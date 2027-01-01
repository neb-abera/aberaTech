using aberaTech.Fitness.Domain;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// Bodyweight and body fat from the stated plan and the weigh-ins since it
/// began, on one invented cut.
/// </summary>
public sealed class WeightForecastTests
{
    private static readonly LocalDate Today = new(2026, 11, 26);
    private static readonly LocalDate Due = new(2027, 12, 31);

    // The plan: 1.5 lb a week from 2 November to 180 lb.
    private static readonly WeightPlan Plan = new(new LocalDate(2026, 11, 2), 1.5, 180);

    /// <summary>A year of weigh-ins from before the cut, and the four since it began.</summary>
    private static readonly IReadOnlyList<DatedValue> WeighIns =
    [
        new(new(2025, 12, 20), 186.4), new(new(2026, 4, 17), 190.5), new(new(2026, 4, 19), 192.0), new(new(2026, 8, 28), 190.0),
        new(new(2026, 11, 2), 188.0), new(new(2026, 11, 3), 191.0), new(new(2026, 11, 21), 186.4), new(new(2026, 11, 23), 185.8),
    ];

    private static OutlookContext Context(WeightPlan? plan, IReadOnlyList<DatedValue>? weighIns = null, double? fat = 20)
    {
        var fit = ModelFit.Fit([], new ModelFit.Priors(36.8));
        var p = new TrajectoryParameters(36.8, null, fit.RatePerMonth.Value, fit.Responsiveness.Value);
        var limits = p.Limits();
        var histories = new Dictionary<string, IReadOnlyList<DatedValue>>
        {
            [SelectionReadiness.Metrics.BodyweightLb] = weighIns ?? WeighIns
        };
        if (fat is { } percent) histories[SelectionReadiness.Metrics.BodyFat] = [new(new(2026, 8, 28), percent)];

        return new OutlookContext(
            p, fit, DoseSchedule.Constant(DoseResponse.Allocate(7, limits).Dose), limits, 15, 86.0,
            new Dictionary<string, Measurement>(), histories, Today, plan);
    }

    private static Requirement Weight => new(
        SelectionReadiness.Metrics.BodyweightLb, "Bodyweight", Comparison.AtMost, 180, "lb", "test");

    private static Requirement Fat => new(
        SelectionReadiness.Metrics.BodyFat, "Body fat %", Comparison.AtMost, 10, "%", "test");

    private static double Months(LocalDate to) => Period.Between(Today, to, PeriodUnits.Days).Days / 30.4375;

    [Fact]
    public void Weigh_ins_from_before_the_plan_move_nothing()
    {
        var state = WeightForecast.Fit(Plan, WeighIns)!;
        var sinceOnly = WeightForecast.Fit(Plan, WeighIns.Where(w => w.Date >= Plan.StartedOn).ToArray())!;

        Assert.Equal(sinceOnly, state);
        Assert.Equal(4, state.WeighIns);
        Assert.Equal(new LocalDate(2026, 11, 2), state.FirstWeighIn);
    }

    [Fact]
    public void The_rate_combines_the_plan_and_the_weigh_ins_with_early_water_taken_off()
    {
        var state = WeightForecast.Fit(Plan, WeighIns)!;

        // The plan at the 73% dieters reach: 1.5 × 20.1 ÷ 27.6 = 1.09 ± 0.61.
        Assert.Equal(1.5 * 20.1 / 27.6, state.PriorLbPerWeek, precision: 9);
        Assert.Equal(1.5 * 11.3 / 27.6, state.PriorSd, precision: 9);

        // Least squares through the four weigh-ins: 1.20 lb a week.
        Assert.Equal(1.196, state.ObservedLbPerWeek!.Value, precision: 2);

        // All 21 days sit in the first 28, so the whole early-water ratio applies.
        Assert.Equal(4858.0 / 6569.0, state.Discount, precision: 9);

        // Between the two, nearer the measured one: about 0.92 lb a week.
        Assert.InRange(state.RateLbPerWeek, 0.89, 0.95);
        Assert.InRange(state.RateSd, 0.20, 0.29);

        // The level is the fitted line at the last weigh-in, not the last reading alone.
        Assert.InRange(state.LevelLb, 185.8, 186.2);
        Assert.Equal(new LocalDate(2026, 11, 23), state.LevelOn);
    }

    [Fact]
    public void The_goal_is_reached_in_early_January_and_held_to_the_due_date()
    {
        var line = GateOutlook.Line(Weight, Months(Due), Context(Plan));

        Assert.Equal(OutlookMethod.Plan, line.Method);

        // The weight stops at the goal and is held there.
        Assert.Equal(180, line.Projected!.Value, precision: 6);
        Assert.True(line.Probability > 0.99);

        // (186.0 − 180) ÷ 0.92 = 6.5 weeks after 23 November: 8 January.
        var reach = WeightForecast.ReachOn(WeightForecast.Fit(Plan, WeighIns)!, 180)!.Value;
        Assert.InRange(reach, new LocalDate(2027, 1, 2), new LocalDate(2027, 1, 14));
        Assert.InRange(line.ReachMonths!.Value, 1.2, 1.7);

        Assert.Contains("81.6 kg on about", line.Evidence);
        Assert.Contains("Holding the goal is your plan and is not forecast.", line.Evidence);
        Assert.Contains(line.Steps!, s => s.Label == "Less early water");
        Assert.Contains(line.Steps!, s => s.Label == "Reaches 81.6 kg");
    }

    [Fact]
    public void A_date_four_weeks_out_is_unlikely_and_the_page_says_so()
    {
        var line = GateOutlook.Line(Weight, Months(new LocalDate(2026, 12, 21)), Context(Plan));

        // 186.0 − 0.92 × 4.0 weeks = 182.3 lb, about 1.2 lb of spread.
        Assert.InRange(line.Projected!.Value, 181.8, 182.8);
        Assert.InRange(line.Probability!.Value, 0.005, 0.10);
    }

    [Fact]
    public void Without_a_plan_or_a_weigh_in_since_it_began_nothing_is_forecast()
    {
        var none = GateOutlook.Line(Weight, Months(Due), Context(null));
        Assert.Equal(OutlookMethod.None, none.Method);
        Assert.Equal(GateOutlook.NoPlan, none.Evidence);
        Assert.Null(none.Probability);

        var before = WeighIns.Where(w => w.Date < Plan.StartedOn).ToArray();
        var waiting = GateOutlook.Line(Weight, Months(Due), Context(Plan, before));
        Assert.Equal(OutlookMethod.None, waiting.Method);
        Assert.Contains("no weigh-in since the plan began on 2 Nov 2026", waiting.Evidence);
    }

    [Fact]
    public void One_weigh_in_gives_a_level_and_the_plans_rate_alone()
    {
        var state = WeightForecast.Fit(Plan, [new(new(2026, 11, 3), 191.0)])!;

        Assert.Null(state.ObservedLbPerWeek);
        Assert.Equal(state.PriorLbPerWeek, state.RateLbPerWeek);
        Assert.Equal(191.0, state.LevelLb);
    }

    [Fact]
    public void A_later_span_takes_less_off_for_early_water()
    {
        // Weigh-ins from day 0 to day 56: half the span is past the first 28 days.
        IReadOnlyList<DatedValue> eightWeeks =
        [
            new(new(2026, 11, 2), 190), new(new(2026, 11, 30), 186), new(new(2026, 12, 28), 183)
        ];

        var state = WeightForecast.Fit(Plan, eightWeeks)!;

        Assert.Equal(1 - (1 - 4858.0 / 6569.0) * 28 / 56, state.Discount, precision: 9);
    }

    [Fact]
    public void The_body_fat_goal_sets_the_weight_the_cut_reaches()
    {
        // Until 17 Dec 2026 the cut stopped at the plan's weight, 180 lb here,
        // which gives 16.5%, so 10% read as under 1% on any date. The goal now
        // sets the weight: 20% of 190.0 lb is 38.0 lb of fat and 152.0 lb
        // lean. With 83% of each pound lost as fat,
        // (0.83 × 190.0 − 38.0) ÷ (0.83 − 0.10) = 164.0 lb. Keeping all lean
        // mass, 152.0 ÷ 0.90 = 168.9 lb.
        var reading = new BodyFatReading(new LocalDate(2026, 8, 28), 20, 190.0);
        Assert.Equal((0.83 * 190.0 - 38.0) / 0.73, BodyFatForecast.WeightFor(reading, 10), precision: 6);
        Assert.Equal(152.0 / 0.9, BodyFatForecast.WeightFor(reading, 10, leanShare: 0), precision: 6);
        Assert.Equal(10, BodyFatForecast.At(reading, BodyFatForecast.WeightFor(reading, 10)), precision: 6);

        var line = GateOutlook.Line(Fat, Months(Due), Context(Plan));
        Assert.Equal(OutlookMethod.Plan, line.Method);

        var state = WeightForecast.Fit(Plan, WeighIns)!;
        var needed = BodyFatForecast.WeightFor(reading, 10);
        Assert.Equal(WeightForecast.ChanceReached(state, needed, Due), line.Probability!.Value, precision: 9);
        Assert.Equal(BodyFatForecast.At(reading, WeightForecast.At(state, needed, Due)).Projected, line.Projected!.Value, precision: 6);
        Assert.True(line.Probability > 0.5);
        Assert.NotNull(line.ReachMonths);

        Assert.Contains("10% needs about 74.4 kg", line.Evidence);
        Assert.Contains("or 76.6 kg if you keep all 68.9 kg of your lean mass", line.Evidence);
        Assert.Contains("Your bodyweight goal of 81.6 kg gives 16.5%.", line.Evidence);
        Assert.Contains("10% at 81.6 kg needs 73.5 kg of lean mass, 4.5 kg more than today.", line.Evidence);

        // No reading, no forecast.
        var blank = GateOutlook.Line(Fat, Months(Due), Context(Plan, fat: null));
        Assert.Equal(OutlookMethod.None, blank.Method);
    }

    [Fact]
    public void A_stalled_cut_makes_the_body_fat_goal_far_away_and_says_when_the_plan_would_reach_it()
    {
        // Flat weigh-ins: the rate from here falls toward zero, and the
        // evidence gives the plan's date beside it.
        var flat = Enumerable.Range(0, 8)
            .Select(i => new DatedValue(new LocalDate(2026, 11, 2).PlusDays(i * 3), 190.0))
            .Prepend(new DatedValue(new LocalDate(2026, 8, 28), 190.0))
            .ToArray();
        var line = GateOutlook.Line(Fat, Months(Due), Context(Plan, flat, fat: 20));
        var state = WeightForecast.Fit(Plan, flat)!;
        Assert.Contains(Formattable($"At your plan's rate as dieters reach it, {BodyMass.Kg(state.PriorLbPerWeek):0.00} kg a week, it comes on about"), line.Evidence);
        Assert.True(line.Probability < 0.5);
    }

    [Fact]
    public void The_weight_and_body_fat_table_runs_from_now_to_the_goal()
    {
        var table = aberaTech.Fitness.Api.GoalReports.BodyCompositionTable(Context(Plan), 10)!;
        var state = WeightForecast.Fit(Plan, WeighIns)!;

        Assert.Equal(152.0, table.LeanLb);
        Assert.Equal(164.0, table.NeededLb);
        Assert.Equal(168.9, table.NeededLeanHeldLb);
        Assert.Equal(162.0, table.LeanForGoalAtWeightGoalLb);

        // Heaviest first, from today's level down to the weight that gives 10%.
        Assert.Equal("trend now", table.Rows[0].Label);
        Assert.Equal(Math.Round(state.LevelLb, 1), table.Rows[0].WeightLb);
        Assert.Equal(164.0, table.Rows[^1].WeightLb);
        Assert.Equal(10.0, table.Rows[^1].BodyFat);
        Assert.True(table.Rows.Zip(table.Rows.Skip(1)).All(p => p.First.WeightLb > p.Second.WeightLb));

        // Keeping all lean mass, 10% comes at 168.9 lb, and the column is
        // body fat, not lean mass: 100 − 152 ÷ 168.9 × 100 = 10.0%.
        var held = table.Rows.Single(r => r.Label == "10% keeping all lean mass");
        Assert.Equal(10.0, held.BodyFatLeanHeld);
        Assert.Contains(table.Rows, r => r.Label == "bodyweight goal" && r.WeightLb == 180);
    }

    private static string Formattable(FormattableString value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
