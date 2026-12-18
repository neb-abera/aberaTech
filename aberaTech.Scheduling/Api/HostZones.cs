using aberaTech.Scheduling.Alerts;
using aberaTech.Scheduling.Data;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace aberaTech.Scheduling.Api;

/// <summary>
/// The zone a text to the host is written in: where the host is now.
/// </summary>
/// <remarks>
/// The paired phone's zone first, as the alarms and cloud routines use. Then
/// the zone the weekly hours are written in. Then the configured zone. A fixed
/// setting alone wrote "Canceled: 3:00 PM +03." to the host in Washington on
/// 16 November 2026, three days after leaving Jordan, for a 7:00 AM booking.
/// </remarks>
public static class HostZones
{
    public static async Task<DateTimeZone> CurrentAsync(
        SchedulingDbContext database,
        SchedulingOptions options,
        CancellationToken cancellationToken)
    {
        if (await new DatabaseAlertDeviceStore(database).LatestTimeZoneAsync(cancellationToken) is { } phone
            && DateTimeZoneProviders.Tzdb.GetZoneOrNull(phone) is { } phoneZone)
        {
            return phoneZone;
        }

        var hours = await database.AvailabilityRules
            .AsNoTracking()
            .Where(rule => rule.Active)
            .Select(rule => rule.ZoneId)
            .FirstOrDefaultAsync(cancellationToken);

        return (hours is null ? null : DateTimeZoneProviders.Tzdb.GetZoneOrNull(hours)) ?? options.HostZone;
    }
}
