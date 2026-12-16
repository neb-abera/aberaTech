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
/// <param name="DailyCalories">daily-calorie-summary.csv: each day's budget and Lose It's estimate of the energy spent (EER).</param>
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
/// so this reads the plan and nothing else.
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
    public const string BoxStartSource = "loseit-box-start";

    /// <summary>No more than once a day.</summary>
    public static readonly Duration Interval = Duration.FromHours(24);

    /// <summary>A run that was asked for and did not report is asked for again after this.</summary>
    public static readonly Duration Retry = Duration.FromHours(4);

    /// <summary>
    /// Past this since the last read, the site starts the box. A day short of
    /// a week, so a start that fails once still lands inside the week.
    /// </summary>
    public static readonly Duration StartBoxAfter = Duration.FromDays(6);

    /// <summary>A start that did not lead to a read is tried again after this.</summary>
    public static readonly Duration StartRetry = Duration.FromHours(12);

    /// <summary>Lose It's step: 250 kcal a day for each half pound a week.</summary>
    public const double KcalPerHalfPound = 250;

    /// <summary>Whether the box should read Lose It on this heartbeat.</summary>
    public static bool Due(SyncState? state, Instant now) =>
        (state?.LastSuccessAt is not { } ok || now - ok >= Interval)
        && (state?.LastRunAt is not { } asked || now - asked >= Retry);

    /// <summary>Whether the site should start a parked box to read Lose It.</summary>
    public static bool BoxStartDue(SyncState? state, SyncState? starts, Instant now) =>
        (state?.LastSuccessAt is not { } ok || now - ok >= StartBoxAfter)
        && (starts?.LastRunAt is not { } started || now - started >= StartRetry);

    /// <summary>Reads the plan from the two files; the problem when they do not hold one.</summary>
    public static (LoseItPlan? Plan, string? Problem) Read(LoseItExport export, LocalDate today)
    {
        if (export.Profile is not { } profileText) return (null, "The export had no profile.csv.");

        var profile = ParseProfile(profileText);
        if (!profile.TryGetValue("Start Date", out var startText) || ParseDate(startText) is not { } start)
        {
            return (null, "profile.csv has no Start Date.");
        }

        if (!profile.TryGetValue("Goal Weight", out var goalText)
            || !double.TryParse(goalText, NumberStyles.Float, CultureInfo.InvariantCulture, out var goal)
            || goal is <= 60 or > 550)
        {
            return (null, "profile.csv has no usable Goal Weight.");
        }

        var days = ParseDays(export.DailyCalories ?? "")
            .Where(d => d.Day >= start && d.Day <= today)
            .OrderByDescending(d => d.Day)
            .ToArray();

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

    /// <summary>A gap within a kilocalorie of 1 to 8 whole steps, as the number of half pounds; null otherwise.</summary>
    internal static int? Step(double gap)
    {
        var steps = (int)Math.Round(gap / KcalPerHalfPound);
        return steps is >= 1 and <= 8 && Math.Abs(gap - steps * KcalPerHalfPound) <= 1 ? steps : null;
    }

    /// <summary>Stores the plan on the profile and says what changed.</summary>
    public static async Task<string> ApplyAsync(FitnessDbContext database, LoseItPlan plan, Instant now, CancellationToken cancellationToken)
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

        var outcome = Describe(plan) + (changed ? " The profile was updated." : " The profile already held it.");
        await RecordAsync(database, SyncSource, outcome, now, success: true, cancellationToken);
        return outcome;
    }

    /// <summary>What the Data tab says about a read.</summary>
    public static string Describe(LoseItPlan plan)
    {
        var text = plan.LbPerWeek is { } lb
            ? Text($"Plan from {Day(plan.StartedOn)}: {lb:0.#} lb a week to {plan.GoalLb:0.#} lb, the rate from the budget on {Day(plan.RateOn!.Value)}.")
            : Text($"Plan from {Day(plan.StartedOn)} to {plan.GoalLb:0.#} lb. No day's budget showed a plan step, so the rate was left as it was.");
        if (plan.Held is { } held)
        {
            text += Text($" The budget of {Day(held.Day)}, {held.Budget:0} kcal, is held above the plan's step, so it does not set the rate.");
        }

        return text;
    }

    /// <summary>Records a read, a failure, or an order, on its SyncState row.</summary>
    public static async Task RecordAsync(
        FitnessDbContext database, string source, string? outcome, Instant now, bool success, CancellationToken cancellationToken)
    {
        var state = await database.SyncStates.FindAsync([source], cancellationToken);
        if (state is null)
        {
            state = new SyncState { Source = source };
            database.SyncStates.Add(state);
        }

        state.LastRunAt = now;
        if (success) state.LastSuccessAt = now;
        if (outcome is not null) state.LastOutcome = outcome;
        await database.SaveChangesAsync(cancellationToken);
    }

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

    private static IEnumerable<(LocalDate Day, double Budget, double Eer)> ParseDays(string text)
    {
        var lines = Lines(text).ToArray();
        if (lines.Length == 0) yield break;
        var header = lines[0].Split(',').Select(h => h.Trim()).ToArray();
        var date = Array.IndexOf(header, "Date");
        var budget = Array.IndexOf(header, "Budget cals");
        var eer = Array.IndexOf(header, "EER");
        if (date < 0 || budget < 0 || eer < 0) yield break;

        foreach (var line in lines.Skip(1))
        {
            var cells = line.Split(',');
            if (cells.Length <= Math.Max(date, Math.Max(budget, eer))) continue;
            if (ParseDate(cells[date]) is not { } day) continue;
            if (!double.TryParse(cells[budget], NumberStyles.Float, CultureInfo.InvariantCulture, out var b)) continue;
            if (!double.TryParse(cells[eer], NumberStyles.Float, CultureInfo.InvariantCulture, out var e)) continue;
            yield return (day, b, e);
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
