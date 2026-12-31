using aberaTech.Fitness.Api;
using aberaTech.Fitness.Data;
using Microsoft.AspNetCore.OutputCaching;
using NodaTime;

namespace aberaTech.Server.App;

/// <summary>
/// <c>POST /api/app/health/weights</c> and <c>/calories</c>: Apple Health
/// weigh-ins and daily food from the owner's aberaTech app. A weigh-in is
/// stored as the Log tab's, and the food as Lose It's day.
/// </summary>
/// <remarks>
/// Neb logs his weight and food in Lose It, which writes both to Apple
/// Health and sends nothing to Garmin. Apple Health has no server API, so the app on
/// his phone reads it and posts it here (2026-11-21). The owner's token
/// alone: a household member's app reads his fitness and never writes it.
/// </remarks>
public static class AppHealth
{
    public const string WeightsPath = "/api/app/health/weights";
    public const string CaloriesPath = "/api/app/health/calories";
    public const string StatusPath = "/api/app/health/status";

    public static IEndpointRouteBuilder MapAppHealthEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapPost(WeightsPath, async (
                HealthWeightsUpload upload, FitnessDbContext database, IClock clock,
                IOutputCacheStore cache, CancellationToken cancellationToken) =>
            {
                var today = clock.GetCurrentInstant().InUtc().Date;
                if (HealthWeights.Problem(upload, today) is { } problem)
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["weights"] = [problem] });
                }

                var result = await HealthWeights.ApplyAsync(database, upload, cancellationToken);
                await HealthWeights.RecordAsync(
                    database, HealthWeights.SyncSource, HealthWeights.Describe(upload, result), clock.GetCurrentInstant(), cancellationToken);
                if (result.Saved > 0) await cache.EvictFitnessAsync();
                return Results.Ok(result);
            })
            .RequireAuthorization(AppAuth.OwnerPolicy)
            .RequireRateLimiting(AppRequests.WritePolicy);

        routes.MapPost(CaloriesPath, async (
                HealthCaloriesUpload upload, FitnessDbContext database, IClock clock,
                IOutputCacheStore cache, CancellationToken cancellationToken) =>
            {
                var today = clock.GetCurrentInstant().InUtc().Date;
                if (HealthCalories.Problem(upload, today) is { } problem)
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["days"] = [problem] });
                }

                var result = await HealthCalories.ApplyAsync(database, upload, cancellationToken);
                await HealthWeights.RecordAsync(
                    database, HealthCalories.SyncSource, HealthCalories.Describe(upload, result), clock.GetCurrentInstant(), cancellationToken);
                if (result.Saved > 0) await cache.EvictFitnessAsync();
                return Results.Ok(result);
            })
            .RequireAuthorization(AppAuth.OwnerPolicy)
            .RequireRateLimiting(AppRequests.WritePolicy);

        // A run that sent nothing says why: no weigh-ins in Health, Health
        // locked, or nothing new. The Data tab shows it beside the others.
        routes.MapPost(StatusPath, async (
                HealthSyncReport report, FitnessDbContext database, IClock clock, CancellationToken cancellationToken) =>
            {
                if (HealthWeights.Problem(report) is { } problem)
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["outcome"] = [problem] });
                }

                await HealthWeights.RecordAsync(database, HealthWeights.SourceOf(report), report.Outcome!, clock.GetCurrentInstant(), cancellationToken);
                return Results.NoContent();
            })
            .RequireAuthorization(AppAuth.OwnerPolicy)
            .RequireRateLimiting(AppRequests.WritePolicy);

        return routes;
    }
}
