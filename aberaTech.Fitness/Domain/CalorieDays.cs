using NodaTime;

namespace aberaTech.Fitness.Domain;

/// <summary>One day as stored: the food, and what Lose It's export says of the rest once the dev box has read it.</summary>
public sealed record StoredDay(LocalDate Date, double Food, double? Exercise, double? Budget, double? Eer);

/// <summary>Where a day's exercise and budget came from when Lose It's export has not been read for it.</summary>
/// <param name="BudgetOf">The day whose budget and energy estimate it carries.</param>
/// <param name="Extra">What Lose It counts as exercise beyond the recorded workouts, on an average day.</param>
public sealed record DayEstimate(LocalDate BudgetOf, double Extra);

/// <summary>
/// The days the calories check reads. The iPhone sends each day's food, and
/// the dev box reads Lose It's budget and exercise once a week, so the days
/// since that read are filled here.
/// </summary>
/// <remarks>
/// Lose It's budget moves only when a weigh-in moves its energy estimate, by
/// a few kcal, so the newest one read is carried. Exercise moves by hundreds
/// from day to day, so it comes from the workouts the watch recorded that
/// day. Lose It also counts movement outside workouts. The mean of that over
/// the newest <see cref="ExtraDays"/> days read is added, because without it
/// every filled day would read as too little exercise.
/// </remarks>
public static class CalorieDays
{
    /// <summary>Days read that the extra exercise is averaged over, and the fewest that give one.</summary>
    public const int ExtraDays = 14, MinimumExtraDays = 3;

    /// <param name="workoutKcal">The recorded workouts' energy by the athlete's own day.</param>
    /// <returns>Every day, oldest first; none when Lose It's budget has never been read.</returns>
    public static IReadOnlyList<LoggedDay> Fill(IReadOnlyList<StoredDay> days, IReadOnlyDictionary<LocalDate, double> workoutKcal)
    {
        var read = days
            .Where(d => d is { Exercise: not null, Budget: not null, Eer: not null })
            .OrderBy(d => d.Date)
            .Select(d => new LoggedDay(d.Date, d.Food, d.Exercise!.Value, d.Budget!.Value, d.Eer!.Value))
            .ToArray();
        if (read.Length == 0) return [];

        var byDate = read.ToDictionary(d => d.Date);
        var recent = read.TakeLast(ExtraDays).ToArray();
        var extra = recent.Length >= MinimumExtraDays ? recent.Average(d => d.Exercise - Workouts(d.Date)) : 0;

        return days.OrderBy(d => d.Date).Select(d => byDate.GetValueOrDefault(d.Date) ?? Estimate(d)).ToArray();

        double Workouts(LocalDate date) => workoutKcal.GetValueOrDefault(date);

        LoggedDay Estimate(StoredDay day)
        {
            var budget = read.LastOrDefault(d => d.Date < day.Date) ?? read[0];
            return new LoggedDay(
                day.Date, day.Food, Math.Max(0, Workouts(day.Date) + extra), budget.Budget, budget.Eer, new DayEstimate(budget.Date, extra));
        }
    }
}
