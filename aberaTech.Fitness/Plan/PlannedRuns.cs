using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using aberaTech.Fitness.IntervalsIcu;

namespace aberaTech.Fitness.Plan;

/// <summary>
/// One step of a planned run. A step is set by time or by meters, never
/// both. Speeds are for a treadmill, in km/h, slowest first. Paces are
/// seconds per kilometer, fastest first.
/// </summary>
/// <param name="Zone">The step's pace letter, or null for a step with none. <see cref="StepNames"/> reads it from the text.</param>
/// <param name="Unknown">The text is no step this site knows, so its numbers are the calendar's own.</param>
public sealed record PlannedStep(
    string Text,
    int? Seconds,
    int? Meters,
    double? KmhLow,
    double? KmhHigh,
    int? PaceFast,
    int? PaceSlow,
    string? Intensity,
    string? Zone = null,
    bool Unknown = false);

/// <summary>Steps run one after another, the whole set this many times.</summary>
public sealed record PlannedSet(int Times, IReadOnlyList<PlannedStep> Steps);

/// <summary>
/// One run on the calendar. Minutes and kilometers come from the run's name,
/// where the plan states them. Kilometers are an estimate.
/// </summary>
/// <param name="Recorded">
/// The calendar has a recording paired with the run. Its text is then the
/// record of what was run, on any date. The plan's answer leaves it out.
/// </param>
public sealed record PlannedRun(
    string Date,
    string Kind,
    int? Minutes,
    double? Kilometers,
    IReadOnlyList<PlannedSet> Sets,
    [property: JsonIgnore] bool Recorded = false);

/// <summary>
/// Reads the athlete's running plan from his intervals.icu calendar, the one
/// place it is kept. A run is named "Easy 60 min (9 km)", and its description
/// is a workout in intervals.icu's own text format, one step to a line.
/// </summary>
public static partial class PlannedRuns
{
    public static IReadOnlyList<PlannedRun> Read(IEnumerable<IcuEvent> events) =>
        [.. Pairs(events).Select(pair => pair.Run)];

    /// <summary>Each run of the plan beside the calendar entry it was read from, oldest first.</summary>
    internal static IReadOnlyList<(IcuEvent Event, PlannedRun Run)> Pairs(IEnumerable<IcuEvent> events)
    {
        var runs = events
            .Where(e => e is { Category: "WORKOUT", Type: "Run", Name: not null, StartDateLocal.Length: >= 10 })
            .OrderBy(e => e.StartDateLocal, StringComparer.Ordinal)
            .Select(e => (Event: e, Run: One(e)))
            .ToList();

        // The plan begins at its first run named with minutes and kilometers.
        // An older workout on the calendar would move week 1.
        var first = runs.FindIndex(pair => pair.Run.Minutes is not null);
        return first < 0 ? [] : runs[first..];
    }

    private static PlannedRun One(IcuEvent e)
    {
        var name = NameFormat().Match(e.Name!);
        return new PlannedRun(
            e.StartDateLocal![..10],
            name.Success ? name.Groups["kind"].Value : e.Name!.Trim(),
            name.Success ? Whole(name.Groups["min"]) : null,
            name.Success ? Number(name.Groups["km"]) : null,
            Sets(e.Description ?? ""),
            e.Recorded);
    }

    /// <summary>
    /// The description's blocks. A block that opens with "Reps 8x" repeats.
    /// A line that is not a step is left out of the list of steps.
    /// </summary>
    internal static IReadOnlyList<PlannedSet> Sets(string description)
    {
        var sets = new List<PlannedSet>();
        foreach (var block in description.ReplaceLineEndings("\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var lines = block.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var times = lines.Length > 0 && Repeat().Match(lines[0]) is { Success: true } repeat
                ? Whole(repeat.Groups["times"]) ?? 1
                : 1;
            var steps = lines.Select(Step).OfType<PlannedStep>().ToList();
            if (steps.Count > 0) sets.Add(new PlannedSet(times, steps));
        }

        return sets;
    }

    private static PlannedStep? Step(string line)
    {
        var step = StepFormat().Match(line);
        if (!step.Success) return null;

        var amount = Whole(step.Groups["amount"]);
        var unit = step.Groups["unit"].Value;
        // A speed band is written faster end first. Older text has the slower end first.
        var first = Number(step.Groups["first"]);
        var second = Number(step.Groups["second"]) ?? first;
        var fast = Clock(step.Groups["fast"]);
        return new PlannedStep(
            step.Groups["text"].Value,
            unit switch { "h" => amount * 3600, "m" => amount * 60, "s" => amount, _ => null },
            unit switch { "km" => amount * 1000, "mtr" => amount, _ => null },
            first < second ? first : second,
            first < second ? second : first,
            fast,
            Clock(step.Groups["slow"]) ?? fast,
            step.Groups["intensity"] is { Success: true } intensity ? intensity.Value : null);
    }

    private static int? Whole(Group group) =>
        int.TryParse(group.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static double? Number(Group group) =>
        double.TryParse(group.ValueSpan, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>"5:40" as 340 seconds.</summary>
    private static int? Clock(Group group)
    {
        if (!group.Success) return null;
        var parts = group.Value.Split(':');
        return int.Parse(parts[0], CultureInfo.InvariantCulture) * 60 + int.Parse(parts[1], CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"^(?<kind>\S.*?) (?<min>[0-9]{1,4}) min \((?<km>[0-9]{1,3}(\.[0-9]{1,2})?) km\)\s*$", RegexOptions.ExplicitCapture | RegexOptions.NonBacktracking)]
    internal static partial Regex NameFormat();

    [GeneratedRegex(@"(^|\s)(?<times>[0-9]{1,3})x$", RegexOptions.ExplicitCapture | RegexOptions.NonBacktracking)]
    private static partial Regex Repeat();

    [GeneratedRegex(
        @"^- (?<text>\S.*?)(, (?<first>[0-9]{1,2}(\.[0-9])?)(-(?<second>[0-9]{1,2}(\.[0-9])?))? km/h)? (?<amount>[0-9]{1,5})(?<unit>h|m|s|km|mtr)( (?<fast>[0-9]{1,2}:[0-9]{2})(-(?<slow>[0-9]{1,2}:[0-9]{2}))?/km Pace)?(?<lap> press lap)?( intensity=(?<intensity>[a-z]{1,20}))?$",
        RegexOptions.ExplicitCapture | RegexOptions.NonBacktracking)]
    internal static partial Regex StepFormat();
}
