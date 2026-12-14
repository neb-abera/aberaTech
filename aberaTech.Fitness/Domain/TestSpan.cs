namespace aberaTech.Fitness.Domain;

/// <summary>The part of a recording that is the test, and what the watch measured over it.</summary>
/// <param name="First">Index of the first lap of the test, in the order given.</param>
/// <param name="Last">Index of the last lap of the test.</param>
/// <param name="Seconds">The test's time, as the watch timed it.</param>
/// <param name="Meters">The distance the watch measured over the test, when every lap carried one.</param>
/// <param name="AverageHr">The heart rate over the test, each lap weighted by its time.</param>
public sealed record TestSpan(int First, int Last, double Seconds, double? Meters, int? AverageHr);

/// <summary>
/// Finds the test inside a recording from the workout steps the watch wrote
/// on its laps.
/// </summary>
/// <remarks>
/// A Garmin workout marks each lap with its step's intensity. A run from a
/// test workout is one recording: warm-up laps, the test, then cool-down
/// laps. The test is what lies between them. Neb asked on 2026-12-14 for
/// abera.tech to read warm-up, active and cool-down from Garmin, so a test
/// run needs no second save and no rename.
/// </remarks>
public static class TestSpans
{
    public const string Warmup = "warmup";
    public const string Cooldown = "cooldown";

    /// <summary>
    /// The laps between the leading warm-up laps and the trailing cool-down
    /// laps. Null when the laps mark neither, since then the whole recording
    /// is the test, or when nothing lies between them.
    /// </summary>
    public static TestSpan? Of(IReadOnlyList<LoggedLap> laps)
    {
        var first = 0;
        while (first < laps.Count && laps[first].Intensity == Warmup) first++;
        var last = laps.Count - 1;
        while (last >= first && laps[last].Intensity == Cooldown) last--;

        if (first == 0 && last == laps.Count - 1) return null;
        if (last < first) return null;

        double seconds = 0, meters = 0, weighted = 0, span = 0;
        var everyDistance = true;
        for (var i = first; i <= last; i++)
        {
            var lap = laps[i];
            seconds += lap.Seconds;
            if (lap.DistanceMeters is { } d) meters += d;
            else everyDistance = false;
            if (lap.AverageHr is > 0)
            {
                weighted += lap.AverageHr.Value * lap.Seconds;
                span += lap.Seconds;
            }
        }

        if (seconds <= 0) return null;
        return new TestSpan(
            first,
            last,
            seconds,
            everyDistance && meters > 0 ? meters : null,
            span > 0 ? (int)Math.Round(weighted / span) : null);
    }
}
