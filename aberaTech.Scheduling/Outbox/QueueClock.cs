using aberaTech.Scheduling.Data;
using aberaTech.Scheduling.Domain;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace aberaTech.Scheduling.Outbox;

/// <summary>
/// What a queue owes people because time passed, with nobody pressing anything.
/// </summary>
/// <remarks>
/// Every other change to a queue starts with a request, and that request
/// writes the texts. Two things start with the clock: somebody's turn comes
/// within ten minutes, and the queue reaches its closing time. Before this
/// worker the first was texted only if the line happened to move just then,
/// and at the second nobody was told, and the queue stayed open in the
/// database, so the host could not open the next one.
/// </remarks>
public sealed class QueueClock(
    IServiceScopeFactory scopeFactory,
    IClock clock,
    ILogger<QueueClock> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long after closing time the people still waiting are worth a text.
    /// A server that was down overnight says nothing about yesterday's queue.
    /// </summary>
    private static readonly Duration TellWithin = Duration.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await TickAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // One bad pass must not end the loop, as in the dispatcher.
                logger.LogError(exception, "Queue clock pass failed. Continuing.");
            }

            try
            {
                await Task.Delay(Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    internal async Task TickAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<SchedulingDbContext>();

        if (!await database.QueueSessions.AnyAsync(session => session.Open, cancellationToken))
        {
            return;
        }

        var notifier = scope.ServiceProvider.GetRequiredService<QueueNotifier>();
        await using var change = await notifier.BeginChangeAsync(cancellationToken);

        var session = await database.QueueSessions
            .Include(candidate => candidate.Entries)
            .FirstOrDefaultAsync(candidate => candidate.Open, cancellationToken);

        if (session is null)
        {
            return;
        }

        var now = clock.GetCurrentInstant();

        if (session.ClosesAt <= now)
        {
            notifier.Close(session, tellThoseWaiting: now - session.ClosesAt <= TellWithin);
            logger.LogInformation("Queue {SessionId} reached its closing time and was closed.", session.Id);
        }
        else
        {
            notifier.Reconcile(session, change, onlyUpSoon: true);
        }

        await database.SaveChangesAsync(cancellationToken);
        await change.CommitAsync(cancellationToken);
    }
}
