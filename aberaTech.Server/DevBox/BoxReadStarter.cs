using aberaTech.Fitness.Data;
using aberaTech.Fitness.Sync;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace aberaTech.Server.DevBox;

/// <summary>
/// Starts the parked box when any read it makes for this site (Lose It's
/// plan, the Withings scale) has not worked for <see cref="BoxReads.StartBoxAfter"/>,
/// so each runs at least once a week whether or not anyone used the box.
/// </summary>
/// <remarks>
/// The box reads on a heartbeat order, at most once a day. A box that nobody
/// starts for a week sends no heartbeat, so this checks every hour and starts
/// it. Once it is up its heartbeat takes the orders, the reads run, and the
/// idle watchdog parks it 30 minutes later. A start costs about half an hour
/// of the box, $0.23 at $0.456 an hour.
/// </remarks>
public sealed class BoxReadStarter(
    IServiceScopeFactory scopes, IDevBoxClient box, IClock clock, ILogger<BoxReadStarter> logger) : BackgroundService
{
    public static readonly TimeSpan Tick = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Tick);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "The box read start check failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>One check: start the box when a read is a week stale and the box is down. True when it started it.</summary>
    public async Task<bool> RunOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        if (scope.ServiceProvider.GetService<FitnessDbContext>() is not { } database) return false;

        var now = clock.GetCurrentInstant();
        var sources = BoxReads.Sources.Append(BoxReads.StartSource).ToList();
        var states = await database.SyncStates.Where(s => sources.Contains(s.Source)).ToDictionaryAsync(s => s.Source, cancellationToken);
        var starts = states.GetValueOrDefault(BoxReads.StartSource);
        var stale = BoxReads.Sources.Where(s => BoxReads.BoxStartDue(states.GetValueOrDefault(s), starts, now)).ToList();
        if (stale.Count == 0) return false;

        var power = await box.GetPowerStateAsync(cancellationToken);
        if (power is "running" or "starting")
        {
            // Up already: its heartbeat carries the orders.
            return false;
        }

        await box.StartAsync(cancellationToken);
        var why = string.Join(", ", stale.Select(s =>
            $"{s} last read {(states.GetValueOrDefault(s)?.LastSuccessAt is { } ok ? ok.ToString("uuuu-MM-dd", null) : "never")}"));
        await BoxReads.RecordAsync(database, BoxReads.StartSource, $"Started the box: {why}.", now, success: true, cancellationToken);
        logger.LogInformation("Started the dev box for its reads: {Why}", why);
        return true;
    }
}
