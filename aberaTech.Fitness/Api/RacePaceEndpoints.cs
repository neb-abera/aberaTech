using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace aberaTech.Fitness.Api;

/// <summary>The max heart rate in use, with the day and the source it was logged with.</summary>
public sealed record MaxHeartRateDto(int Value, string? MeasuredOn, string? Source);

/// <summary>The race paces table as the page reads it, with the thresholds it is set against.</summary>
public sealed record RacePacesDto(
    double Vdot,
    double InclinePercent,
    MaxHeartRateDto? MaxHeartRate,
    double? LtSecondsPerKm,
    int? LtHr,
    int AetHr,
    IReadOnlyList<RacePaceRow> Rows,
    IReadOnlyList<CalculationStep> Steps,
    IReadOnlyList<Citation> Sources);

/// <summary>
/// What to hold in a race at each distance. Nothing is typed: the VDOT is the
/// anchor every other card reads, the incline is the saved one, and the max
/// heart rate and the thresholds are the logged ones.
/// </summary>
public static class RacePaceEndpoints
{
    /// <summary>The belt speed is at this incline when none is saved.</summary>
    public const double DefaultInclinePercent = 1;

    public static RouteGroupBuilder MapRacePaceEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/race-paces", async (FitnessDbContext database, CancellationToken cancellationToken) =>
        {
            var history = await TrainingHistory.LoadAsync(database, cancellationToken);
            var thresholds = await database.Thresholds.AsNoTracking().ToListAsync(cancellationToken);
            return Results.Ok(Answer(history, thresholds));
        });

        return api;
    }

    internal static RacePacesDto Answer(TrainingHistory history, IReadOnlyCollection<ThresholdEntry> thresholds)
    {
        var row = history.Row;
        var vdot = history.Anchor?.Vdot ?? row.StartVdot;
        var incline = Math.Clamp(row.TreadmillGradePercent ?? DefaultInclinePercent, 0, TreadmillGrade.MaxPercent);
        var max = ThresholdEndpoints.Latest(thresholds, ThresholdEntry.MaxHr);

        var table = RacePaces.For(
            vdot,
            incline,
            row.LtSecondsPerKm,
            max is null ? null : (int)Math.Round(max.Value),
            MeasuredOf(history));

        // The heart rate column and its tooltip name the paper with and
        // without a max, so its line shows in the math either way.
        IReadOnlyList<CalculationStep> steps = max is null
            ? [.. table.Steps, HeartRateStepWithoutMax]
            : table.Steps;

        return new RacePacesDto(
            table.Vdot,
            table.InclinePercent,
            max is null
                ? null
                : new MaxHeartRateDto((int)Math.Round(max.Value), max.MeasuredOn?.ToString("yyyy-MM-dd", null), max.Source),
            row.LtSecondsPerKm,
            row.LtHr,
            row.ReferenceHr,
            table.Rows,
            steps,
            SourcesOf(steps));
    }

    private static readonly CalculationStep HeartRateStepWithoutMax = new(
        "Average heart rate in a race",
        FormattableString.Invariant(
            $"max heart rate × ({RacePaces.AverageIntercept:0.000} - {RacePaces.AverageSlopePerDay:0.000} × race time in days) ÷ 100"),
        "not worked: no max heart rate is logged",
        Citations.EsteveLanaoRaceHeartRate.Id);

    /// <summary>
    /// A race entered by hand is the run recorded that day whose timed part
    /// lasted as long as the entered time, within this many seconds.
    /// </summary>
    internal const double SameRunSeconds = 3;

    /// <summary>
    /// The heart rate of the race the VDOT comes from, when the watch recorded
    /// it: the average over the timed part, and the highest reading. A race
    /// entered by hand, as a certified course is, reads the recording of the
    /// same run.
    /// </summary>
    private static MeasuredRace? MeasuredOf(TrainingHistory history)
    {
        if (history.Anchor?.Effort is not { } effort) return null;
        var activity = effort.Kind switch
        {
            EffortKind.Recording when effort.Id is { } id => history.Activities.FirstOrDefault(a => a.Id == id),
            EffortKind.Entered => RecordingOf(effort, history.Activities),
            _ => null,
        };
        if (activity is null) return null;

        return (TimedPartOf(activity)?.AverageHr ?? activity.AverageHr) is { } average
            ? new MeasuredRace(effort.DistanceMeters, average, activity.MaxHr)
            : null;
    }

    /// <summary>The one run of the entered race's day that lasted as long. Two such runs name neither.</summary>
    private static Activity? RecordingOf(Effort entered, IReadOnlyList<Activity> activities)
    {
        var runs = activities
            .Where(a => a.Sport == "run" && a.StartedAt.InUtc().Date == entered.Date)
            .Where(a => Math.Abs((TimedPartOf(a)?.Seconds ?? a.DurationSeconds) - entered.Seconds) <= SameRunSeconds)
            .Take(2)
            .ToArray();
        return runs.Length == 1 ? runs[0] : null;
    }

    /// <summary>The laps between the warm-up and the cool-down, when the recording marks them.</summary>
    private static TestSpan? TimedPartOf(Activity activity) =>
        TestSpans.Of(activity.Laps
            .OrderBy(l => l.Index)
            .Select(l => new LoggedLap(l.DistanceMeters, l.Seconds, l.AverageHr, l.Intensity))
            .ToArray());

    private static Citation[] SourcesOf(IEnumerable<CalculationStep> steps) =>
        steps
            .Select(s => s.CitationId)
            .Where(id => id is not null)
            .Distinct()
            .Select(id => Citations.All.Single(c => c.Id == id))
            .ToArray();
}
