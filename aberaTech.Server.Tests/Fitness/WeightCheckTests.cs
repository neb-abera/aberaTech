using aberaTech.Fitness.Domain;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// A plan to lose weight is read against the weigh-ins since it began.
/// </summary>
public sealed class WeightCheckTests
{
    private static readonly LocalDate Newest = new(2026, 12, 20); // a Sunday

    /// <summary>A plan to lose 1 kg a week from 1 November, to 70 kg.</summary>
    private static readonly WeightPlan Plan = new(new LocalDate(2026, 11, 1), BodyMass.PoundsPerKg, 70 * BodyMass.PoundsPerKg);

    /// <summary>Eight weigh-ins over 28 days that lose <paramref name="kgPerWeek"/> and end at 80 kg.</summary>
    private static DatedValue[] WeighIns(double kgPerWeek, double endKg = 80) =>
        Enumerable.Range(0, 8).Reverse()
            .Select(i => i * 27 / 7)
            .Select(back => new DatedValue(Newest.PlusDays(-back), (endKg + kgPerWeek * back / 7) * BodyMass.PoundsPerKg))
            .ToArray();

    [Fact]
    public void A_flat_month_on_a_plan_to_lose_is_a_finding_with_its_arithmetic()
    {
        var finding = Assert.Single(WeightCheck.Findings(Plan, WeighIns(0), Newest));

        Assert.Equal("weight-behind", finding.Kind);
        Assert.False(finding.Positive);
        Assert.Equal("Weight is flat, against a plan to lose 1.0 kg a week", finding.Headline);
        Assert.Contains("8 weigh-ins from 2026-11-23 to 2026-12-20", finding.Evidence);
        Assert.Contains("The plan, from 2026-11-01, is 1.00 kg a week.", finding.Evidence);
    }

    [Theory]
    [InlineData(0.4, "weight-behind", "Weight is down 0.4 kg a week, against a plan to lose 1.0 kg a week")]
    [InlineData(-0.5, "weight-behind", "Weight is up 0.5 kg a week, against a plan to lose 1.0 kg a week")]
    [InlineData(1.0, "weight-on-plan", "Weight is down 1.0 kg a week")]
    [InlineData(0.8, "weight-on-plan", "Weight is down 0.8 kg a week")]
    public void The_rate_is_read_against_what_dieters_reach(double kgPerWeek, string kind, string headline)
    {
        var finding = Assert.Single(WeightCheck.Findings(Plan, WeighIns(kgPerWeek), Newest));

        Assert.Equal(kind, finding.Kind);
        Assert.Equal(headline, finding.Headline);
        Assert.Equal(kind == "weight-on-plan", finding.Positive);
    }

    /// <summary>With the calories check on the page, the reader is not sent to compare them by hand.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void The_advice_to_compare_calories_stops_once_the_page_does_it(bool caloriesRead, bool said)
    {
        var finding = Assert.Single(WeightCheck.Findings(Plan, WeighIns(0), Newest, caloriesRead: caloriesRead));
        Assert.Equal(said, finding.Evidence.Contains("Compare the calories logged in Lose It"));
    }

    /// <summary>Within one standard deviation of the bar the weigh-ins cannot tell, so nothing is said.</summary>
    [Fact]
    public void A_rate_too_close_to_call_stays_quiet() =>
        Assert.Empty(WeightCheck.Findings(Plan, WeighIns(0.68), Newest));

    [Fact]
    public void Weigh_ins_from_before_the_plan_move_nothing()
    {
        // Ten kilograms heavier before the plan would read as a fast loss.
        var before = new DatedValue(Plan.StartedOn.PlusDays(-1), 90 * BodyMass.PoundsPerKg);
        var late = Plan with { StartedOn = Newest.PlusDays(-27) };

        Assert.Equal("weight-behind", Assert.Single(WeightCheck.Findings(Plan, [before, .. WeighIns(0)], Newest)).Kind);
        Assert.Equal("weight-behind", Assert.Single(WeightCheck.Findings(
            late, [new DatedValue(late.StartedOn.PlusDays(-1), 90 * BodyMass.PoundsPerKg), .. WeighIns(0)], Newest)).Kind);
    }

    [Fact]
    public void Eight_days_without_a_weigh_in_is_a_finding_and_seven_is_not()
    {
        Assert.DoesNotContain(WeightCheck.Findings(Plan, WeighIns(0), Newest.PlusDays(7)), f => f.Kind == "weight-stale");

        var findings = WeightCheck.Findings(Plan, WeighIns(0), Newest.PlusDays(8));
        var stale = Assert.Single(findings, f => f.Kind == "weight-stale");
        Assert.Equal("No weigh-in for 8 days", stale.Headline);
        Assert.Contains("80.0 kg on Sun 2026-12-20", stale.Evidence);
        Assert.Contains(findings, f => f.Kind == "weight-behind");
    }

    /// <summary>A rate needs weigh-ins 14 days apart, so a young plan names the first day that can give one.</summary>
    [Fact]
    public void A_plan_under_two_weeks_old_says_when_its_rate_can_be_read()
    {
        var young = Plan with { StartedOn = new LocalDate(2026, 12, 15) };

        var stale = Assert.Single(WeightCheck.Findings(young, WeighIns(0), Newest.PlusDays(8)));

        Assert.Equal("weight-stale", stale.Kind);
        Assert.Contains("The plan began on Tue 2026-12-15", stale.Evidence);
        // The first weigh-in of this plan is on 17 December.
        Assert.Contains("a weigh-in on or after Thu 2026-12-31", stale.Evidence);
        Assert.DoesNotContain("2026-12-31", Assert.Single(
            WeightCheck.Findings(Plan, WeighIns(0), Newest.PlusDays(8)), f => f.Kind == "weight-stale").Evidence);
    }

    [Fact]
    public void After_two_weeks_the_rate_is_old_news_and_only_the_gap_is_left() =>
        Assert.Equal("weight-stale", Assert.Single(WeightCheck.Findings(Plan, WeighIns(0), Newest.PlusDays(15))).Kind);

    [Fact]
    public void A_phone_that_stopped_is_its_own_finding_so_the_gap_is_not_said_twice() =>
        Assert.Empty(WeightCheck.Findings(Plan, WeighIns(0), Newest.PlusDays(15), sourceQuiet: true));

    [Fact]
    public void No_plan_no_weigh_ins_and_a_goal_already_reached_say_nothing()
    {
        Assert.Empty(WeightCheck.Findings(null, WeighIns(0), Newest));
        Assert.Empty(WeightCheck.Findings(Plan, [], Newest));
        Assert.Empty(WeightCheck.Findings(Plan, WeighIns(0, endKg: 68), Newest.PlusDays(30)));
    }
}
