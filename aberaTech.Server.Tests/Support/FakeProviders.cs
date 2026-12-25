using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;

namespace aberaTech.Server.Tests.Support;

/// <summary>One text as Twilio's API received it.</summary>
public sealed record TwilioSend(string Sid, string To, string From, string Body, string StatusCallback);

/// <summary>One call to Google's events API, with the event it named.</summary>
public sealed record GoogleEventCall(string Method, string EventId, string Query, string? Body);

/// <summary>
/// Twilio and Google as the server meets them over HTTP. The senders and
/// readers under test are the ones production runs, down to the URL and the
/// form fields. Any other address throws, so no test reaches the internet.
/// </summary>
public sealed class FakeProviders
{
    private readonly ConcurrentQueue<TwilioSend> _texts = new();
    private readonly ConcurrentQueue<GoogleEventCall> _eventCalls = new();
    private readonly ConcurrentDictionary<string, GoogleEvent> _events = new();
    private int _sids;
    private int _freeBusyCalls;

    /// <summary>What Twilio answers instead of accepting, by number. Null accepts.</summary>
    public Func<string, (HttpStatusCode Status, int Code)?> TwilioRefuses { get; set; } = _ => null;

    /// <summary>Every request to Twilio fails to connect.</summary>
    public bool TwilioDown { get; set; }

    /// <summary>Google answers free/busy with 503.</summary>
    public bool FreeBusyDown { get; set; }

    /// <summary>Google accepts the connection and answers nothing until the client gives up.</summary>
    public bool GoogleHangs { get; set; }

    /// <summary>Google refuses the refresh token, as after the grant is withdrawn.</summary>
    public bool TokenRevoked { get; set; }

    /// <summary>Busy periods on the host's calendar, as RFC 3339 text.</summary>
    public List<(string Start, string End)> Busy { get; } = [];

    public IReadOnlyList<TwilioSend> Texts => [.. _texts];

    public IReadOnlyList<GoogleEventCall> EventCalls => [.. _eventCalls];

    public int FreeBusyCalls => Volatile.Read(ref _freeBusyCalls);

    /// <summary>The bodies sent to one number, in order.</summary>
    public IReadOnlyList<string> TextsTo(string phone) => [.. _texts.Where(text => text.To == phone).Select(text => text.Body)];

    /// <summary>The visitor answers no on the invite.</summary>
    public void Decline(Guid booking) => Change(booking, held => held with { Response = "declined" });

    /// <summary>The host drags the event.</summary>
    public void Move(Guid booking, string start, string end) => Change(booking, held => held with { Start = start, End = end });

    public HttpMessageHandler Handler() => new Line(this);

    private void Change(Guid booking, Func<GoogleEvent, GoogleEvent> change) =>
        _events.AddOrUpdate(
            booking.ToString("N"), _ => throw new InvalidOperationException("Google holds no such event."), (_, held) => change(held));

    private async Task<HttpResponseMessage> AnswerAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!;
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);

        if (uri.Host == "api.twilio.com") return Twilio(body!);

        if (uri.Host is "oauth2.googleapis.com" or "www.googleapis.com" && GoogleHangs)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        if (uri.Host == "oauth2.googleapis.com")
        {
            return TokenRevoked
                ? Json(HttpStatusCode.BadRequest, """{"error":"invalid_grant","error_description":"Token has been expired or revoked."}""")
                : Json(HttpStatusCode.OK, """{"access_token":"fake-access","expires_in":3599}""");
        }

        if (uri.Host == "www.googleapis.com" && uri.AbsolutePath == "/calendar/v3/freeBusy")
        {
            Interlocked.Increment(ref _freeBusyCalls);
            var asked = JsonDocument.Parse(body!).RootElement;
            var (from, to) = (asked.GetProperty("timeMin").GetDateTimeOffset(), asked.GetProperty("timeMax").GetDateTimeOffset());
            var inside = Busy.Where(period => At(period.End) > from && At(period.Start) < to);
            return FreeBusyDown
                ? Json(HttpStatusCode.ServiceUnavailable, """{"error":{"code":503}}""")
                : Json(HttpStatusCode.OK, JsonSerializer.Serialize(new
                {
                    calendars = new Dictionary<string, object>
                    {
                        ["primary"] = new { busy = inside.Select(period => new { start = period.Start, end = period.End }) }
                    }
                }));
        }

        const string events = "/calendar/v3/calendars/primary/events";
        if (uri.Host == "www.googleapis.com" && uri.AbsolutePath.StartsWith(events, StringComparison.Ordinal))
        {
            return Event(request.Method.Method, uri.AbsolutePath[events.Length..].TrimStart('/'), uri.Query, body);
        }

        throw new InvalidOperationException($"The tests do not reach {uri.GetLeftPart(UriPartial.Path)}.");
    }

    private HttpResponseMessage Twilio(string body)
    {
        if (TwilioDown) throw new HttpRequestException("Connection refused.");

        var form = HttpUtility.ParseQueryString(body);
        if (TwilioRefuses(form["To"]!) is { } refusal)
        {
            return Json(refusal.Status, JsonSerializer.Serialize(new { code = refusal.Code, message = "Refused." }));
        }

        var sid = $"SM{Interlocked.Increment(ref _sids):D32}";
        _texts.Enqueue(new TwilioSend(sid, form["To"]!, form["From"]!, form["Body"]!, form["StatusCallback"] ?? string.Empty));
        return Json(HttpStatusCode.Created, JsonSerializer.Serialize(new { sid, status = "queued" }));
    }

    private HttpResponseMessage Event(string method, string id, string query, string? body)
    {
        if (method == "POST")
        {
            var root = JsonDocument.Parse(body!).RootElement;
            id = root.GetProperty("id").GetString()!;
            _eventCalls.Enqueue(new GoogleEventCall(method, id, query, body));
            var added = _events.TryAdd(id, new GoogleEvent(
                "confirmed",
                root.GetProperty("start").GetProperty("dateTime").GetString()!,
                root.GetProperty("end").GetProperty("dateTime").GetString()!,
                root.GetProperty("attendees")[0].GetProperty("email").GetString()!,
                "needsAction"));
            return Json(added ? HttpStatusCode.OK : HttpStatusCode.Conflict, "{}");
        }

        if (method == "DELETE") _eventCalls.Enqueue(new GoogleEventCall(method, id, query, body));

        if (!_events.TryGetValue(id, out var held)) return Json(HttpStatusCode.NotFound, "{}");

        if (method == "DELETE")
        {
            _events[id] = held with { Status = "cancelled" };
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        return Json(HttpStatusCode.OK, JsonSerializer.Serialize(new
        {
            status = held.Status,
            start = new { dateTime = held.Start },
            end = new { dateTime = held.End },
            attendees = new[] { new { email = held.Email, responseStatus = held.Response } }
        }));
    }

    private static DateTimeOffset At(string time) =>
        DateTimeOffset.Parse(time, System.Globalization.CultureInfo.InvariantCulture);

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed record GoogleEvent(string Status, string Start, string End, string Email, string Response);

    private sealed class Line(FakeProviders providers) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            providers.AnswerAsync(request, cancellationToken);
    }
}
