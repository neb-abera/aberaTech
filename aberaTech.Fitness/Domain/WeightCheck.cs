using System.Globalization;
using NodaTime;

namespace aberaTech.Fitness.Domain;

/// <summary>Whether the weigh-ins are losing weight at the plan's rate, and whether there are any lately.</summary>
/// <remarks>
/// The plan is the one he set in Lose It. The rate is the line
/// <see cref="WeightForecast.Fit"/> puts through the last four weeks of
/// weigh-ins, before that method combines it with the published average.
/// </remarks>
public static class WeightCheck
{
    /// <summary>Days of weigh-ins the rate is read from, ending at the newest one.</summary>
    public const int WindowDays = 28;

    /// <summary>Days without a weigh-in after which the gap is a finding.</summary>
    public const int StaleAfterDays = 7;

    /// <summary>Days without a weigh-in after which the rate is no longer recent.</summary>
    public const int RateStaleAfterDays = 14;

    /// <param name="weighIns">In pounds, the unit the plan is in.</param>
    /// <param name="sourceQuiet">The phone or the scale that sends weigh-ins has stopped, which is a finding of its own.</param>
    /// <param name="caloriesRead">The page already sets the calories against the budget (<see cref="CalorieCheck"/>).</param>
    public static IReadOnlyList<Highlight> Findings(
        WeightPlan? plan, IReadOnlyList<DatedValue> weighIns, LocalDate today, bool sourceQuiet = false, bool caloriesRead = false)
    {
        if (plan is null || weighIns.Count == 0) return [];

        var newest = weighIns.MaxBy(w => w.Date)!;
        if (newest.Value <= plan.GoalLb) return [];

        var findings = new List<Highlight>();
        var age = Period.Between(newest.Date, today, PeriodUnits.Days).Days;

        if (age > StaleAfterDays && !sourceQuiet)
        {
            // Two weigh-ins this far apart are the least a rate is read from.
            var first = weighIns.Where(w => w.Date >= plan.StartedOn).Select(w => w.Date).DefaultIfEmpty(today).Min();
            var ready = first.PlusDays(WeightForecast.MinimumSpanDays);
            var next = ready > newest.Date
                ? Text($"The plan began on {plan.StartedOn:ddd yyyy-MM-dd}, and its rate needs a weigh-in on or after {ready:ddd yyyy-MM-dd}.")
                : Text($"The rate of loss needs one at least every {StaleAfterDays} days.");
            findings.Add(new Highlight("weight-stale",
                Text($"No weigh-in for {age} days"),
                Text($"The last was {Kg(newest.Value)} kg on {newest.Date:ddd yyyy-MM-dd}. ") + next,
                Positive: false));
        }

        if (age > RateStaleAfterDays) return findings;

        var recent = weighIns.Where(w => w.Date > newest.Date.PlusDays(-WindowDays)).ToArray();
        if (WeightForecast.Fit(plan, recent) is not { ObservedLbPerWeek: { } rate, ObservedSd: { } sd } state) return findings;

        // Dieters reach 73% of a stated deficit on average, so that share is the bar.
        var bar = plan.LbPerWeek * WeightForecast.RuleShare;
        var evidence = Text($"{state.WeighIns} weigh-ins from {state.FirstWeighIn:yyyy-MM-dd} to {state.LevelOn:yyyy-MM-dd}: {Kg(rate, 2)} ± {Kg(sd, 2)} kg a week lost. The plan, from {plan.StartedOn:yyyy-MM-dd}, is {Kg(plan.LbPerWeek, 2)} kg a week.");

        if (rate + sd < bar)
        {
            var moving = Math.Abs(rate) <= sd
                ? "Weight is flat"
                : rate > 0 ? Text($"Weight is down {Kg(rate)} kg a week") : Text($"Weight is up {Kg(-rate)} kg a week");
            findings.Add(new Highlight("weight-behind",
                Text($"{moving}, against a plan to lose {Kg(plan.LbPerWeek)} kg a week"),
                evidence + (caloriesRead ? "" : " Compare the calories logged in Lose It with its budget."),
                Positive: false));
        }
        else if (rate >= bar)
        {
            findings.Add(new Highlight("weight-on-plan", Text($"Weight is down {Kg(rate)} kg a week"), evidence, Positive: true));
        }

        return findings;
    }

    private static string Kg(double pounds, int decimals = 1) =>
        BodyMass.Kg(pounds).ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static string Text(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
