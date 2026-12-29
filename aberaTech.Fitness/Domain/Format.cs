using System.Globalization;

namespace aberaTech.Fitness.Domain;

/// <summary>Number-to-words helpers the calculation traces share.</summary>
internal static class Format
{
    /// <summary>Seconds as m:ss, or h:mm:ss once an hour is involved.</summary>
    public static string Clock(double totalSeconds)
    {
        var seconds = (int)Math.Round(totalSeconds);
        var hours = seconds / 3600;
        var minutes = seconds % 3600 / 60;
        var rest = seconds % 60;
        return hours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours}:{minutes:00}:{rest:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes}:{rest:00}");
    }

    /// <summary>
    /// A fraction as a percentage. Written out rather than using the "P"
    /// format, which under the invariant culture renders "3 %".
    /// </summary>
    public static string Percent(double fraction, int decimals = 0) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{Math.Round(fraction * 100, decimals).ToString($"0.{new string('0', decimals)}".TrimEnd('.'), CultureInfo.InvariantCulture)}%");

    /// <summary>Seconds per kilometer as m:ss.</summary>
    public static string Pace(double secPerKm) => Clock(secPerKm);

    /// <summary>Seconds per mile, as goals are stored, printed per kilometer.</summary>
    public static string PaceFromMile(double secPerMile) => string.Create(
        CultureInfo.InvariantCulture, $"{Clock(secPerMile * 1000 / Vdot.MileMeters)}/km");

    /// <summary>Meters as the unit an athlete would say it in.</summary>
    public static string Distance(double meters)
    {
        // Miles only for a mile distance (whole or half), as the page's own
        // formatter does. The old test passed any distance within 0.005 mi of
        // two decimals, so the 3200 m read "1.99-mile".
        var miles = meters / Vdot.MileMeters;
        if (Math.Abs(miles * 2 - Math.Round(miles * 2)) < 0.002 && miles >= 0.5)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{miles:0.#}-mile");
        }

        var km = meters / 1000;
        if (Math.Abs(km - Math.Round(km)) < 0.002) return string.Create(CultureInfo.InvariantCulture, $"{Math.Round(km):0} km");
        return km >= 10
            ? string.Create(CultureInfo.InvariantCulture, $"{km:0.#} km")
            : string.Create(CultureInfo.InvariantCulture, $"{meters:0} m");
    }
}
