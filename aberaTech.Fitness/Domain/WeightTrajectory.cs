using System.Globalization;
using NodaTime;

namespace aberaTech.Fitness.Domain;

/// <summary>One rate carried from the trend weight to the goal.</summary>
/// <param name="On">The day the goal is reached; null when the rate is not a loss, or takes over ten years.</param>
/// <param name="Earliest">The day the chance of being there passes one in six, on the expected rate alone.</param>
/// <param name="Latest">The day that chance passes five in six; null when it never does.</param>
public sealed record WeightPath(string Name, double LbPerWeek, LocalDate? On, LocalDate? Earliest = null, LocalDate? Latest = null);

/// <summary>The weight line, what it rests on, the weigh-ins, the paths, and the arithmetic.</summary>
/// <param name="State">Where every path starts; null with no weigh-in since the plan began.</param>
/// <param name="WeighIns">One a day since the plan began, in pounds.</param>
public sealed record WeightTrajectoryReading(
    string Reading,
    IReadOnlyList<string> Notes,
    double GoalLb,
    WeightState? State,
    IReadOnlyList<DatedValue> WeighIns,
    IReadOnlyList<WeightPath> Paths,
    IReadOnlyList<CalculationStep> Steps);

/// <summary>
/// The day the goal weight is reached at the expected rate, at the plan's
/// rate, and at the scale's rate so far.
/// </summary>
/// <remarks>
/// Every path starts from the level <see cref="WeightForecast.Fit"/> gives,
/// and the expected path is <see cref="WeightForecast.ReachOn"/>, so this
/// line and the Bodyweight goal give one date.
/// </remarks>
public static class WeightTrajectory
{
    /// <summary>One standard deviation below the middle of a normal distribution.</summary>
    private const double OneSdBelow = 0.1587;

    /// <summary>Days after which the reading carries the date of its weigh-in.</summary>
    private const int DatedAfterDays = 7;

    /// <param name="weighIns">In pounds, the unit the plan is in.</param>
    /// <returns>Null when there is no plan to forecast from.</returns>
    public static WeightTrajectoryReading? Read(WeightPlan? plan, IReadOnlyList<DatedValue> weighIns, LocalDate today)
    {
        if (plan is null) return null;

        // A range carries the year on both ends or on neither.
        string When(LocalDate date, LocalDate? end = null) =>
            date.ToString((end ?? date) >= today.PlusMonths(11) ? "d MMMM yyyy" : "d MMMM", CultureInfo.InvariantCulture);

        if (WeightForecast.Fit(plan, weighIns) is not { } state)
        {
            return new($"No weigh-in since the plan began on {When(plan.StartedOn)}",
                ["The iPhone sends each weigh-in in Lose It. Its last sync is on the Data tab, under Apple Health."], plan.GoalLb, null, [], [], []);
        }

        var since = weighIns.Where(w => w.Date >= plan.StartedOn).GroupBy(w => w.Date).Select(g => g.Last()).OrderBy(w => w.Date).ToArray();
        var goal = Text($"{BodyMass.Kg(plan.GoalLb):0.#} kg");
        var now = Text($"Trend {BodyMass.Kg(state.LevelLb):0.0} kg")
            + (Period.Between(state.LevelOn, today, PeriodUnits.Days).Days > DatedAfterDays ? $" on {When(state.LevelOn)}" : "");
        var trace = WeightForecast.ExplainStart(plan, state, plan.GoalLb);

        if (state.LevelLb <= plan.GoalLb)
        {
            return new($"{now}, and your goal of {goal} is reached", [], plan.GoalLb, state, since, [], trace.Steps);
        }

        var expected = new WeightPath("Expected", state.RateLbPerWeek, WeightForecast.ReachOn(state, plan.GoalLb));
        if (expected.On is not null)
        {
            expected = expected with
            {
                Earliest = FirstDay(state, plan.GoalLb, OneSdBelow),
                Latest = FirstDay(state, plan.GoalLb, 1 - OneSdBelow)
            };
        }

        var paths = new List<WeightPath> { expected, At("Plan", plan.LbPerWeek) };
        if (state.ObservedLbPerWeek is { } observed) paths.Add(At("Scale so far", observed));

        foreach (var (path, rate) in paths.Zip(["the expected rate", "the plan's rate", "the scale's rate"]))
        {
            trace.Add($"{goal} at {rate}",
                path.On is null ? Text($"{BodyMass.Kg(path.LbPerWeek):0.00} kg a week") : WeightForecast.WeeksTo(state, plan.GoalLb, path.LbPerWeek),
                path.On is { } on ? WeightForecast.Day(on) : "not reached");
        }

        var notes = new List<string>();
        if (expected is { Earliest: { } earliest, Latest: { } latest })
        {
            notes.Add($"Two chances in three put it between {When(earliest, latest)} and {When(latest)}.");
        }

        if (state.ObservedLbPerWeek is null)
        {
            notes.Add(Text($"Your own rate counts from a weigh-in on or after {When(state.FirstWeighIn.PlusDays(WeightForecast.MinimumSpanDays))}. Until then the expected rate is {WeightForecast.RuleShare * 100:0}% of your plan, what dieters reach."));
        }
        else if (state.ObservedLbPerWeek > 0 && state.Discount < 1)
        {
            notes.Add("Part of the loss so far is water, so the scale should slow.");
        }

        var rateText = Text($"{BodyMass.Kg(state.RateLbPerWeek):0.00} kg a week");
        var reading = expected.On is { } day ? $"{now}, {goal} about {When(day)} at {rateText}"
            : state.RateLbPerWeek <= 0 ? $"{now}, not falling, so {goal} has no date"
            : $"{now}, over ten years from {goal} at {rateText}";
        return new(reading, notes, plan.GoalLb, state, since, paths, trace.Steps);

        WeightPath At(string name, double lbPerWeek) =>
            new(name, lbPerWeek, WeightForecast.DaysAt(state, plan.GoalLb, lbPerWeek) is { } days ? state.LevelOn.PlusDays(days) : null);
    }

    /// <summary>The first day the chance of having reached the goal passes a level, within ten years.</summary>
    private static LocalDate? FirstDay(WeightState state, double goalLb, double chance)
    {
        for (var days = 0; days <= 3650; days++)
        {
            var date = state.LevelOn.PlusDays(days);
            if (WeightForecast.ChanceReached(state, goalLb, date) >= chance) return date;
        }

        return null;
    }

    private static string Text(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
