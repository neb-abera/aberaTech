namespace aberaTech.Fitness.Domain;

/// <summary>One of Daniels' training intensities, as a pace band.</summary>
/// <param name="Zone">E, M, T, I or R, or Mod for his moderate pace.</param>
/// <param name="Name">The zone's full name.</param>
/// <param name="Purpose">What the zone is for, in one clause.</param>
/// <param name="FastSecPerKm">The fast end of the band.</param>
/// <param name="SlowSecPerKm">The slow end of the band.</param>
public sealed record TrainingPace(
    string Zone,
    string Name,
    string Purpose,
    double FastSecPerKm,
    double SlowSecPerKm);

/// <summary>
/// Daniels' five training paces, computed from the current VDOT.
/// </summary>
/// <remarks>
/// The most actionable number a VDOT gives is not a prediction but a
/// prescription: the pace each kind of training should happen at. The bands
/// are Daniels' published intensity ranges as fractions of VO2max (Easy
/// 59–74%, Marathon 75–84%, Threshold 83–88%, Interval 95–100%, Repetition
/// ~105–110%), inverted through the same oxygen-cost curve the VDOT score
/// comes from. Computed this way the paces land within a few seconds per
/// kilometer of Daniels' printed tables, which carry additional empirical
/// smoothing; treat these as bands, not laps to hit to the second.
///
/// Citation: <see cref="Citations.DanielsVdot"/>.
/// </remarks>
public static class TrainingPaces
{
    public static IReadOnlyList<TrainingPace> For(double vdot)
    {
        if (vdot <= 0) throw new ArgumentOutOfRangeException(nameof(vdot));

        return
        [
            Band(vdot, "E", "Easy", "aerobic base, where Zone 2 volume lives", 0.59, 0.74),
            Band(vdot, "M", "Marathon", "steady long efforts and ruck-pace calibration", 0.75, 0.84),
            Band(vdot, "T", "Threshold", "cruise intervals and tempo, comfortably hard", 0.83, 0.88),
            Band(vdot, "I", "Interval", "VO2max work, 3–5 minute repeats", 0.95, 1.00),
            Band(vdot, "R", "Repetition", "speed and economy, where strides live", 1.05, 1.10)
        ];
    }

    /// <summary>
    /// The paces a plan is run at: the five bands with Daniels' moderate
    /// pace after Easy, in the order his plan tables use them.
    /// </summary>
    public static IReadOnlyList<TrainingPace> ForPlan(double vdot)
    {
        var bands = For(vdot);
        return [bands[0], Moderate(vdot), .. bands.Skip(1)];
    }

    /// <summary>
    /// Daniels' moderate pace, Mod in the 4th edition's 1,500 m to 2-mile
    /// tables: about 20 to 30 seconds per mile faster than the runner's
    /// typical Easy and long-run pace (4th ed. pp. 181 and 184).
    /// </summary>
    /// <remarks>
    /// Daniels gives no number for "typical". Taking it as the middle of the
    /// Easy band is this site's reading. 20 to 30 s per mile is 12.4 to
    /// 18.6 s per km.
    /// </remarks>
    public static TrainingPace Moderate(double vdot)
    {
        var easy = For(vdot)[0];
        var typical = (easy.FastSecPerKm + easy.SlowSecPerKm) / 2;

        return new TrainingPace(
            "Mod", "Moderate", "steady running, 12 to 19 s per km faster than the middle of Easy",
            FastSecPerKm: typical - ModerateFastSecPerMile / KmPerMile,
            SlowSecPerKm: typical - ModerateSlowSecPerMile / KmPerMile);
    }

    private const double ModerateFastSecPerMile = 30;
    private const double ModerateSlowSecPerMile = 20;
    private const double KmPerMile = 1.609344;

    private static TrainingPace Band(
        double vdot, string zone, string name, string purpose, double lowFraction, double highFraction)
    {
        // Slower fraction of VO2max means a slower pace, so the low end of the
        // intensity band is the slow end of the pace band.
        return new TrainingPace(
            zone, name, purpose,
            FastSecPerKm: SecPerKmAt(vdot * highFraction),
            SlowSecPerKm: SecPerKmAt(vdot * lowFraction));
    }

    /// <summary>
    /// The pace whose oxygen cost equals <paramref name="vo2"/>. It is the Daniels
    /// &amp; Gilbert cost curve solved for velocity.
    /// </summary>
    private static double SecPerKmAt(double vo2)
    {
        // 0.000104·v² + 0.182258·v − (4.60 + vo2) = 0, taking the positive root.
        const double a = 0.000104;
        const double b = 0.182258;
        var c = -(4.60 + vo2);

        var metersPerMinute = (-b + Math.Sqrt(b * b - 4 * a * c)) / (2 * a);
        return 60_000.0 / metersPerMinute;
    }
}
