using aberaTech.Fitness.Domain;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

public sealed class TrajectoryTests
{
    private static readonly TrajectoryParameters P = new(StartVdot: 37);

    [Fact]
    public void Starts_at_the_anchor()
    {
        Assert.Equal(37, Trajectory.VdotAt(P, effectiveHours: 5.7, months: 0), precision: 6);
    }

    [Fact]
    public void Approaches_but_never_passes_the_ceiling()
    {
        var ceiling = Trajectory.Ceiling(P, 8.55);
        Assert.Equal(DoseResponse.Ceiling(DoseResponse.Allocate(8.55).Dose), ceiling, precision: 6);

        var atTwoYears = Trajectory.VdotAt(P, 8.55, 24);
        var atFiveYears = Trajectory.VdotAt(P, 8.55, 60);
        Assert.True(atTwoYears < atFiveYears);
        Assert.True(atFiveYears < ceiling);
    }

    [Fact]
    public void Committed_dose_matches_the_published_scenario_table()
    {
        // 9.5 h at 90% compliance is the "committed" scenario: ~44.2 at 12
        // months, ~45.2 at 24. These values were computed independently before
        // this class existed; they are the calibration, not its echo.
        var effective = Trajectory.EffectiveHours(9.5, 0.90);
        Assert.InRange(Trajectory.VdotAt(P, effective, 12), 44.7, 45.7);
        Assert.InRange(Trajectory.VdotAt(P, effective, 24), 48.3, 49.3);
    }

    [Fact]
    public void Unreachable_goal_reports_no_date_rather_than_a_wrong_one()
    {
        // An hour and a half a week cannot support VDOT 48, so no date is the
        // honest answer rather than one far enough out to look like arithmetic.
        Assert.True(Trajectory.Ceiling(P, 1.5) < 48);
        Assert.Null(Trajectory.MonthsToReach(P, 1.5, 48));
    }

    [Fact]
    public void Integration_reproduces_the_closed_form_it_replaced()
    {
        // With no trained past the rate is constant, so the differential
        // equation has the exponential solution the old model wrote out by
        // hand. Runge-Kutta must land on it, or the numerics are the model.
        var dose = DoseResponse.Allocate(8.55).Dose;
        var ceiling = Trajectory.Ceiling(P, dose);

        foreach (var months in new[] { 1.0, 6, 12, 24, 60 })
        {
            var closedForm = P.StartVdot
                             + (ceiling - P.StartVdot) * (1 - Math.Exp(-P.RatePerMonth * months));
            Assert.Equal(closedForm, Trajectory.VdotAt(P, dose, months), precision: 8);
        }
    }

    [Fact]
    public void A_plan_that_ramps_arrives_later_than_one_that_teleports()
    {
        // Nobody starts next Monday at nine hours a week from four, and a date
        // computed as though they did is a date that will be missed.
        var target = DoseResponse.Allocate(9).Dose;
        var now = DoseResponse.Allocate(4).Dose;

        var ramped = new DoseSchedule(target, now);
        var immediate = DoseSchedule.Constant(target);

        Assert.True(Trajectory.VdotAt(P, ramped, 6) < Trajectory.VdotAt(P, immediate, 6));

        // And the two converge once the ramp is done and the gap has closed.
        Assert.InRange(ramped.MonthsToFullDose(), 2, 3);
        Assert.Equal(Trajectory.VdotAt(P, immediate, 120), Trajectory.VdotAt(P, ramped, 120), precision: 3);
    }

    [Fact]
    public void The_dose_a_goal_needs_accounts_for_the_ramp_to_it()
    {
        var from = DoseResponse.Allocate(3).Dose;
        var standingStart = Trajectory.HoursToReach(P, targetVdot: 45, months: 12, from: from);
        var alreadyThere = Trajectory.HoursToReach(P, targetVdot: 45, months: 12);

        Assert.NotNull(standingStart);
        Assert.NotNull(alreadyThere);
        Assert.True(standingStart > alreadyThere);
    }

    [Fact]
    public void Reachable_goal_dates_are_consistent_with_the_forward_model()
    {
        var months = Trajectory.MonthsToReach(P, 8.55, 48);
        Assert.NotNull(months);
        Assert.Equal(48, Trajectory.VdotAt(P, 8.55, months!.Value), precision: 6);
    }

    [Fact]
    public void Inverse_dose_roundtrips_through_the_forward_model()
    {
        var hours = Trajectory.HoursToReach(P, targetVdot: 45, months: 12);
        Assert.NotNull(hours);
        Assert.Equal(45, Trajectory.VdotAt(P, hours!.Value, 12), precision: 6);
    }

    [Fact]
    public void Impossible_timelines_are_refused_not_flattered()
    {
        // VDOT 51 in three months would take an absurd dose; the model says so.
        Assert.Null(Trajectory.HoursToReach(P, targetVdot: 51, months: 3));
    }

    [Fact]
    public void Already_met_goals_need_no_dose()
    {
        Assert.Equal(0, Trajectory.HoursToReach(P, targetVdot: 36, months: 6));
        Assert.Equal(0, Trajectory.MonthsToReach(P, 5, targetVdot: 37));
    }

    [Fact]
    public void A_standing_start_still_ramps_somewhere()
    {
        // A percentage increase on an empty log is still nothing, which once
        // made every goal unreachable for an athlete with no imports.
        var schedule = new DoseSchedule(DoseResponse.Allocate(8).Dose, new TrainingDose());

        Assert.True(schedule.At(0).RunningHours > 1);
        Assert.True(schedule.At(12).RunningHours > schedule.At(1).RunningHours);
        Assert.InRange(schedule.MonthsToFullDose(), 4, 6);
        Assert.True(Trajectory.VdotAt(P, schedule, 24) > 44);
    }
}

/// <summary>The ceiling ages with the athlete (Neb, 2026-12-14: use the model for a lifetime goal).</summary>
public sealed class TrajectoryAgeingTests
{
    [Fact]
    public void The_ceiling_holds_through_the_plateau_and_falls_after_it()
    {
        var young = new TrajectoryParameters(40, AgeYears: 30);
        Assert.Equal(1, young.AgeFactor(48), precision: 9);

        var older = new TrajectoryParameters(38, AgeYears: 35);
        Assert.Equal(Math.Pow(1 - Retraining.DeclinePerYear, 10), older.AgeFactor(120), precision: 9);
        Assert.Equal(1, new TrajectoryParameters(38).AgeFactor(120), precision: 9);
    }

    [Fact]
    public void An_ageing_curve_peaks_then_falls_and_no_age_never_falls()
    {
        var schedule = DoseSchedule.Constant(DoseResponse.Allocate(7).Dose);
        var ageing = new TrajectoryParameters(38, AgeYears: 35);
        var (peak, at) = Trajectory.Peak(ageing, schedule);
        Assert.InRange(at, 1, 599);
        Assert.True(Trajectory.VdotAt(ageing, schedule, 600) < peak);

        var ageless = new TrajectoryParameters(38);
        Assert.True(Trajectory.Peak(ageless, schedule).Vdot >= peak);
    }

    [Fact]
    public void A_goal_reached_before_the_decline_is_reached_once_on_the_way_up()
    {
        var schedule = DoseSchedule.Constant(DoseResponse.Allocate(7).Dose);
        var p = new TrajectoryParameters(38, AgeYears: 35);
        var (peak, at) = Trajectory.Peak(p, schedule);
        var reach = Trajectory.MonthsToReach(p, schedule, (38 + peak) / 2);
        Assert.NotNull(reach);
        Assert.InRange(reach!.Value, 0, at);
        Assert.Null(Trajectory.MonthsToReach(p, schedule, peak + 0.5));
    }
}

/// <summary>Each factor switch reaches the model (Neb, 2026-12-14: let me choose whether ageing applies).</summary>
public sealed class ModelFactorSwitchTests
{
    private static aberaTech.Fitness.Data.AthleteSettings Row(params string[] off) => new()
    {
        Id = 1, BirthYear = 1990, PastPeakDistanceMeters = 3218.688, PastPeakSeconds = 790, PastPeakYear = 2017,
        DisabledFactors = [.. off]
    };

    [Fact]
    public void Ageing_off_leaves_no_age_for_the_trajectory_and_no_discount_on_a_past_peak()
    {
        Assert.Equal(36, aberaTech.Fitness.Api.FitnessReports.AgeOf(Row(), 2026));
        Assert.Null(aberaTech.Fitness.Api.FitnessReports.AgeOf(Row(ModelFactors.Ageing), 2026));
        var aged = aberaTech.Fitness.Api.FitnessReports.ReclaimVdotFrom(Row(), 2040)!.Value;
        var ageless = aberaTech.Fitness.Api.FitnessReports.ReclaimVdotFrom(Row(ModelFactors.Ageing), 2040)!.Value;
        Assert.True(ageless > aged);
    }

    [Fact]
    public void Past_peak_off_drops_the_reclaim_and_trainability_off_narrows_the_prior()
    {
        Assert.Null(aberaTech.Fitness.Api.FitnessReports.ReclaimVdotFrom(Row(ModelFactors.PastPeak), 2026));
        Assert.Equal(ModelFit.ResponsivenessPriorSd, ModelFit.ResponsivenessSdFor([]));
        Assert.Equal(ModelFit.AverageResponderSd, ModelFit.ResponsivenessSdFor([ModelFactors.Trainability]));
        Assert.True(ModelFit.ResponsivenessPriorSd > ModelFit.AverageResponderSd);
    }

    [Fact]
    public void Spikes_take_2_4_percent_off_a_track_time_and_nothing_when_off()
    {
        Assert.Equal(570 * 0.976, ModelFactors.InSpikes(570, []), precision: 9);
        Assert.Equal(570, ModelFactors.InSpikes(570, [ModelFactors.TrackSpikes]), precision: 9);
    }

    [Fact]
    public void Racing_lighter_raises_the_ceiling_and_not_only_the_start()
    {
        var schedule = DoseSchedule.Constant(DoseResponse.Allocate(12).Dose);
        var now = new TrajectoryParameters(38);
        var lighter = now with { MassFactor = 80.0 / 71.7 };
        var far = Trajectory.VdotAt(now, schedule, 120);
        Assert.Equal(far * 80.0 / 71.7, Trajectory.VdotAt(lighter, schedule, 120), precision: 1);
    }

    [Fact]
    public void A_goal_only_racing_lighter_reaches_still_has_a_date()
    {
        // 2026-12-22: at 13 h/week and race weight the lifetime 3200 m peaked
        // at VDOT 68.9, above the 67.5 it needs, and the page said it never
        // got there. The shortcut read the ceiling at today's weight.
        var schedule = DoseSchedule.Constant(DoseResponse.Allocate(12).Dose);
        var now = new TrajectoryParameters(38);
        var lighter = now with { MassFactor = 169.4 / 150 };
        var atToday = Trajectory.Ceiling(now, schedule.Target);
        var target = atToday + 1;

        Assert.Null(Trajectory.MonthsToReach(now, schedule, target));
        var months = Trajectory.MonthsToReach(lighter, schedule, target);
        Assert.NotNull(months);
        Assert.Equal(target, Trajectory.VdotAt(lighter, schedule, months!.Value), precision: 2);
    }

    [Fact]
    public void The_hours_to_reach_a_goal_count_the_lifting_the_forecast_counts()
    {
        // 2026-12-22: the lifetime 3200 m reached its goal at 13 h/week with
        // 2.3 h of lifting, and the same line said 13.6 h was needed. The
        // hours were solved for a week with no lifting.
        var p = new TrajectoryParameters(38, MassFactor: 169.4 / 150);
        var target = 60.0;
        var hours = Trajectory.HoursToReach(p, target, 60, alongside: new TrainingDose(StrengthHours: 2.3));
        Assert.NotNull(hours);
        var week = DoseResponse.Allocate(hours!.Value, p.Limits()).Dose with { StrengthHours = 2.3 };
        Assert.Equal(target, Trajectory.VdotAt(p, DoseSchedule.Constant(week), 60), precision: 2);
        Assert.NotEqual(Trajectory.HoursToReach(p, target, 60)!.Value, hours.Value, precision: 2);
    }

    [Theory]
    [InlineData(3200, "3200 m")]
    [InlineData(1609.344, "1-mile")]
    [InlineData(2 * 1609.344, "2-mile")]
    [InlineData(5000, "5 km")]
    [InlineData(21097.5, "21.1 km")]
    [InlineData(800, "800 m")]
    public void Distances_read_in_the_units_a_runner_names_them(double meters, string text)
    {
        Assert.Equal(text, Format.Distance(meters));
    }
}
