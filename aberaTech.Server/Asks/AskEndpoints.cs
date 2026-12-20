using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using aberaTech.Scheduling.Admin;
using aberaTech.Scheduling.Alerts;
using aberaTech.Scheduling.Asks;
using NodaTime;

namespace aberaTech.Server.Asks;

/// <summary>The "Asks" section: the token Claude sessions present.</summary>
public sealed class AskOptions
{
    public const string Section = "Asks";

    /// <summary>
    /// The shared secret every machine's `needs-neb` command presents. A
    /// container app secret (needs-neb-token), never appsettings. Unset, the
    /// session routes refuse every call and the owner page still works.
    /// </summary>
    public string? Token { get; init; }

    /// <summary>The dev box's heartbeat token, which the box already holds. Set from DevBox:HeartbeatToken.</summary>
    public string? BoxToken { get; init; }
}

/// <summary>What a session posts to /api/asks/session.</summary>
public sealed record AskRequest(
    [property: JsonPropertyName("session")] string? Session,
    [property: JsonPropertyName("sessionId")] string? SessionId,
    [property: JsonPropertyName("machine")] string? Machine,
    [property: JsonPropertyName("action")] string? Action,
    [property: JsonPropertyName("link")] string? Link,
    [property: JsonPropertyName("minutes")] int? Minutes);

/// <summary>What the page posts for Delay: when the ask alerts again.</summary>
public sealed record AskDelayRequest([property: JsonPropertyName("until")] DateTimeOffset? Until);

/// <summary>What the page posts for Skip: an optional reason for the session.</summary>
public sealed record AskSkipRequest([property: JsonPropertyName("reason")] string? Reason);

/// <summary>
/// One alert per new ask, through Pushover at normal priority. His iPhone's
/// Focus and silent switch hold it back like any other app's message, and
/// it sounds once. Pushover deletes it from the phone when the ask expires
/// (pushover.net/api#ttl). At most <see cref="MaxPerHour"/> an hour, so a
/// looping session cannot flood the phone.
/// </summary>
/// <remarks>
/// On 2026-12-19 he chose alerts that sound through Silent, at emergency
/// priority. On 2026-12-20 they broke through his Focus at a movie and
/// while working out. He said these are not emergencies and asked for a
/// priority his Focus obeys.
/// </remarks>
public sealed class AskNotifier(IServiceProvider services, TimeProvider clock, ILogger<AskNotifier> logger)
{
    public const int MaxPerHour = 30;

    /// <summary>Pushover's normal priority: no retry, and no sound past Focus or Silent (pushover.net/api#priority).</summary>
    public const int Priority = 0;

    public const string Page = "https://abera.tech/asks";

    private readonly Lock _lock = new();
    private readonly Queue<DateTimeOffset> _sent = new();

    /// <summary>Sends the alert. Ok is false when none went. Receipt stops it.</summary>
    public Task<(bool Ok, string? Receipt)> SendAsync(NebAsk ask, CancellationToken cancellationToken) =>
        SendAsync(ask, ask.Action, cancellationToken);

    /// <summary>The one alert of a delayed ask, at the time he picked.</summary>
    public Task<(bool Ok, string? Receipt)> SendDelayedAsync(NebAsk ask, CancellationToken cancellationToken) =>
        SendAsync(ask, $"Delayed: {ask.Action}", cancellationToken);

    private async Task<(bool Ok, string? Receipt)> SendAsync(NebAsk ask, string title, CancellationToken cancellationToken)
    {
        var pushover = services.GetService<PushoverClient>();
        if (pushover is null || !Allowed()) return (false, null);

        var life = Math.Max(60, (int)Math.Ceiling((ask.ExpiresAt - ask.CreatedAt).TotalSeconds));
        var result = await pushover.SendAsync(
            title,
            $"{ask.Machine} · {ask.Session}",
            new PushoverDelivery(Priority, null, null, null, Url: Page, TtlSeconds: life),
            cancellationToken);
        if (!result.Ok) logger.LogWarning("Ask alert failed: {Error}", result.Error);
        return (result.Ok, result.Receipt);
    }

    /// <summary>Stops the alerts of cleared asks. A failure is logged: the alert then stops at its expiry.</summary>
    public async Task CancelAsync(IEnumerable<string?> receipts, CancellationToken cancellationToken)
    {
        var pushover = services.GetService<PushoverClient>();
        if (pushover is null) return;
        foreach (var receipt in receipts)
        {
            if (receipt is null) continue;
            var result = await pushover.CancelAsync(receipt, cancellationToken);
            if (!result.Ok) logger.LogWarning("Ask alert cancel failed: {Error}", result.Error);
        }
    }

    private bool Allowed()
    {
        var now = clock.GetUtcNow();
        lock (_lock)
        {
            while (_sent.TryPeek(out var oldest) && now - oldest > TimeSpan.FromHours(1)) _sent.Dequeue();
            if (_sent.Count >= MaxPerHour) return false;
            _sent.Enqueue(now);
            return true;
        }
    }
}

/// <summary>
/// The one channel for everything a Claude session needs the owner to do.
/// A session posts its ask with the shared token and clears it when it
/// stops waiting. The owner reads the open asks on /asks and marks one done
/// there.
/// </summary>
/// <remarks>
/// On 2026-12-19 about ten sessions on three machines asked the owner for
/// clicks and phone steps in their own transcripts and in long messages,
/// and the Claude app's own pushes never reached his phone. Session routes
/// take the token. Owner routes take the owner's sign-in.
/// </remarks>
public static class AskEndpoints
{
    public const string SessionPath = "/api/asks/session";

    public static IEndpointRouteBuilder MapAskEndpoints(this IEndpointRouteBuilder routes, AskOptions options)
    {
        var owner = routes.MapGroup("/api/asks")
            .RequireAuthorization(AdminAuth.PolicyName)
            .WithTags("Asks");

        owner.MapGet("", async (INebAskStore store, IClock clock, CancellationToken cancellationToken) =>
            Results.Ok(new { asks = (await store.OpenAsync(clock.GetCurrentInstant(), cancellationToken)).Select(View) }));

        owner.MapDelete("/{id:guid}", async (Guid id, INebAskStore store, AskNotifier notifier, IClock clock, CancellationToken cancellationToken) =>
            await Clear(id, "owner", store, notifier, clock, cancellationToken))
            .RequireRateLimiting(AlertsEndpoints.ActionsPolicy);

        // Seen: he will do it later. It stays listed and sends no more alerts.
        owner.MapPost("/{id:guid}/seen", async (Guid id, INebAskStore store, IClock clock, CancellationToken cancellationToken) =>
            await store.SeeAsync(id, clock.GetCurrentInstant(), cancellationToken) ? Results.NoContent() : Results.NotFound())
            .RequireRateLimiting(AlertsEndpoints.ActionsPolicy);

        // Delay: one alert again at the time he picked, at most a day out.
        owner.MapPost("/{id:guid}/delay", async (Guid id, AskDelayRequest body, INebAskStore store, IClock clock, CancellationToken cancellationToken) =>
        {
            var now = clock.GetCurrentInstant();
            if (body.Until is not { } until) return Results.ValidationProblem(new Dictionary<string, string[]> { ["until"] = ["When to alert again."] });
            var at = Instant.FromDateTimeOffset(until);
            if (at <= now || at > now + NebAsk.MaxDelay)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["until"] = ["A time in the next 24 hours."] });
            return await store.DelayAsync(id, at, now, cancellationToken) ? Results.NoContent() : Results.NotFound();
        }).RequireRateLimiting(AlertsEndpoints.ActionsPolicy);

        // Skip: he will not do it. The session reads the reason and stops waiting.
        owner.MapPost("/{id:guid}/skip", async (Guid id, AskSkipRequest body, INebAskStore store, AskNotifier notifier, IClock clock, CancellationToken cancellationToken) =>
        {
            var reason = string.IsNullOrWhiteSpace(body.Reason) ? null : body.Reason.Trim();
            if (reason is { Length: > NebAsk.MaxSkipReason })
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["reason"] = [$"At most {NebAsk.MaxSkipReason} characters."] });
            var (cleared, receipt) = await store.SkipAsync(id, reason, clock.GetCurrentInstant(), cancellationToken);
            if (!cleared) return Results.NotFound();
            await notifier.CancelAsync([receipt], CancellationToken.None);
            return Results.NoContent();
        }).RequireRateLimiting(AlertsEndpoints.ActionsPolicy);

        var session = routes.MapGroup(SessionPath)
            .AllowAnonymous()
            .RequireRateLimiting(AlertsEndpoints.ActionsPolicy)
            .WithTags("Asks");

        // Open asks, and the ones he closed in the last day, so a session
        // learns Done or Skip and his reason.
        session.MapGet("", async (HttpRequest request, INebAskStore store, IClock clock, CancellationToken cancellationToken) =>
        {
            if (!Allowed(request, options)) return Results.Unauthorized();
            var now = clock.GetCurrentInstant();
            var closed = await store.ClosedByOwnerAsync(now - Duration.FromDays(1), cancellationToken);
            return Results.Ok(new
            {
                asks = (await store.OpenAsync(now, cancellationToken)).Select(View),
                closed = closed.Select(ask => new
                {
                    id = ask.Id, sessionId = ask.SessionId, action = ask.Action, outcome = ask.Outcome,
                    reason = ask.Reason, closedAt = ask.ClosedAt.ToDateTimeOffset()
                })
            });
        });

        session.MapPost("", async (HttpRequest request, AskRequest body, INebAskStore store, AskNotifier notifier, IClock clock, CancellationToken cancellationToken) =>
        {
            if (!Allowed(request, options)) return Results.Unauthorized();

            var problem = Problem(body);
            if (problem is not null) return Results.ValidationProblem(new Dictionary<string, string[]> { [problem.Value.Field] = [problem.Value.Message] });

            var ask = new NewNebAsk(
                body.Session!.Trim(),
                string.IsNullOrWhiteSpace(body.SessionId) ? null : body.SessionId.Trim(),
                body.Machine!.Trim(),
                body.Action!.Trim(),
                string.IsNullOrWhiteSpace(body.Link) ? null : body.Link.Trim(),
                Duration.FromMinutes(body.Minutes ?? NebAsk.DefaultMinutes));
            var (opened, created) = await store.OpenAsync(ask, clock.GetCurrentInstant(), cancellationToken);
            var alerted = false;
            if (created)
            {
                var (ok, receipt) = await notifier.SendAsync(opened, cancellationToken);
                alerted = ok;
                if (receipt is not null) await store.SetReceiptAsync(opened.Id, receipt, cancellationToken);
            }

            return created
                ? Results.Created($"{SessionPath}/{opened.Id}", new { id = opened.Id, created, alerted, expiresAt = opened.ExpiresAt.ToDateTimeOffset() })
                : Results.Ok(new { id = opened.Id, created, alerted, expiresAt = opened.ExpiresAt.ToDateTimeOffset() });
        });

        session.MapDelete("/{id:guid}", async (Guid id, HttpRequest request, INebAskStore store, AskNotifier notifier, IClock clock, CancellationToken cancellationToken) =>
            Allowed(request, options)
                ? await Clear(id, "session", store, notifier, clock, cancellationToken)
                : Results.Unauthorized());

        // Every open ask of one session: the hook calls this when the owner
        // answers in the session, and when the session ends.
        session.MapDelete("", async (HttpRequest request, string? sessionId, INebAskStore store, AskNotifier notifier, IClock clock, CancellationToken cancellationToken) =>
        {
            if (!Allowed(request, options)) return Results.Unauthorized();
            if (string.IsNullOrWhiteSpace(sessionId) || sessionId.Length > NebAsk.MaxSessionId) return Results.BadRequest();
            var receipts = await store.ClearSessionAsync(sessionId.Trim(), "session", clock.GetCurrentInstant(), cancellationToken);
            await notifier.CancelAsync(receipts, CancellationToken.None);
            return Results.Ok(new { cleared = receipts.Count });
        });

        return routes;
    }

    /// <summary>Clears one ask and stops its alert.</summary>
    private static async Task<IResult> Clear(Guid id, string by, INebAskStore store, AskNotifier notifier, IClock clock, CancellationToken cancellationToken)
    {
        var (cleared, receipt) = await store.ClearAsync(id, by, clock.GetCurrentInstant(), cancellationToken);
        if (!cleared) return Results.NotFound();
        await notifier.CancelAsync([receipt], CancellationToken.None);
        return Results.NoContent();
    }

    private static object View(NebAsk ask) => new
    {
        id = ask.Id,
        session = ask.Session,
        sessionId = ask.SessionId,
        machine = ask.Machine,
        action = ask.Action,
        link = ask.Link,
        createdAt = ask.CreatedAt.ToDateTimeOffset(),
        expiresAt = ask.ExpiresAt.ToDateTimeOffset(),
        state = ask.State,
        seenAt = ask.SeenAt?.ToDateTimeOffset(),
        delayedUntil = ask.DelayedUntil?.ToDateTimeOffset()
    };

    /// <summary>The first field that is missing, too long, or not allowed. Null when the ask is good.</summary>
    internal static (string Field, string Message)? Problem(AskRequest body)
    {
        static bool Bad(string? value, int max) => string.IsNullOrWhiteSpace(value) || value.Trim().Length > max;

        if (Bad(body.Action, NebAsk.MaxAction)) return ("action", $"One action, 1 to {NebAsk.MaxAction} characters.");
        if (Bad(body.Session, NebAsk.MaxSession)) return ("session", $"The session's title, 1 to {NebAsk.MaxSession} characters.");
        if (Bad(body.Machine, NebAsk.MaxMachine)) return ("machine", $"The machine, 1 to {NebAsk.MaxMachine} characters.");
        if (body.SessionId is { } id && id.Trim().Length > NebAsk.MaxSessionId) return ("sessionId", $"At most {NebAsk.MaxSessionId} characters.");
        if (body.Minutes is { } minutes && minutes is < 1 or > NebAsk.MaxMinutes) return ("minutes", $"1 to {NebAsk.MaxMinutes}.");
        if (!NebAsk.IsLink(body.Link?.Trim())) return ("link", "An https link to Claude, abera.tech, GitHub, Gmail, or Notion, or a claude:// session link.");
        return null;
    }

    /// <summary>A session's token, or the dev box's own.</summary>
    private static bool Allowed(HttpRequest request, AskOptions options) =>
        Presents(request, options.Token) || Presents(request, options.BoxToken);

    /// <summary>The request carries this bearer token. An unset token is never presented.</summary>
    private static bool Presents(HttpRequest request, string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;
        var header = request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.Ordinal)) return false;
        var given = Encoding.UTF8.GetBytes(header["Bearer ".Length..].Trim());
        var expected = Encoding.UTF8.GetBytes(token);
        return CryptographicOperations.FixedTimeEquals(given, expected);
    }
}

/// <summary>
/// Sends the one alert of each delayed ask when its time comes. Checks every
/// <see cref="Interval"/>. An ask is marked before it is sent, so two
/// instances never alert twice.
/// </summary>
public sealed class AskDelayWorker(IServiceScopeFactory scopes, AskNotifier notifier, IClock clock, ILogger<AskDelayWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    /// <summary>One pass. Returns how many alerts went.</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<INebAskStore>();
        var now = clock.GetCurrentInstant();
        var sent = 0;
        foreach (var ask in await store.DueAsync(now, cancellationToken))
        {
            if (!await store.MarkDelayAlertedAsync(ask.Id, now, cancellationToken)) continue;
            var (ok, receipt) = await notifier.SendDelayedAsync(ask, cancellationToken);
            if (receipt is not null) await store.SetReceiptAsync(ask.Id, receipt, cancellationToken);
            if (ok) sent++;
        }

        return sent;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (Exception error) when (error is not OperationCanceledException) { logger.LogWarning(error, "Delayed ask alerts failed"); }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
