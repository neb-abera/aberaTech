using aberaTech.Fitness.Api;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using aberaTech.Fitness.Withings;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace aberaTech.Fitness.Sync;

public sealed record WithingsSyncOutcome(int Fetched, int Saved, string? Error);

/// <summary>
/// One pull from Withings: refresh the grant, read what changed since the last
/// run, and store one weigh-in a day with the scale's body fat.
/// </summary>
public sealed class WithingsSync(
    FitnessDbContext database,
    WithingsClient withings,
    IDataProtectionProvider protection,
    PosteriorCache cache,
    IOutputCacheStore pages,
    IClock clock,
    ILogger<WithingsSync> logger)
{
    /// <summary>The purpose the refresh token is sealed under.</summary>
    public const string ProtectorPurpose = "aberaTech.Fitness.WithingsRefreshToken";

    /// <summary>
    /// The oldest weigh-in a run stores, as the phone's 30 days. Withings
    /// returns anything modified since the last run, and an account set up
    /// with a weight typed in on day one returned a weigh-in dated 2018.
    /// </summary>
    public const int MaxAgeDays = 30;

    public const string NotConnected = "Withings is not connected. Connect it on the Data tab.";

    public async Task<WithingsSyncOutcome> RunAsync(CancellationToken cancellationToken)
    {
        // Nothing to run and nothing to record until the owner connects.
        var connection = await database.WithingsConnections.SingleOrDefaultAsync(c => c.Id == 1, cancellationToken);
        if (connection is null) return new WithingsSyncOutcome(0, 0, NotConnected);

        var state = await database.SyncStates.SingleOrDefaultAsync(s => s.Source == SyncSchedule.WithingsSource, cancellationToken);
        if (state is null)
        {
            state = new SyncState { Source = SyncSchedule.WithingsSource };
            database.SyncStates.Add(state);
        }

        var now = clock.GetCurrentInstant();
        state.LastRunAt = now;

        try
        {
            var protector = protection.CreateProtector(ProtectorPurpose);
            var tokens = await withings.RefreshAsync(protector.Unprotect(connection.ProtectedRefreshToken), cancellationToken);

            // Saved before the read: the old refresh token lapses 8 hours
            // after this one is issued, and a read that fails must not lose it.
            connection.ProtectedRefreshToken = protector.Protect(tokens.RefreshToken);
            await database.SaveChangesAsync(cancellationToken);

            var since = connection.LastUpdate ?? (now - Duration.FromDays(MaxAgeDays)).ToUnixTimeSeconds();
            var (groups, zone, updateTime) = await withings.MeasuresSinceAsync(tokens.AccessToken, since, cancellationToken);

            var oldest = now.InUtc().Date.PlusDays(-MaxAgeDays);
            var weighIns = WithingsWeighIns.Daily(groups, zone).Where(w => w.Date >= oldest).ToList();
            var saved = await StoreAsync(database, weighIns, cancellationToken);

            connection.LastUpdate = updateTime ?? now.ToUnixTimeSeconds();
            state.LastSuccessAt = now;
            state.LastOutcome = weighIns.Count == 0
                ? "No new weigh-ins."
                : $"{saved} new, {weighIns.Count - saved} already here. Newest weigh-in {weighIns[^1].Date:yyyy-MM-dd}.";
            await database.SaveChangesAsync(cancellationToken);

            if (saved > 0)
            {
                cache.Invalidate();
                await pages.EvictFitnessAsync();
            }

            return new WithingsSyncOutcome(weighIns.Count, saved, null);
        }
        catch (Exception exception) when (SyncFailure.Counts(exception, cancellationToken))
        {
            logger.LogWarning(exception, "Withings sync failed.");
            var outcome = exception switch
            {
                WithingsException withingsError => withingsError.Message,
                // The Data Protection keys changed, so the sealed grant cannot be opened.
                System.Security.Cryptography.CryptographicException => "The stored Withings sign-in cannot be read. Connect Withings again.",
                _ => SyncFailure.Describe("Withings", exception)
            };
            await SyncFailure.RecordAsync(database, SyncSchedule.WithingsSource, now, outcome, cancellationToken);
            return new WithingsSyncOutcome(0, 0, outcome);
        }
    }

    /// <summary>
    /// One row a day. The scale's weight replaces the day's weight. Its body
    /// fat replaces the day's body fat when it has one, so a body fat typed on
    /// the Log tab survives a weigh-in without one.
    /// </summary>
    public static async Task<int> StoreAsync(FitnessDbContext database, IReadOnlyList<ScaleWeighIn> weighIns, CancellationToken cancellationToken)
    {
        if (weighIns.Count == 0) return 0;
        var dates = weighIns.Select(w => w.Date).ToList();
        var held = await database.BodyMetrics.Where(m => dates.Contains(m.Date)).ToDictionaryAsync(m => m.Date, cancellationToken);

        var saved = 0;
        foreach (var weighIn in weighIns)
        {
            if (held.TryGetValue(weighIn.Date, out var existing))
            {
                var sameWeight = Math.Abs(existing.WeightKg - weighIn.WeightKg) < 0.005;
                var sameFat = weighIn.BodyFatPercent is null
                              || (existing.BodyFatPercent is { } was && Math.Abs(was - weighIn.BodyFatPercent.Value) < 0.05
                                  && existing.BodyFatSource == BodyFatCalibration.Withings);
                if (sameWeight && sameFat) continue;
                existing.WeightKg = weighIn.WeightKg;
                if (weighIn.BodyFatPercent is { } fat)
                {
                    existing.BodyFatPercent = fat;
                    existing.BodyFatSource = BodyFatCalibration.Withings;
                }
            }
            else
            {
                database.BodyMetrics.Add(new BodyMetric
                {
                    Id = Guid.NewGuid(),
                    Date = weighIn.Date,
                    WeightKg = weighIn.WeightKg,
                    BodyFatPercent = weighIn.BodyFatPercent,
                    BodyFatSource = weighIn.BodyFatPercent is null ? null : BodyFatCalibration.Withings
                });
            }

            saved++;
        }

        if (saved > 0) await database.SaveChangesAsync(cancellationToken);
        return saved;
    }
}
