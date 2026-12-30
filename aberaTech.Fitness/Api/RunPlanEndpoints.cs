using System.Text.Json;
using aberaTech.Fitness.IntervalsIcu;
using aberaTech.Fitness.Plan;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;

namespace aberaTech.Fitness.Api;

/// <summary>The running plan. Not configured means the site holds no intervals.icu key.</summary>
public sealed record RunPlanDto(bool Configured, IReadOnlyList<PlannedRun> Runs);

/// <summary>
/// The athlete's running plan, read live from his intervals.icu calendar.
/// Nothing is stored here: a run he moves there moves here.
/// </summary>
internal static class RunPlanEndpoints
{
    /// <summary>How far each way the calendar is read. A plan is a season, and the next one follows it.</summary>
    private const int DaysBack = 365;
    private const int DaysAhead = 730;

    /// <summary>A page waits on this read, so it gives up long before the sync's own limit.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    public static void MapRunPlan(this IEndpointRouteBuilder api, IntervalsIcuOptions options) =>
        api.MapGet("/plan", async (HttpContext context, IClock clock, CancellationToken cancellationToken) =>
        {
            if (!options.IsConfigured) return Results.Ok(new RunPlanDto(false, []));

            var client = context.RequestServices.GetRequiredService<IntervalsIcuClient>();
            var today = clock.GetCurrentInstant().InUtc().Date;
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            patience.CancelAfter(Patience);
            try
            {
                var events = await client.EventsAsync(today.PlusDays(-DaysBack), today.PlusDays(DaysAhead), patience.Token);
                return Results.Ok(new RunPlanDto(true, PlannedRuns.Read(events)));
            }
            catch (Exception e) when (e is HttpRequestException or JsonException
                || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                return Results.Problem("intervals.icu did not send the plan.", statusCode: StatusCodes.Status502BadGateway);
            }
        }).CacheOutput(FitnessOutputCache.PlanPolicyName);
}
