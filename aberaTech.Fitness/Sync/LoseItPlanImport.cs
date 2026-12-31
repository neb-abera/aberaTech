using System.Globalization;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace aberaTech.Fitness.Sync;

/// <summary>
/// What the dev box sends from Lose It's data export: two of its files as
/// text, or the reason it could not read them.
/// </summary>
/// <param name="Profile">profile.csv: Name,Value rows with Start Date and Goal Weight.</param>
/// <param name="DailyCalories">daily-calorie-summary.csv: each day's food, exercise, budget, and Lose It's estimate of the energy spent (EER).</param>
/// <param name="Error">Why the box read nothing, such as signed-out; null when it read the files.</param>
public sealed record LoseItExport(string? Profile, string? DailyCalories, string? Error = null);

/// <summary>The weight plan Lose It holds, read from its export.</summary>
/// <param name="StartedOn">The plan's start date.</param>
/// <param name="GoalLb">The goal weight, in pounds.</param>
/// <param name="LbPerWeek">The planned loss, or null when no day's budget shows a plan step.</param>
/// <param name="RateOn">The day whose budget gave <paramref name="LbPerWeek"/>.</param>
/// <param name="Held">The newest day's budget, when it sits above the plan's step and so is not the plan.</param>
public sealed record LoseItPlan(LocalDate StartedOn, double GoalLb, double? LbPerWeek, LocalDate? RateOn, (LocalDate Day, double Budget)? Held);

/// <summary>
/// Lose It's weight plan, read from its data export by a job on the dev box.
/// </summary>
/// <remarks>
/// Lose It has no API, and Apple Health carries its weigh-ins but not its
/// plan. Neb asked on 16 Dec 2026 for the plan to come from Lose It, read by
/// the box, with no duplicates, no more than once a day and no less than once
/// a week. The weigh-ins keep their one path, Apple Health through the phone,
/// so this never reads a weight. Since 29 Dec 2026 it also keeps each finished
/// day's totals of food, exercise, and budget for <see cref="CalorieCheck"/>.
/// The food diary stays in Lose It.
///
/// The export holds the start date and the goal weight. It does not hold the
/// pounds a week. Lose It sets each day's budget to its energy estimate minus
/// 250 kcal for each half pound a week, so the rate is read from the newest
/// day whose gap is a whole step. A budget held above that step, as at a
/// measured resting rate, is reported and does not move the rate.
/// </remarks>
public static class LoseItPlanImport
{
    /// <summary>The SyncState row for the plan.</summary>
    public const string SyncSource = "loseit";

    /// <summary>The SyncState row for the times abera.tech started the box to read it.</summary>
    public const string BoxStartSource = BoxReads.StartSource;

    /// <summary>Lose It's step: 250 kcal a day for each half pound a week.</summary>
    public const double KcalPerHalfPound = 250;

    /// <summary>Whether the box should read Lose It on this heartbeat.</summary>
    public static bool Due(SyncState? state, Instant now) => BoxReads.Due(state, now);

    /// <summary>Whether the site should start a parked box to read Lose It.</summary>
    public static bool BoxStartDue(SyncState? state, SyncState? starts, Instant now) => BoxReads.BoxStartDue(state, starts, now);

    /// <summary>Reads the plan from the two files; the problem when they do not hold one.</summary>
    public static (LoseItPlan? Plan, string? Problem) Read(LoseItExport export, LocalDate today)
    {
        if (export.Profile is not { } profileText) return (null, "The export had no profile.csv.");

        var profile = ParseProfile(profileText);
        if (!profile.TryGetValue("Start Date", out var startText) || ParseDate(startText) is not { } start)
        {
            return (null, "profile.csv has no Start Date.");
        }

        // Lose It writes weights in the unit the account is set to. On
        // 17 Dec 2026 the account changed to metric and the export read
        // "Goal Weight,68.0388555" and "Plan,1 kg per week". Read as pounds,
        // that set a 68 lb goal. The Plan row names the unit, and a Height
        // over 100 is centimeters when there is no Plan row.
        var plan = profile.TryGetValue("Plan", out var planText) ? ParsePlan(planText) : null;
        var metric = plan?.Metric
                     ?? (profile.TryGetValue("Height", out var heightText)
                         && double.TryParse(heightText, NumberStyles.Float, CultureInfo.InvariantCulture, out var height)
                         && height > 100);
        var toLb = metric ? BodyMass.PoundsPerKg : 1.0;

        if (!profile.TryGetValue("Goal Weight", out var goalText)
            || !double.TryParse(goalText, NumberStyles.Float, CultureInfo.InvariantCulture, out var goalInUnit)
            || goalInUnit * toLb is <= 60 or > 550)
        {
            return (null, "profile.csv has no usable Goal Weight.");
        }

        var goal = goalInUnit * toLb;

        var days = ParseDays(export.DailyCalories ?? "")
            .Where(d => d.Day >= start && d.Day <= today)
            .OrderByDescending(d => d.Day)
            .ToArray();

        if (plan is { } stated)
        {
            // The rate as Lose It states it. Its daily deficit is 7,700 kcal a
            // kilogram or 3,500 a pound, over 7 days, and a newest budget away
            // from that is held, as at a measured resting rate.
            var lbPerWeek = stated.PerWeek * (stated.Metric ? BodyMass.PoundsPerKg : 1.0);
            var deficit = stated.PerWeek * (stated.Metric ? KcalPerKg : KcalPerLb) / 7;
            (LocalDate, double)? heldByPlan = days.Length > 0 && Math.Abs(days[0].Eer - days[0].Budget - deficit) > 1
                ? (days[0].Day, days[0].Budget)
                : null;
            return (new LoseItPlan(start, goal, lbPerWeek, null, heldByPlan), null);
        }

        double? rate = null;
        LocalDate? rateOn = null;
        foreach (var day in days)
        {
            if (Step(day.Eer - day.Budget) is { } steps)
            {
                rate = steps * 0.5;
                rateOn = day.Day;
                break;
            }
        }

        (LocalDate, double)? held = days.Length > 0 && rateOn != days[0].Day ? (days[0].Day, days[0].Budget) : null;
        return (new LoseItPlan(start, goal, rate, rateOn, held), null);
    }

    /// <summary>The totals of each day from <paramref name="from"/> that ended before <paramref name="today"/>.</summary>
    public static IReadOnlyList<LoggedDay> DaysOf(LoseItExport export, LocalDate from, LocalDate today) =>
        ParseDays(export.DailyCalories ?? "")
            .Where(d => d.Day >= from && d.Day < today)
            .Where(d => new[] { d.Food, d.Exercise, d.Budget, d.Eer }.All(v => double.IsFinite(v) && v >= 0))
            .GroupBy(d => d.Day)
            .Select(g => g.Last())
            .Select(d => new LoggedDay(d.Day, d.Food, d.Exercise, d.Budget, d.Eer))
            .ToArray();

    /// <summary>Kilocalories in a pound and in a kilogram of loss, as Lose It counts them.</summary>
    public const double KcalPerLb = 3500, KcalPerKg = 7700;

    /// <summary>Lose It's Plan row, such as "1 kg per week" or "1.5 lb per week"; null when it names no rate.</summary>
    internal static (double PerWeek, bool Metric)? ParsePlan(string text)
    {
        var match = System.Text.RegularExpressions.Regex.Match(text, @"^\s*([0-9]+(?:\.[0-9]+)?)\s*(kg|kgs|lb|lbs)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!match.Success) return null;
        var perWeek = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        return perWeek > 0 ? (perWeek, match.Groups[2].Value.StartsWith("kg", StringComparison.OrdinalIgnoreCase)) : null;
    }

    /// <summary>A gap within a kilocalorie of 1 to 8 whole steps, as the number of half pounds; null otherwise.</summary>
    internal static int? Step(double gap)
    {
        var steps = (int)Math.Round(gap / KcalPerHalfPound);
        return steps is >= 1 and <= 8 && Math.Abs(gap - steps * KcalPerHalfPound) <= 1 ? steps : null;
    }

    /// <summary>
    /// Stores the plan on the profile and the days' totals, and says what
    /// changed on the profile. A stored day that <paramref name="days"/> leaves out stays.
    /// </summary>
    public static async Task<string> ApplyAsync(FitnessDbContext database, LoseItPlan plan, IReadOnlyList<LoggedDay> days, Instant now, CancellationToken cancellationToken)
    {
        var row = await database.Settings.SingleOrDefaultAsync(s => s.Id == 1, cancellationToken);
        if (row is null)
        {
            row = new AthleteSettings { Id = 1 };
            database.Settings.Add(row);
        }

        var goalKg = plan.GoalLb / BodyMass.PoundsPerKg;
        var changed = row.WeightPlanStartedOn != plan.StartedOn
                      || row.GoalWeightKg is not { } g || Math.Abs(g - goalKg) > 0.01
                      || (plan.LbPerWeek is { } lb && (row.WeightPlanKgPerWeek is not { } k || Math.Abs(k - lb / BodyMass.PoundsPerKg) > 0.001));

        row.WeightPlanStartedOn = plan.StartedOn;
        row.GoalWeightKg = goalKg;
        if (plan.LbPerWeek is { } perWeek) row.WeightPlanKgPerWeek = perWeek / BodyMass.PoundsPerKg;

        if (days.Count > 0)
        {
            var from = days.Min(d => d.Date);
            var stored = await database.LoseItDays.Where(d => d.Date >= from).ToDictionaryAsync(d => d.Date, cancellationToken);
            foreach (var day in days)
            {
                if (!stored.TryGetValue(day.Date, out var kept)) database.LoseItDays.Add(kept = new LoseItDay { Date = day.Date });
                kept.FoodKcal = day.Food;
                kept.ExerciseKcal = day.Exercise;
                kept.BudgetKcal = day.Budget;
                kept.EerKcal = day.Eer;
            }
        }

        var outcome = Describe(plan) + (changed ? " The profile was updated." : " The profile already held it.");
        await RecordAsync(database, SyncSource, outcome, now, success: true, cancellationToken);
        return outcome;
    }

    /// <summary>What the Data tab says about a read.</summary>
    public static string Describe(LoseItPlan plan)
    {
        var text = plan.LbPerWeek is { } lb
            ? Text($"Plan from {Day(plan.StartedOn)}: {BodyMass.Kg(lb):0.##} kg a week to {BodyMass.Kg(plan.GoalLb):0.#} kg, the rate {(plan.RateOn is { } on ? $"from the budget on {Day(on)}" : "on Lose It's plan")}.")
            : Text($"Plan from {Day(plan.StartedOn)} to {BodyMass.Kg(plan.GoalLb):0.#} kg. No day's budget showed a plan step, so the rate was left as it was.");
        if (plan.Held is { } held)
        {
            text += Text($" The budget of {Day(held.Day)}, {held.Budget:0} kcal, is held above the plan's step, so it does not set the rate.");
        }

        return text;
    }

    /// <summary>Records a read, a failure, or an order, on its SyncState row.</summary>
    public static Task RecordAsync(
        FitnessDbContext database, string source, string? outcome, Instant now, bool success, CancellationToken cancellationToken) =>
        BoxReads.RecordAsync(database, source, outcome, now, success, cancellationToken);

    private static Dictionary<string, string> ParseProfile(string text)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in Lines(text).Skip(1))
        {
            var comma = line.IndexOf(',');
            if (comma > 0) values[line[..comma].Trim()] = line[(comma + 1)..].Trim().Trim('"');
        }

        return values;
    }

    private static IEnumerable<(LocalDate Day, double Budget, double Eer, double Food, double Exercise)> ParseDays(string text)
    {
        var lines = Lines(text).ToArray();
        if (lines.Length == 0) yield break;
        var header = lines[0].Split(',').Select(h => h.Trim()).ToArray();
        var date = Array.IndexOf(header, "Date");
        var budget = Array.IndexOf(header, "Budget cals");
        var eer = Array.IndexOf(header, "EER");
        if (date < 0 || budget < 0 || eer < 0) yield break;
        var food = Array.IndexOf(header, "Food cals");
        var exercise = Array.IndexOf(header, "Exercise cals");

        foreach (var line in lines.Skip(1))
        {
            var cells = line.Split(',');
            if (cells.Length <= Math.Max(date, Math.Max(budget, eer))) continue;
            if (ParseDate(cells[date]) is not { } day) continue;
            if (!double.TryParse(cells[budget], NumberStyles.Float, CultureInfo.InvariantCulture, out var b)) continue;
            if (!double.TryParse(cells[eer], NumberStyles.Float, CultureInfo.InvariantCulture, out var e)) continue;
            yield return (day, b, e, Cell(food), Cell(exercise));

            // The plan is read without these two, so a file that lacks them still holds it.
            double Cell(int column) =>
                column >= 0 && column < cells.Length && double.TryParse(cells[column], NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                    ? value
                    : double.NaN;
        }
    }

    private static IEnumerable<string> Lines(string text) =>
        text.Replace("\r", "", StringComparison.Ordinal).Split('\n').Where(l => l.Trim().Length > 0);

    private static LocalDate? ParseDate(string text) =>
        DateTime.TryParseExact(text.Trim(), "MM/dd/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? LocalDate.FromDateTime(d)
            : null;

    private static string Day(LocalDate day) => day.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    private static string Text(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
