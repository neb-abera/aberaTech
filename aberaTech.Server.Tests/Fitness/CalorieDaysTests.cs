using aberaTech.Fitness.Domain;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// Days whose food came from the iPhone and whose budget and exercise Lose
/// It's export has not been read for. Every number here is invented.
/// </summary>
public sealed class CalorieDaysTests
{
    private static LocalDate On(int day) => new(2026, 12, day);

    private static StoredDay Whole(int day, double exercise, double budget = 1200, double eer = 2300) => new(On(day), 1800, exercise, budget, eer);

    private static StoredDay FoodOnly(int day, double food = 1700) => new(On(day), food, null, null, null);

    private static Dictionary<LocalDate, double> Workouts(params (int Day, double Kcal)[] days) => days.ToDictionary(d => On(d.Day), d => d.Kcal);

    [Fact]
    public void A_day_read_from_the_export_stays_as_it_was()
    {
        var day = Assert.Single(CalorieDays.Fill([Whole(1, 640)], Workouts((1, 500))));
        Assert.Equal(new LoggedDay(On(1), 1800, 640, 1200, 2300), day);
    }

    /// <summary>Lose It counted 100, 150 and 200 beyond the workouts: 150 a day on average.</summary>
    [Fact]
    public void A_day_with_food_alone_takes_its_workouts_the_usual_extra_and_the_newest_budget()
    {
        var days = CalorieDays.Fill(
            [FoodOnly(5), FoodOnly(4), Whole(3, 700, budget: 1210, eer: 2310), Whole(2, 150), Whole(1, 600)],
            Workouts((1, 500), (3, 500), (4, 800)));

        Assert.Equal([1, 2, 3, 4, 5], days.Select(d => d.Date.Day));
        Assert.Equal(new LoggedDay(On(4), 1700, 950, 1210, 2310, new DayEstimate(On(3), 150)), days[3]);
        Assert.Equal(new LoggedDay(On(5), 1700, 150, 1210, 2310, new DayEstimate(On(3), 150)), days[4]);
    }

    [Fact]
    public void A_gap_between_two_reads_carries_the_budget_before_it_and_a_day_before_the_first_read_the_first()
    {
        var days = CalorieDays.Fill([FoodOnly(1), Whole(2, 0, budget: 1250), FoodOnly(3), Whole(4, 0, budget: 1190)], Workouts());

        Assert.Equal(1250, days[0].Budget);
        Assert.Equal(On(2), days[0].Estimate!.BudgetOf);
        Assert.Equal(1250, days[2].Budget);
    }

    [Fact]
    public void Two_days_read_are_too_few_for_an_extra()
    {
        var days = CalorieDays.Fill([Whole(1, 900), Whole(2, 900), FoodOnly(3)], Workouts((3, 400)));
        Assert.Equal((400, 0), (days[2].Exercise, days[2].Estimate!.Extra));
    }

    [Fact]
    public void Only_the_newest_days_read_set_the_extra()
    {
        var old = Enumerable.Range(1, 6).Select(day => Whole(day, 2000));
        var recent = Enumerable.Range(7, CalorieDays.ExtraDays).Select(day => Whole(day, 100));
        Assert.Equal(100, CalorieDays.Fill([.. old, .. recent, FoodOnly(25)], Workouts())[^1].Exercise);
    }

    /// <summary>Lose It can count less than the watch did. Exercise is never below zero.</summary>
    [Fact]
    public void Exercise_is_never_negative()
    {
        var days = CalorieDays.Fill([Whole(1, 100), Whole(2, 100), Whole(3, 100), FoodOnly(4)], Workouts((1, 400), (2, 400), (3, 400)));
        Assert.Equal((0, -300), (days[3].Exercise, days[3].Estimate!.Extra));
    }

    [Fact]
    public void With_no_budget_ever_read_there_is_nothing_to_set_the_food_against() =>
        Assert.Empty(CalorieDays.Fill([FoodOnly(1), FoodOnly(2)], Workouts((1, 500))));
}
