using System.Globalization;
using System.Text;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace aberaTech.Fitness.Api;

/// <summary>The week in one page: the numbers a Monday morning should open with.</summary>
public sealed record DigestDto(
    string Date,
    string WeekStart,
    string Text,
    IReadOnlyList<string> Lines);

/// <summary>
/// Writes the week up as plain text, for the morning brief and for the
/// dashboard's "this week" card. One source, so the brief and the console
/// never disagree.
/// </summary>
internal static class DigestReports
{
    public static async Task<DigestDto> BuildAsync(
        FitnessDbContext database, OneDrive.IWorkbookSource source, PosteriorCache cache, Instant now, CancellationToken cancellationToken)
    {
        // One read of the log for both halves of the page.
        var read = await source.ReadAsync(cancellationToken);
        var history = await TrainingHistory.LoadAsync(database, cancellationToken);
        var evidence = await ReadinessEvidence.LoadAsync(database, cancellationToken);
        var predictions = await database.Predictions.AsNoTracking().ToListAsync(cancellationToken);
        var today = now.InUtc().Date;

        var syncs = await database.SyncStates.AsNoTracking().ToListAsync(cancellationToken);

        var summary = FitnessReports.Summary(history, evidence, predictions, now, syncs);
        var posterior = await FitnessReports.PosteriorAsync(
            FitnessReports.Snapshot(history, now, today.Year), cache, cancellationToken);
        var goals = GoalReports.Build(read, history, evidence, null, 1.0, today, now, posterior);
        var phone = syncs.SingleOrDefault(s => s.Source == HealthWeights.SyncSource);
        return Compose(summary, goals, today, PhoneQuiet(phone, now));
    }

    /// <summary>The iPhone app reports at least once a day. Two days of silence means its sync stopped.</summary>
    internal static readonly Duration PhoneQuietAfter = Duration.FromHours(48);

    /// <summary>The ATTENTION line for a phone that stopped sending weigh-ins, or null.</summary>
    internal static string? PhoneQuiet(SyncState? phone, Instant now)
    {
        if (phone?.LastRunAt is not { } last) return null;
        if (now - last <= PhoneQuietAfter) return null;
        var days = (int)((now - last).TotalDays);
        return Text($"Weigh-ins: the iPhone app last reported {days} days ago ({last.InUtc().Date:yyyy-MM-dd}). Open aberaTech on the iPhone: the Apple Health section of the Me tab says what it last did. Last report: {phone.LastOutcome}");
    }

    /// <summary>The page itself, from the two reports it is written from.</summary>
    internal static DigestDto Compose(SummaryDto summary, GoalsDto goals, LocalDate today, string? phoneQuiet = null)
    {
        var weekStart = today.PlusDays(-(((int)today.DayOfWeek - 1 + 7) % 7));

        var lines = new List<string>();
        var settings = summary.Settings;

        lines.Add(Text($"abera.tech/fitness: week of {weekStart:yyyy-MM-dd}"));
        lines.Add("");

        // What was done.
        // Rolling windows first: a seven-day block is the same length every
        // day, where a calendar week is short until Sunday.
        var rolling = Rolling.Of(summary.DailyVolume);
        var thisWeek = summary.WeeklyVolume.LastOrDefault();
        lines.Add("TRAINING");
        lines.Add(Text($"  Endurance: {rolling.Last7:0} min in the last 7 days, {rolling.Previous7:0} min the 7 before, {rolling.Last28PerWeek:0} min/wk over 28 days; plan {settings.PlanMinutesPerWeek:0}/wk."));
        lines.Add(Text($"  Calendar week so far: {(thisWeek?.WeekStart == weekStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ? thisWeek.Minutes : 0):0} min."));
        var dose = summary.MeasuredDose;
        lines.Add(Text($"  8-week average: {dose.RunningHours:0.0} h/wk running ({Format.Percent(dose.EasyShare)} easy), {dose.StrengthHours:0.0} h strength."));

        var d = summary.Durability;
        lines.Add(Text($"  Load: acute:chronic {(d.Acwr is { } a ? a.ToString("0.00", CultureInfo.InvariantCulture) : "n/a")}, monotony {(d.Monotony is { } m ? m.ToString("0.0", CultureInfo.InvariantCulture) : "n/a")}, {d.ImpactStreakDays} days of impact in a row, {d.RestDaysLast7} rest days in 7."));
        lines.Add("");

        // The engine.
        lines.Add("ENGINE");
        if (summary.AerobicTrend.Count > 0)
        {
            var latest = summary.AerobicTrend[^1];
            var previous = summary.AerobicTrend.Count >= 2 ? summary.AerobicTrend[^2] : null;
            var change = previous is null ? "" : Text($" ({Format.Percent((previous.MedianSecPerKm - latest.MedianSecPerKm) / previous.MedianSecPerKm, 1)} vs {previous.Month})");
            lines.Add(Text($"  AeT pace at {settings.ReferenceHr} bpm: {Format.Pace(latest.MedianSecPerKm)}/km over {latest.Runs} runs in {latest.Month}{change}{(latest.IndoorRuns > 0 ? Text($", {latest.IndoorRuns} on a treadmill") : "")}."));
        }
        lines.Add(Text($"  VDOT anchor {settings.StartVdot:0.0}{(settings.VdotMeasuredOn is { } on ? Text($" from {on}") : "")}; its 2-mile equivalent is {Format.Clock(Vdot.MinutesFor(2 * Vdot.MileMeters, settings.StartVdot) * 60)}."));
        if (summary.DeficiencySpread is { } spread)
        {
            lines.Add(Text($"  AeT–LT spread {Format.Percent(spread)} ({(spread > AerobicAnalysis.DeficiencyThreshold ? "over the 10% line: base volume" : "inside the 10% line")})."));
        }
        if (summary.ThresholdSuggestion is { } suggestion)
        {
            lines.Add(Text($"  Thresholds: a test suggests {Describe(suggestion)}. Apply it on the Data tab."));
        }
        lines.Add("");

        // The goals, as the workbook states them.
        lines.Add(Text($"GOALS{(goals.DueOn is { } due ? Text($" (due {due})") : "")}"));
        if (goals.Source.Error is { } error) lines.Add(Text($"  The workbook could not be read: {error}"));
        if (goals.Sections.Count == 0 && goals.Source.Error is null)
        {
            lines.Add(!goals.Source.Configured
                ? "  No goals read: this deployment has no OneDrive connection set up."
                : "  No goals read: connect OneDrive on the Goals tab.");
        }
        foreach (var section in goals.Sections)
        {
            lines.Add(section.Test is null
                ? Text($"  {section.Name}")
                : Text($"  {section.Name}: latest {(section.PointsNow is { } pn ? pn.ToString(CultureInfo.InvariantCulture) : "not all events tested")}, goal {(section.PointsGoal is { } pg ? pg.ToString(CultureInfo.InvariantCulture) : "n/a")} of {section.PointsMax} pts"));
            foreach (var row in section.Rows)
            {
                // "Latest" with its date: a reading can be months old, and
                // "now" read as today (Neb, 2026-11-04).
                var latest = row.Current is { } c
                    ? Text($"latest {SelectionReadiness.Describe(row.Unit, c.Value)} ({(c.Basis switch { "Modeled" => "modeled", "Training" => "from training", _ => "measured" })}{(c.On is { } readOn ? Text($" {readOn}") : "")})")
                    : "untested";
                var goal = row.Goal is { } g ? SelectionReadiness.Describe(row.Unit, g) : "blank";
                var chance = row.Forecast?.Probability is { } p ? Text($", {Format.Percent(p)} by the due date at {goals.WeeklyHours:0.0} h/wk") : "";
                lines.Add(Text($"    {row.Label}: {latest}, goal {goal}{chance}."));
            }
        }
        lines.Add("");

        // What needs doing.
        var actions = summary.Highlights.Where(h => !h.Positive).ToArray();
        var wins = summary.Highlights.Where(h => h.Positive).ToArray();
        lines.Add("ATTENTION");
        if (phoneQuiet is not null) lines.Add($"  - {phoneQuiet}");
        if (actions.Length == 0 && phoneQuiet is null) lines.Add("  Nothing flagged.");
        foreach (var h in actions) lines.Add(Text($"  - {h.Headline}. {h.Evidence}"));
        if (wins.Length > 0)
        {
            lines.Add("PROGRESS");
            foreach (var h in wins) lines.Add(Text($"  + {h.Headline}. {h.Evidence}"));
        }

        return new DigestDto(
            today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            weekStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            string.Join("\n", lines),
            lines);
    }

    private static string Describe(ThresholdSuggestionDto s)
    {
        var parts = new List<string>();
        if (s.AetHr is { } aet) parts.Add(Text($"AeT {aet} bpm"));
        if (s.LtHr is { } lt) parts.Add(Text($"LT {lt} bpm"));
        if (s.LtSecPerKm is { } pace) parts.Add(Text($"LT pace {Format.Pace(pace)}/km"));
        return string.Join(", ", parts);
    }

    private static string Text(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
