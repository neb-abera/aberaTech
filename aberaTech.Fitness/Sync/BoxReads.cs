using aberaTech.Fitness.Data;
using NodaTime;

namespace aberaTech.Fitness.Sync;

/// <summary>
/// The schedule of the reads the dev box makes for this site: Lose It's plan
/// and the Withings scale, each from a session only the box's Chrome holds.
/// </summary>
/// <remarks>
/// Neb asked on 16 Dec 2026 for such a read to run no more than once a day
/// and no less than once a week. A heartbeat reply orders a read when the
/// last one is a day old, and orders it again after 4 hours if none came
/// back. A box nobody starts sends no heartbeat, so the site starts it when
/// any read nears a week old (<c>BoxReadStarter</c>).
/// </remarks>
public static class BoxReads
{
    /// <summary>The SyncState row for the times abera.tech started the box for a read.</summary>
    public const string StartSource = "box-read-start";

    /// <summary>No more than once a day.</summary>
    public static readonly Duration Interval = Duration.FromHours(24);

    /// <summary>A read that was ordered and did not report is ordered again after this.</summary>
    public static readonly Duration Retry = Duration.FromHours(4);

    /// <summary>
    /// Past this since the last read, the site starts the box. A day short of
    /// a week, so a start that fails once still lands inside the week.
    /// </summary>
    public static readonly Duration StartBoxAfter = Duration.FromDays(6);

    /// <summary>A start that did not lead to a read is tried again after this.</summary>
    public static readonly Duration StartRetry = Duration.FromHours(12);

    /// <summary>Every read the box makes, by its SyncState row.</summary>
    public static readonly IReadOnlyList<string> Sources = [LoseItPlanImport.SyncSource, WithingsScaleImport.SyncSource];

    /// <summary>Whether the box should make a read on this heartbeat.</summary>
    public static bool Due(SyncState? state, Instant now) =>
        (state?.LastSuccessAt is not { } ok || now - ok >= Interval)
        && (state?.LastRunAt is not { } asked || now - asked >= Retry);

    /// <summary>Whether the site should start a parked box for a read.</summary>
    public static bool BoxStartDue(SyncState? state, SyncState? starts, Instant now) =>
        (state?.LastSuccessAt is not { } ok || now - ok >= StartBoxAfter)
        && (starts?.LastRunAt is not { } started || now - started >= StartRetry);

    /// <summary>Records a run of <paramref name="source"/>: when it ran, whether it worked, and what it found.</summary>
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
}
