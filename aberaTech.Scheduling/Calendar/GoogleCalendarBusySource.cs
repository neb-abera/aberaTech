using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using aberaTech.Scheduling.Data;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace aberaTech.Scheduling.Calendar;

/// <summary>Reads the host's Google calendar so booked-elsewhere time is not offered here.</summary>
public sealed class GoogleCalendarBusySource(
    HttpClient http,
    SchedulingDbContext database,
    GoogleAccessTokens tokens,
    GoogleCalendarOptions options,
    GoogleBusyCache cache,
    IClock clock,
    ILogger<GoogleCalendarBusySource> logger) : IBusySource
{
    public async Task<IReadOnlyList<Interval>> GetBusyAsync(Interval range, CancellationToken cancellationToken)
    {
        if (cache.Current(range, clock.GetCurrentInstant()) is { } known)
        {
            return known;
        }

        await cache.Gate.WaitAsync(cancellationToken);
        try
        {
            // Re-check inside the gate: several requests can arrive together on
            // a cold cache, and only the first should call Google.
            var now = clock.GetCurrentInstant();
            if (cache.Current(range, now) is { } learned)
            {
                return learned;
            }

            var credential = await database.Set<HostCalendarCredential>()
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);

            if (credential is null)
            {
                cache.Clear();
                return [];
            }

            var (busy, problem) = await AskAsync(credential, range, cancellationToken);
            if (busy is null)
            {
                return cache.Failed(now, problem);
            }

            cache.Learned(busy, range, now + Duration.FromSeconds(options.CacheSeconds), now);
            return busy;
        }
        finally
        {
            cache.Gate.Release();
        }
    }

    /// <summary>
    /// Whether the calendar can be read, for the host's page. Asks Google
    /// about the next hour unless it was asked in the last 30 s.
    /// </summary>
    /// <remarks>
    /// Asked here, so the host learns of it with nobody on the booking page.
    /// The hour's answer is thrown away. Kept, it would replace the weeks of
    /// busy time a failing Google is answered from.
    /// </remarks>
    public async Task<CalendarProblem?> ProblemAsync(HostCalendarCredential credential, CancellationToken cancellationToken)
    {
        if (cache.IsProblemCurrent(credential.ConnectedAt, clock.GetCurrentInstant()))
        {
            return cache.Problem;
        }

        await cache.Gate.WaitAsync(cancellationToken);
        try
        {
            var now = clock.GetCurrentInstant();
            if (!cache.IsProblemCurrent(credential.ConnectedAt, now))
            {
                var (busy, problem) = await AskAsync(credential, new Interval(now, now + Duration.FromHours(1)), cancellationToken);
                if (busy is null) cache.Failed(now, problem);
                else cache.Answered(now);
            }

            return cache.Problem;
        }
        finally
        {
            cache.Gate.Release();
        }
    }

    /// <summary>One question to Google: the busy time, or null and what went wrong.</summary>
    private async Task<(IReadOnlyList<Interval>? Busy, CalendarProblem Problem)> AskAsync(
        HostCalendarCredential credential,
        Interval range,
        CancellationToken cancellationToken)
    {
        try
        {
            var accessToken = await tokens.GetAccessTokenAsync(credential.ProtectedRefreshToken, cancellationToken);

            if (accessToken is null)
            {
                // Connected, and Google gave no token. Every slot now looks
                // free, so it is said, where before it was silent.
                logger.LogWarning("Google refused the stored calendar token. Slots may be offered that are busy on the calendar.");
                return (null, tokens.ConnectionRefused ? CalendarProblem.Refused : CalendarProblem.Unreadable);
            }

            return (await QueryFreeBusyAsync(accessToken, credential.CalendarId, range, cancellationToken), default);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // A timeout arrives here too, as a TaskCanceledException that
            // no caller asked for.
            logger.LogWarning(exception, "Google free/busy could not be read. Slots may be offered that are busy on the calendar.");
            return (null, CalendarProblem.Unreadable);
        }
    }

    private async Task<IReadOnlyList<Interval>> QueryFreeBusyAsync(
        string accessToken,
        string calendarId,
        Interval range,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new
        {
            timeMin = InstantPattern.ExtendedIso.Format(range.Start),
            timeMax = InstantPattern.ExtendedIso.Format(range.End),
            items = new[] { new { id = calendarId } }
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/calendar/v3/freeBusy")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var response = await http.SendAsync(request, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Google free/busy returned {(int)response.StatusCode}.");
        }

        return Parse(await response.Content.ReadAsStringAsync(cancellationToken), calendarId);
    }

    /// <summary>
    /// Pulls the busy blocks out of a free/busy response.
    /// </summary>
    /// <remarks>
    /// Internal so it can be tested against a captured response without a
    /// network: the parsing is where a change in Google's shape would break
    /// this, and that is worth an assertion rather than a hope.
    /// </remarks>
    internal static IReadOnlyList<Interval> Parse(string json, string calendarId)
    {
        using var document = JsonDocument.Parse(json);

        if (!document.RootElement.TryGetProperty("calendars", out var calendars)
            || !calendars.TryGetProperty(calendarId, out var calendar))
        {
            throw new InvalidOperationException($"Google free/busy did not answer for calendar {calendarId}.");
        }

        // Google answers 200 with an errors list and no busy times for a
        // calendar it cannot read. Read as an empty calendar, that offered
        // every slot and logged nothing.
        if (calendar.TryGetProperty("errors", out var errors) && errors.GetArrayLength() > 0)
        {
            throw new InvalidOperationException($"Google free/busy reported {errors} for calendar {calendarId}.");
        }

        if (!calendar.TryGetProperty("busy", out var busy))
        {
            return [];
        }

        var intervals = new List<Interval>();

        foreach (var period in busy.EnumerateArray())
        {
            var start = period.TryGetProperty("start", out var from) ? from.GetString() : null;
            var end = period.TryGetProperty("end", out var to) ? to.GetString() : null;

            if (start is null || end is null)
            {
                continue;
            }

            if (TryParseRfc3339(start) is { } busyStart
                && TryParseRfc3339(end) is { } busyEnd
                && busyEnd > busyStart)
            {
                intervals.Add(new Interval(busyStart, busyEnd));
            }
        }

        return BusyMerge.Coalesce(intervals);
    }

    /// <summary>
    /// Parses an RFC 3339 timestamp, with or without a numeric offset.
    /// </summary>
    /// <remarks>
    /// Both forms are necessary. NodaTime's ExtendedIso pattern requires a "Z"
    /// and rejects "2027-06-01T09:00:00-04:00" outright — and a rejected period
    /// is a period silently dropped, which would offer a slot in the middle of
    /// something the host is already doing. The offset form is the dangerous one
    /// precisely because it fails quietly rather than loudly.
    /// </remarks>
    private static Instant? TryParseRfc3339(string value)
    {
        var utc = InstantPattern.ExtendedIso.Parse(value);
        if (utc.Success)
        {
            return utc.Value;
        }

        var offset = OffsetDateTimePattern.Rfc3339.Parse(value);
        return offset.Success ? offset.Value.ToInstant() : null;
    }
}
