using aberaTech.Fitness.Domain;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// The day the goal weight is reached at each rate, from the weigh-ins since
/// the plan began. Every number here is invented.
/// </summary>
public sealed class WeightTrajectoryTests
{
    private static readonly LocalDate Began = new(2026, 11, 1);

    /// <summary>A plan to lose 1 kg a week from 1 November to 72 kg.</summary>
    private static readonly WeightPlan Plan = new(Began, Lb(1), Lb(72));

    private static double Lb(double kg) => kg * BodyMass.PoundsPerKg;

    /// <summary>A weigh-in on each of the days after the plan began, on one straight line from 80 kg.</summary>
    private static DatedValue[] Falling(double kgPerWeek, params int[] days) =>
        [.. days.Select(day => new DatedValue(Began.PlusDays(day), Lb(80 - kgPerWeek * day / 7)))];

    private static WeightTrajectoryReading Read(IReadOnlyList<DatedValue> weighIns, LocalDate? today = null) =>
        WeightTrajectory.Read(Plan, weighIns, today ?? weighIns[^1].Date)!;

    [Fact]
    public void Three_rates_each_give_the_day_the_goal_is_reached()
    {
        var weighIns = Falling(1.4, 0, 3, 7, 10, 14);
        var state = WeightForecast.Fit(Plan, weighIns)!;

        var read = Read(weighIns);

        // The line ends at 80 − 1.4 × 2 = 77.2 kg on 15 November, 5.2 kg over the goal.
        Assert.Equal(["Expected", "Plan", "Scale so far"], read.Paths.Select(p => p.Name));
        Assert.Equal(WeightForecast.ReachOn(state, Plan.GoalLb), read.Paths[0].On);
        Assert.Equal(new LocalDate(2026, 12, 22), read.Paths[1].On); // 5.2 ÷ 1.0 × 7 = 36.4 days
        Assert.Equal(new LocalDate(2026, 12, 11), read.Paths[2].On); // 5.2 ÷ 1.4 × 7 = 26 days
        Assert.Equal(Lb(1.4), read.Paths[2].LbPerWeek, precision: 6);

        var kg = BodyMass.Kg(state.RateLbPerWeek).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal($"Trend 77.2 kg, 72 kg about {read.Paths[0].On!.Value.Day} December at {kg} kg a week", read.Reading);
        Assert.Equal(weighIns, read.WeighIns);
    }

    /// <summary>The range is one standard deviation each way on the forecast's own chance of being there.</summary>
    [Fact]
    public void The_expected_date_has_the_range_two_chances_in_three_give()
    {
        var weighIns = Falling(1.4, 0, 3, 7, 10, 14);
        var state = WeightForecast.Fit(Plan, weighIns)!;

        var read = Read(weighIns);
        var expected = read.Paths[0];

        // One in six is passed on the first of these days, and five in six on the second.
        double Chance(LocalDate day) => WeightForecast.ChanceReached(state, Plan.GoalLb, day);
        Assert.True(Chance(expected.Earliest!.Value.PlusDays(-1)) < 0.159 && Chance(expected.Earliest.Value) > 0.158);
        Assert.True(Chance(expected.Latest!.Value.PlusDays(-1)) < 0.842 && Chance(expected.Latest.Value) > 0.841);
        Assert.InRange(expected.On!.Value, expected.Earliest.Value, expected.Latest.Value);
        Assert.Contains(read.Notes, n => n.StartsWith("Two chances in three put it between ", StringComparison.Ordinal));
        Assert.All(read.Paths.Skip(1), p => Assert.Null(p.Earliest));
    }

    [Fact]
    public void Before_day_14_the_trend_weight_starts_the_forecast_and_the_published_rate_carries_it()
    {
        var weighIns = Falling(1.4, 0, 3, 7, 10);

        var state = WeightForecast.Fit(Plan, weighIns)!;
        // 80 − 1.4 × 10 ÷ 7 = 78.0 kg. The mean of the four is 79.0 kg.
        Assert.Equal(78.0, BodyMass.Kg(state.LevelLb), precision: 6);
        Assert.Null(state.ObservedLbPerWeek);
        Assert.Equal(state.PriorLbPerWeek, state.RateLbPerWeek);

        var read = Read(weighIns);
        // 6.0 ÷ (20.1 ÷ 27.6) = 8.2 weeks after 11 November.
        Assert.Equal("Trend 78.0 kg, 72 kg about 8 January at 0.73 kg a week", read.Reading);
        Assert.Equal(["Expected", "Plan"], read.Paths.Select(p => p.Name));
        Assert.Contains("Your own rate counts from a weigh-in on or after 15 November. Until then the expected rate is 73% of your plan, what dieters reach.", read.Notes);
    }

    [Fact]
    public void A_line_through_few_days_is_less_certain_than_their_mean()
    {
        var state = WeightForecast.Fit(Plan, Falling(1.4, 0, 1, 2))!;
        var noise = WeightForecast.WeighInNoise * state.LevelLb;

        // √(1 ÷ 3 + 1² ÷ 2) = 0.91 of one weigh-in's noise, where a mean of three has 0.58.
        Assert.InRange(state.LevelSd / noise, 0.90, 0.93);
    }

    /// <summary>One model answers both pages, so they give one date.</summary>
    [Fact]
    public void The_goal_page_gives_the_same_date()
    {
        var weighIns = Falling(1.4, 0, 3, 7, 10);
        var fit = ModelFit.Fit([], new ModelFit.Priors(35.8));
        var p = new TrajectoryParameters(35.8, null, fit.RatePerMonth.Value, fit.Responsiveness.Value);
        var limits = p.Limits();
        var context = new OutlookContext(
            p, fit, DoseSchedule.Constant(DoseResponse.Allocate(7, limits).Dose), limits, 15, 78,
            new Dictionary<string, Measurement>(),
            new Dictionary<string, IReadOnlyList<DatedValue>> { [SelectionReadiness.Metrics.BodyweightLb] = weighIns },
            weighIns[^1].Date, Plan);
        var line = GateOutlook.Line(
            new Requirement(SelectionReadiness.Metrics.BodyweightLb, "Bodyweight", Comparison.AtMost, Plan.GoalLb, "lb", "test"), 12, context);

        Assert.Contains($"72 kg on about {WeightForecast.Day(Read(weighIns).Paths[0].On!.Value)}", line.Evidence);
    }

    [Fact]
    public void The_arithmetic_shows_every_rate_and_every_date()
    {
        var read = Read(Falling(1.4, 0, 3, 7, 10, 14));

        Assert.Equal(
            ["Plan", "Plan rate dieters reach", "Your rate so far", "Less early water", "Rate from here", "Weight now",
                "72 kg at the expected rate", "72 kg at the plan's rate", "72 kg at the scale's rate"],
            read.Steps.Select(s => s.Label));
        Assert.Equal("(77.2 − 72) ÷ 1.40 = 3.7 weeks after 15 Nov 2026", read.Steps[^1].Expression);
        Assert.Equal("11 Dec 2026", read.Steps[^1].Value);
    }

    [Fact]
    public void Water_in_the_early_loss_is_named_while_it_is_counted()
    {
        const string water = "Part of the loss so far is water, so the scale should slow.";

        Assert.Contains(water, Read(Falling(1.4, 0, 7, 14)).Notes);
        Assert.DoesNotContain(water, Read(Falling(1.4, 0, 7, 10)).Notes);
    }

    [Fact]
    public void At_the_goal_there_is_no_date_left_to_give()
    {
        var read = Read(Falling(4.2, 0, 7, 14));

        Assert.Equal("Trend 71.6 kg, and your goal of 72 kg is reached", read.Reading);
        Assert.Empty(read.Paths);
        Assert.Equal(3, read.WeighIns.Count);
    }

    [Fact]
    public void A_rate_that_is_not_a_loss_gives_no_date()
    {
        // Up 1 kg a week over 29 days outweighs the published rate.
        var read = Read(Falling(-1, 0, 4, 8, 12, 16, 20, 24, 28));

        Assert.Equal("Trend 84.0 kg, not falling, so 72 kg has no date", read.Reading);
        Assert.Null(read.Paths[0].On);
        Assert.Null(read.Paths[0].Latest);
        Assert.NotNull(read.Paths[1].On);
        Assert.Null(read.Paths[2].On);
        Assert.Equal("not reached", read.Steps[^1].Value);
        Assert.DoesNotContain(read.Notes, n => n.StartsWith("Two chances", StringComparison.Ordinal));
    }

    [Fact]
    public void An_old_weigh_in_carries_its_date()
    {
        var weighIns = Falling(1.4, 0, 3, 7, 10);

        Assert.StartsWith("Trend 78.0 kg, ", Read(weighIns, new LocalDate(2026, 11, 18)).Reading);
        Assert.StartsWith("Trend 78.0 kg on 11 November, ", Read(weighIns, new LocalDate(2026, 11, 19)).Reading);
    }

    [Fact]
    public void A_date_a_year_away_carries_its_year()
    {
        var slow = new WeightPlan(Began, Lb(0.2), Lb(72));
        var weighIns = Falling(0, 0);

        var read = WeightTrajectory.Read(slow, weighIns, Began)!;

        // 8.0 ÷ (0.2 × 20.1 ÷ 27.6) = 54.9 weeks.
        Assert.Contains("72 kg about 21 November 2027 at 0.15 kg a week", read.Reading);

        // The near end of the range is under a year away. It carries the year of the far end.
        Assert.True(read.Paths[0].Earliest!.Value < Began.PlusMonths(11));
        Assert.Matches(@"between \d+ \w+ 2027 and \d+ \w+ 20\d\d\.$", read.Notes[0]);
    }

    [Fact]
    public void Without_a_plan_or_a_weigh_in_since_it_began_there_is_no_forecast()
    {
        Assert.Null(WeightTrajectory.Read(null, Falling(1, 0), Began));

        var read = WeightTrajectory.Read(Plan, [new(Began.PlusDays(-3), Lb(80))], Began)!;
        Assert.Equal("No weigh-in since the plan began on 1 November", read.Reading);
        Assert.Equal("The iPhone sends each weigh-in in Lose It. Its last sync is on the Data tab, under Apple Health.", Assert.Single(read.Notes));
        Assert.Empty(read.WeighIns);
        Assert.Empty(read.Paths);
        Assert.Empty(read.Steps);
    }
}
