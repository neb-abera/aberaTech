using System.Globalization;
using System.Text.RegularExpressions;

namespace aberaTech.Fitness.Plan;

/// <summary>What a step's name says about its pace.</summary>
public enum StepKind
{
    /// <summary>The step runs at a pace letter, and its numbers follow the VDOT.</summary>
    Paced,

    /// <summary>A stride, a walk, or a recovery jog. It has no pace letter and keeps its text and speed.</summary>
    Plain,

    /// <summary>A name this site does not know. The step keeps the calendar's numbers and is marked.</summary>
    Unknown,
}

/// <summary>A step's name, read.</summary>
/// <param name="Name">The name with its incline taken off, as the plan wrote it.</param>
/// <param name="Zone">The pace letter, for a paced step.</param>
/// <param name="RepeatMeters">The distance a repetition's name states, for "Run 200 in 55 s".</param>
public sealed record StepName(StepKind Kind, string Name, string? Zone = null, int? RepeatMeters = null);

/// <summary>
/// The one rule from a step's name to its pace letter. The week list, the
/// lag count, and the text written to the calendar all ask here.
/// </summary>
/// <remarks>
/// The plan's steps have seven names. Easy and Long, easy run at E. Moderate
/// runs at Mod. "Run 200 in 55 s" is a repetition at R. A stride, a walk to
/// recovery, and "Jog 200 in 90 s" have no letter. Daniels gives a stride and
/// a recovery by feel, so their text and speed stay as the calendar has them.
/// A step renamed by hand matches none of these and is left alone.
/// </remarks>
public static partial class StepNames
{
    public static StepName Read(string text)
    {
        var name = Incline().Replace(text, "");
        if (name is "Easy" or "Long, easy") return new StepName(StepKind.Paced, name, "E");
        if (name is "Moderate") return new StepName(StepKind.Paced, name, "Mod");

        if (Repetition().Match(name) is { Success: true } repetition)
        {
            return new StepName(
                StepKind.Paced, name, "R",
                int.Parse(repetition.Groups["meters"].ValueSpan, CultureInfo.InvariantCulture));
        }

        return name is "Stride, light and quick" or "Walk or jog to full recovery" || RecoveryJog().IsMatch(name)
            ? new StepName(StepKind.Plain, name)
            : new StepName(StepKind.Unknown, name);
    }

    /// <summary>A lettered step's text at an incline. intervals.icu reads a percent sign as a power target, so none is written.</summary>
    public static string AtIncline(string name, double gradePercent) =>
        string.Create(CultureInfo.InvariantCulture, $"{name}, incline {gradePercent:0.#}");

    /// <summary>A repetition's name: its distance and the time it takes at the slow end of R.</summary>
    public static string Repetition(int meters, int seconds) =>
        string.Create(CultureInfo.InvariantCulture, $"Run {meters} in {seconds} s");

    [GeneratedRegex(@", incline [0-9]{1,2}(\.[0-9])?$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex Incline();

    [GeneratedRegex(@"^Run (?<meters>[0-9]{1,5}) in [0-9]{1,4} s$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex Repetition();

    [GeneratedRegex(@"^Jog [0-9]{1,5} in [0-9]{1,4} s$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 100)]
    private static partial Regex RecoveryJog();
}
