using aberaTech.Fitness.Data;
using NodaTime;

namespace aberaTech.Fitness.Domain;

/// <summary>How far the scale reads from DXA, and the arithmetic behind it.</summary>
/// <param name="ScanDate">The DXA scan the offset comes from.</param>
/// <param name="DxaPercent">The scan's body fat.</param>
/// <param name="ScaleDate">The scale weigh-in paired with it.</param>
/// <param name="ScalePercent">That weigh-in's body fat, as the scale read it.</param>
public sealed record BodyFatOffset(LocalDate ScanDate, double DxaPercent, LocalDate ScaleDate, double ScalePercent)
{
    /// <summary>Points added to every scale reading: DXA minus scale.</summary>
    public double Points => Math.Round(DxaPercent - ScalePercent, 2);
}

/// <summary>
/// Puts scale body fat on the DXA scale. A bioimpedance scale reads body fat
/// off by an amount that differs per person: individual limits of agreement
/// of 6 to 9 points against DXA (Bosy-Westphal 2008), and a Withings scale
/// read fat mass 3.7 kg low on average. That error is mostly a constant for
/// one person on one scale, so one DXA scan measures it and the scale tracks
/// the trend after.
/// </summary>
/// <remarks>
/// The newest scan that has a scale weigh-in within <see cref="PairingDays"/>
/// sets the offset, and it applies to every scale reading, before and after
/// the scan. A later scan measures the offset again and replaces it. Body fat
/// typed on the Log tab is a measurement in its own right and is never moved.
/// </remarks>
public static class BodyFatCalibration
{
    /// <summary>The farthest a scale weigh-in may sit from a scan and still pair with it.</summary>
    public const int PairingDays = 2;

    /// <summary>Where scale body fat comes from: the Withings API, or Apple Health from the phone.</summary>
    public const string Withings = "withings", AppleHealth = "apple-health";

    public static bool IsScale(string? source) => source is Withings or AppleHealth;

    /// <summary>The offset from the newest scan that pairs with a scale weigh-in, or null when none does.</summary>
    public static BodyFatOffset? Offset(IEnumerable<DxaScan> scans, IReadOnlyList<BodyMetric> metrics)
    {
        var scale = metrics.Where(m => m.BodyFatPercent is not null && IsScale(m.BodyFatSource)).ToList();
        foreach (var scan in scans.OrderByDescending(s => s.Date))
        {
            var paired = scale
                .Select(m => (Metric: m, Gap: Math.Abs(Period.Between(scan.Date, m.Date, PeriodUnits.Days).Days)))
                .Where(p => p.Gap <= PairingDays)
                // The same day first, then the scale reading before the scan,
                // which shares the scan's fasted morning more often than the
                // one after.
                .OrderBy(p => p.Gap)
                .ThenBy(p => p.Metric.Date > scan.Date)
                .Select(p => p.Metric)
                .FirstOrDefault();
            if (paired is not null) return new BodyFatOffset(scan.Date, scan.BodyFatPercent, paired.Date, paired.BodyFatPercent!.Value);
        }

        return null;
    }

    /// <summary>
    /// The weigh-ins with scale body fat moved by the offset. Copies, so a
    /// tracked entity is never changed by a read.
    /// </summary>
    public static IReadOnlyList<BodyMetric> Apply(IReadOnlyList<BodyMetric> metrics, BodyFatOffset? offset)
    {
        if (offset is null) return metrics;
        return metrics.Select(m => m.BodyFatPercent is { } fat && IsScale(m.BodyFatSource)
            ? new BodyMetric
            {
                Id = m.Id,
                Date = m.Date,
                WeightKg = m.WeightKg,
                BodyFatPercent = Math.Clamp(Math.Round(fat + offset.Points, 2), 2, 60),
                BodyFatSource = m.BodyFatSource
            }
            : m).ToList();
    }
}
