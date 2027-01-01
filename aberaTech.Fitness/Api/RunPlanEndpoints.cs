using System.Text.Json;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.IntervalsIcu;
using aberaTech.Fitness.Plan;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Text;

namespace aberaTech.Fitness.Api;

/// <summary>
/// The running plan. Not configured means the site holds no intervals.icu
/// key. Behind says how far the calendar's own numbers trail the VDOT today.
/// Vdot and GradePercent are the pair the runs' speeds were set from, so a
/// page can tell this answer from a summary made before a save.
/// </summary>
public sealed record RunPlanDto(bool Configured, IReadOnlyList<PlannedRun> Runs, CalendarLag? Behind = null, double? Vdot = null, double? GradePercent = null);

/// <summary>
/// The athlete's running plan, read live from his intervals.icu calendar.
/// Nothing is stored here: a run he moves there moves here. A run dated today
/// or later is printed at the VDOT and the incline on file
/// (<see cref="PlanSpeeds"/>), so the week list and the pace table agree.
/// </summary>
internal static class RunPlanEndpoints
{
    /// <summary>How far each way the calendar is read. A plan is a season, and the next one follows it.</summary>
    private const int DaysBack = 365;
    private const int DaysAhead = 730;

    /// <summary>A page waits on this read, so it gives up long before the sync's own limit.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    /// <param name="madeUpCalendar">Development reads the plan from <see cref="FakeIntervalsIcu"/>.</param>
    public static void MapRunPlan(this IEndpointRouteBuilder api, IntervalsIcuOptions options, bool madeUpCalendar = false) =>
        api.MapGet("/plan", async (string? today, HttpContext context, FitnessDbContext database, IClock clock, CancellationToken cancellationToken) =>
        {
            if (!options.IsConfigured && !madeUpCalendar) return Results.Ok(new RunPlanDto(false, []));

            var client = context.RequestServices.GetRequiredService<IntervalsIcuClient>();
            var utc = clock.GetCurrentInstant().InUtc().Date;
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            patience.CancelAfter(Patience);
            try
            {
                var events = await client.EventsAsync(utc.PlusDays(-DaysBack), utc.PlusDays(DaysAhead), patience.Token);
                var history = await TrainingHistory.LoadAsync(database, cancellationToken);
                var vdot = history.Row.StartVdot;
                var grade = PlanTargets.Grade(history.Row.TreadmillGradePercent);
                var plan = PlanSpeeds.At(
                    PlannedRuns.Read(events), vdot, grade, LocalDatePattern.Iso.Format(ReadersDay(today, utc)));
                return Results.Ok(new RunPlanDto(true, plan.Runs, plan.Behind, vdot, grade));
            }
            catch (Exception e) when (e is HttpRequestException or JsonException
                || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                return Results.Problem("intervals.icu did not send the plan.", statusCode: StatusCodes.Status502BadGateway);
            }
        }).CacheOutput(FitnessOutputCache.PlanPolicyName);

    /// <summary>
    /// The day the reader calls today. His evening run is still today's when
    /// the server's UTC date has moved on, so his own date is taken when it is
    /// within a day of the server's. Anything else is the server's date.
    /// </summary>
    private static LocalDate ReadersDay(string? today, LocalDate utc) =>
        LocalDatePattern.Iso.Parse(today ?? "") is { Success: true, Value: var day }
        && Math.Abs(Period.DaysBetween(utc, day)) <= 1
            ? day
            : utc;
}
