using NodaTime;

namespace aberaTech.Scheduling.Calendar;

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
        Instant FailingUntil);

    private static readonly Memory Nothing = new([], null, Instant.MinValue, Instant.MinValue);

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

    internal void Learned(IReadOnlyList<Interval> busy, Interval range, Instant until) =>
        memory = new Memory(busy, range, until, Instant.MinValue);

    /// <summary>Records a failure and answers with the last known busy time.</summary>
    internal IReadOnlyList<Interval> Failed(Instant now)
    {
        var held = memory;
        memory = held with { FailingUntil = now + FailurePause };
        return held.Busy;
    }

    /// <summary>Forgets everything, for a calendar that was disconnected.</summary>
    internal void Clear() => memory = Nothing;
}
