namespace aberaTech.Fitness.IntervalsIcu;

/// <summary>
/// The intervals.icu account this deployment reads. Optional: without a key
/// the bridge is never mapped and the page says so.
/// </summary>
/// <remarks>
/// intervals.icu is the bridge to the watch. Garmin has no personal API and
/// Strava's now costs a subscription, but Garmin Connect pushes every
/// activity to intervals.icu through Garmin's own partner integration, and
/// intervals.icu's personal API is free: one key from Settings → Developer,
/// sent as basic auth. It also keeps the original FIT file, so what arrives
/// here is exactly what a manual upload would have been, with laps, sub-sport,
/// and all. The key is a container app secret, never appsettings.
/// </remarks>
public sealed class IntervalsIcuOptions
{
    public const string Section = "IntervalsIcu";

    /// <summary>The personal API key from intervals.icu Settings → Developer.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>The athlete the key belongs to; "0" means the key's own athlete.</summary>
    public string AthleteId { get; set; } = "0";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);

    /// <summary>
    /// `make up` and `make e2e`: the running plan is read from a made-up
    /// calendar in memory (<see cref="FakeIntervalsIcu"/>). Development only,
    /// and only with no key. Nothing is synced from it.
    /// </summary>
    public bool Fake { get; set; }

    /// <summary>Whether the plan is read from the made-up calendar.</summary>
    public bool ReadsFake(bool development) => development && Fake && !IsConfigured;

    /// <summary>
    /// Whether the server writes the plan's speeds to the calendar
    /// (PlanCalendarWrite). Unset means production only. A development copy
    /// that holds the real key reads the calendar and never writes it.
    /// </summary>
    public bool? WriteCalendar { get; set; }

    /// <summary>Whether the plan's speeds are written to the calendar this deployment reads.</summary>
    public bool WritesCalendar(bool production, bool development) =>
        (IsConfigured || ReadsFake(development)) && (WriteCalendar ?? (production && IsConfigured));
}
