using aberaTech.Fitness.Api;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.IntervalsIcu;
using aberaTech.Fitness.Plan;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;
using NodaTime.Text;

namespace aberaTech.Fitness.Sync;

/// <summary>What the last pass wrote from, kept for the life of the process.</summary>
public sealed class PlanWriteMemory
{
    /// <summary>The VDOT and the incline of the last pass that finished. Null after a start.</summary>
    public (double Vdot, double GradePercent)? Written { get; set; }

    /// <summary>The fitness cache's eviction count when the VDOT on file was last read.</summary>
    public long? Seen { get; set; }
}

/// <summary>
/// Writes the plan's speeds, paces, and repetition times to the intervals.icu
/// calendar, so the watch shows what the site prints. Registered only where
/// <see cref="IntervalsIcuOptions.WritesCalendar"/> says so: production, or a
/// copy told to.
/// </summary>
/// <remarks>
/// A pass reads the calendar once and writes each run dated today or later
/// whose text differs (<see cref="CalendarText"/>). It runs when the VDOT or
/// the incline on file changes, once after a start, and once a day, which
/// brings a run added or typed over by hand into line. A profile with no
/// measured VDOT is never written: its VDOT is the default, and a calendar
/// is not rewritten from a default. A write that fails stops the pass. The
/// next pass reads the calendar again and writes what is still behind.
/// Today is the day in the time zone intervals.icu holds for the athlete,
/// the zone the calendar's own days are in. A calendar that names none is
/// read in <see cref="Withings.WithingsWeighIns.FallbackZone"/>.
/// </remarks>
public sealed class PlanCalendarWrite(
    FitnessDbContext database,
    IntervalsIcuClient icu,
    PlanWriteMemory memory,
    IOutputCacheStore pages,
    IClock clock,
    ILogger<PlanCalendarWrite> logger)
{
    /// <summary>The words the page shows, or null when no pass was due.</summary>
    /// <param name="state">The last pass, as the worker read it at the start of this tick.</param>
    public async Task<string?> RunAsync(SyncState? state, CancellationToken cancellationToken)
    {
        var now = clock.GetCurrentInstant();
        var scheduled = SyncSchedule.IsDue(SyncSchedule.PlanWriteSource, state?.LastRunAt, state?.LastSuccessAt, now);
        var failing = state is { LastRunAt: not null } && state.LastSuccessAt != state.LastRunAt;

        // Every change to what the pages show evicts the fitness cache, a new
        // VDOT included. An unchanged count means an unchanged VDOT, with no
        // read of the training history. A failed pass waits for its retry time.
        var evictions = (pages as FitnessOutputCache.EvictionAwareStore)?.Evictions;
        if (!scheduled && (failing || (evictions is not null && evictions == memory.Seen))) return null;

        var history = await TrainingHistory.LoadAsync(database, cancellationToken);
        memory.Seen = evictions;
        if (history.Row.VdotMeasuredOn is null) return null;

        var pair = (Vdot: history.Row.StartVdot, GradePercent: PlanTargets.Grade(history.Row.TreadmillGradePercent));
        if (!scheduled && memory.Written == pair) return null;

        try
        {
            var named = await icu.TimeZoneAsync(cancellationToken);
            var zone = (named is null ? null : DateTimeZoneProviders.Tzdb.GetZoneOrNull(named))
                       ?? DateTimeZoneProviders.Tzdb[Withings.WithingsWeighIns.FallbackZone];
            var today = now.InZone(zone).Date;
            var events = await icu.EventsAsync(
                today.PlusDays(-RunPlanEndpoints.DaysBack), today.PlusDays(RunPlanEndpoints.DaysAhead), cancellationToken);
            var edits = CalendarText.Edits(events, pair.Vdot, pair.GradePercent, LocalDatePattern.Iso.Format(today));

            foreach (var edit in edits)
            {
                await icu.UpdateEventAsync(edit.Id, edit.Name, edit.Description, cancellationToken);
            }

            var outcome = edits.Count == 1 ? "1 run written" : $"{edits.Count} runs written";
            database.ChangeTracker.Clear();
            var row = await database.SyncStates.SingleOrDefaultAsync(s => s.Source == SyncSchedule.PlanWriteSource, cancellationToken);
            if (row is null)
            {
                row = new SyncState { Source = SyncSchedule.PlanWriteSource };
                database.SyncStates.Add(row);
            }

            row.LastRunAt = now;
            row.LastSuccessAt = now;
            row.LastOutcome = outcome;
            await database.SaveChangesAsync(cancellationToken);

            memory.Written = pair;
            await pages.EvictFitnessAsync();
            return outcome;
        }
        catch (Exception exception) when (SyncFailure.Counts(exception, cancellationToken))
        {
            logger.LogWarning(exception, "The plan's write to intervals.icu failed.");
            var outcome = SyncFailure.Describe("intervals.icu", exception);
            await SyncFailure.RecordAsync(database, SyncSchedule.PlanWriteSource, now, outcome, cancellationToken);
            await pages.EvictFitnessAsync();
            return outcome;
        }
    }
}
