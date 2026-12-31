using aberaTech.Fitness.Data;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace aberaTech.Fitness.Api;

/// <summary>One day's weigh-in as Apple Health holds it: the last sample of that day on the phone.</summary>
public sealed record HealthWeight(string Date, double WeightKg, double? BodyFatPercent = null);

/// <summary>What the phone sends: the weigh-ins of its recent days.</summary>
public sealed record HealthWeightsUpload(IReadOnlyList<HealthWeight>? Weights);

/// <summary>What one run on the phone did when it had nothing to send or could not send.</summary>
/// <param name="Kind">What it read: <see cref="Weights"/>, or <see cref="Calories"/>. An app from before the calories names none and means weigh-ins.</param>
public sealed record HealthSyncReport(string? Outcome, string? Kind = null)
{
    public const string Weights = "weights";
    public const string Calories = "calories";
}

/// <summary>How many days were stored or changed, and how many already matched.</summary>
public sealed record HealthWeightsResult(int Saved, int Unchanged);

/// <summary>
/// Weigh-ins that reach abera.tech from Apple Health, through the paired
/// abera-alarms phone.
/// </summary>
/// <remarks>
/// Neb logs his weight in Lose It. Lose It writes it to Apple Health and
/// sends nothing to Garmin, so it never reached intervals.icu, and on
/// 2026-11-21 the newest weigh-in here was 83 days old. Apple Health has no
/// server API: only an app on the phone can read it, so the phone sends
/// what it reads.
///
/// One weigh-in a day, as the Log tab keeps them. A day already held takes
/// the phone's weight and keeps any body fat entered by hand. The phone
/// sends its last 30 days on every sync, so a repeat is the normal case and
/// costs nothing.
/// </remarks>
public static class HealthWeights
{
    /// <summary>More than a year of days in one request is not a sync.</summary>
    public const int MaxWeights = 400;

    /// <summary>The Log tab's own bounds for a weigh-in, in kilograms.</summary>
    public const double MinKg = 30;
    public const double MaxKg = 250;

    /// <summary>Checks the upload; null when it is good, the reason when it is not.</summary>
    public static string? Problem(HealthWeightsUpload upload, LocalDate today)
    {
        var weights = upload.Weights;
        if (weights is null || weights.Count == 0) return "No weigh-ins sent.";
        if (weights.Count > MaxWeights) return $"At most {MaxWeights} weigh-ins a request.";
        foreach (var weight in weights)
        {
            if (Parse(weight.Date) is not { } date) return $"Not a date: {weight.Date}.";
            // A day ahead allows for a phone in a zone east of the server's clock.
            if (date > today.PlusDays(1)) return $"A weigh-in from the future: {weight.Date}.";
            if (weight.WeightKg is <= MinKg or > MaxKg || double.IsNaN(weight.WeightKg)) return $"Implausible weigh-in on {weight.Date}.";
            if (weight.BodyFatPercent is { } fat && (fat is < MinFatPercent or > MaxFatPercent || double.IsNaN(fat))) return $"Implausible body fat on {weight.Date}.";
        }

        return weights.Select(w => Parse(w.Date)).Distinct().Count() == weights.Count ? null : "One weigh-in a day.";
    }

    /// <summary>The longest outcome the phone may report.</summary>
    public const int MaxOutcomeLength = 300;

    /// <summary>The body fat a scale may report, in percent. Outside it is a misread.</summary>
    public const double MinFatPercent = 2, MaxFatPercent = 60;

    /// <summary>Checks a phone's report; null when it is good, the reason when it is not.</summary>
    public static string? Problem(HealthSyncReport report) =>
        string.IsNullOrWhiteSpace(report.Outcome) ? "No outcome sent."
        : report.Outcome.Length > MaxOutcomeLength ? $"At most {MaxOutcomeLength} characters."
        : report.Kind is not (null or HealthSyncReport.Weights or HealthSyncReport.Calories) ? "Not a kind of report."
        : null;

    /// <summary>The SyncState row a report belongs to.</summary>
    public static string SourceOf(HealthSyncReport report) =>
        report.Kind == HealthSyncReport.Calories ? HealthCalories.SyncSource : SyncSource;

    /// <summary>
    /// Records what the phone's last run did, so a sync that stops shows on
    /// the Data tab. Until 2026-12-09 nothing recorded it: the phone sent
    /// nothing after 21 November, and the forecast went 18 days on old
    /// weigh-ins before anyone saw.
    /// </summary>
    public static async Task RecordAsync(
        FitnessDbContext database, string source, string outcome, Instant now, CancellationToken cancellationToken)
    {
        var state = await database.SyncStates.FindAsync([source], cancellationToken);
        if (state is null)
        {
            state = new SyncState { Source = source };
            database.SyncStates.Add(state);
        }

        state.LastRunAt = now;
        state.LastOutcome = outcome.Trim();
        await database.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The SyncState row for weigh-ins from the phone.</summary>
    public const string SyncSource = "apple-health";

    /// <summary>What a stored upload says on the Data tab.</summary>
    public static string Describe(HealthWeightsUpload upload, HealthWeightsResult result)
    {
        var newest = upload.Weights!.Select(w => w.Date.Trim()).Max();
        return $"{result.Saved} new, {result.Unchanged} already here. Newest weigh-in {newest}.";
    }

    /// <summary>Stores the upload, which <see cref="Problem"/> passed.</summary>
    public static async Task<HealthWeightsResult> ApplyAsync(
        FitnessDbContext database, HealthWeightsUpload upload, CancellationToken cancellationToken)
    {
        // Body fat from Apple Health is a scale's, so it is marked as one and
        // takes the DXA offset. The Withings app writes body fat to Apple
        // Health only with a Withings+ subscription (checked 2026-12-15), so
        // the Withings scale's body fat arrives through WithingsScaleImport instead.
        // A day without one keeps what it held, so a body fat typed on the
        // Log tab is never cleared by a weigh-in without one.
        var byDate = upload.Weights!.ToDictionary(w => Parse(w.Date)!.Value, w => (Kg: w.WeightKg, Fat: w.BodyFatPercent));
        var dates = byDate.Keys.ToList();
        var held = await database.BodyMetrics.Where(m => dates.Contains(m.Date)).ToDictionaryAsync(m => m.Date, cancellationToken);

        var saved = 0;
        foreach (var (date, (kg, fat)) in byDate)
        {
            if (held.TryGetValue(date, out var existing))
            {
                var sameWeight = Math.Abs(existing.WeightKg - kg) < 0.005;
                var sameFat = fat is null || (existing.BodyFatPercent is { } was && Math.Abs(was - fat.Value) < 0.05
                                              && existing.BodyFatSource == Domain.BodyFatCalibration.AppleHealth);
                if (sameWeight && sameFat) continue;
                existing.WeightKg = kg;
                if (fat is not null)
                {
                    existing.BodyFatPercent = fat;
                    existing.BodyFatSource = Domain.BodyFatCalibration.AppleHealth;
                }
            }
            else
            {
                database.BodyMetrics.Add(new BodyMetric
                {
                    Id = Guid.NewGuid(), Date = date, WeightKg = kg, BodyFatPercent = fat,
                    BodyFatSource = fat is null ? null : Domain.BodyFatCalibration.AppleHealth
                });
            }

            saved++;
        }

        if (saved > 0) await database.SaveChangesAsync(cancellationToken);
        return new HealthWeightsResult(saved, byDate.Count - saved);
    }

    internal static LocalDate? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var parsed = LocalDatePattern.Iso.Parse(value.Trim());
        return parsed.Success ? parsed.Value : null;
    }
}
