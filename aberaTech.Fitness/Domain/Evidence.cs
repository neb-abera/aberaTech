using NodaTime;

namespace aberaTech.Fitness.Domain;

/// <summary>One calendar month of running, and whether the fit reads it.</summary>
/// <param name="Runs">Days with a run that month.</param>
/// <param name="Counts">Whether any of the month's running is inside the evidence.</param>
/// <param name="Why">The reason, in words a page can show.</param>
public sealed record EvidenceMonth(int Year, int Month, int Runs, bool Counts, string Why);

/// <summary>A break in running long enough to end a block of training.</summary>
public sealed record TrainingBreak(LocalDate LastRun, LocalDate NextRun)
{
    public int Days => Period.Between(LastRun, NextRun, PeriodUnits.Days).Days;
}

/// <summary>
/// Which of the athlete's history is evidence about how he responds to
/// training, as one rule every view reads.
/// </summary>
/// <param name="Since">The first day that counts, or null when nothing does yet.</param>
/// <param name="StartTest">The race or time trial the evidence starts at.</param>
/// <param name="Tests">Every race and named time trial inside the evidence, oldest first.</param>
/// <param name="LastBreak">The last break before the start test, when there was one.</param>
/// <param name="Months">Every month with a run, oldest first, each marked.</param>
/// <param name="Why">The rule applied to this record, in one paragraph.</param>
public sealed record EvidenceWindow(
    LocalDate? Since,
    Effort? StartTest,
    IReadOnlyList<Effort> Tests,
    TrainingBreak? LastBreak,
    IReadOnlyList<EvidenceMonth> Months,
    string Why)
{
    /// <summary>Whether a day's training is inside the evidence.</summary>
    public bool Covers(LocalDate date) => Since is { } since && date >= since;
}

/// <summary>
/// The rule for which history counts as evidence of dose-response.
/// </summary>
/// <remarks>
/// A month of running is evidence about how an athlete responds to training
/// only when the model knows where his fitness stood when it began. That is a
/// race or a time trial he ran and named. Sporadic running before one carries
/// no measured level, and improvement during a return is detraining unwinding
/// rather than a training response. So the evidence starts at the first race
/// or named time trial after the last break of <see cref="BreakDays"/> days or
/// more without a run. Every later test, and every month of running after the
/// start test, counts. A new break ends the block, and the next test starts a
/// new one.
///
/// An AFT 2-mile is run after four other events and only ever sets a floor
/// (Neb, 2026-11-13), so it never starts or enters the evidence. A VDOT typed
/// into the profile is not a test he ran. Neb set the 5-mile time trial of
/// 2026-12-03 as the start on 2026-12-14: "the 5 mile time trial should be
/// treated as such, and that should be the anchor that the predictions base
/// off of as I go forward and grow more consistent."
/// </remarks>
public static class Evidence
{
    /// <summary>
    /// Days without a run that end a block of training. Two to four weeks
    /// off costs 4 to 14% of VO2max (Mujika and Padilla 2000), so a level
    /// measured before such a break no longer describes the athlete after it.
    /// </summary>
    public const int BreakDays = 14;

    /// <summary>Whether an effort is a test he ran and named: a race or a time trial, run fresh.</summary>
    public static bool IsTest(Effort effort) => effort.Kind is EffortKind.Recording or EffortKind.Entered;

    public static EvidenceWindow For(IReadOnlyList<Effort> efforts, IReadOnlyList<LocalDate> runDates)
    {
        var tests = efforts.Where(IsTest).OrderBy(e => e.Date).ToArray();

        // A race entered by hand is a day of running too, recorded or not.
        var days = runDates.Concat(tests.Select(t => t.Date)).Distinct().OrderBy(d => d).ToArray();

        TrainingBreak? Break(LocalDate until)
        {
            TrainingBreak? last = null;
            for (var i = 1; i < days.Length && days[i] <= until; i++)
            {
                var gap = new TrainingBreak(days[i - 1], days[i]);
                if (gap.Days >= BreakDays) last = gap;
            }

            return last;
        }

        // The block running now begins after the last break in the log.
        var blockBreak = days.Length > 0 ? Break(days[^1]) : null;
        var blockStart = blockBreak?.NextRun ?? LocalDate.MinIsoValue;

        var start = tests.FirstOrDefault(t => t.Date >= blockStart);
        if (start is null)
        {
            var reason = tests.Length == 0
                ? "No race or named time trial is recorded, so none of your running is evidence yet. The rate and responsiveness are the literature's. Run a race or a time trial and name it, and the evidence starts there."
                : Text($"No race or named time trial since your last break of {blockBreak!.Days} days without a run ({blockBreak.LastRun:yyyy-MM-dd} to {blockBreak.NextRun:yyyy-MM-dd}), so none of your running is evidence yet. Run a race or a time trial and name it, and the evidence starts there.");
            return new EvidenceWindow(null, null, [], blockBreak, MonthsOf(days, null, null), reason);
        }

        var since = start.Date;
        var counted = tests.Where(t => t.Date >= since).ToArray();
        var before = Break(since);

        var why = before is null
            ? Text($"The evidence starts at your {start.Name} of {since:yyyy-MM-dd}, your first race or named time trial. Running before it had no measured level, so it does not count. Every month of running after it counts, and every later race or time trial. A break of {BreakDays} days or more without a run ends the block, and the next test starts a new one.")
            : Text($"The evidence starts at your {start.Name} of {since:yyyy-MM-dd}, your first race or named time trial since your last break of {before.Days} days without a run ({before.LastRun:yyyy-MM-dd} to {before.NextRun:yyyy-MM-dd}). Running before it had no measured level, so it does not count. Every month of running after it counts, and every later race or time trial. A break of {BreakDays} days or more without a run ends the block, and the next test starts a new one.");

        return new EvidenceWindow(since, start, counted, before, MonthsOf(days, since, start), why);
    }

    private static IReadOnlyList<EvidenceMonth> MonthsOf(IReadOnlyList<LocalDate> days, LocalDate? since, Effort? start) =>
        days
            .GroupBy(d => (d.Year, d.Month))
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var all = g.Count();
                var inside = since is { } s ? g.Count(d => d >= s) : 0;
                var why = since is null
                    ? "no race or time trial starts the evidence yet"
                    : inside == all
                        ? "after the start test"
                        : inside > 0
                            ? Text($"{inside} of {all} days with a run are on or after the start test")
                            : Text($"before your {start!.Name} of {since:yyyy-MM-dd}");
                return new EvidenceMonth(g.Key.Year, g.Key.Month, all, inside > 0, why);
            })
            .ToArray();

    private static string Text(FormattableString text) => FormattableString.Invariant(text);
}
