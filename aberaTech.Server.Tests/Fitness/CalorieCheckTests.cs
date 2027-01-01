using aberaTech.Fitness.Domain;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// Lose It's daily figures read against its budget, the scale, and the DXA
/// scan. Every number here is invented.
/// </summary>
public sealed class CalorieCheckTests
{
    private static readonly LocalDate Today = new(2026, 12, 21); // a Monday
    private static readonly LocalDate Yesterday = Today.PlusDays(-1);

    /// <summary>A plan to lose 1 kg a week from 1 November: 1,100 kcal a day under what Lose It says is burned.</summary>
    private static readonly WeightPlan Plan = new(new LocalDate(2026, 11, 1), BodyMass.PoundsPerKg, 70 * BodyMass.PoundsPerKg);

    /// <summary>80 kg at 25% body fat: 60 kg of fat-free mass.</summary>
    private static readonly FatFreeMass Lean = new(new LocalDate(2026, 11, 1), 60);

    /// <summary>A day that eats exactly the budget: 1,800 eaten, 600 of exercise, a budget of 1,200.</summary>
    private static LoggedDay Day(LocalDate date, double food = 1800, double exercise = 600) => new(date, food, exercise, 1200, 2300);

    /// <summary>The <paramref name="count"/> days that end yesterday.</summary>
    private static LoggedDay[] Days(int count, double food = 1800, double exercise = 600) =>
        Enumerable.Range(0, count).Select(i => Day(Yesterday.PlusDays(-i), food, exercise)).ToArray();

    /// <summary>Eight weigh-ins over 27 days that lose <paramref name="kgPerWeek"/> and end yesterday at 80 kg.</summary>
    private static DatedValue[] WeighIns(double kgPerWeek) =>
        Enumerable.Range(0, 8).Reverse()
            .Select(i => i * 27 / 7)
            .Select(back => new DatedValue(Yesterday.PlusDays(-back), (80 + kgPerWeek * back / 7) * BodyMass.PoundsPerKg))
            .ToArray();

    private static CalorieReading Read(
        IReadOnlyList<LoggedDay> days, IReadOnlyList<DatedValue>? weighIns = null, FatFreeMass? lean = null, MeasuredRestingRate? resting = null, LocalDate? today = null) =>
        CalorieCheck.Read(Plan, days, weighIns ?? [], lean, resting, today ?? Today)!;

    [Theory]
    [InlineData(1800, "1,800 kcal a day eaten, 600 burned in exercise: on the budget of 1,200")]
    [InlineData(1750, "1,750 kcal a day eaten, 600 burned in exercise: 50 under the budget of 1,200")]
    [InlineData(1900, "1,900 kcal a day eaten, 600 burned in exercise: 100 over the budget of 1,200")]
    public void One_line_sets_what_he_eats_against_the_budget(double food, string reading)
    {
        var read = Read(Days(7, food), lean: Lean);

        Assert.Equal(reading, read.Reading);
        Assert.Empty(read.Findings);
        Assert.Contains("Averages of 7 logged days of 7, 2026-12-14 to 2026-12-20.", read.Notes);
    }

    [Fact]
    public void With_no_plan_there_is_no_line() =>
        Assert.Null(CalorieCheck.Read(null, Days(7), [], Lean, null, Today));

    [Fact]
    public void A_plan_with_no_days_says_so()
    {
        var read = Read([]);

        Assert.Equal("No daily figures read from Lose It yet", read.Reading);
        Assert.Empty(read.Findings);
        Assert.Equal("The iPhone sends each finished day's food. The budget comes with the dev box's next read of Lose It, at least once a week.", Assert.Single(read.Notes));
    }

    [Fact]
    public void Food_with_no_budget_ever_read_says_what_is_missing_and_when_it_comes()
    {
        var read = CalorieCheck.Read(Plan, [], [], null, null, Today, foodOnly: true)!;

        Assert.Equal("Food arrives from the iPhone, and no budget has been read from Lose It yet", read.Reading);
        Assert.Equal("The budget comes with the dev box's next read of Lose It, at least once a week.", Assert.Single(read.Notes));
    }

    [Theory]
    [InlineData(150, "plus 150 kcal, what Lose It adds to them on an average day")]
    [InlineData(0, "exercise from the recorded workouts. ")]
    [InlineData(-40, "less 40 kcal, what Lose It takes off them on an average day")]
    public void Estimated_days_are_counted_and_say_what_they_rest_on(double extra, string adds)
    {
        var estimate = new DayEstimate(Yesterday.PlusDays(-2), extra);
        var days = Days(7).Select((d, i) => i < 2 ? d with { Estimate = estimate } : d).ToArray();

        var note = Assert.Single(Read(days).Notes, n => n.Contains("Apple Health", StringComparison.Ordinal));
        Assert.StartsWith("2 of these days are estimates: food from Apple Health, the budget of 2026-12-18, and exercise from the recorded workouts", note);
        Assert.Contains(adds, note);
        Assert.EndsWith("The dev box's next read of Lose It replaces them.", note);
        Assert.DoesNotContain(Read(Days(7)).Notes, n => n.Contains("Apple Health", StringComparison.Ordinal));
    }

    /// <summary>A missing day, an empty day, and a day with breakfast only are not low intakes.</summary>
    [Fact]
    public void A_day_missing_or_logged_in_part_is_left_out_and_counted()
    {
        LoggedDay[] days = [Day(Yesterday), Day(Yesterday.PlusDays(-1), 0, 0), Day(Yesterday.PlusDays(-2), 450), Day(Yesterday.PlusDays(-4)), Day(Yesterday.PlusDays(-5)), Day(Yesterday.PlusDays(-6))];

        var read = Read(days, lean: Lean);

        Assert.StartsWith("1,800 kcal a day eaten", read.Reading);
        Assert.Contains("Averages of 4 logged days of 7, 2026-12-14 to 2026-12-20. Left out: 3 with nothing or under 800 kcal logged.", read.Notes);
        Assert.Empty(read.Findings);
    }

    /// <summary>At exactly the study's floor a day counts.</summary>
    [Theory]
    [InlineData(800, true)]
    [InlineData(799.9, false)]
    public void A_day_counts_from_800_kcal(double food, bool counts) =>
        Assert.Equal(counts, Day(Yesterday, food).Complete);

    /// <summary>A day that is not over, a day before the plan, and a day of a week ago move nothing.</summary>
    [Fact]
    public void Today_and_the_days_before_the_plan_are_never_counted()
    {
        var early = new LocalDate(2026, 11, 4);
        LoggedDay[] days =
        [
            Day(early, 5000), // today
            Day(early.PlusDays(-1)), Day(early.PlusDays(-2)), Day(early.PlusDays(-3)),
            Day(early.PlusDays(-4), 5000), // 31 October, before the plan
        ];

        var read = Read(days, lean: Lean, today: early);

        Assert.StartsWith("1,800 kcal a day eaten", read.Reading);
        Assert.Contains("Averages of 3 logged days of 3, 2026-11-01 to 2026-11-03.", read.Notes);
    }

    [Fact]
    public void Two_logged_days_are_too_few_to_warn_on()
    {
        var read = Read(Days(2, 4000), lean: Lean);

        Assert.Equal("2 full days logged from 2026-12-14 to 2026-12-20, and a reading needs 3", read.Reading);
        Assert.Equal("A full day has 800 kcal of food or more logged.", Assert.Single(read.Notes));
        Assert.Empty(read.Findings);
    }

    [Fact]
    public void One_logged_day_is_a_day_and_not_days() =>
        Assert.Equal("1 full day logged from 2026-12-14 to 2026-12-20, and a reading needs 3", Read(Days(1)).Reading);

    [Fact]
    public void Days_read_over_a_week_ago_raise_no_warning()
    {
        var days = Enumerable.Range(8, 7).Select(i => Day(Today.PlusDays(-i), 4000)).ToArray();

        var read = Read(days, lean: Lean);

        Assert.Equal("Not read since 2026-12-13", read.Reading);
        Assert.Equal("The iPhone sends each finished day's food. Its last sync is on the Data tab, under Apple Health.", Assert.Single(read.Notes));
        Assert.Empty(read.Findings);
    }

    // Check 3: within days, before the scale can show a trend.

    [Fact]
    public void Three_days_over_the_plan_are_a_finding()
    {
        var early = new LocalDate(2026, 11, 4);
        var days = Enumerable.Range(1, 3).Select(i => Day(early.PlusDays(-i), 2300)).ToArray();

        var finding = Assert.Single(Read(days, lean: Lean, today: early).Findings);

        Assert.Equal("calories-over", finding.Kind);
        Assert.Equal("Eating 500 kcal a day over the budget", finding.Headline);
        Assert.Equal("2,300 eaten less 600 of exercise is 1,700, against a budget of 1,200, over 3 logged days from 2026-11-01 to 2026-11-03. That leaves a deficit of 600 kcal a day, and the plan is 1,100.", finding.Evidence);
        Assert.False(finding.Positive);
    }

    /// <summary>3,500 eaten against 2,300 + 600 burned: the finding and the note both say gain.</summary>
    [Fact]
    public void Eating_more_than_is_burned_is_a_surplus_and_a_gain()
    {
        var read = Read(Days(7, 3500), lean: Lean);

        Assert.EndsWith("That leaves a surplus of 600 kcal a day, and the plan is 1,100.", Assert.Single(read.Findings).Evidence);
        Assert.Contains(read.Notes, n => n.StartsWith("The log predicts a gain of 0.5 to 0.6 kg a week. "));
    }

    [Fact]
    public void Eating_well_under_the_budget_is_a_finding_that_names_unlogged_food()
    {
        // 1,400 - 0 = 1,400 against 1,800: 23 kcal per kg of fat-free mass, so not too low to train on.
        var days = Days(7).Select(d => d with { Food = 1400, Exercise = 0, Budget = 1800 }).ToArray();

        var finding = Assert.Single(Read(days, lean: Lean).Findings);

        Assert.Equal("calories-under", finding.Kind);
        Assert.Equal("Eating 400 kcal a day under the budget", finding.Headline);
        Assert.EndsWith("Food that was not logged would look the same.", finding.Evidence);
    }

    /// <summary>The bar is 27% of the planned deficit, 300 of 1,100 kcal: dieters reach 73% of theirs.</summary>
    [Theory]
    [InlineData(2090, false)]
    [InlineData(2110, true)]
    public void A_small_miss_is_not_a_finding(double food, bool found) =>
        Assert.Equal(found, Read(Days(7, food), lean: Lean).Findings.Any(f => f.Kind == "calories-over"));

    /// <summary>Three uneven days of seven say little about the other four. The same mean on seven even days does.</summary>
    [Fact]
    public void Days_that_were_not_logged_widen_the_doubt()
    {
        LoggedDay[] uneven = [Day(Yesterday, 1500), Day(Yesterday.PlusDays(-3), 2200), Day(Yesterday.PlusDays(-6), 2900)];

        Assert.Empty(Read(uneven, lean: Lean).Findings);
        Assert.Contains(Read(Days(7, 2200), lean: Lean).Findings, f => f.Kind == "calories-over");
    }

    // Check 2: enough to train on.

    [Fact]
    public void Too_little_food_for_the_training_is_a_finding_with_its_arithmetic()
    {
        var read = Read(Days(7, 1500), lean: Lean, resting: new(new LocalDate(2026, 11, 2), 1800));
        var finding = Assert.Single(read.Findings);
        Assert.Contains("Food less exercise is 50% of the resting rate of 1,800, measured on 2026-11-02.", read.Notes);
        Assert.Contains(read.Notes, n => n.Contains("(DXA scan 2026-11-01)"));

        Assert.Equal("energy-low", finding.Kind);
        Assert.Equal("Too little food to train on: 15.0 kcal per kg of fat-free mass a day", finding.Headline);
        Assert.Equal(
            "900 kcal after exercise, over 60.0 kg of fat-free mass. "
            + "In 12 trained men endurance power fell at 17.3 (Jurov 2022). "
            + "Eating the whole budget gives 20.0.",
            finding.Evidence);
    }

    [Theory]
    [InlineData(1638, true)] // 17.3
    [InlineData(1644, false)] // 17.4
    public void The_line_is_the_17_3_kcal_per_kg_the_trial_measured(double food, bool found) =>
        Assert.Equal(found, Read(Days(7, food), lean: Lean).Findings.Any(f => f.Kind == "energy-low"));

    /// <summary>Food far under the budget is one problem, so it is said once.</summary>
    [Fact]
    public void Too_little_to_train_on_replaces_under_the_budget() =>
        Assert.Equal(["energy-low"], Read(Days(7, 1300), lean: Lean).Findings.Select(f => f.Kind));

    [Fact]
    public void Enough_food_is_a_note_and_no_scan_says_what_is_missing()
    {
        Assert.Contains(Read(Days(7), lean: Lean).Notes, n => n.StartsWith("Food less exercise is 20.0 kcal per kg of fat-free mass a day (DXA scan 2026-11-01). In 12 trained men endurance power fell at 17"));
        Assert.Contains("Food per kg of fat-free mass needs a DXA scan with a weight, on the Data tab.", Read(Days(7)).Notes);
    }

    // Check 1: is the deficit real?

    [Fact]
    public void A_scale_slower_than_the_logs_names_both_causes()
    {
        var finding = Assert.Single(Read(Days(40), WeighIns(0.4), Lean).Findings);

        Assert.Equal("deficit-gap", finding.Kind);
        Assert.Equal("The scale shows less loss than the food log predicts", finding.Headline);
        Assert.StartsWith("The log predicts 1.0 to 1.2 kg a week from 2026-11-23 to 2026-12-20. The scale shows 0.4 ± 0.1.", finding.Evidence);
        Assert.EndsWith("Either food is not logged, or you burn less than Lose It estimates.", finding.Evidence);
    }

    [Fact]
    public void A_scale_faster_than_the_logs_is_named_too()
    {
        var finding = Assert.Single(Read(Days(40), WeighIns(2.0), Lean).Findings);

        Assert.Equal("The scale shows more loss than the food log predicts", finding.Headline);
        Assert.EndsWith("Either you burn more than Lose It estimates, or part of the loss is water.", finding.Evidence);
    }

    [Fact]
    public void A_scale_that_agrees_is_a_note()
    {
        var read = Read(Days(40), WeighIns(1.1), Lean);

        Assert.Empty(read.Findings);
        Assert.Contains("The scale agrees with the log: 1.1 ± 0.1 kg a week lost, and the log predicts 1.0 to 1.2.", read.Notes);
    }

    /// <summary>A scale outside the log's range but inside its own error neither agrees nor is a finding.</summary>
    [Theory]
    [InlineData(0.9, "less")]
    [InlineData(1.35, "more")]
    public void A_scale_within_its_error_of_the_log_does_not_read_as_agreeing(double rate, string side)
    {
        var read = Read(Days(40), WeighIns(rate), Lean);

        Assert.Empty(read.Findings);
        Assert.DoesNotContain(read.Notes, n => n.Contains("agrees"));
        Assert.Contains(read.Notes, n => n.StartsWith($"The scale shows {side} loss than the log predicts, within the scale's error: ")
            && n.EndsWith("against 1.0 to 1.2 from 2026-11-23 to 2026-12-20. More weigh-ins narrow it."));
    }

    [Fact]
    public void Too_few_weigh_ins_say_when_the_scale_can_answer()
    {
        DatedValue[] weighIns = [new(new LocalDate(2026, 12, 10), 178), new(new LocalDate(2026, 12, 15), 177)];

        var read = Read(Days(40), weighIns, Lean);

        Assert.Empty(read.Findings);
        Assert.Contains(read.Notes, n => n.StartsWith("The log predicts a loss of ")
            && n.EndsWith("The scale cannot check it yet: 2 weigh-ins since the plan began, over 5 days. It needs one on or after 2026-12-24."));
        Assert.Contains(Read(Days(40), [], Lean).Notes, n => n.EndsWith("The scale cannot check it yet: no weigh-in since the plan began."));
    }

    /// <summary>One weigh-in before the plan, one five weeks old, and one of two days ago: the check has one to read.</summary>
    [Fact]
    public void A_weigh_in_before_the_plan_or_the_window_is_not_counted()
    {
        DatedValue[] weighIns = [new(new LocalDate(2026, 10, 20), 185), new(new LocalDate(2026, 11, 14), 181), new(new LocalDate(2026, 12, 19), 177)];

        Assert.Contains(Read(Days(40), weighIns, Lean).Notes, n =>
            n.EndsWith("The scale cannot check it yet: 1 weigh-in in the last 28 days. It needs one on or after 2027-01-02."));
        Assert.Contains(Read(Days(40), weighIns[..1], Lean).Notes, n => n.EndsWith("The scale cannot check it yet: no weigh-in since the plan began."));
    }

    /// <summary>A line through old weigh-ins says nothing about this week.</summary>
    [Fact]
    public void Old_weigh_ins_do_not_check_the_log()
    {
        var old = WeighIns(0.2).Select(w => w with { Date = w.Date.PlusDays(-15) }).ToArray();

        var read = Read(Days(49), old, Lean);

        Assert.Empty(read.Findings);
        Assert.Contains(read.Notes, n => n.EndsWith("The scale cannot check it: the last weigh-in was on 2026-12-05."));
    }

    [Fact]
    public void Weeks_with_most_days_unlogged_do_not_check_the_scale()
    {
        var read = Read(Days(10), WeighIns(0.2), Lean);

        Assert.DoesNotContain(read.Findings, f => f.Kind == "deficit-gap");
        Assert.Contains(read.Notes, n => n.EndsWith("The scale cannot check it: food is logged on 9 of the 27 days between the weigh-ins."));
    }

    // The arithmetic and the limits.

    [Fact]
    public void The_arithmetic_and_the_limits_are_shown()
    {
        var read = Read(Days(40), WeighIns(1.1), Lean, new(new LocalDate(2026, 11, 2), 1800));

        Assert.Contains("Exercise calories are estimates. Food that is not logged makes the deficit look bigger than it is. A day logged in part, but over 800 kcal, counts as full.", read.Notes);
        Assert.Contains(read.Steps, s => s.Expression == "1,800 − 600" && s.Value == "1,200 kcal a day");
        Assert.Contains(read.Steps, s => s.Expression == "1,200 ÷ 60.0" && s.Value == "20.0 kcal per kg a day" && s.CitationId == Citations.JurovEnergy.Id);
        Assert.Contains(read.Steps, s => s.Expression == "2,300 + 600 − 1,800" && s.Value == "1,100 kcal a day");
        Assert.Contains(read.Steps, s => s.Expression == "1,200 ÷ 1,800" && s.Value == "67%");
        // 1,100 × 27% is 297, so the share carries the decimal that gives 299.
        Assert.Contains(read.Steps, s => s.Expression == "1,100 × 27.2%" && s.Value == "299 kcal a day");
        Assert.All(read.Steps, s => Assert.True(s.CitationId is null || Citations.All.Any(c => c.Id == s.CitationId)));
    }

    [Fact]
    public void Every_paper_the_check_uses_is_in_the_sources()
    {
        Assert.Contains(Citations.JurovEnergy, Citations.All);
        Assert.Contains(Citations.TurnerMcGrievyLogging, Citations.All);
    }
}
