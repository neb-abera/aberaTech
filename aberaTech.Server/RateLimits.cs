using System.Threading.RateLimiting;
using aberaTech.Scheduling.Admin;
using aberaTech.Scheduling.Alerts;
using aberaTech.Scheduling.Api;
using aberaTech.Scheduling.Sms;
using aberaTech.Server.DevBox;

namespace aberaTech.Server;

/// <summary>
/// Every ceiling on what one visitor can ask of the server, in one place.
/// All of them count against <see cref="ClientAddress.PartitionKey(HttpContext)"/>,
/// and all reject outright rather than queue: holding excess requests is
/// itself a way to exhaust the server.
/// </summary>
public static class RateLimits
{
    /// <summary>A route where only failure is suspicious, and how much of it one visitor gets a minute.</summary>
    /// <param name="Route">The route pattern as mapped.</param>
    /// <param name="FailureStatus">The status that route answers a wrong guess with.</param>
    /// <param name="Failures">Wrong guesses a minute before the visitor is refused unheard.</param>
    public sealed record GuessedRoute(string Route, int FailureStatus, int Failures);

    /// <summary>
    /// Routes limited by their failures rather than their traffic.
    /// </summary>
    /// <remarks>
    /// The digest's one legitimate caller presents the right key once a day,
    /// and Twilio's receipts arrive correctly signed and in bursts — every
    /// reminder for a day can land at once. A limit on requests would have to
    /// be loose enough for that burst, which is loose enough to guess through.
    /// A limit on failures costs the real caller nothing, ever, and can
    /// therefore be tight. Once it is spent the visitor is refused before the
    /// route runs — right answers included, or the limit would slow a search
    /// down without ending it.
    /// </remarks>
    public static readonly IReadOnlyList<GuessedRoute> GuessedRoutes =
    [
        new("/api/fitness/digest.txt", StatusCodes.Status401Unauthorized, 10),
        new(aberaTech.Fitness.Api.FitnessEndpoints.GoalWorkbookPath, StatusCodes.Status401Unauthorized, 10),
        new(SmsReceiptEndpoint.Path, StatusCodes.Status403Forbidden, 30),
        // The dev box reports once a minute with a token; a wrong token is a guess.
        new(DevBoxEndpoints.HeartbeatPath, StatusCodes.Status401Unauthorized, 10),
        new(DevBoxEndpoints.NotifyPath, StatusCodes.Status401Unauthorized, 10),
        // Pushover posts receipts this server sent. A receipt it never sent is a guess.
        new(PushoverCallback.Path, StatusCodes.Status404NotFound, 10)
    ];

    /// <summary>
    /// Wrong bearer tokens a minute, per address, on any /api/alerts route.
    /// A paired phone presents a right one. A browser presents none and is
    /// never counted.
    /// </summary>
    public const int AlertsDeviceTokenFailures = 10;

    private const string AlertsRoutes = "/api/alerts/";

    /// <summary>
    /// Wrong bearer tokens a minute, per address, on any /api/app route.
    /// The aberaTech app presents a right one. A budget of its own, so a
    /// guesser on one surface never locks out the other's phones.
    /// </summary>
    public const int AppTokenFailures = 10;

    private const string AppRoutes = "/api/app/";

    /// <summary>
    /// The anonymous read of the schedule, per address a minute. The booking
    /// page asks when it opens, every 15 s, and after a join: at most 6 for
    /// one page in its first minute. 300 is a room of 30 people doing that,
    /// with 4 more each to look through days.
    /// </summary>
    public const int DefaultPublicReadPerMinute = 300;

    /// <summary>
    /// Reading one place in line, per address a minute. A room of 30 spends
    /// 150 in its first minute. 600 is 120 people waiting behind one address.
    /// The id is 122 random bits, so 600 guesses a minute find nobody.
    /// </summary>
    public const int DefaultPlaceReadPerMinute = 600;

    /// <summary>
    /// Everything a stranger can write, per address a minute: a room of 30
    /// joining at once, and one more press for each. One browser and one
    /// number get five (<see cref="PublicWriteLimits"/>).
    /// </summary>
    public const int DefaultPublicWritePerMinute = 60;
    public const int DefaultPublicWritePerBrowserPerMinute = 5;
    public const int DefaultPublicWritePerNumberPerMinute = 5;

    /// <summary>Bookings per address a minute. Each one sends an invite and may send a text.</summary>
    public const int DefaultBookingsPerMinute = 10;

    /// <summary>The sign-in, start and heartbeat budgets in production. Compose raises them for `make e2e` (compose.yaml says why).</summary>
    public const int DefaultSignInPerMinute = 10;
    public const int DefaultDevBoxStartPerMinute = 5;
    public const int DefaultDevBoxHeartbeatPerMinute = 10;

    public static IServiceCollection AddAppRateLimits(this IServiceCollection services, IConfiguration configuration) =>
        services
        .AddSingleton(_ => new PublicWriteLimits(
            configuration.GetValue("RateLimits:PublicWritePerBrowserPerMinute", DefaultPublicWritePerBrowserPerMinute),
            configuration.GetValue("RateLimits:PublicWritePerNumberPerMinute", DefaultPublicWritePerNumberPerMinute),
            configuration.GetValue("RateLimits:BookingsPerMinute", DefaultBookingsPerMinute),
            ClientAddress.PartitionKey))
        .AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            var publicWritePerMinute = configuration.GetValue("RateLimits:PublicWritePerMinute", DefaultPublicWritePerMinute);
            var publicReadPerMinute = configuration.GetValue("RateLimits:PublicReadPerMinute", DefaultPublicReadPerMinute);
            var placeReadPerMinute = configuration.GetValue("RateLimits:PlaceReadPerMinute", DefaultPlaceReadPerMinute);
            var signInPerMinute = configuration.GetValue("RateLimits:SignInPerMinute", DefaultSignInPerMinute);
            var startPerMinute = configuration.GetValue("RateLimits:DevBoxStartPerMinute", DefaultDevBoxStartPerMinute);
            var heartbeatPerMinute = configuration.GetValue("RateLimits:DevBoxHeartbeatPerMinute", DefaultDevBoxHeartbeatPerMinute);
            var alertsPerMinute = configuration.GetValue("RateLimits:AlertsActionsPerMinute", AlertsEndpoints.DefaultActionsPerMinute);
            var drillsPerMinute = configuration.GetValue("RateLimits:DrillsPerMinute", aberaTech.Server.Training.TrainingEndpoints.DefaultDrillsPerMinute);
            var pushoverCallbacksPerMinute = configuration.GetValue("RateLimits:PushoverCallbacksPerMinute", PushoverCallback.DefaultPerMinute);

            // Everything a stranger can call that writes a row or causes a
            // message to be sent. The booking page is public by design, and a
            // public form wired to an SMS provider is a way to spend somebody
            // else's money; this is the second half of that defense, after
            // restricting destinations to +1.
            options.AddPolicy(SchedulingEndpoints.PublicWritePolicy, context => PerMinute(context, publicWritePerMinute));

            // The schedule and a place in line: the two reads a stranger can
            // make, each a database query. A page polls them. A loop that
            // walks ids or dates is refused.
            options.AddPolicy(SchedulingEndpoints.PublicReadPolicy, context => PerMinute(context, publicReadPerMinute));
            options.AddPolicy(SchedulingEndpoints.PlaceReadPolicy, context => PerMinute(context, placeReadPerMinute));

            // Each sign-in attempt mints correlation state and a redirect to
            // Google. A person does it once; ten a minute is a loop.
            options.AddPolicy(AdminAuth.SignInPolicy, context => PerMinute(context, signInPerMinute));

            // The aberaTech app's sign-in and code exchange: a person signs in
            // once per phone. Ten a minute is a loop.
            options.AddPolicy(App.AppSignIn.RateLimitPolicy, context => PerMinute(context, signInPerMinute));

            // The app's writes, each a Notion call. A person taps a few a minute.
            var appWritesPerMinute = configuration.GetValue("RateLimits:AppWritesPerMinute", App.AppRequests.DefaultWritesPerMinute);
            options.AddPolicy(App.AppRequests.WritePolicy, context => PerMinute(context, appWritesPerMinute));

            // Each press asks Azure to start a VM that bills by the hour. The
            // owner presses once and waits; five a minute is a stuck finger.
            // Start, hold and park share the budget. The end-to-end suite
            // spends four per engine, so compose raises it there.
            options.AddPolicy(DevBoxEndpoints.StartPolicy, context => PerMinute(context, startPerMinute));

            // The box reports once a minute with a token. The failure limit
            // below counts wrong tokens; this one bounds a right token in a
            // loop, or a replay of a captured one.
            options.AddPolicy(DevBoxEndpoints.HeartbeatPolicy, context => PerMinute(context, heartbeatPerMinute));

            // The /alerts buttons: mute, unmute, skip, undo, save and the two
            // test sends. A test send costs a Pushover message. The owner presses a few times
            // a day; ten a minute is a loop. The end-to-end suite spends
            // more across three engines, so compose raises it there.
            options.AddPolicy(AlertsEndpoints.ActionsPolicy, context => PerMinute(context, alertsPerMinute));

            // Pushover's acknowledgment callback. One post per acknowledged
            // alarm, and one a minute while it gets no 2xx. Each post that
            // names a stored receipt asks Pushover once, so this also bounds
            // what a forger can make the server ask.
            options.AddPolicy(PushoverCallback.Policy, context => PerMinute(context, pushoverCallbacksPerMinute));

            // /training's drill runs. Each sends one Compiler Explorer call
            // per test, and that service is shared and free. The owner runs
            // a drill a few times; ten a minute is a loop.
            options.AddPolicy(aberaTech.Server.Training.TrainingEndpoints.DrillPolicy, context => PerMinute(context, drillsPerMinute));
        });

    /// <summary>Applies <see cref="GuessedRoutes"/>. After routing, which is what names the route.</summary>
    public static IApplicationBuilder UseGuessLimits(this IApplicationBuilder app)
    {
        var limiters = GuessedRoutes.ToDictionary(
            route => route.Route,
            route => (route.FailureStatus, Limiter: PartitionedRateLimiter.Create<string, string>(key =>
                RateLimitPartition.GetFixedWindowLimiter(key, _ => Window(route.Failures)))),
            StringComparer.OrdinalIgnoreCase);

        // The phones' tokens: one budget across every /api/alerts route and
        // one across every /api/app route, each counted only for a request
        // that presented a bearer token.
        (string Prefix, (int FailureStatus, PartitionedRateLimiter<string> Limiter) Guard)[] bearerFailures =
        [
            (AlertsRoutes, BearerFailures(AlertsDeviceTokenFailures)),
            (AppRoutes, BearerFailures(AppTokenFailures))
        ];

        return app.Use(async (context, next) =>
        {
            // The pattern the endpoint was mapped with, not the request path:
            // routing ignores case and a trailing slash, and a limit that
            // compared paths itself would be one that "/x/" walks around.
            var pattern = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;

            var guarded = default((int FailureStatus, PartitionedRateLimiter<string> Limiter));
            if (pattern is not null && limiters.TryGetValue(pattern, out var route))
            {
                guarded = route;
            }
            else if (pattern is not null
                     && context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                     && Array.Find(bearerFailures, candidate => pattern.StartsWith(candidate.Prefix, StringComparison.OrdinalIgnoreCase)) is { Prefix: not null } surface)
            {
                guarded = surface.Guard;
            }
            else
            {
                await next();
                return;
            }

            var key = ClientAddress.PartitionKey(context);

            if (guarded.Limiter.GetStatistics(key) is { CurrentAvailablePermits: <= 0 })
            {
                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                return;
            }

            await next();

            if (context.Response.StatusCode == guarded.FailureStatus)
            {
                guarded.Limiter.AttemptAcquire(key).Dispose();
            }
        });
    }

    private static (int FailureStatus, PartitionedRateLimiter<string> Limiter) BearerFailures(int failures) =>
        (StatusCodes.Status401Unauthorized, PartitionedRateLimiter.Create<string, string>(key =>
            RateLimitPartition.GetFixedWindowLimiter(key, _ => Window(failures))));

    private static RateLimitPartition<string> PerMinute(HttpContext context, int permits) =>
        RateLimitPartition.GetFixedWindowLimiter(ClientAddress.PartitionKey(context), _ => Window(permits));

    private static FixedWindowRateLimiterOptions Window(int permits) => new()
    {
        PermitLimit = permits,
        Window = TimeSpan.FromMinutes(1),
        QueueLimit = 0
    };
}
