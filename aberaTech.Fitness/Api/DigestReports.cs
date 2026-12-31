using System.Globalization;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using NodaTime;

namespace aberaTech.Fitness.Api;

/// <summary>The week in one page: the bottom line, what to act on, what is going well, then the numbers.</summary>
public sealed record DigestDto(string Date, string BottomLine, string Text, IReadOnlyList<string> Lines);

/// <summary>
/// Writes the summary's findings as plain text, for the dashboard's Copy
/// button and the keyed text route. It reads the summary and nothing else, so
/// the text and the page never disagree.
/// </summary>
/// <remarks>
/// The goals are left out. The Goals tab holds them, and until 2026-12-29 the
/// table of them here pushed the findings to the bottom of the page.
/// </remarks>
internal static class DigestReports
{
    public static async Task<DigestDto> BuildAsync(FitnessDbContext database, IClock clock, CancellationToken cancellationToken) =>
        (await FitnessReports.SummaryAsync(database, clock, cancellationToken)).Digest!;

    /// <summary>The page itself, from the summary it is part of.</summary>
    internal static DigestDto Compose(SummaryDto summary, LocalDate today)
    {
        var findings = summary.Highlights
            .Select(h => new Highlight(h.Kind, h.Headline, h.Evidence, h.Positive))
            .ToArray();
        var bottomLine = Takeaways.BottomLine(findings);

        var lines = new List<string> { Text($"abera.tech/fitness: {today:dddd yyyy-MM-dd}"), "", "BOTTOM LINE", $"  {bottomLine}" };
        AddFindings(lines, "ACT ON", findings.Where(f => !f.Positive));
        AddFindings(lines, "GOING WELL", findings.Where(f => f.Positive));
        lines.Add("");
        lines.Add("NUMBERS");
        lines.AddRange(Numbers(summary).Select(line => $"  {line}"));

        return new DigestDto(
            today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            bottomLine,
            string.Join("\n", lines),
            lines);
    }

    private static void AddFindings(List<string> lines, string heading, IEnumerable<Highlight> findings)
    {
        var rows = findings.Select(f => $"  - {f.Headline}. {f.Evidence}").ToArray();
        if (rows.Length == 0) return;
        lines.Add("");
        lines.Add(heading);
        lines.AddRange(rows);
    }

    private static IEnumerable<string> Numbers(SummaryDto summary)
    {
        var rolling = Rolling.Of(summary.DailyVolume);
        yield return Text($"Runs and rucks: {rolling.Last7:0} min in the last 7 days, {rolling.Previous7:0} the 7 before, {rolling.Last28PerWeek:0} a week over 28 days.");

        var dose = summary.MeasuredDose;
        yield return Text($"8-week average: {dose.RunningHours:0.0} h a week running ({Format.Percent(dose.EasyShare)} easy), {dose.StrengthHours:0.0} h strength.");

        var d = summary.Durability;
        yield return Text($"Load: last 7 days {Number(d.Acwr, "0.00")}× the 4-week average, monotony {Number(d.Monotony, "0.0")}, days running or rucking in a row {d.ImpactStreakDays}, rest days in the last 7 {d.RestDaysLast7}.");

        var settings = summary.Settings;
        if (summary.AerobicTrend.Count > 0)
        {
            var latest = summary.AerobicTrend[^1];
            var treadmill = latest.IndoorRuns > 0 ? Text($", {latest.IndoorRuns} on a treadmill") : "";
            yield return Text($"Easy pace at {settings.ReferenceHr} bpm: {Format.Pace(latest.MedianSecPerKm)}/km over {latest.Runs} runs in {latest.Month}{treadmill}.");
        }

        var measured = settings.VdotMeasuredOn is { } on ? Text($", measured {on}") : ", the default";
        yield return Text($"VDOT {settings.StartVdot:0.0}{measured}. Its 2-mile time is {Format.Clock(Vdot.MinutesFor(2 * Vdot.MileMeters, settings.StartVdot) * 60)}.");

        if (summary.DeficiencySpread is { } spread)
        {
            var side = spread > AerobicAnalysis.DeficiencyThreshold ? "over" : "inside";
            yield return Text($"Easy pace to threshold pace gap: {Format.Percent(spread)}, {side} the {Format.Percent(AerobicAnalysis.DeficiencyThreshold)} line.");
        }

        var lifts = summary.StrengthTrend.GroupBy(e => e.Exercise)
            .Select(g => g.MaxBy(e => e.Date, StringComparer.Ordinal)!)
            .OrderByDescending(e => e.Date, StringComparer.Ordinal).ThenBy(e => e.Exercise, StringComparer.Ordinal)
            .Select(e => Text($"{e.Exercise} {e.E1RmKg:0.0} kg ({e.Date})"))
            .ToArray();
        if (lifts.Length > 0) yield return $"Estimated one-rep max: {string.Join(", ", lifts)}.";

        if (summary.Readiness.Body.Points.LastOrDefault() is { } body)
        {
            var fat = body.BodyFatPercent is { } percent ? Text($", body fat {percent:0.0}%") : "";
            yield return Text($"Weight: {body.WeightKg:0.0} kg{fat} on {body.Date}.");
        }

        if (summary.Weight is { } weight)
        {
            yield return $"Weight forecast: {string.Join(" ", weight.Notes.Prepend(weight.Reading + "."))}";
            if (weight.Paths.Count > 0)
            {
                var paths = weight.Paths.Select(p => Text($"{p.Name} {p.KgPerWeek:0.00} kg a week, {p.On ?? "not reached"}."));
                yield return $"Goal weight by rate: {string.Join(" ", paths)}";
            }
        }

        if (summary.Calories is { } calories)
        {
            yield return $"Calories: {string.Join(" ", calories.Notes.Prepend(calories.Reading + "."))}";
        }
    }

    private static string Number(double? value, string format) =>
        value?.ToString(format, CultureInfo.InvariantCulture) ?? "not known yet";

    private static string Text(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
