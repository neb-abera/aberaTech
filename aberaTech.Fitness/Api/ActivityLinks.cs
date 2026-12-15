using aberaTech.Fitness.Data;
using aberaTech.Fitness.IntervalsIcu;

namespace aberaTech.Fitness.Api;

/// <summary>Where a stored activity can be opened in the service it came from.</summary>
public static class ActivityLinks
{
    /// <summary>
    /// An archive row without a Garmin id is keyed by its start in Unix
    /// seconds, about 1.8 billion today. Garmin's recent activity ids are
    /// above ten billion. A key below that cannot be told from a start time,
    /// so it gets no link.
    /// </summary>
    private const long MinGarminActivityId = 10_000_000_000;

    public static string? For(Activity? activity)
    {
        if (activity?.ExternalId is not { } key) return null;
        if (activity.Source == IntervalsIcuMapping.Source && key.StartsWith("intervals:", StringComparison.Ordinal))
        {
            return $"https://intervals.icu/activities/{Uri.EscapeDataString(key["intervals:".Length..])}";
        }
        if (activity.Source == "garmin-export" && key.StartsWith("garmin:", StringComparison.Ordinal)
            && long.TryParse(key["garmin:".Length..], out var id) && id >= MinGarminActivityId)
        {
            return $"https://connect.garmin.com/modern/activity/{id}";
        }
        return null;
    }
}
