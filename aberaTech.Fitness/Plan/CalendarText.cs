using System.Globalization;
using System.Text.RegularExpressions;
using aberaTech.Fitness.IntervalsIcu;

namespace aberaTech.Fitness.Plan;

/// <summary>One calendar entry's name and workout text, as the plan prints the run today.</summary>
public sealed record CalendarEdit(long Id, string Name, string Description);

/// <summary>
/// The text the server writes to the intervals.icu calendar. Each number in
/// it comes from <see cref="PlanSpeeds"/>, the function the week list prints
/// from, so the calendar read back is the plan as the site prints it.
/// </summary>
/// <remarks>
/// Only numbers change. A line is rewritten when it is a step with a pace
/// letter. A stride, a walk, a recovery jog, a step renamed by hand, a repeat
/// line, and a blank line stay as they are, byte for byte. The minutes, the
/// repeats, the lap press, and the intensity of a rewritten step are copied
/// from the line it replaces. A run dated before today is never written,
/// because its text is the record of what was run. Neither is a run with a
/// recording paired to it.
/// </remarks>
public static partial class CalendarText
{
    /// <summary>The entries whose text differs from the plan at this VDOT and incline, oldest first.</summary>
    /// <param name="today">yyyy-MM-dd. A run on it or after it is written, until it is recorded.</param>
    public static IReadOnlyList<CalendarEdit> Edits(
        IEnumerable<IcuEvent> events, double vdot, double gradePercent, string today)
    {
        var pairs = PlannedRuns.Pairs(events);
        var printed = PlanSpeeds.At([.. pairs.Select(pair => pair.Run)], vdot, gradePercent, today).Runs;

        var edits = new List<CalendarEdit>();
        for (var i = 0; i < pairs.Count; i++)
        {
            var (entry, run) = (pairs[i].Event, printed[i]);
            if (run.Recorded || string.CompareOrdinal(run.Date, today) < 0) continue;

            var was = entry.Description ?? "";
            var description = Description(was, run, gradePercent);
            var name = Name(entry.Name!, run);
            if (name != entry.Name || description != was) edits.Add(new CalendarEdit(entry.Id, name, description));
        }

        return edits;
    }

    /// <summary>The name with the distance the plan prints. The kind and the minutes stay.</summary>
    private static string Name(string name, PlannedRun run)
    {
        if (run.Kilometers is not { } kilometers) return name;
        if (PlannedRuns.NameFormat().Match(name) is not { Success: true } match) return name;

        var was = match.Groups["km"];
        return string.Concat(
            name.AsSpan(0, was.Index),
            kilometers.ToString("0.#", CultureInfo.InvariantCulture),
            name.AsSpan(was.Index + was.Length));
    }

    private static string Description(string was, PlannedRun run, double gradePercent)
    {
        var steps = run.Sets.SelectMany(set => set.Steps).ToList();
        var lines = was.Split('\n');

        // Each step line pairs with the next step of the printed run. A text
        // this reading cannot pair is left alone.
        var matches = lines.Select(line => PlannedRuns.StepFormat().Match(line.Trim())).ToList();
        if (matches.Count(match => match.Success) != steps.Count) return was;

        var next = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (matches[i].Success)
            {
                var step = steps[next++];
                if (step is { Zone: not null, Unknown: false }) lines[i] = Around(line, Step(step, matches[i]));
            }
            else if (Header().Match(line) is { Success: true } header)
            {
                var grade = gradePercent.ToString("0.#", CultureInfo.InvariantCulture);
                lines[i] = string.Concat(
                    line.AsSpan(0, header.Groups["incline"].Index),
                    $"{grade} ({grade} pct grade)",
                    line.AsSpan(header.Index + header.Length));
            }
        }

        return string.Join('\n', lines);
    }

    /// <summary>A lettered step as the site states it: name and incline, speed, amount, pace, each band faster end first.</summary>
    private static string Step(PlannedStep step, Match was) => string.Create(
        CultureInfo.InvariantCulture,
        $"- {step.Text}, {Range(step.KmhHigh, step.KmhLow, Kmh)} km/h {was.Groups["amount"].Value}{was.Groups["unit"].Value} {Range(step.PaceFast, step.PaceSlow, Clock)}/km Pace{was.Groups["lap"].Value}{Intensity(was)}");

    private static string Intensity(Match was) =>
        was.Groups["intensity"] is { Success: true } intensity ? $" intensity={intensity.Value}" : "";

    private static string Range<T>(T? faster, T? slower, Func<T, string> print)
        where T : struct, IEquatable<T> =>
        faster is not { } first ? "" : slower is { } second && !second.Equals(first) ? $"{print(first)}-{print(second)}" : print(first);

    private static string Kmh(double kmh) => kmh.ToString("0.0", CultureInfo.InvariantCulture);

    private static string Clock(int seconds) =>
        string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}");

    /// <summary>The new text between the white space the line had, so a carriage return stays.</summary>
    private static string Around(string line, string text)
    {
        var lead = line.Length - line.TrimStart().Length;
        var trail = line.TrimEnd().Length;
        return string.Concat(line.AsSpan(0, lead), text, line.AsSpan(trail));
    }

    [GeneratedRegex(
        @"^\s*Treadmill km/h is at incline (?<incline>[0-9]{1,2}(\.[0-9])?) \([0-9]{1,2}(\.[0-9])? pct grade\)",
        RegexOptions.ExplicitCapture | RegexOptions.NonBacktracking)]
    private static partial Regex Header();
}
