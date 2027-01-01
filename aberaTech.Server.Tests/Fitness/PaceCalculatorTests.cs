using aberaTech.Fitness.Domain;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// The pace calculator against values worked by hand from the same published
/// equations: race equivalents from one race, and interval targets with
/// Daniels' rest and session rules.
/// </summary>
public sealed class PaceCalculatorTests
{
    private const double Marathon = 42195;
    private const double TwoFifty = 170 * 60;

    [Fact]
    public void The_inverse_reaches_a_400_m_time()
    {
        // 400 m at VDOT 57 takes about 70 s. The search once started at 4 minutes.
        var minutes = Vdot.MinutesFor(400, 57.26);

        Assert.InRange(minutes * 60, 69, 71);
        Assert.InRange(Vdot.FromRace(400, minutes), 57.25, 57.27);
    }

    [Fact]
    public void A_2_50_marathon_gives_its_equivalents()
    {
        var result = PaceCalculator.FromRace(Marathon, TwoFifty);

        Assert.InRange(result.Vdot, 57.2, 57.3);
        Assert.InRange(Race(result, "Half marathon").DanielsSeconds, 4880, 4884); // 1:21:22
        Assert.InRange(Race(result, "5 km").DanielsSeconds, 1063, 1067); // 17:45
        Assert.InRange(Race(result, "2 mile").DanielsSeconds, 662, 666); // 11:04
        Assert.InRange(Race(result, "Marathon").DanielsSeconds, TwoFifty - 1, TwoFifty + 1);
    }

    [Fact]
    public void Riegel_scales_the_entered_race_by_distance_to_the_1_06()
    {
        var result = PaceCalculator.FromRace(Marathon, TwoFifty);

        var expected = TwoFifty * Math.Pow(21097.5 / Marathon, 1.06);
        Assert.Equal(expected, Race(result, "Half marathon").RiegelSeconds!.Value, 3);
    }

    [Fact]
    public void Distances_under_1500_m_are_marked_as_outside_the_model()
    {
        var result = PaceCalculator.FromRace(Marathon, TwoFifty);

        Assert.True(Race(result, "400 m").Extrapolated);
        Assert.True(Race(result, "800 m").Extrapolated);
        Assert.True(Race(result, "1 km").Extrapolated);
        Assert.True(Race(result, "1,200 m").Extrapolated);
        Assert.False(Race(result, "1,500 m").Extrapolated);
        Assert.False(Race(result, "1,600 m").Extrapolated);
        Assert.False(Race(result, "2 km").Extrapolated);
        Assert.False(Race(result, "5 km").Extrapolated);
    }

    [Fact]
    public void The_1500_m_and_the_3200_m_sit_in_the_list_in_distance_order()
    {
        var meters = PaceCalculator.Distances.Select(d => d.Meters).ToArray();
        var labels = PaceCalculator.Distances.Select(d => d.Label).ToArray();

        Assert.Equal(meters.Order(), meters);
        Assert.Equal(1500, meters[Array.IndexOf(labels, "1,500 m")]);
        Assert.Equal(3200, meters[Array.IndexOf(labels, "3,200 m")]);
        Assert.Equal("1,200 m", labels[Array.IndexOf(labels, "1,500 m") - 1]);
        Assert.Equal("2 mile", labels[Array.IndexOf(labels, "3,200 m") + 1]);
    }

    [Fact]
    public void A_bare_vdot_has_no_race_for_riegel_to_scale()
    {
        var result = PaceCalculator.FromVdot(57.26);

        Assert.All(result.Races, race => Assert.Null(race.RiegelSeconds));
        Assert.InRange(Race(result, "5 km").DanielsSeconds, 1063, 1067);
    }

    [Fact]
    public void Eight_400s_fit_both_paces_and_repetition_is_the_faster()
    {
        var result = PaceCalculator.Intervals(57.26, 400, 8, null);
        var interval = Option(result, "I");
        var repetition = Option(result, "R");

        Assert.True(interval.Fits);
        Assert.True(repetition.Fits);
        // Interval is 95% to 100% of VDOT: 400 m in about 1:23 to 1:26.
        Assert.InRange(interval.FastRepSeconds, 81, 84);
        Assert.InRange(interval.SlowRepSeconds, 84, 88);
        // Repetition is 105% to 110%: 400 m in about 1:16 to 1:19.
        Assert.InRange(repetition.FastRepSeconds, 75, 78);
        Assert.InRange(repetition.SlowRepSeconds, 78, 81);
    }

    [Fact]
    public void Interval_rest_is_the_work_bout_or_slightly_less()
    {
        var interval = Option(PaceCalculator.Intervals(57.26, 800, 5, null), "I");

        // Daniels' example is 3 minutes on, 2 minutes off: two thirds to all of the bout.
        Assert.Equal(interval.FastRepSeconds * 2 / 3, interval.RestLowSeconds!.Value, 6);
        Assert.Equal(interval.SlowRepSeconds, interval.RestHighSeconds!.Value, 6);
    }

    [Fact]
    public void Repetition_rest_has_no_number()
    {
        var repetition = Option(PaceCalculator.Intervals(57.26, 400, 8, null), "R");

        Assert.Null(repetition.RestLowSeconds);
        Assert.Null(repetition.RestHighSeconds);
        Assert.Contains("fully recovered", repetition.Rest);
    }

    [Fact]
    public void An_800_is_too_long_for_repetition_pace()
    {
        var result = PaceCalculator.Intervals(57.26, 800, 5, null);

        Assert.True(Option(result, "I").Fits);
        Assert.False(Option(result, "R").Fits);
        Assert.Contains("2 minutes", Option(result, "R").WhyNot);
    }

    [Fact]
    public void A_rep_over_5_minutes_fits_neither_pace()
    {
        var result = PaceCalculator.Intervals(41, 3000, 3, null);

        Assert.False(Option(result, "I").Fits);
        Assert.Contains("5 minutes", Option(result, "I").WhyNot);
        Assert.False(Option(result, "R").Fits);
    }

    [Fact]
    public void A_rep_under_1_minute_is_too_short_for_interval_pace()
    {
        var result = PaceCalculator.Intervals(57.26, 200, 10, null);

        Assert.False(Option(result, "I").Fits);
        Assert.Contains("1 minute", Option(result, "I").WhyNot);
        Assert.True(Option(result, "R").Fits);
    }

    [Fact]
    public void The_session_cap_is_the_lesser_of_the_weekly_share_and_the_fixed_limit()
    {
        const double fortyMiles = 40 * Vdot.MileMeters;

        var capped = PaceCalculator.Intervals(57.26, 800, 8, fortyMiles);
        var interval = Option(capped, "I");
        Assert.Equal(0.08 * fortyMiles, interval.CapMeters, 3); // 5.15 km, under 10 km
        Assert.False(interval.WithinCap); // 6.4 km asked
        Assert.Equal(6, interval.MaxReps);

        var repetition = Option(PaceCalculator.Intervals(57.26, 400, 8, fortyMiles), "R");
        Assert.Equal(0.05 * fortyMiles, repetition.CapMeters, 3); // 3.22 km, under 5 miles
        Assert.True(repetition.WithinCap); // 3.2 km asked
        Assert.Equal(8, repetition.MaxReps);

        // With no weekly distance only the fixed limits apply.
        var open = PaceCalculator.Intervals(57.26, 400, 8, null);
        Assert.Equal(10_000, Option(open, "I").CapMeters, 3);
        Assert.Equal(5 * Vdot.MileMeters, Option(open, "R").CapMeters, 3);

        // A high weekly distance leaves the fixed limit as the lesser.
        var high = PaceCalculator.Intervals(57.26, 400, 8, 200_000);
        Assert.Equal(10_000, Option(high, "I").CapMeters, 3);
    }

    [Fact]
    public void Every_cited_step_names_a_registered_source()
    {
        var steps = PaceCalculator.FromRace(Marathon, TwoFifty).Steps
            .Concat(PaceCalculator.Intervals(57.26, 400, 8, 64_000).Steps)
            .ToArray();

        Assert.NotEmpty(steps);
        Assert.All(
            steps.Where(s => s.CitationId is not null),
            step => Assert.Contains(Citations.All, c => c.Id == step.CitationId));
        Assert.Contains(steps, s => s.CitationId == Citations.DanielsVdot.Id);
        Assert.Contains(steps, s => s.CitationId == Citations.Riegel.Id);
        Assert.Contains(steps, s => s.CitationId == Citations.DanielsIntensities.Id);
    }

    [Fact]
    public void The_vdot_steps_can_be_reworked_by_hand()
    {
        var steps = PaceCalculator.FromRace(5000, 17 * 60 + 45).Steps;

        // 5000 m in 17.75 min is 281.7 m/min.
        Assert.Contains(steps, s => s.Label == "Speed" && s.Value == "281.7 m/min");
        Assert.Contains(steps, s => s.Label == "VDOT" && s.Value == "57.2");
    }

    private static RaceEquivalent Race(RaceEquivalents result, string label) =>
        result.Races.Single(r => r.Label == label);

    private static IntervalOption Option(IntervalTargets result, string zone) =>
        result.Options.Single(o => o.Zone == zone);
}
