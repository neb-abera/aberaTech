using NodaTime;

namespace aberaTech.Fitness.Withings;

/// <summary>One day's weigh-in from the scale.</summary>
/// <param name="Date">The day in the zone the Withings account is set to.</param>
/// <param name="WeightKg">The weight.</param>
/// <param name="BodyFatPercent">The scale's body fat, before any DXA offset. Null when the scale gave none.</param>
public sealed record ScaleWeighIn(LocalDate Date, double WeightKg, double? BodyFatPercent);

/// <summary>Turns Withings measurement groups into one weigh-in a day, the way the Log tab keeps them.</summary>
public static class WithingsWeighIns
{
    /// <summary>The zone a weigh-in is dated in when the account names none: home.</summary>
    public const string FallbackZone = "America/New_York";

    /// <summary>
    /// The last step on the scale each day that carries a weight. A second step
    /// the same morning replaces the first, as a second weigh-in on the phone
    /// does. Body fat comes from that same step, so the two always agree.
    /// </summary>
    public static IReadOnlyList<ScaleWeighIn> Daily(IEnumerable<WithingsGroup> groups, string? zoneId)
    {
        var zone = (zoneId is null ? null : DateTimeZoneProviders.Tzdb.GetZoneOrNull(zoneId))
                   ?? DateTimeZoneProviders.Tzdb[FallbackZone];

        return groups
            .Where(g => g.Measures.TryGetValue(WithingsMeasures.Weight, out var kg) && kg > 0)
            .GroupBy(g => g.Taken.InZone(zone).Date)
            .Select(day =>
            {
                var last = day.MaxBy(g => g.Taken)!;
                double? fat = last.Measures.TryGetValue(WithingsMeasures.FatRatio, out var ratio) && ratio > 0 ? Math.Round(ratio, 2) : null;
                return new ScaleWeighIn(day.Key, Math.Round(last.Measures[WithingsMeasures.Weight], 3), fat);
            })
            .OrderBy(w => w.Date)
            .ToList();
    }
}
