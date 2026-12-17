using NodaTime;

namespace aberaTech.Scheduling.Alerts;

/// <summary>The last thing sent, or tried: when, what, and how it went.</summary>
public sealed record LastSend(Instant At, string Title, string Outcome);

/// <summary>What the page shows about the worker. One copy per process.</summary>
/// <param name="Plan">The last good read of the feed. <see cref="AlertsPlan"/> adds the events created through /alerts.</param>
public sealed record AlertsSnapshot(
    IReadOnlyList<PlannedAlert> Plan,
    DateTimeZone Zone,
    Instant? LastFetchAt,
    string? LastFetchError,
    Instant? LastSuccessAt,
    LastSend? LastSend)
{
    /// <summary>Every UID in the last good read. Empty until a read works.</summary>
    public IReadOnlySet<string> FeedEventIds { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The feed's X-WR-CALNAME in the last good read.</summary>
    public string? CalendarName { get; init; }
}

/// <summary>
/// The worker's state in memory: the list from the last good read, and how
/// the last read and the last send went. Mute, skip and the send claims are
/// in the database; this is only what a restart can afford to lose, because
/// the next read is at most one poll away.
/// </summary>
public sealed class AlertsStatus(AlertsOptions options)
{
    private readonly Lock _lock = new();
    private AlertsSnapshot _snapshot = new([], AlertSettings.Defaults(options).FallbackZone(), null, null, null, null);

    public AlertsSnapshot Snapshot()
    {
        lock (_lock) return _snapshot;
    }

    public void Planned(CalendarPlan plan, Instant at)
    {
        lock (_lock)
        {
            _snapshot = _snapshot with
            {
                Plan = plan.Alerts,
                Zone = plan.Zone,
                LastFetchAt = at,
                LastFetchError = null,
                LastSuccessAt = at,
                FeedEventIds = plan.EventIds,
                CalendarName = plan.CalendarName
            };
        }
    }

    public void FetchFailed(string error, Instant at)
    {
        lock (_lock) _snapshot = _snapshot with { LastFetchAt = at, LastFetchError = error };
    }

    public void Sent(LastSend send)
    {
        lock (_lock) _snapshot = _snapshot with { LastSend = send };
    }
}

/// <summary>How one due alert ended.</summary>
public enum DeliveryOutcome
{
    Sent,
    Failed,
    Skipped,

    /// <summary>Acknowledged on a paired phone or in a browser before its send: nothing more is needed.</summary>
    Acknowledged,
    Muted,
    AlreadyClaimed,
    Started,

    /// <summary>
    /// The event's type is none. Nothing is claimed or recorded, so a
    /// change to Notification or Alarm before the start still sends.
    /// </summary>
    Off,

    /// <summary>
    /// An alarm inside its backup delay: the phone rings first, and nothing
    /// is claimed until <see cref="AlertSettings.PushoverAt"/>.
    /// </summary>
    Waiting
}

/// <summary>
/// Sends one due alert, after the checks that must be read at that moment
/// rather than at the last calendar read: skipped, acknowledged, muted, the
/// event's type, the backup delay, already claimed. The settings are read then too, so a save changes the
/// next send.
/// </summary>
public sealed class AlertDispatcher(
    IServiceScopeFactory scopes,
    AlertsStatus status,
    AlertsOptions options,
    IClock clock,
    ILogger<AlertDispatcher> logger)
{
    public async Task<DeliveryOutcome> DeliverAsync(PlannedAlert alert, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IAlertStore>();

        var now = clock.GetCurrentInstant();
        if (alert.Until <= now) return DeliveryOutcome.Started;
        // A notification of an occurrence: a skip or a Done of the whole occurrence stops it too.
        if (await store.IsSkippedAsync(alert.Key, cancellationToken)
            || (alert.NotificationOf is { } skippedOccurrence && await store.IsSkippedAsync(skippedOccurrence, cancellationToken)))
        {
            return DeliveryOutcome.Skipped;
        }

        if (await store.IsAcknowledgedAsync(alert.Key, cancellationToken)
            || (alert.NotificationOf is { } doneOccurrence && await store.IsAcknowledgedAsync(doneOccurrence, cancellationToken)))
        {
            return DeliveryOutcome.Acknowledged;
        }

        if (await store.MutedUntilAsync(cancellationToken) is { } until && until > now) return DeliveryOutcome.Muted;
        var settings = await AlertSettings.CurrentAsync(store, options, cancellationToken);
        var type = AlertTypes.Resolve(alert, await store.EventTypeAsync(alert.EventId, cancellationToken), settings);
        if (settings.DeliveryFor(type.Type) is not { } delivery) return DeliveryOutcome.Off;
        if (settings.PushoverAt(alert, type.Type) > now) return DeliveryOutcome.Waiting;
        if (!await store.TryClaimAsync(alert.Key, alert.StartsAt, now, cancellationToken)) return DeliveryOutcome.AlreadyClaimed;

        var pushover = scope.ServiceProvider.GetRequiredService<PushoverClient>();
        // An alarm names the callback, so an acknowledgment in the Pushover app reaches every phone and browser.
        if (delivery.Priority == PushoverClient.EmergencyPriority) delivery = delivery with { Callback = options.PushoverCallbackUrl() };
        var result = await pushover.SendAsync(
            alert.Title,
            AlertText.Message(alert, status.Snapshot().Zone),
            delivery,
            cancellationToken);

        var done = clock.GetCurrentInstant();
        await store.RecordOutcomeAsync(alert.Key, result.Outcome, done, cancellationToken, result.Receipt);
        status.Sent(new LastSend(done, alert.Title, result.Outcome));

        // Acknowledged while the message was on its way: the acknowledgment
        // found no receipt to cancel, so cancel here.
        if (result.Receipt is not null
            && (await store.IsAcknowledgedAsync(alert.Key, cancellationToken)
                || (alert.NotificationOf is { } occurrence && await store.IsAcknowledgedAsync(occurrence, cancellationToken))))
        {
            await CancelRepeatsAsync(alert.Key, cancellationToken);
        }

        // The event's start, or a routine ring's time, and the outcome.
        // Never its title: the log leaves this process for Application Insights.
        if (result.Ok)
        {
            if (alert.Routine) logger.LogInformation("Routine alarm sent for a ring at {AlertAt}.", alert.AlertAt);
            else logger.LogInformation("Calendar alert sent for an event starting at {StartsAt}.", alert.StartsAt);
            return DeliveryOutcome.Sent;
        }

        if (alert.Routine) logger.LogWarning("Routine alarm for a ring at {AlertAt} failed ({Failure}).", alert.AlertAt, result.Error);
        else logger.LogWarning("Calendar alert for an event starting at {StartsAt} failed ({Failure}).", alert.StartsAt, result.Error);
        return DeliveryOutcome.Failed;
    }

    /// <summary>
    /// Stops an emergency message from repeating once its occurrence is
    /// acknowledged. Nothing to do when nothing was sent at emergency
    /// priority. A failure is logged and not thrown: the acknowledgment
    /// stands, and the message stops at its expiry or in the Pushover app.
    /// </summary>
    public async Task CancelRepeatsAsync(string key, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IAlertStore>();
        if (await store.DeliveryAsync(key, cancellationToken) is not { Receipt: { } receipt } delivery) return;

        var result = await scope.ServiceProvider.GetRequiredService<PushoverClient>().CancelAsync(receipt, cancellationToken);

        // The start and the outcome, as for a send. Never the receipt.
        if (result.Ok)
        {
            logger.LogInformation("Repeats canceled for an acknowledged alert starting at {StartsAt}.", delivery.StartsAt);
        }
        else
        {
            logger.LogWarning(
                "Canceling the repeats of an acknowledged alert starting at {StartsAt} failed ({Failure}).",
                delivery.StartsAt,
                result.Error);
        }
    }

    /// <summary>
    /// The page's two test buttons: Test: ring until stopped goes as an
    /// alarm, Test: ring once as a notification. Not deduplicated and not muted:
    /// pressing one is the owner asking. Each goes with the saved settings
    /// for its type, so it shows what an event of that type will do.
    /// </summary>
    public async Task<PushoverResult> SendTestAsync(string type, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var settings = await AlertSettings.CurrentAsync(
            scope.ServiceProvider.GetRequiredService<IAlertStore>(), options, cancellationToken);
        var delivery = settings.DeliveryFor(type)
                       ?? throw new ArgumentOutOfRangeException(nameof(type), type, "A test is an alarm or a notification.");
        var pushover = scope.ServiceProvider.GetRequiredService<PushoverClient>();
        var now = clock.GetCurrentInstant();
        var name = AlertText.TestName(type);

        var result = await pushover.SendAsync(
            name, AlertText.TestMessage(now, status.Snapshot().Zone, type, delivery), delivery, cancellationToken);

        status.Sent(new LastSend(clock.GetCurrentInstant(), name, result.Outcome));
        if (!result.Ok) logger.LogWarning("{Test} failed ({Failure}).", name, result.Error);
        return result;
    }

    /// <summary>
    /// Send test on one listed alert: that event's own text, sent as its
    /// type with that type's saved settings, titled "Test: ". Null when the
    /// type is none: there is nothing to test. Nothing is claimed and mute
    /// and skip are not read, so the real alert still goes at its time.
    /// </summary>
    public async Task<PushoverResult?> SendEventTestAsync(PlannedAlert alert, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IAlertStore>();
        var settings = await AlertSettings.CurrentAsync(store, options, cancellationToken);
        var type = AlertTypes.Resolve(alert, await store.EventTypeAsync(alert.EventId, cancellationToken), settings);
        if (settings.DeliveryFor(type.Type) is not { } delivery) return null;
        var pushover = scope.ServiceProvider.GetRequiredService<PushoverClient>();
        var title = AlertText.TestTitle(alert.Title);

        var result = await pushover.SendAsync(
            title, AlertText.Message(alert, status.Snapshot().Zone), delivery, cancellationToken);

        status.Sent(new LastSend(clock.GetCurrentInstant(), title, result.Outcome));
        if (!result.Ok) logger.LogWarning("Test of the alert for an event starting at {StartsAt} failed ({Failure}).", alert.StartsAt, result.Error);
        return result;
    }
}

/// <summary>
/// Reads the calendar every <see cref="AlertSettings.PollMinutes"/> and sends
/// each alert at its own time from the list in memory. A reminder at 08:47
/// goes at 08:47, not at the next read.
/// </summary>
/// <remarks>
/// The settings are read at the start of every pass. A saved change to
/// what the plan depends on (lead, look-ahead, all-day, zone, addresses)
/// reads the calendar again in that pass, on every replica.
///
/// Every replica runs this. The claim in <see cref="IAlertStore"/> decides
/// which one sends, so two replicas, or one restarted mid-minute, send once.
/// An alert whose time passed while the process was down still goes if the
/// event has not started.
/// </remarks>
public sealed class CalendarAlertWorker(
    IServiceScopeFactory scopes,
    AlertDispatcher dispatcher,
    AlertsStatus status,
    AlertsOptions options,
    IClock clock,
    ILogger<CalendarAlertWorker> logger) : BackgroundService
{
    /// <summary>How long a send that could not reach the database waits before it is tried again.</summary>
    public static readonly Duration RetryAfter = Duration.FromSeconds(30);

    /// <summary>Claims and skips for events this long past are forgotten.</summary>
    public static readonly Duration KeepFor = Duration.FromDays(14);

    /// <summary>
    /// A type chosen for an event that has not been in the feed for this long
    /// is forgotten. Long enough that a feed read that briefly drops an event
    /// does not lose the choice. Short enough that deleted events do not pile up.
    /// </summary>
    public static readonly Duration KeepChoicesFor = Duration.FromDays(60);

    private readonly SemaphoreSlim _tick = new(1, 1);
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly HashSet<string> _handled = new(StringComparer.Ordinal);
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _released = new();
    private Instant? _lastRead;
    private string? _plannedWith;
    private AlertSettings _settings = AlertSettings.Defaults(options);

    /// <summary>
    /// One pass: read the calendar if a read is due, send whatever is due,
    /// and say when to come back.
    /// </summary>
    public Task<Instant> TickAsync(CancellationToken cancellationToken) => TickAsync(readNow: false, cancellationToken);

    /// <summary>
    /// A pass that reads the calendar whether or not a read is due. For the
    /// development calendar's reset, which moves every event at once.
    /// </summary>
    public Task<Instant> ReadNowAsync(CancellationToken cancellationToken) => TickAsync(readNow: true, cancellationToken);

    private async Task<Instant> TickAsync(bool readNow, CancellationToken cancellationToken)
    {
        await _tick.WaitAsync(cancellationToken);
        try
        {
            while (_released.TryDequeue(out var key)) _handled.Remove(key);
            var now = clock.GetCurrentInstant();
            var settings = await SettingsAsync(cancellationToken);
            if (readNow || _lastRead is null || now >= _lastRead + settings.Poll || _plannedWith != settings.PlanKey)
            {
                await ReadAsync(now, settings, cancellationToken);
                _lastRead = now;
            }

            Instant? retry = null;
            var plan = await PlanAsync(now, settings, cancellationToken);
            foreach (var alert in plan)
            {
                now = clock.GetCurrentInstant();
                if (alert.AlertAt > now || alert.Until <= now || _handled.Contains(alert.Key)) continue;

                try
                {
                    // An event set to send nothing is asked again next pass:
                    // switched on before its start, it still goes. So is an
                    // alarm inside its backup delay.
                    var outcome = await dispatcher.DeliverAsync(alert, cancellationToken);
                    if (outcome is not (DeliveryOutcome.Off or DeliveryOutcome.Waiting)) _handled.Add(alert.Key);
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    // Nothing was claimed, or the claim is ours and stays:
                    // either way a later pass decides again.
                    logger.LogWarning("A calendar alert could not be sent ({Failure}); trying again shortly.", exception.GetType().Name);
                    retry = now + RetryAfter;
                }
            }

            try
            {
                await PhoneWatch.CheckAsync(scopes, settings, status.Snapshot().Zone, clock.GetCurrentInstant(), logger, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning("The quiet phone check failed ({Failure}).", exception.GetType().Name);
            }

            now = clock.GetCurrentInstant();
            var next = _lastRead.Value + settings.Poll;
            foreach (var alert in plan)
            {
                if (_handled.Contains(alert.Key)) continue;
                // Its own time, or for one already past it, the backup's.
                var due = alert.AlertAt > now ? alert.AlertAt : settings.PushoverAt(alert, AlertTypes.Alarm);
                if (due > now && due < next) next = due;
            }

            return retry is { } at && at < next ? at : next;
        }
        finally
        {
            _tick.Release();
        }
    }

    /// <summary>
    /// Lets this replica send these keys again at their new time, for rings
    /// a delay moved after they were sent. The next pass applies it.
    /// </summary>
    public void Release(IEnumerable<string> keys)
    {
        foreach (var key in keys) _released.Enqueue(key);
    }

    /// <summary>
    /// Ends the wait before the next pass. An event created through /alerts
    /// can be due before the wait would end, and this replica plans it on
    /// the next pass. Another replica reads it from the database at its own
    /// next pass, at most one poll later, and the claim decides who sends.
    /// </summary>
    public void Wake()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // Already woken: one wake is enough.
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            Instant next;
            try
            {
                next = await TickAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("The calendar alert pass failed ({Failure}).", exception.GetType().Name);
                next = clock.GetCurrentInstant() + RetryAfter;
            }
            catch (Exception) when (stoppingToken.IsCancellationRequested)
            {
                // The host is stopping. A pass cut short by it can fail with
                // something other than a cancellation, such as Npgsql's
                // answer to a connect it gave up on, and that is no fault.
                return;
            }

            var wait = next - clock.GetCurrentInstant();
            if (wait < Duration.Zero) wait = Duration.Zero;
            if (wait > _settings.Poll) wait = _settings.Poll;

            try
            {
                await _wake.WaitAsync(wait.ToTimeSpan(), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// The feed's plan with the events created through /alerts that the feed
    /// does not have yet, and the edits and deletions it does not show yet,
    /// read from the database on every pass. The stored rows that are done
    /// are forgotten. With no database the feed's plan stands alone.
    /// </summary>
    private async Task<IReadOnlyList<PlannedAlert>> PlanAsync(Instant now, AlertSettings settings, CancellationToken cancellationToken)
    {
        var snapshot = status.Snapshot();
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<IAlertStore>();
            var created = await store.CreatedEventsAsync(cancellationToken);
            var done = CreatedEvents.Done(created, snapshot.FeedEventIds, now);
            if (done.Count > 0) await store.ForgetCreatedEventsAsync(done, cancellationToken);
            var kept = created.Where(stored => !done.Contains(stored.EventId)).ToList();

            // Edits the feed now shows, deletions it no longer lists, and
            // both once their occurrence has passed.
            var changes = await store.EventChangesAsync(cancellationToken);
            var merged = CreatedEvents.Merge(snapshot.Plan, snapshot.FeedEventIds, kept, now, settings);
            var finished = EventChanges.Done(merged, snapshot.Plan, changes, snapshot.Zone, now, snapshot.LastSuccessAt is not null);
            if (finished.Count > 0) await store.ForgetEventChangesAsync(finished, cancellationToken);
            var plan = AlertsPlan.Merge(
                snapshot, kept, changes.Where(change => !finished.Contains(change.Id)), now, settings,
                await store.EventLeadListsAsync(cancellationToken),
                await store.EventChoicesAsync(cancellationToken));
            // Each reminder of an occurrence is sent on its own, at its delayed time when Delay moved it.
            var notifications = AlertNotifications.Expand(plan, await store.NotificationDelaysAsync(cancellationToken));

            // The routine alarms' rings, from the one ringing now to the look-ahead.
            var rings = await RoutineRings.CurrentAsync(
                store,
                scope.ServiceProvider.GetService<IAlertDeviceStore>(),
                settings,
                now - Duration.FromMinutes(settings.StopAfterMinutes),
                now + settings.Lookahead,
                cancellationToken);
            return [.. notifications, .. rings.Select(ring => ring.ToPlanned())];
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Reading the events created on /alerts failed ({Failure}).", exception.GetType().Name);
            return AlertNotifications.Expand(snapshot.Plan, new Dictionary<string, Instant>());
        }
    }

    /// <summary>The saved settings, or the last ones read when the database does not answer.</summary>
    private async Task<AlertSettings> SettingsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            _settings = await AlertSettings.CurrentAsync(
                scope.ServiceProvider.GetRequiredService<IAlertStore>(), options, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Reading the alert settings failed ({Failure}). The last ones stay in use.", exception.GetType().Name);
        }

        return _settings;
    }

    private async Task ReadAsync(Instant now, AlertSettings settings, CancellationToken cancellationToken)
    {
        _plannedWith = settings.PlanKey;
        await using var scope = scopes.CreateAsyncScope();
        CalendarPlan plan;
        try
        {
            var ics = await scope.ServiceProvider.GetRequiredService<CalendarFeed>().FetchAsync(cancellationToken);
            plan = AlertPlanner.Plan(ics, now, settings);
            status.Planned(plan, now);

            // A notification's key is its occurrence's key, "#", and its lead.
            var keys = plan.Alerts.Select(alert => alert.Key).ToHashSet(StringComparer.Ordinal);
            _handled.RemoveWhere(key => !keys.Contains(key) && !(key.LastIndexOf(AlertNotifications.Separator) is var at
                                                                 && at > 0 && keys.Contains(key[..at])));
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The message only when it is ours: an HttpRequestException can
            // carry the address, which is the secret.
            var reason = exception is CalendarFeedException ? exception.Message : exception.GetType().Name;
            status.FetchFailed(reason, now);
            logger.LogWarning("Reading the calendar failed ({Failure}). The last list stays in use.", reason);
            return;
        }

        try
        {
            var store = scope.ServiceProvider.GetRequiredService<IAlertStore>();
            await store.PruneAsync(now - KeepFor, cancellationToken);
            await store.SeenEventsAsync(plan.EventIds, now, now - KeepChoicesFor, cancellationToken);

            // A one-time routine with steps goes once its last step stops
            // ringing, with no acknowledgment to set it off (OneTimeAlarms).
            if (await OneTimeAlarms.ForgetAcknowledgedAsync(
                    store, scope.ServiceProvider.GetService<IAlertDeviceStore>(), settings, now, cancellationToken)
                && scope.ServiceProvider.GetService<AlertPushWorker>() is { } changed)
            {
                await changed.PlanChangedAsync(cancellationToken);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Pruning old calendar alert rows failed ({Failure}).", exception.GetType().Name);
        }

        // Phones hear about a read whose alarms differ from the last ones.
        if (scope.ServiceProvider.GetService<AlertPushWorker>() is { } pushes)
        {
            await pushes.CalendarReadAsync(cancellationToken);
        }
    }
}

public static class AlertsRegistration
{
    /// <summary>
    /// The worker, the send path, the sound list, the phone pushes and the four HTTP clients. The caller
    /// registers <see cref="AlertsOptions"/>, an <see cref="IClock"/> and an
    /// <see cref="IAlertStore"/>.
    /// </summary>
    public static IServiceCollection AddCalendarAlerts(this IServiceCollection services)
    {
        services.AddSingleton<AlertsStatus>();
        services.AddSingleton<AlertDispatcher>();
        services.AddSingleton<PushoverSounds>();
        services.AddSingleton<PushoverDevices>();
        services.AddSingleton<CalendarAlertWorker>();
        services.AddHostedService(provider => provider.GetRequiredService<CalendarAlertWorker>());

        // No request logging on either client: the default logger writes the
        // full URL, and the calendar's URL is its secret.
        services.AddHttpClient<CalendarFeed>(client => client.Timeout = TimeSpan.FromSeconds(30)).RemoveAllLoggers();
        services.AddHttpClient<PushoverClient>(client => client.Timeout = TimeSpan.FromSeconds(15)).RemoveAllLoggers();
        // Writes to the owner's Google Calendar. The caller registers an IAlertCalendarGrant.
        services.AddHttpClient<GoogleAlertEvents>(client => client.Timeout = TimeSpan.FromSeconds(10)).RemoveAllLoggers();

        // Phone pushes. Apple's push service speaks HTTP/2 only, and the
        // device token is in the path, so this client logs nothing either.
        services.AddSingleton<ApnsTokens>();
        services.AddSingleton<ApnsDelay>();
        services.AddSingleton<AlertPushWorker>();
        services.AddHostedService(provider => provider.GetRequiredService<AlertPushWorker>());
        services.AddHttpClient<ApnsClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestVersion = System.Net.HttpVersion.Version20;
            client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact;
        }).RemoveAllLoggers();
        return services;
    }
}
