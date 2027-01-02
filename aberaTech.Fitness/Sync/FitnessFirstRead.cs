using aberaTech.Fitness.Api;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.OneDrive;
using NodaTime;

namespace aberaTech.Fitness.Sync;

/// <summary>
/// Works the Goals tab out a few times, right after the site starts.
/// </summary>
/// <remarks>
/// The first answer after a start samples the forecast's fit, and .NET compiles
/// the model's code again as it finds out which parts run often. At
/// production's half CPU a visitor waited 4 to 9 s for each of the first two
/// answers on 2027-01-01, and every deploy is a start. After four answers each
/// one took 1 s, and the four took 10 s. They are thrown away. What they leave
/// behind is the fit in <see cref="PosteriorCache"/> and the compiled code.
/// </remarks>
public sealed class FitnessFirstRead(
    IServiceScopeFactory scopeFactory,
    IHostApplicationLifetime lifetime,
    IClock clock,
    ILogger<FitnessFirstRead> logger) : BackgroundService
{
    /// <summary>How many answers bring the code to its full speed.</summary>
    private const int Answers = 4;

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
        for (var answer = 0; answer < Answers; answer++) await AnswerAsync(cancellationToken);
    }

    private async Task AnswerAsync(CancellationToken cancellationToken)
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
