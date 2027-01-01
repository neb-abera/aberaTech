namespace aberaTech.Fitness.Plan;

/// <summary>How far the calendar's own numbers are behind the VDOT today.</summary>
/// <param name="Runs">Runs dated today or later with a lettered step the calendar has at other numbers.</param>
/// <param name="UnknownSteps">Steps dated today or later whose name this site does not know.</param>
/// <param name="Was">An Easy step as the calendar has it, when a run is behind.</param>
/// <param name="Now">The same step at the VDOT today.</param>
public sealed record CalendarLag(int Runs, int UnknownSteps, PlannedStep? Was, PlannedStep Now);

/// <summary>The plan as the site prints it, and how far the calendar is behind it.</summary>
public sealed record PlanOfToday(IReadOnlyList<PlannedRun> Runs, CalendarLag Behind);

/// <summary>
/// The plan's runs with each lettered step's speed, pace, and repetition
/// time taken from <see cref="PlanTargets"/>, the function the pace table
/// prints from. A run dated before today keeps the calendar's text, because
/// that text is the record of what was run.
/// </summary>
/// <remarks>
/// The calendar's step text holds numbers written from the VDOT of the day
/// they were written. On 31 Dec 2026 the week list printed those above a
/// pace table computed from the VDOT that day, and the two gave different
/// speeds for Easy. The minutes, the repeats, the order of the steps, and each
/// step's name stay as the calendar has them. Only numbers change.
/// </remarks>
public static class PlanSpeeds
{
    /// <param name="today">The reader's day, yyyy-MM-dd. A run on it or after it follows the VDOT.</param>
    public static PlanOfToday At(IReadOnlyList<PlannedRun> runs, double vdot, double gradePercent, string today)
    {
        var targets = PlanTargets.For(vdot, gradePercent).ToDictionary(target => target.Zone);
        var easy = targets["E"];

        var behind = 0;
        var unknown = 0;
        PlannedStep? was = null;
        var printed = new List<PlannedRun>(runs.Count);

        foreach (var run in runs)
        {
            var ahead = string.CompareOrdinal(run.Date, today) >= 0;
            var late = false;

            PlannedStep One(PlannedStep step)
            {
                var name = StepNames.Read(step.Text);
                var read = step with { Zone = name.Zone, Unknown = name.Kind == StepKind.Unknown };
                if (!ahead) return read;

                if (name.Kind == StepKind.Unknown) unknown++;
                if (name.Kind != StepKind.Paced) return read;

                var now = Step(read, name, targets[name.Zone!], gradePercent);
                if (now != read)
                {
                    late = true;
                    if (name.Zone == "E") was ??= read;
                }

                return now;
            }

            var sets = run.Sets
                .Select(set => new PlannedSet(set.Times, [.. set.Steps.Select(One)]))
                .ToArray();

            if (late) behind++;
            printed.Add(run with
            {
                Sets = sets,
                Kilometers = ahead ? Kilometers(sets, easy) ?? run.Kilometers : run.Kilometers,
            });
        }

        var easyNow = Step(
            new PlannedStep("Easy", null, null, null, null, null, null, null, "E"),
            new StepName(StepKind.Paced, "Easy", "E"), easy, gradePercent);
        return new PlanOfToday(printed, new CalendarLag(behind, unknown, behind > 0 ? was : null, easyNow));
    }

    /// <summary>
    /// A lettered step at a target. A repetition runs at one speed, the slow
    /// end of its pace, and its name states the time that speed gives.
    /// </summary>
    public static PlannedStep Step(PlannedStep step, StepName name, PaceTarget target, double gradePercent)
    {
        if (name.RepeatMeters is { } named)
        {
            var meters = step.Meters ?? named;
            return step with
            {
                Text = StepNames.AtIncline(StepNames.Repetition(meters, target.Repeat(meters).SlowSeconds), gradePercent),
                KmhLow = target.KmhLow,
                KmhHigh = target.KmhLow,
                PaceFast = target.PaceFast,
                PaceSlow = target.PaceSlow,
            };
        }

        return step with
        {
            Text = StepNames.AtIncline(name.Name, gradePercent),
            KmhLow = target.KmhLow,
            KmhHigh = target.KmhHigh,
            PaceFast = target.PaceFast,
            PaceSlow = target.PaceSlow,
        };
    }

    /// <summary>
    /// A run's distance, as an estimate. A step set by meters counts its
    /// meters. A step set by time counts the middle of its pace. A stride or
    /// a walk has no pace and counts at the slow end of Easy.
    /// </summary>
    private static double? Kilometers(IReadOnlyList<PlannedSet> sets, PaceTarget easy)
    {
        var meters = sets.Sum(set => set.Times * set.Steps.Sum(step => Meters(step, easy)));
        return meters > 0 ? Math.Round(meters / 1000, 1, MidpointRounding.AwayFromZero) : null;
    }

    private static double Meters(PlannedStep step, PaceTarget easy)
    {
        if (step.Meters is { } meters) return meters;
        if (step.Seconds is not { } seconds) return 0;

        var pace = step is { PaceFast: { } fast, PaceSlow: { } slow } ? (fast + slow) / 2.0 : easy.PaceSlow;
        return seconds * 1000.0 / pace;
    }
}
