using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.WebUtilities;
using NodaTime;

namespace aberaTech.Scheduling.Alerts;

/// <summary>One message the fake Pushover took.</summary>
/// <remarks>
/// Retry, expire, sound and callback are null when the request left them
/// out. Receipt is the one the fake answered an emergency message with.
/// </remarks>
public sealed record FakeMessage(
    string Title, string Message, string Priority, string? Retry, string? Expire, string? Sound,
    string? Callback = null, string? Receipt = null);

/// <summary>One push the fake Apple took: the host, the plan version and the headers. Never the token.</summary>
public sealed record FakePush(
    string Host, long Version, string PushType, string Priority, string Topic, string CollapseId, string Body);

/// <summary>
/// Development only: a calendar and a Pushover that live in this process,
/// so `make up` and the browser suite can drive /alerts without either
/// account. The real <see cref="CalendarFeed"/> and <see cref="PushoverClient"/>
/// run on top; only the network under them is replaced. Program.cs wires
/// this in Development with Alerts:Fake set, and a test proves Production
/// never does.
/// </summary>
/// <remarks>
/// The calendar's events are placed relative to an anchor minute, so their
/// keys hold still across reads and a Skip sticks. The anchor is the
/// process start until <see cref="Reanchor"/> moves it to the present. The
/// browser suite calls it first, so its events are hours ahead of the test
/// however long the app has been up. Anchored at the start alone, the
/// standup began 3 h after it and the suite failed from then on.
/// </remarks>
public sealed class FakeAlertServices(IClock clock)
{
    private readonly Lock _lock = new();
    private readonly ConcurrentQueue<FakeMessage> _sent = new();
    private readonly ConcurrentQueue<string> _cancelled = new();
    private readonly ConcurrentQueue<FakePush> _pushes = new();
    private Instant _anchor = Minute(clock.GetCurrentInstant());
    private bool _failing;
    private Instant? _dueStart;
    private int _dueCount;
    private readonly ConcurrentDictionary<string, bool> _acknowledgedInApp = new(StringComparer.Ordinal);
    private readonly List<string> _deleted = [];

    /// <summary>
    /// The owner's Google Calendar and its stored connection, in memory. It
    /// knows the standing events below, at the same times, so a type change,
    /// an edit or a deletion on the page has something to change.
    /// </summary>
    public FakeGoogleCalendar Google { get; } = Seeded(Minute(clock.GetCurrentInstant()));

    /// <summary>How many days the daily standing event repeats.</summary>
    public const int DailyCount = 3;

    /// <summary>
    /// The daily standing event's rule: weekly on the weekday of its first
    /// start and the next two, three occurrences. The same days as
    /// FREQ=DAILY;COUNT=3, written with BYDAY so a move of the series to
    /// another day has a rule to rewrite.
    /// </summary>
    public static string DailyRule(Instant start)
    {
        string[] days = ["MO", "TU", "WE", "TH", "FR", "SA", "SU"];
        var first = (int)start.InUtc().DayOfWeek - 1;
        var byDay = string.Join(',', Enumerable.Range(0, DailyCount).Select(day => days[(first + day) % 7]));
        return $"RRULE:FREQ=WEEKLY;BYDAY={byDay};COUNT={DailyCount}";
    }

    private static FakeGoogleCalendar Seeded(Instant anchor) => Seed(new FakeGoogleCalendar(), anchor);

    /// <summary>The standing events, as the calendar below places them from <paramref name="anchor"/>.</summary>
    private static FakeGoogleCalendar Seed(FakeGoogleCalendar google, Instant anchor)
    {
        google.Seed("e2e-standup", "Dial-in: room 4", start: anchor + Duration.FromHours(3), summary: "E2E standup");
        google.Seed("e2e-review", start: anchor + Duration.FromHours(5), minutes: 60, summary: "E2E review #critical");
        google.Seed(
            "e2e-daily", recurring: true, start: anchor + Duration.FromHours(4), timeZone: "UTC", count: DailyCount,
            summary: "E2E daily", recurrence: [DailyRule(anchor + Duration.FromHours(4))]);
        return google;
    }

    public IReadOnlyList<FakeMessage> Sent => [.. _sent];

    /// <summary>The receipts whose repeats were canceled, oldest first.</summary>
    public IReadOnlyList<string> Cancelled => [.. _cancelled];

    /// <summary>
    /// Adds an alarm that is due now, until the next <see cref="Reanchor"/>:
    /// "E2E drill", marked #critical, starting in 30 minutes with a reminder
    /// an hour before. Each call is a new event, so an earlier engine's
    /// acknowledgment of the last one does not carry over. Returns its UID.
    /// </summary>
    public string AddDue()
    {
        int count;
        lock (_lock)
        {
            _dueStart = clock.GetCurrentInstant() + Duration.FromMinutes(30);
            count = ++_dueCount;
        }

        Google.Seed($"e2e-drill-{count}");
        return $"e2e-drill-{count}";
    }

    /// <summary>
    /// Places the calendar's events relative to the present minute, and ends
    /// <see cref="Fail"/>. The events created through the page since the last
    /// reset are deleted from the fake Google, and the feed lists them as
    /// canceled, as Google's does, so the server stops keeping them. The
    /// standing events are put back in the fake Google as they were, at the
    /// new times, whatever an earlier run edited or deleted.
    /// </summary>
    public void Reanchor()
    {
        var gone = Google.ForgetInserted();
        var anchor = Minute(clock.GetCurrentInstant());
        Seed(Google, anchor);
        lock (_lock)
        {
            _anchor = anchor;
            _failing = false;
            _dueStart = null;
            _deleted.AddRange(gone);
        }
    }

    /// <summary>
    /// The calendar answers 404 until the next <see cref="Reanchor"/>, as
    /// Google does for a wrong secret address. For the page's failed-read
    /// banner in the browser suite.
    /// </summary>
    public void Fail()
    {
        lock (_lock) _failing = true;
    }

    public string Calendar()
    {
        static string Utc(Instant instant) => instant.ToDateTimeUtc().ToString("yyyyMMdd'T'HHmmss'Z'");

        Instant anchor;
        Instant? due;
        int dueCount;
        string[] deleted;
        lock (_lock)
        {
            anchor = _anchor;
            due = _dueStart;
            dueCount = _dueCount;
            deleted = [.. _deleted];
        }

        var tomorrow = anchor.InUtc().Date.PlusDays(1);
        string[] drill = due is { } start
            ?
            [
                "BEGIN:VEVENT",
                $"UID:e2e-drill-{dueCount}",
                $"DTSTART:{Utc(start)}",
                $"DTEND:{Utc(start + Duration.FromMinutes(30))}",
                "SUMMARY:E2E drill #critical",
                "BEGIN:VALARM",
                "ACTION:DISPLAY",
                "TRIGGER:-PT1H",
                "END:VALARM",
                "END:VEVENT"
            ]
            : [];
        return string.Join("\r\n",
        [
            "BEGIN:VCALENDAR",
            "PRODID:-//aberaTech//Development calendar//EN",
            "VERSION:2.0",
            "X-WR-CALNAME:owner@example.test",
            "X-WR-TIMEZONE:America/New_York",
            "BEGIN:VEVENT",
            "UID:e2e-standup",
            $"DTSTART:{Utc(anchor + Duration.FromHours(3))}",
            $"DTEND:{Utc(anchor + Duration.FromHours(3.5))}",
            "SUMMARY:E2E standup",
            "LOCATION:Room 4",
            "BEGIN:VALARM",
            "ACTION:DISPLAY",
            "TRIGGER:-PT15M",
            "END:VALARM",
            "END:VEVENT",
            "BEGIN:VEVENT",
            "UID:e2e-review",
            $"DTSTART:{Utc(anchor + Duration.FromHours(5))}",
            $"DTEND:{Utc(anchor + Duration.FromHours(6))}",
            "SUMMARY:E2E review #critical",
            "END:VEVENT",
            "BEGIN:VEVENT",
            "UID:e2e-daily",
            $"DTSTART:{Utc(anchor + Duration.FromHours(4))}",
            $"DTEND:{Utc(anchor + Duration.FromHours(4.5))}",
            DailyRule(anchor + Duration.FromHours(4)),
            "SUMMARY:E2E daily",
            "BEGIN:VALARM",
            "ACTION:DISPLAY",
            "TRIGGER:-PT10M",
            "END:VALARM",
            "END:VEVENT",
            "BEGIN:VEVENT",
            "UID:e2e-holiday",
            $"DTSTART;VALUE=DATE:{tomorrow:yyyyMMdd}",
            $"DTEND;VALUE=DATE:{tomorrow.PlusDays(1):yyyyMMdd}",
            "SUMMARY:E2E holiday",
            "END:VEVENT",
            "BEGIN:VEVENT",
            "UID:e2e-cancelled",
            $"DTSTART:{Utc(anchor + Duration.FromHours(6))}",
            "SUMMARY:E2E cancelled",
            "STATUS:CANCELLED",
            "END:VEVENT",
            .. drill,
            .. deleted.SelectMany(uid => new[]
            {
                "BEGIN:VEVENT",
                $"UID:{uid}",
                $"DTSTART:{Utc(anchor - Duration.FromDays(1))}",
                "SUMMARY:Deleted",
                "STATUS:CANCELLED",
                "END:VEVENT"
            }),
            "END:VCALENDAR",
            ""
        ]);
    }

    public HttpMessageHandler CalendarHandler() => new Handler(_ =>
    {
        bool failing;
        lock (_lock) failing = _failing;
        return Task.FromResult(failing
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(Calendar(), System.Text.Encoding.UTF8, "text/calendar")
            });
    });

    /// <summary>The pushes the fake Apple took, oldest first.</summary>
    public IReadOnlyList<FakePush> Pushes => [.. _pushes];

    /// <summary>
    /// A key, key id and team id for the fake Apple, made at start. The key
    /// is a new P-256 key each run and signs nothing outside this process.
    /// </summary>
    public static Dictionary<string, string?> DevelopmentApns()
    {
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        return new Dictionary<string, string?>
        {
            ["Alerts:ApnsKeyP8"] = key.ExportPkcs8PrivateKeyPem(),
            ["Alerts:ApnsKeyId"] = "DEVKEY0000",
            ["Alerts:ApnsTeamId"] = "DEVTEAM000"
        };
    }

    /// <summary>Apple's push service: takes every push and answers 200, as Apple does for a live token.</summary>
    public HttpMessageHandler ApnsHandler() => new Handler(async request =>
    {
        static string Header(HttpRequestMessage request, string name) =>
            request.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : "";

        var body = await request.Content!.ReadAsStringAsync();
        using var json = System.Text.Json.JsonDocument.Parse(body);
        _pushes.Enqueue(new FakePush(
            request.RequestUri!.Host,
            json.RootElement.GetProperty("v").GetInt64(),
            Header(request, "apns-push-type"),
            Header(request, "apns-priority"),
            Header(request, "apns-topic"),
            Header(request, "apns-collapse-id"),
            body));
        return new HttpResponseMessage(HttpStatusCode.OK);
    });

    /// <summary>
    /// The owner pressed Acknowledge in the Pushover app on the message with
    /// this receipt. The receipts API answers acknowledged from then on. The
    /// callback is the browser suite's to post, as Pushover would.
    /// </summary>
    public void AcknowledgeInApp(string receipt) => _acknowledgedInApp[receipt] = true;

    /// <summary>The one sound the fake Pushover account has uploaded, beside the built-ins.</summary>
    public const string CustomSound = "aberaalarm";

    public HttpMessageHandler PushoverHandler() => new Handler(async request =>
    {
        if (request.RequestUri?.AbsolutePath == "/1/sounds.json")
        {
            // pushover.net/api#sounds: the built-ins and the account's own uploads.
            var sounds = PushoverSounds.BuiltIn.ToDictionary(sound => sound.Name, sound => sound.Description);
            sounds[CustomSound] = "Abera alarm (29.5 s)";
            return Json(System.Text.Json.JsonSerializer.Serialize(new { sounds, status = 1, request = "development" }));
        }

        if (request.RequestUri?.AbsolutePath == "/1/users/validate.json")
        {
            // pushover.net/api#validate: the account's devices. It sends no message.
            return Json("{\"status\":1,\"devices\":[\"development\"],\"licenses\":[\"iOS\"],\"request\":\"development\"}");
        }

        if (request.Method == HttpMethod.Get
            && request.RequestUri?.AbsolutePath.StartsWith("/1/receipts/", StringComparison.Ordinal) == true)
        {
            // pushover.net/api/receipts#poll: /1/receipts/{receipt}.json
            var polled = request.RequestUri.Segments[3].Replace(".json", "", StringComparison.Ordinal);
            var acknowledged = _acknowledgedInApp.ContainsKey(polled) ? 1 : 0;
            return Json($"{{\"status\":1,\"acknowledged\":{acknowledged},\"request\":\"development\"}}");
        }

        var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync());
        if (request.RequestUri?.AbsolutePath.StartsWith("/1/receipts/", StringComparison.Ordinal) == true)
        {
            // pushover.net/api/receipts#cancel: /1/receipts/{receipt}/cancel.json
            _cancelled.Enqueue(request.RequestUri.Segments[3].TrimEnd('/'));
            return Json("{\"status\":1,\"request\":\"development\"}");
        }

        static string? Field(Dictionary<string, Microsoft.Extensions.Primitives.StringValues> form, string name) =>
            form.TryGetValue(name, out var value) ? value.ToString() : null;

        // Pushover answers an emergency message with a receipt, 30 letters and
        // digits. Random, because the database outlives the process: a counter
        // restarted at 1 gave a new alarm the receipt of an acknowledged one.
        var receipt = form["priority"].ToString() == "2"
            ? $"development{System.Security.Cryptography.RandomNumberGenerator.GetHexString(19, lowercase: true)}"
            : null;
        _sent.Enqueue(new FakeMessage(
            form["title"].ToString(),
            form["message"].ToString(),
            form["priority"].ToString(),
            Field(form, "retry"),
            Field(form, "expire"),
            Field(form, "sound"),
            Field(form, "callback"),
            receipt));

        return receipt is not null
            ? Json($"{{\"status\":1,\"request\":\"development\",\"receipt\":\"{receipt}\"}}")
            : Json("{\"status\":1,\"request\":\"development\"}");
    });

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json")
    };

    private static Instant Minute(Instant instant) => Instant.FromUnixTimeSeconds(instant.ToUnixTimeSeconds() / 60 * 60);

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            answer(request);
    }
}
