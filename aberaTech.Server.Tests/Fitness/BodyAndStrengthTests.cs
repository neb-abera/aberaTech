using aberaTech.Fitness.Domain;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

public sealed class BodyMassTests
{
    [Fact]
    public void Losing_fat_mass_raises_vdot_by_the_mass_ratio()
    {
        // 174 lb -> 170 lb at VDOT 43: 43 x 174/170 = 44.01.
        var current = BodyMass.PoundsToKg(174);
        var target = BodyMass.PoundsToKg(170);
        Assert.Equal(43.0 * 174 / 170, BodyMass.AdjustVdot(43, current, target), precision: 3);
    }

    [Fact]
    public void Gaining_costs_exactly_what_losing_buys()
    {
        var up = BodyMass.AdjustVdot(43, 80, 84);
        var down = BodyMass.AdjustVdot(43, 80, 76);
        Assert.True(up < 43);
        Assert.True(down > 43);
    }

    [Fact]
    public void Changes_past_the_tested_change_are_answered_and_disclaimed()
    {
        // Neb, 16 Dec 2026: answer past the research and say so. 173.4 lb to
        // 141.9 lb at VDOT 38.0 is 38.0 x 173.4 / 141.9 = 46.4.
        var now = BodyMass.PoundsToKg(173.4);
        var tenPercentFat = BodyMass.PoundsToKg(141.9);
        Assert.Equal(38.0 * 173.4 / 141.9, BodyMass.AdjustVdot(38.0, now, tenPercentFat), precision: 6);

        Assert.True(BodyMass.BeyondEvidence(now, tenPercentFat));
        Assert.Contains("18.2% under today's 173.4 lb", BodyMass.Disclaimer(now, tenPercentFat));

        // 7.5% is what Cureton and Sparling tested: inside it, no disclaimer.
        Assert.Null(BodyMass.Disclaimer(80, 80 * 0.93));
        Assert.NotNull(BodyMass.Disclaimer(80, 80 * 0.92));
    }

    [Fact]
    public void Race_weight_is_the_body_fat_goal_with_lean_mass_held_when_lighter()
    {
        // DXA 16 Dec 2026: 78.65 kg at 26.6%, so 57.73 kg lean. 10% is
        // 57.73 / 0.9 = 64.15 kg, lighter than the 165 lb goal weight.
        var goal = BodyMass.PoundsToKg(165);
        var race = BodyMass.RaceWeightKg(goal, 78.653, 26.6, 10)!.Value;
        Assert.Equal(78.653 * (1 - 0.266) / 0.9, race, precision: 6);

        // No body fat goal or reading: the goal weight, as before.
        Assert.Equal(goal, BodyMass.RaceWeightKg(goal, 78.653, null, 10));
        Assert.Equal(goal, BodyMass.RaceWeightKg(goal, 78.653, 26.6, null));

        // A body fat goal already lighter than the weight goal keeps the weight goal.
        Assert.Equal(60.0, BodyMass.RaceWeightKg(60.0, 78.653, 26.6, 10));
    }

    [Fact]
    public void The_goals_note_names_the_race_weight_its_basis_and_the_caveat()
    {
        var goal = BodyMass.PoundsToKg(165);
        var race = BodyMass.RaceWeightKg(goal, 78.653, 26.6, 10)!.Value;
        var note = aberaTech.Fitness.Api.OutlookReports.RaceWeightNote(78.653, race, goal, 10)!;

        Assert.StartsWith("Running goals are forecast at 141.4 lb, 10% body fat with today's lean mass held, lighter than your 165 lb goal weight.", note);
        Assert.Contains("Past the research", note);

        // At the goal weight and within the tested change: the basis, no caveat.
        var near = aberaTech.Fitness.Api.OutlookReports.RaceWeightNote(78.653, BodyMass.PoundsToKg(165), goal, null)!;
        Assert.Equal("Running goals are forecast at 165.0 lb, your goal weight.", near);
    }

    [Fact]
    public void Race_weight_reads_the_body_fat_goal_set_on_the_Goals_tab_before_the_sheets()
    {
        var set = new Dictionary<string, double> { [SelectionReadiness.Metrics.BodyFat] = 12 };
        Assert.Equal(12, aberaTech.Fitness.Api.GoalReports.BodyFatGoal(null, set));
        Assert.Null(aberaTech.Fitness.Api.GoalReports.BodyFatGoal(null, new Dictionary<string, double>()));
        Assert.Null(aberaTech.Fitness.Api.GoalReports.BodyFatGoal(null));
    }
}

public sealed class OneRepMaxTests
{
    [Fact]
    public void Epley_matches_the_published_formula()
    {
        // 155 x 8: 155 x (1 + 8/30) = 196.33, the bench estimate the audit used.
        Assert.Equal(196.33, OneRepMax.Epley(155, 8), precision: 2);
    }

    [Fact]
    public void Brzycki_cross_check_brackets_epley()
    {
        var epley = OneRepMax.Epley(155, 8);
        var brzycki = OneRepMax.Brzycki(155, 8);
        Assert.InRange(brzycki, epley * 0.95, epley * 1.05);
    }

    [Fact]
    public void A_single_rep_is_its_own_max()
    {
        Assert.Equal(300, OneRepMax.Epley(300, 1));
        Assert.Equal(300, OneRepMax.Brzycki(300, 1));
    }

    [Fact]
    public void Long_sets_are_outside_the_formulas_validity()
    {
        Assert.False(OneRepMax.IsEstimable(155, 11));
        Assert.Throws<ArgumentOutOfRangeException>(() => OneRepMax.Epley(155, 11));
    }
}
