using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using aberaTech.Fitness.Withings;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace aberaTech.Fitness.Sync;

/// <summary>
/// What the dev box sends from the Withings web app: the getmeas answer as
/// it came, or the reason it could not read it.
/// </summary>
/// <param name="Measures">Withings' getmeas JSON for the last 30 days.</param>
/// <param name="Error">Why the box read nothing, such as signed-out; null when it read the answer.</param>
public sealed record WithingsRead(string? Measures, string? Error = null);

/// <summary>
/// The Withings scale's weigh-ins, read by the dev box from the owner's own
/// Withings session, stored one a day with the scale's body fat.
/// </summary>
public static class WithingsScaleImport
{
    /// <summary>The SyncState row for the scale.</summary>
    public const string SyncSource = "withings";

    /// <summary>
    /// The oldest weigh-in a read stores, as the phone's 30 days. An account
    /// set up with a weight typed in on day one returned a weigh-in dated 2018.
    /// </summary>
    public const int MaxAgeDays = 30;

    /// <summary>Reads the answer and stores its weigh-ins. Returns the outcome shown on the Data tab.</summary>
    /// <exception cref="WithingsException">The answer was a refusal or not Withings' answer at all.</exception>
    public static async Task<string> ApplyAsync(FitnessDbContext database, string measures, Instant now, CancellationToken cancellationToken)
    {
        var page = WithingsMeasures.Parse(measures);
        var oldest = now.InUtc().Date.PlusDays(-MaxAgeDays);
        var weighIns = WithingsWeighIns.Daily(page.Groups, page.TimeZone).Where(w => w.Date >= oldest).ToList();
        var saved = await StoreAsync(database, weighIns, cancellationToken);
        var outcome = weighIns.Count == 0
            ? "No weigh-ins in the last 30 days."
            : $"{saved} new or changed, {weighIns.Count - saved} already here. Newest weigh-in {weighIns[^1].Date:yyyy-MM-dd}.";
        await BoxReads.RecordAsync(database, SyncSource, outcome, now, success: true, cancellationToken);
        return outcome;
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
