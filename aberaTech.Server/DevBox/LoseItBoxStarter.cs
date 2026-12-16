using aberaTech.Fitness.Data;
using aberaTech.Fitness.Sync;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace aberaTech.Server.DevBox;

/// <summary>
/// Starts the parked box when Lose It's plan has not been read for
/// <see cref="LoseItPlanImport.StartBoxAfter"/>, so the read happens at least
/// once a week whether or not anyone used the box.
/// </summary>
/// <remarks>
/// The box reads Lose It on a heartbeat order, at most once a day. A box that
/// nobody starts for a week sends no heartbeat, so this checks every hour
/// and starts it. Once it is up its heartbeat takes the order, the read
/// runs, and the idle watchdog parks it 30 minutes later. A start costs about
/// half an hour of the box, $0.23 at $0.456 an hour.
/// </remarks>
public sealed class LoseItBoxStarter(
    IServiceScopeFactory scopes, IDevBoxClient box, IClock clock, ILogger<LoseItBoxStarter> logger) : BackgroundService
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
                logger.LogWarning(exception, "The Lose It box start check failed");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>One check: start the box when the read is a week stale and the box is down. True when it started it.</summary>
    public async Task<bool> RunOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        if (scope.ServiceProvider.GetService<FitnessDbContext>() is not { } database) return false;

        var now = clock.GetCurrentInstant();
        var states = await database.SyncStates
            .Where(s => s.Source == LoseItPlanImport.SyncSource || s.Source == LoseItPlanImport.BoxStartSource)
            .ToDictionaryAsync(s => s.Source, cancellationToken);
        var read = states.GetValueOrDefault(LoseItPlanImport.SyncSource);
        var starts = states.GetValueOrDefault(LoseItPlanImport.BoxStartSource);
        if (!LoseItPlanImport.BoxStartDue(read, starts, now)) return false;

        var power = await box.GetPowerStateAsync(cancellationToken);
        if (power is "running" or "starting")
        {
            // Up already: its heartbeat carries the order.
            return false;
        }

        await box.StartAsync(cancellationToken);
        await LoseItPlanImport.RecordAsync(
            database, LoseItPlanImport.BoxStartSource,
            $"Started the box: Lose It last read {(read?.LastSuccessAt is { } ok ? ok.ToString("uuuu-MM-dd", null) : "never")}.",
            now, success: true, cancellationToken);
        logger.LogInformation("Started the dev box to read Lose It");
        return true;
    }
}
