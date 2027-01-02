using Azure.Monitor.OpenTelemetry.AspNetCore;
using aberaTech.Server;
using aberaTech.Server.DevBox;
using aberaTech.Server.Asks;
using aberaTech.Scheduling.Asks;
using aberaTech.Server.App;
using aberaTech.Server.Playbook;
using aberaTech.Server.Training;
using Azure.Core;
using Azure.Identity;
using aberaTech.Scheduling;
using aberaTech.Scheduling.Api;
using aberaTech.Scheduling.Data;
using aberaTech.Scheduling.Domain;
using aberaTech.Scheduling.Outbox;
using aberaTech.Scheduling.Admin;
using aberaTech.Scheduling.Alerts;
using aberaTech.Scheduling.Calendar;
using aberaTech.Scheduling.Compliance;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using aberaTech.Scheduling.Sms;
using Microsoft.AspNetCore.RateLimiting;
using aberaTech.Fitness;
using aberaTech.Fitness.Api;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Ingest;
using aberaTech.Fitness.IntervalsIcu;
using aberaTech.Fitness.Sync;
using aberaTech.Postgres;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Npgsql;
using OpenTelemetry.Instrumentation.Http;

var builder = WebApplication.CreateBuilder(args);

// Observability: OpenTelemetry traces, metrics and logs shipped to Azure
// Monitor when APPLICATIONINSIGHTS_CONNECTION_STRING is set (the container
// app sets it; local runs stay silent). The availability alerts tell us
// *that* something broke; this is how we see *why*.
if (!string.IsNullOrEmpty(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
{
    builder.Services.AddOpenTelemetry().UseAzureMonitor();
}

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

// ---------------------------------------------------------------- scheduling

var schedulingOptions = builder.Configuration.GetSection(SchedulingOptions.Section).Get<SchedulingOptions>()
                        ?? new SchedulingOptions();
builder.Services.AddSingleton(schedulingOptions);

var twilioOptions = builder.Configuration.GetSection(TwilioOptions.Section).Get<TwilioOptions>() ?? new TwilioOptions();
builder.Services.AddSingleton(twilioOptions);

var adminOptions = builder.Configuration.GetSection(AdminOptions.Section).Get<AdminOptions>() ?? new AdminOptions();
builder.Services.AddSingleton(adminOptions);

// The aberaTech iPhone app: who signs in to it and where its data lives. App/AppOptions.cs.
var appOptions = builder.Configuration.GetSection(AppOptions.Section).Get<AppOptions>() ?? new AppOptions();
builder.Services.AddSingleton(appOptions);

// Without Google credentials and an allowlist there is no admin surface at all:
// the endpoints are never mapped. Failing closed rather than falling back to
// something weaker means a half-finished configuration cannot quietly leave the
// queue open to whoever finds it.
if (adminOptions.IsConfigured)
{
    builder.Services.AddSchedulingAdminAuth(
        adminOptions, builder.Environment.IsDevelopment() && adminOptions.DevelopmentSignIn);
    builder.Services.AddSessionAudit();

    // /api/alerts: the owner's cookie, or a paired phone's token on the
    // routes a phone needs. AlertsAuth.cs.
    builder.Services.AddAlertsDeviceAuth(adminOptions);

    // /api/app: the aberaTech app's own token, for the owner and his
    // household. A Google sign-in the app started ends in the app. App/AppAccess.cs.
    builder.Services.AddAppAuth();
    builder.Services.AddScoped<aberaTech.Scheduling.AppAccess.IAppSignInHandoff, AppSignInHandoff>();

    // Deny by default. Every endpoint says who may call it — a policy, or an
    // explicit AllowAnonymous — and RouteTableTests fails the build on one that
    // says nothing. This is the runtime half of the same rule: should an
    // endpoint ever be mapped without either, it answers as the admin surface
    // does — 401 with no session, 403 for a Google account the allowlist does
    // not name — rather than serving whoever finds it. "Signed in" alone would
    // be no bar here, since anybody has a Google account. Registered here
    // because the authorization middleware only runs when sign-in is
    // configured; a deployment with no admin surface has no caller it could
    // require, and its route table is entirely anonymous by the same test.
    builder.Services.AddAuthorizationBuilder()
        .SetFallbackPolicy(new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .RequireAssertion(context => adminOptions.Allows(context.User.FindFirstValue(ClaimTypes.Email)))
            .Build());
}

// One clock, injected everywhere, so that "now" is a dependency rather than an
// ambient fact. It is what lets the domain tests assert behavior at a daylight
// saving transition without waiting for March.
builder.Services.AddSingleton<IClock>(SystemClock.Instance);

var connectionString = builder.Configuration.GetConnectionString("Scheduling");

if (!string.IsNullOrWhiteSpace(connectionString))
{
    var databaseOptions = builder.Configuration.GetSection(DatabaseOptions.Section).Get<DatabaseOptions>()
                          ?? new DatabaseOptions();
    builder.Services.AddSingleton(databaseOptions);

    // One data source for the process. It owns the connection pool and, with
    // Entra auth, the token refresh — so the token is fetched on a timer for the
    // whole application rather than per connection.
    builder.Services.AddSingleton(services => PostgresDataSource.Build(
        connectionString,
        databaseOptions,
        services.GetRequiredService<ILoggerFactory>()));

    builder.Services.AddDbContext<SchedulingDbContext>((services, options) =>
        options.UseNpgsql(services.GetRequiredService<NpgsqlDataSource>(), npgsql => npgsql.UseNodaTime()));

    builder.Services.AddScoped<IAppAccessStore, DatabaseAppAccessStore>();

    builder.Services.AddScoped<QueueNotifier>();

    // Busy time comes from two places. Appointments booked here are local and
    // always available; the host's Google calendar is remote and may not be.
    // The composite tolerates the second failing, so a slow or unreachable
    // Google costs accuracy rather than availability.
    var calendarOptions = builder.Configuration.GetSection(GoogleCalendarOptions.Section)
                              .Get<GoogleCalendarOptions>() ?? new GoogleCalendarOptions();
    builder.Services.AddSingleton(calendarOptions);

    builder.Services.AddScoped<DatabaseBusySource>();

    if (adminOptions.IsConfigured)
    {
        // The session version each admin cookie is checked against. Without
        // the database there is none, and every admin cookie is refused.
        builder.Services.AddScoped<IAdminSessionVersions, DatabaseAdminSessionVersions>();

        // Keys in the database, so the encrypted refresh token survives a
        // restart. Without this the container regenerates its key ring on every
        // deploy and the stored token becomes permanently unreadable.
        builder.Services
            .AddDataProtection()
            .PersistKeysToDbContext<SchedulingDbContext>();

        builder.Services.AddHttpClient<GoogleAccessTokens>(client =>
            client.Timeout = TimeSpan.FromSeconds(calendarOptions.TimeoutSeconds));

        builder.Services.AddSingleton<GoogleBusyCache>();
        builder.Services.AddHttpClient<GoogleCalendarBusySource>(client =>
            client.Timeout = TimeSpan.FromSeconds(calendarOptions.TimeoutSeconds));

        builder.Services.AddHttpClient<GoogleCalendarInvites>(client =>
            client.Timeout = TimeSpan.FromSeconds(calendarOptions.TimeoutSeconds));
        builder.Services.AddScoped<ICalendarInvites>(services =>
            services.GetRequiredService<GoogleCalendarInvites>());
    }
    else
    {
        // Same shape as the logging SMS sender: booking with an email works in
        // development without a Google project, it just sends no invite.
        builder.Services.AddScoped<ICalendarInvites, NoCalendarInvites>();
    }

    builder.Services.AddScoped<IBusySource>(services =>
    {
        var sources = new List<IBusySource> { services.GetRequiredService<DatabaseBusySource>() };

        if (adminOptions.IsConfigured)
        {
            sources.Add(services.GetRequiredService<GoogleCalendarBusySource>());
        }

        return new CompositeBusySource(
            sources,
            services.GetRequiredService<ILogger<CompositeBusySource>>());
    });

    if (twilioOptions.IsConfigured)
    {
        builder.Services.AddHttpClient<IMessageSender, TwilioMessageSender>(client =>
            // Bounded so a hung provider cannot pin a dispatcher slot: the tick
            // that follows will pick the message up again anyway.
            client.Timeout = TimeSpan.FromSeconds(15));
    }
    else
    {
        // No credentials, so the dispatcher still runs, retries and dead letters
        // against a sender that only writes to the log. The whole path stays
        // exercisable without an SMS account or A2P registration.
        builder.Services.AddScoped<IMessageSender, LoggingMessageSender>();

        if (twilioOptions.IsPartiallyConfigured)
        {
            // Loud, because the symptom otherwise looks like the carrier is at
            // fault: messages send and then every one of them dead letters.
            builder.Services.AddSingleton<IHostedService>(services =>
                new StartupWarning(
                    services.GetRequiredService<ILoggerFactory>().CreateLogger("Sms"),
                    "Twilio is partly configured, so no SMS will be sent. All four of "
                    + "Twilio:AccountSid, AuthToken, FromNumber and StatusCallbackUrl are required; "
                    + "the callback URL is what delivery receipts arrive on."));
        }
    }
    builder.Services.AddHostedService<OutboxDispatcher>();
    builder.Services.AddHostedService<BookingCalendarSync>();
    builder.Services.AddHostedService<QueueClock>();
}

// ---------------------------------------------------------------- fitness

// Personal training data and predictions. Fails closed three separate ways on
// purpose: no database connection, no allowlist, or no Google credentials for
// the sign-in schemes each mean the endpoints are never mapped at all. The one
// exception is the explicit Development-only owner bypass, decided by
// FitnessGate, so `make up` can show the real console against the local
// loopback database without a Google project.
var fitnessOptions = builder.Configuration.GetSection(FitnessOptions.Section).Get<FitnessOptions>()
                     ?? new FitnessOptions();
builder.Services.AddSingleton(fitnessOptions);

var intervalsIcuOptions = builder.Configuration.GetSection(IntervalsIcuOptions.Section).Get<IntervalsIcuOptions>()
                          ?? new IntervalsIcuOptions();
builder.Services.AddSingleton(intervalsIcuOptions);

var oneDriveOptions = builder.Configuration.GetSection(aberaTech.Fitness.OneDrive.OneDriveOptions.Section)
                          .Get<aberaTech.Fitness.OneDrive.OneDriveOptions>()
                      ?? new aberaTech.Fitness.OneDrive.OneDriveOptions();
builder.Services.AddSingleton(oneDriveOptions);

var fitnessConnection = builder.Configuration.GetConnectionString("Fitness");
var fitnessRequiresSignIn = FitnessGate.RequiresOwnerSignIn(
    builder.Environment.IsDevelopment(), fitnessOptions);
var fitnessEnabled = FitnessGate.IsEnabled(
    builder.Environment.IsDevelopment(), fitnessOptions, adminOptions.IsConfigured, fitnessConnection);

if (fitnessEnabled)
{
    if (fitnessRequiresSignIn)
    {
        builder.Services.AddFitnessAuthorization(fitnessOptions);
    }

    // One posterior per version of the history, shared by every request — the
    // development bypass needs it as much as the signed-in path does.
    builder.Services.AddSingleton<PosteriorCache>();

    // And one copy of each expensive page per version of it; see
    // FitnessOutputCache for who may be served from it and what evicts it.
    builder.Services.AddFitnessOutputCache();

    // Its own data source: a different database on the same shared server, so
    // it cannot share scheduling's. Keyed, because the container can only hold
    // one unkeyed NpgsqlDataSource and scheduling already is it.
    var fitnessDatabaseOptions = builder.Configuration.GetSection(aberaTech.Postgres.DatabaseOptions.Section)
                                     .Get<aberaTech.Postgres.DatabaseOptions>()
                                 ?? new aberaTech.Postgres.DatabaseOptions();

    builder.Services.AddKeyedSingleton(
        "fitness-db",
        (services, _) => PostgresDataSource.Build(
            fitnessConnection!,
            fitnessDatabaseOptions,
            services.GetRequiredService<ILoggerFactory>()));

    builder.Services.AddDbContext<FitnessDbContext>((services, options) =>
        options.UseNpgsql(
            services.GetRequiredKeyedService<NpgsqlDataSource>("fitness-db"),
            npgsql => npgsql.UseNodaTime()));

    if (fitnessOptions.HasHevyApi)
    {
        builder.Services.AddHttpClient<HevyApiClient>(client =>
        {
            client.BaseAddress = new Uri(HevyApiClient.BaseAddress);
            client.DefaultRequestHeaders.Add("api-key", fitnessOptions.HevyApiKey);
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        builder.Services.AddScoped<HevySync>();
    }

    // The intervals.icu bridge needs only the personal API key, sent as
    // basic auth with the literal username the service expects.
    if (intervalsIcuOptions.IsConfigured)
    {
        builder.Services.AddHttpClient<IntervalsIcuClient>(client =>
        {
            client.BaseAddress = new Uri(IntervalsIcuClient.BaseAddress);
            client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
                "Basic",
                Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes(
                    $"{IntervalsIcuClient.ApiKeyUser}:{intervalsIcuOptions.ApiKey}")));
            client.Timeout = TimeSpan.FromSeconds(60);
        });
        builder.Services.AddScoped<IntervalsIcuSync>();
    }
    else if (intervalsIcuOptions.ReadsFake(builder.Environment.IsDevelopment()))
    {
        // `make up` and `make e2e`: the plan from a made-up calendar in
        // memory (FakeIntervalsIcu.cs). No sync is registered, so nothing
        // from it is stored. IntervalsIcuOptions.ReadsFake decides, and
        // PlanSpeedsTests holds it to Development with no key.
        // One calendar for the life of the process, so a write to it stays.
        var madeUp = new FakeIntervalsIcu();
        builder.Services.AddHttpClient<IntervalsIcuClient>(client => client.BaseAddress = new Uri(IntervalsIcuClient.BaseAddress))
            .ConfigurePrimaryHttpMessageHandler(() => madeUp)
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
    }

    // The plan's speeds are written to the calendar in production, and on a
    // copy only when it is told to (IntervalsIcu__WriteCalendar). A local copy
    // that holds the real key reads the calendar and never writes it.
    if (intervalsIcuOptions.WritesCalendar(builder.Environment.IsProduction(), builder.Environment.IsDevelopment()))
    {
        builder.Services.AddSingleton<PlanWriteMemory>();
        builder.Services.AddScoped<PlanCalendarWrite>();
    }

    // The goals workbook: read from OneDrive when the app registration is
    // configured, from a file in development and the e2e suite, and the last
    // good read kept in memory with its time.
    builder.Services.AddSingleton<aberaTech.Fitness.OneDrive.WorkbookCache>();
    builder.Services.AddScoped<aberaTech.Fitness.OneDrive.IWorkbookSource, aberaTech.Fitness.OneDrive.WorkbookSource>();
    if (oneDriveOptions.IsConfigured)
    {
        builder.Services.AddHttpClient<aberaTech.Fitness.OneDrive.OneDriveClient>(client => client.Timeout = TimeSpan.FromSeconds(30));
    }

    // Hevy daily, intervals.icu hourly, each only when it is there to sync.
    builder.Services.AddHostedService<FitnessSyncWorker>();

    // The first goals answer after a deploy takes seconds. This has it ready.
    if (fitnessOptions.ReadAtStart) builder.Services.AddHostedService<FitnessFirstRead>();
}

// ---------------------------------------------------------------- dev box

// The owner's Azure VM, started from the phone. Needs the admin sign-in (it
// is what "owner" means here) and a subscription id. Either missing and the
// status route answers "not configured"; nothing else is mapped.
var devBoxOptions = builder.Configuration.GetSection(DevBoxOptions.Section).Get<DevBoxOptions>()
                    ?? new DevBoxOptions();
builder.Services.AddSingleton(devBoxOptions);
var devBoxEnabled = adminOptions.IsConfigured && devBoxOptions.IsConfigured;

if (devBoxEnabled)
{
    // The same credential shape as the Postgres connection: the container
    // app's managed identity when deployed, az login locally. Registered as
    // the abstraction so the tests can hand the client a fake.
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddSingleton<DevBoxAgentState>();
    builder.Services.AddSingleton<DevBoxNotifier>();
    // At least once a week: start the parked box when one of its reads
    // (Lose It's plan, the Withings scale) has not worked for six days. The
    // heartbeat then carries the order.
    if (devBoxOptions.HasHeartbeat && !builder.Environment.IsDevelopment())
    {
        builder.Services.AddHostedService<BoxReadStarter>();
    }
    if (builder.Environment.IsDevelopment() && devBoxOptions.Fake)
    {
        // `make e2e`: a VM in memory, so the browser suite can press Start
        // and see Running without a subscription. Development only.
        builder.Services.AddSingleton<FakeDevBoxClient>();
        builder.Services.AddSingleton<IDevBoxClient>(s => s.GetRequiredService<FakeDevBoxClient>());
    }
    else
    {
        builder.Services.AddSingleton<TokenCredential>(_ => new DefaultAzureCredential());
        builder.Services.AddHttpClient<IDevBoxClient, DevBoxClient>(client =>
            // Resource Manager answers a start in well under this; a hung call
            // must not hold the request open for the framework's default 100 s.
            client.Timeout = TimeSpan.FromSeconds(20));
    }
}

// ---------------------------------------------------------------- playbook

// The owner's Notion playbook, read live for a computer that cannot reach
// Notion. Needs the admin sign-in. Without Notion__Token and
// Notion__PlaybookPageId the routes answer "not connected" and the server
// starts as usual. Notion stays the record: nothing is stored here.
var notionOptions = builder.Configuration.GetSection(NotionOptions.Section).Get<NotionOptions>()
                    ?? new NotionOptions();
builder.Services.AddSingleton(notionOptions);

if (adminOptions.IsConfigured)
{
    builder.Services.AddMemoryCache();
    builder.Services.TryAddSingleton(TimeProvider.System);
    builder.Services.AddSingleton<NotionClient>();
    // The app's own integration, which may write Tasks. App/AppOptions.cs.
    builder.Services.AddKeyedSingleton(AppOptions.NotionKey, (services, _) => new NotionClient(
        services.GetRequiredService<IHttpClientFactory>(),
        services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(),
        services.GetRequiredService<TimeProvider>(),
        new NotionOptions { Token = appOptions.NotionToken, BaseUrl = notionOptions.BaseUrl, CacheSeconds = notionOptions.CacheSeconds }));
    builder.Services.AddScoped<PlaybookReader>();
    // The fitness console's lessons page: the same reader, rooted there.
    builder.Services.AddKeyedScoped(PlaybookEndpoints.LessonsReader, (services, _) => new PlaybookReader(
        services.GetRequiredService<NotionClient>(),
        services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(),
        notionOptions,
        notionOptions.FitnessLessonsPageId,
        PlaybookEndpoints.LessonsReader));
    // The marksmanship plan: the same reader again, rooted at that page.
    builder.Services.AddKeyedScoped(PlaybookEndpoints.MarksmanshipReader, (services, _) => new PlaybookReader(
        services.GetRequiredService<NotionClient>(),
        services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(),
        notionOptions,
        notionOptions.MarksmanshipPlanPageId,
        PlaybookEndpoints.MarksmanshipReader));
    // The career plan: the same reader again, rooted at that page.
    builder.Services.AddKeyedScoped(PlaybookEndpoints.CareerPlanReader, (services, _) => new PlaybookReader(
        services.GetRequiredService<NotionClient>(),
        services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>(),
        notionOptions,
        notionOptions.CareerPlanPageId,
        PlaybookEndpoints.CareerPlanReader));
    // A hung Notion must not hold the request for the framework's 100 s.
    builder.Services.AddHttpClient(NotionClient.ApiClient, client => client.Timeout = TimeSpan.FromSeconds(30));
    // A file streams for as long as it takes; only the headers are bounded.
    // No redirect is followed: the handler would follow one to any host, and
    // PlaybookReader.IsFileHost checks only the address Notion signed.
    builder.Services.AddHttpClient(NotionClient.FilesClient, client => client.Timeout = TimeSpan.FromMinutes(10))
        .UseSocketsHttpHandler((handler, _) => handler.AllowAutoRedirect = false);

    if (builder.Environment.IsDevelopment() && notionOptions.Fake)
    {
        // `make up` and `make e2e`: a made-up playbook in memory
        // (FakeNotion.cs). Development only; PlaybookRouteTests proves
        // Production ignores it.
        var fakeNotion = FakeNotion.Sample();
        builder.Services.AddSingleton(fakeNotion);
        builder.Services.AddHttpClient(NotionClient.ApiClient).ConfigurePrimaryHttpMessageHandler(() => fakeNotion);
        builder.Services.AddHttpClient(NotionClient.FilesClient).ConfigurePrimaryHttpMessageHandler(() => fakeNotion);
    }
}

// ---------------------------------------------------------------- training

// /training reads the owner's solves from Codeforces and AtCoder Problems at
// request time, owner only. Nothing is stored. Development with
// Training:Fake answers from memory (FakeJudges.cs), for `make e2e`.
if (adminOptions.IsConfigured)
{
    builder.Services.AddMemoryCache();
    builder.Services.TryAddSingleton(TimeProvider.System);
    builder.Services.AddSingleton<JudgeReader>();
    var judges = builder.Services.AddHttpClient(JudgeReader.ClientName, client =>
    {
        // A slow judge must not hold the page for the framework's 100 s.
        client.Timeout = TimeSpan.FromSeconds(15);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("abera.tech-training/1.0 (+https://abera.tech/training)");
    });
    // AtCoder Problems' problem files are about 4 MB as JSON and 0.5 MB
    // compressed, so the client asks for them compressed.
    judges.ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All });
    builder.Services.AddSingleton<SaadPool>();
    // Mostafa Saad's supervision pool, read from his public sheet. Google
    // answers the export with a redirect to googleusercontent.com.
    var saadPool = builder.Services.AddHttpClient(SaadPool.ClientName, client =>
    {
        client.Timeout = TimeSpan.FromSeconds(20);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("abera.tech-training/1.0 (+https://abera.tech/training)");
    });
    builder.Services.AddSingleton<DrillRunner>();
    // Compiler Explorer queues a compile behind the site's own users. A run
    // of a few tests is seconds; a minute is the ceiling.
    var compilerExplorer = builder.Services.AddHttpClient(DrillRunner.ClientName, client =>
    {
        client.Timeout = TimeSpan.FromSeconds(60);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("abera.tech-training/1.0 (+https://abera.tech/training)");
    });
    // The Rust grader (grader/), when Training:GraderUrl names it. It answers
    // within 90 s or says why it stopped, so 100 s is the ceiling here.
    builder.Services.AddSingleton<GraderClient>();
    builder.Services.AddSingleton<ProofChecker>();
    builder.Services.AddHttpClient(GraderClient.ClientName, client => client.Timeout = TimeSpan.FromSeconds(100));
    if (builder.Environment.IsDevelopment() && builder.Configuration.GetValue<bool>("Training:Fake"))
    {
        builder.Services.AddSingleton<FakeJudges>();
        judges.ConfigurePrimaryHttpMessageHandler(services => services.GetRequiredService<FakeJudges>());
        builder.Services.AddSingleton<FakeCompilerExplorer>();
        compilerExplorer.ConfigurePrimaryHttpMessageHandler(services => services.GetRequiredService<FakeCompilerExplorer>());
        builder.Services.AddSingleton<FakeAssessment>();
        builder.Services.AddSingleton<FakeSaadSheet>();
        saadPool.ConfigurePrimaryHttpMessageHandler(services => services.GetRequiredService<FakeSaadSheet>());
    }
}

// ---------------------------------------------------------------- calendar alerts

// A Pushover message before each event on the owner's Google Calendar, read
// from its secret iCal address. Needs the owner sign-in (for the page), the
// scheduling database (for mute, skip and the one-send claim) and the three
// secrets. Any missing and no worker runs; the page names what is missing.
// Phone pushes need three more (Apple's key, key id and team id). Without
// them phones still register and the page names those too.
//
// Development with Alerts:Fake and no key of its own signs pushes to the
// fake Apple with a key made at start (FakeAlertServices.DevelopmentApns).
if (builder.Environment.IsDevelopment()
    && builder.Configuration.GetValue<bool>("Alerts:Fake")
    && string.IsNullOrWhiteSpace(builder.Configuration["Alerts:ApnsKeyP8"]))
{
    builder.Configuration.AddInMemoryCollection(FakeAlertServices.DevelopmentApns());
}

var alertsOptions = builder.Configuration.GetSection(AlertsOptions.Section).Get<AlertsOptions>()
                    ?? new AlertsOptions();
builder.Services.AddSingleton(alertsOptions);
var cloudRoutines = builder.Configuration.GetSection(CloudRoutinesOptions.Section).Get<CloudRoutinesOptions>()
                    ?? new CloudRoutinesOptions();
// A bad schedule stops the start here, naming its setting.
cloudRoutines.Parsed();
builder.Services.AddSingleton(cloudRoutines);
var alertsMissing = alertsOptions.Missing(hasDatabase: !string.IsNullOrWhiteSpace(connectionString));
var alertsEnabled = adminOptions.IsConfigured && alertsMissing.Count == 0;

if (alertsEnabled)
{
    // An unknown Alerts:TimeZone stops the start here rather than at the
    // first read.
    AlertSettings.Defaults(alertsOptions).FallbackZone();

    builder.Services.AddScoped<IAlertStore, DatabaseAlertStore>();
    // What Claude sessions need the owner to do, and one alert per ask (Asks/AskEndpoints.cs).
    builder.Services.AddScoped<INebAskStore, DatabaseNebAskStore>();
    builder.Services.TryAddSingleton(TimeProvider.System);
    builder.Services.AddSingleton<AskNotifier>();
    builder.Services.AddSingleton<AskDelayWorker>();
    builder.Services.AddHostedService(provider => provider.GetRequiredService<AskDelayWorker>());
    builder.Services.AddScoped<IAlertDeviceStore, DatabaseAlertDeviceStore>();
    builder.Services.AddCalendarAlerts();
    // Starts the owner's Claude cloud routines on his phone's clock. Off until one is configured.
    builder.Services.AddScoped<ICloudRoutineFireStore, DatabaseCloudRoutineFireStore>();
    builder.Services.AddCloudRoutineClock();
    // Writes to Google Calendar go through the connection /schedule/admin stores.
    builder.Services.AddScoped<IAlertCalendarGrant, DatabaseAlertCalendarGrant>();

    if (builder.Environment.IsDevelopment() && alertsOptions.Fake)
    {
        // `make up` and `make e2e`: the calendar, Google Calendar's API and Pushover in memory.
        // Development only; AlertsRouteTests proves Production ignores it.
        builder.Services.AddSingleton<FakeAlertServices>();
        builder.Services.AddHttpClient<CalendarFeed>()
            .ConfigurePrimaryHttpMessageHandler(services => services.GetRequiredService<FakeAlertServices>().CalendarHandler());
        builder.Services.AddHttpClient<PushoverClient>()
            .ConfigurePrimaryHttpMessageHandler(services => services.GetRequiredService<FakeAlertServices>().PushoverHandler());
        builder.Services.AddSingleton<IAlertCalendarGrant>(services => services.GetRequiredService<FakeAlertServices>().Google);
        builder.Services.AddHttpClient<GoogleAlertEvents>()
            .ConfigurePrimaryHttpMessageHandler(services => services.GetRequiredService<FakeAlertServices>().Google.Handler());
        builder.Services.AddHttpClient<ApnsClient>()
            .ConfigurePrimaryHttpMessageHandler(services => services.GetRequiredService<FakeAlertServices>().ApnsHandler());
    }
}

// The calendar's address is its secret, and the path carries it. Pushover's
// sound list and its receipt poll take the app token in the query string. A push to Apple has
// the phone's push token in its path. A Notion file's signed address carries
// its signature in the query. Request traces record the full URL,
// so calls to all three are left out of them. Every other
// outgoing call is traced as before. Registered whether or not Azure
// Monitor is on, after it, so it wraps any filter the distro sets.
builder.Services.Configure<HttpClientTraceInstrumentationOptions>(trace =>
{
    var previous = trace.FilterHttpRequestMessage;
    trace.FilterHttpRequestMessage = request =>
        !alertsOptions.IsCalendarRequest(request.RequestUri)
        && !PushoverClient.IsSoundsRequest(request.RequestUri)
        && !PushoverClient.IsReceiptsRequest(request.RequestUri)
        && !ApnsClient.IsApnsRequest(request.RequestUri)
        && !(request.RequestUri is { } address && PlaybookReader.IsFileHost(address))
        && (previous?.Invoke(request) ?? true);
});

// Compress what leaves the origin as it is sent: the pages and the API
// answers. PageCompression.cs says at what level and why. A file under
// /assets is sent from a copy the build compressed (PrecompressedAssets.cs).
builder.Services.AddPageCompression();

builder.Services.AddSingleton(ClientAddress.Bind(builder.Configuration));

// Every ceiling on what one visitor can ask for: RateLimits.cs for how often,
// RequestLimits.cs for how much.
builder.Services.AddAppRateLimits(builder.Configuration);
builder.AddRequestLimits();

// No scheduling database: the app's sessions live in memory, and a restart signs it out.
builder.Services.TryAddSingleton<IAppAccessStore, MemoryAppAccessStore>();

var app = builder.Build();

// `dotnet aberaTech.Server.dll migrate`: apply migrations as whoever the
// connection strings name, and exit without serving. `migrate list` names the
// pending ones and applies nothing. See DatabaseMigrations.
if (DatabaseMigrations.IsRequested(args))
{
    Environment.ExitCode = await DatabaseMigrations.RunAsync(
        app.Configuration,
        app.Services.GetRequiredService<ILoggerFactory>(),
        listOnly: DatabaseMigrations.IsListRequested(args));
    return;
}

app.UseResponseCompression();

// Container Apps ingress terminates TLS and forwards over HTTP. Without this,
// every request appears to come from the ingress over plain HTTP: the rate
// limiter above partitions everyone into one shared bucket and
// HTTPS-dependent behavior never engages. How many forwarded hops to believe
// is configuration — ClientAddress:ForwardedHops — and ClientAddress.cs is the
// one place that reads it.
app.UseClientAddress();

// Only the site's own names, probes excepted. HostAllowlist.cs says why this is
// not the framework's AllowedHosts.
app.UseHostAllowlist();

// Browser hardening headers on every response, static files included.
//
// The CSP is each page's own: ContentSecurityPolicy.cs hashes every shipped
// HTML file and every page the server renders, once, at startup. This sets
// the policy for the path as requested. The static file middleware and the
// SPA fallback set it again for the file they actually send, after the
// rewrites below have chosen it.
var contentSecurityPolicy = ContentSecurityPolicy.Load(app.Environment.WebRootPath, CompliancePages.Pages);

app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["Content-Security-Policy"] = contentSecurityPolicy.ForPath(context.Request.Path.Value, context.Request.IsHttps);
    headers["X-Content-Type-Options"] = "nosniff";
    headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    // Cross-origin isolation (Spectre-class leak mitigations). COEP is
    // deliberately absent: the partner images (va.gov, yceml.net, ...) send
    // no CORP headers and require-corp would block them.
    headers["Cross-Origin-Opener-Policy"] = "same-origin";
    headers["Cross-Origin-Resource-Policy"] = "same-origin";

    if (context.Request.IsHttps)
    {
        headers["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains; preload";
    }

    await next();
});

// Prerendered pages: /transition is on disk as /transition/index.html, so an
// extensionless GET whose prerendered file exists is rewritten to it before
// the static file middleware looks. Anything else falls through unchanged.
var webRoot = app.Environment.WebRootFileProvider;
app.Use((context, next) =>
{
    if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
    {
        var rewritten = PrerenderedPages.RewriteFor(
            context.Request.Path.Value ?? "/",
            candidate => webRoot.GetFileInfo(candidate).Exists);
        if (rewritten is not null)
        {
            context.Request.Path = rewritten;
        }
    }

    return next();
});

app.UseDefaultFiles(); // Serves 'index.html' automatically for root requests.

// One options object shared with the SPA fallback below, so every path that
// serves a file applies the same cache policy.
var staticFileOptions = new StaticFileOptions
{
    ContentTypeProvider = new PrecompressedAssets.ContentTypes(),
    OnPrepareResponse = ctx =>
    {
        ctx.Context.Response.Headers.CacheControl =
            StaticAssetCaching.For(ctx.Context.Request.Path, ctx.File.Name);
        ctx.Context.Response.Headers.ContentSecurityPolicy =
            contentSecurityPolicy.ForPath(ctx.Context.Request.Path.Value, ctx.Context.Request.IsHttps);
        PrecompressedAssets.Describe(ctx.Context, ctx.File.Name);
    }
};

// A script the browser will take as Brotli or gzip is sent from the copy
// the build left beside it, so the rewrite comes before the files are served.
app.UsePrecompressedAssets(webRoot);
app.UseStaticFiles(staticFileOptions); // Serves files from wwwroot.

// Explicit, and deliberately AFTER the static file middleware. Left implicit,
// WebApplication puts routing at the front of the pipeline, where the SPA
// fallback endpoint matches every extensionless request — and the static file
// middleware stands down when an endpoint has already matched, so the
// prerendered-page rewrite and the default-files behavior above would both be
// dead code and every page would serve the empty shell.
app.UseRouting();

// The probes and the API are answers, not files: never stored by a browser
// or the edge. NoStoreResponses.cs says what an edge-cached /healthz cost.
app.UseNoStoreResponses();

// Outside the rate limiter and authentication, so their refusals pass back
// through it. SecurityEvents.cs is the security log.
app.UseSecurityEvents();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    // The API explorer, Development only; anonymous because a developer's own
    // loopback has no sign-in to require.
    app.MapOpenApi().AllowAnonymous();
}

app.UseHttpsRedirection();
app.UseRateLimiter();
app.UseGuessLimits();
app.UseRequestLimits();

if (adminOptions.IsConfigured)
{
    app.UseAuthentication();
    app.UseAuthorization();
}

// After authentication and authorization, never before: the cached fitness
// pages are the owner's, and a request that is not the owner's has to be
// turned away before the cache is asked anything. After routing as well,
// since the policy is endpoint metadata.
if (fitnessEnabled)
{
    app.UseOutputCache();
}

if (!string.IsNullOrWhiteSpace(connectionString))
{
    // In Production the deploy workflow has already migrated, as
    // abera-migrator, and this only refuses a schema that is behind the code.
    // Development migrates here (Database:MigrateOnStart in
    // appsettings.Development.json). See DatabaseMigrations.
    await app.PrepareAsync<SchedulingDbContext>("scheduling");

    if (app.Environment.IsDevelopment())
    {
        using var scope = app.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<SchedulingDbContext>();
        await SchedulingDevelopmentData.SeedAsync(database, schedulingOptions);
    }

    app.MapSchedulingEndpoints();

    if (twilioOptions.IsConfigured)
    {
        app.MapSmsReceipts();
    }

    if (adminOptions.IsConfigured)
    {
        app.MapAdminAuthEndpoints(adminOptions, app.Environment.IsDevelopment());
        app.MapAdminEndpoints();
        app.MapAvailabilityEndpoints();
        app.MapBookingLinkEndpoints();
        app.MapCalendarAdminEndpoints();
    }
}
else
{
    // Deployed without a database yet. The tab is visible either way, so it has
    // to explain itself rather than break.
    app.MapSchedulingUnavailable(schedulingOptions);
}

if (devBoxEnabled)
{
    app.MapDevBoxEndpoints(devBoxOptions);
}
else
{
    app.MapDevBoxUnavailable();
}

if (adminOptions.IsConfigured)
{
    app.MapPlaybookEndpoints(notionOptions);
    app.MapFitnessLessonsEndpoints(notionOptions);
    app.MapMarksmanshipEndpoints(notionOptions);
    app.MapCareerPlanEndpoints(notionOptions);
    app.MapTrainingEndpoints();
    app.MapTrainingPoolEndpoints();
}
else
{
    app.MapPlaybookUnavailable();
    app.MapTrainingUnavailable();
}

if (adminOptions.IsConfigured)
{
    // Mapped with the names that are missing, if any: the page lists them.
    app.MapAlertsEndpoints(alertsOptions, alertsMissing);

    if (alertsEnabled)
    {
        // Needs Pushover and the database, as the alerts do.
        var askOptions = builder.Configuration.GetSection(AskOptions.Section).Get<AskOptions>() ?? new AskOptions();
        app.MapAskEndpoints(new AskOptions { Token = askOptions.Token, BoxToken = devBoxOptions.HeartbeatToken });
    }

    // The aberaTech app: sign-in, a household member's requests, the wish list.
    app.MapAppSignInEndpoints();
    app.MapAppRequestEndpoints();
    app.MapAppWishListEndpoints();
}
else
{
    app.MapAlertsUnavailable();
}

if (fitnessEnabled)
{
    // Same single-writer reasoning as the scheduling migration above.
    await app.PrepareAsync<FitnessDbContext>("fitness");

    app.MapFitnessEndpoints(
        fitnessOptions, fitnessRequiresSignIn, intervalsIcuOptions, oneDriveOptions,
        intervalsIcuOptions.ReadsFake(app.Environment.IsDevelopment()));

    // The aberaTech app's fitness view, and the owner's Apple Health weigh-ins.
    if (adminOptions.IsConfigured)
    {
        app.MapAppFitnessEndpoints();
        app.MapAppHealthEndpoints();
    }
}
else
{
    app.MapFitnessUnavailable();
}

// Running the queue needs a database *and* credentials, so the "not configured"
// answer has to cover a missing either. Kept out of the branches above because
// nesting it under the database check was exactly the bug: with no connection
// string the route was never mapped at all, the request fell through to the SPA
// fallback, and the admin page got index.html where it expected JSON.
if (string.IsNullOrWhiteSpace(connectionString) || !adminOptions.IsConfigured)
{
    app.MapAdminUnavailable();
}

// Liveness, for anything that needs to know the container has finished
// starting: compose, the DAST job's boot gate, a probe in front of the
// container app.
//
// This did not exist. Every caller of /healthz was answered by the SPA
// fallback instead — 200, and the HTML shell — so a check written to wait for
// the app to come up passed the instant the web server bound a port, and would
// have gone on passing had the app been unable to serve a single page. It only
// came to light when unknown paths started answering 404 and the boot gate
// failed for the first time.
//
// Liveness, not readiness: it says this process is up and serving, and
// deliberately does not touch a database. The fitness and scheduling surfaces
// each fail closed on their own configuration, and a deployment with neither
// database is still a healthy deployment of this app.
app.MapGet("/healthz", () => Results.Text("ok", "text/plain")).AllowAnonymous();

// Readiness, which is the other half and was missing. Liveness above answers
// "is this process serving"; this answers "are the dependencies it was
// configured with actually reachable". The distinction matters because the two
// fail differently: a crashed process stops answering at all, while a database
// that has gone away leaves every page up and only the feature broken — which
// is invisible to a deploy that never asks.
//
// A subsystem that is switched off is not a failure. Only something configured
// and unreachable is, so a deployment with no databases is still ready, exactly
// as it is still healthy.
//
// The answer is shared for two seconds (ReadinessProbe.cs): the route is
// unauthenticated and every evaluation opens database connections.
var readiness = new ReadinessProbe(TimeSpan.FromSeconds(2), TimeProvider.System, async deadline =>
{
    async Task<ReadinessCheck> Check<TContext>(string name, bool configured) where TContext : DbContext
    {
        if (!configured) return Readiness.NotConfigured(name);

        try
        {
            using var scope = app.Services.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<TContext>();
            return await database.Database.CanConnectAsync(deadline)
                ? Readiness.Reachable(name)
                : Readiness.Unreachable(name, "unreachable");
        }
        catch (Exception exception)
        {
            // The type, never the message: a connection string can end up in a
            // provider exception and this endpoint is unauthenticated.
            return Readiness.Unreachable(name, exception.GetType().Name);
        }
    }

    return Readiness.From(
    [
        await Check<SchedulingDbContext>("scheduling-db", !string.IsNullOrWhiteSpace(connectionString)),
        await Check<FitnessDbContext>("fitness-db", fitnessEnabled)
    ]);
});

app.MapGet("/readyz", async (CancellationToken cancellationToken) =>
{
    var report = await readiness.GetAsync(cancellationToken);
    return Results.Json(report, statusCode: report.StatusCode);
}).AllowAnonymous();

// Before the SPA fallback, so a plain fetch of these two gets real HTML rather
// than an empty shell. Mapped unconditionally: they must answer on any
// deployment, including one with no database and no messaging configured, since
// a carrier reviewing the campaign will fetch them whatever else is switched on.
app.MapCompliancePages();

// Where to report a vulnerability, at the address scanners and researchers
// look first. SecurityTxt.cs renders it; SECURITY.md says the same.
app.MapSecurityTxt();

// spa.html, not index.html: index.html now carries the home page's
// prerendered markup, and a client-rendered route served over it would flash
// the wrong page and then hydrate against DOM that contradicts it. spa.html is
// the same shell with the root div left empty.
//
// The status code is the app's own answer, not a blanket 200. app-routes.json
// is written at build time from site/routes.ts — the list the router itself
// reads — so a path the app cannot render is a 404 here as well as on screen.
// A deployment without the manifest keeps the old behavior rather than
// answering 404 to everything.
var appRoutes = AppRoutes.Load(app.Environment.WebRootPath);

// "{*path}" rather than the parameterless overload's "{*path:nonfile}". The
// nonfile constraint leaves a path whose last segment has a dot (a
// /robots.txt nobody shipped, /openapi/v1.json in Production) matching no
// endpoint at all, and a request with no endpoint meets the fallback
// authorization policy above: on 2026-09-21 the live site answered 401 to
// /robots.txt, /sitemap.xml and /.well-known/security.txt. A file that is
// not in wwwroot is a 404 to everyone, and never a shell.
app.MapFallback("{*path}", async context =>
{
    // A path under /api or a probe that no endpoint matched is a wrong call,
    // never a page. It gets an empty 404, and the no-store that
    // NoStoreResponses set stays. Until 2026-12-02 /api/nope got the shell
    // and the shell's no-cache written over it.
    if (NoStoreResponses.Applies(context.Request.Path))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    if (System.IO.Path.GetFileName(context.Request.Path.Value ?? "/").Contains('.'))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    var known = appRoutes is null || appRoutes.Contains(context.Request.Path.Value ?? "/");
    context.Response.StatusCode = known ? StatusCodes.Status200OK : StatusCodes.Status404NotFound;

    // The same policy the static pipeline gives the shell: it changes under a
    // stable URL on every deploy, so it always revalidates.
    context.Response.Headers.CacheControl = StaticAssetCaching.For(context.Request.Path, "spa.html");
    context.Response.ContentType = "text/html; charset=utf-8";
    context.Response.Headers.ContentSecurityPolicy =
        contentSecurityPolicy.ForPath("/spa.html", context.Request.IsHttps);

    // The environment's provider, not staticFileOptions': that object leaves
    // FileProvider null and the middleware fills it in from the web root at
    // request time, which this endpoint never goes through.
    await context.Response.SendFileAsync(
        app.Environment.WebRootFileProvider.GetFileInfo("spa.html"),
        context.RequestAborted);
}).AllowAnonymous();

app.Run();

// So WebApplicationFactory can see the entry point; top-level statements
// compile to an internal Program class otherwise.
public partial class Program;
