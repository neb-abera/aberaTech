using NodaTime;

namespace aberaTech.Scheduling.Calendar;

/// <summary>Why the host's calendar is not being read.</summary>
public enum CalendarProblem
{
    /// <summary>Google refused the stored connection. Only connecting again helps.</summary>
    Refused,

    /// <summary>Google did not answer, or answered with an error. It may pass.</summary>
    Unreadable
}

/// <summary>
/// The last free/busy answer, shared by every request, and whether Google is
/// failing right now.
/// </summary>
/// <remarks>
/// A link sent to twenty-eight people at once should cost one call to Google.
/// One instance for the process holds that answer. The gate lets one request
/// ask while the rest wait for what it learns.
///
/// A failure is remembered too. Without that, each request in the line behind
/// a Google that hangs asked again and waited out its own timeout, so the
/// tenth visitor waited ten timeouts.
/// </remarks>
public sealed class GoogleBusyCache
{
    /// <summary>How long after a failure Google is left alone.</summary>
    internal static readonly Duration FailurePause = Duration.FromSeconds(30);

    internal SemaphoreSlim Gate { get; } = new(1, 1);

    /// <summary>One immutable value, so a request reading outside the gate sees all of it or none.</summary>
    private sealed record Memory(
        IReadOnlyList<Interval> Busy,
        Interval? Range,
        Instant Until,
        Instant FailingUntil,
        Instant AskedAt,
        CalendarProblem? Problem);

    private static readonly Memory Nothing = new([], null, Instant.MinValue, Instant.MinValue, Instant.MinValue, null);

    private volatile Memory memory = Nothing;

    /// <summary>
    /// What to use without asking Google, or null when it is time to ask.
    /// While Google fails, that is the last answer it gave, however old: time
    /// that was busy an hour ago most likely still is.
    /// </summary>
    internal IReadOnlyList<Interval>? Current(Interval wanted, Instant now)
    {
        var held = memory;
        var fresh = now < held.Until
                    && held.Range is { } range
                    && range.Start <= wanted.Start
                    && range.End >= wanted.End;

        return fresh || now < held.FailingUntil ? held.Busy : null;
    }

    /// <summary>What went wrong when Google was last asked. Null when it answered.</summary>
    internal CalendarProblem? Problem => memory.Problem;

    /// <summary>
    /// Whether <see cref="Problem"/> still holds: Google was asked since this
    /// connection was made, and within the last 30 s.
    /// </summary>
    internal bool IsProblemCurrent(Instant connectedAt, Instant now)
    {
        var held = memory;
        return held.AskedAt >= connectedAt && now < held.AskedAt + FailurePause;
    }

    internal void Learned(IReadOnlyList<Interval> busy, Interval range, Instant until, Instant now) =>
        memory = new Memory(busy, range, until, Instant.MinValue, now, null);

    /// <summary>Records that Google answers, and keeps the busy time already known.</summary>
    internal void Answered(Instant now) =>
        memory = memory with { FailingUntil = Instant.MinValue, AskedAt = now, Problem = null };

    /// <summary>Records a failure and answers with the last known busy time.</summary>
    internal IReadOnlyList<Interval> Failed(Instant now, CalendarProblem problem)
    {
        var held = memory;
        memory = held with { FailingUntil = now + FailurePause, AskedAt = now, Problem = problem };
        return held.Busy;
    }

    /// <summary>Forgets everything, for a calendar that was disconnected.</summary>
    internal void Clear() => memory = Nothing;
}
