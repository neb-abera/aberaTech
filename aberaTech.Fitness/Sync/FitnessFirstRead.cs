using aberaTech.Fitness.Api;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.OneDrive;
using NodaTime;

namespace aberaTech.Fitness.Sync;

/// <summary>
/// Works the Goals tab out once, right after the site starts.
/// </summary>
/// <remarks>
/// The first answer after a start samples the forecast's fit and compiles the
/// model's code. At production's half CPU that took 4.5 s on 2027-01-01, and
/// every deploy is a start. The answer is thrown away. What it leaves behind
/// is the fit in <see cref="PosteriorCache"/> and code that has run once.
/// </remarks>
public sealed class FitnessFirstRead(
    IServiceScopeFactory scopeFactory,
    IHostApplicationLifetime lifetime,
    IClock clock,
    ILogger<FitnessFirstRead> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // After the site answers, so a start is never held up by it.
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var onStarted = lifetime.ApplicationStarted.Register(started.SetResult);
        using var onStopping = stoppingToken.Register(() => started.TrySetCanceled(stoppingToken));

        try
        {
            await started.Task;
            await ReadAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The site stopped first.
        }
        catch (Exception exception)
        {
            // A visitor's own read says what is wrong. This one only saves time.
            logger.LogWarning(exception, "The goals could not be worked out at the start. The first visitor's read does it.");
        }
    }

    internal async Task ReadAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var services = scope.ServiceProvider;
        await GoalReports.BuildAsync(
            services.GetRequiredService<FitnessDbContext>(),
            services.GetRequiredService<IWorkbookSource>(),
            null,
            1.0,
            services.GetRequiredService<PosteriorCache>(),
            clock.GetCurrentInstant(),
            cancellationToken);
    }
}
