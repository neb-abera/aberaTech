namespace aberaTech.Fitness.Domain;

/// <summary>
/// How a change in body mass moves running performance.
/// </summary>
/// <remarks>
/// VDOT is oxygen uptake <i>per kilogram</i>. Losing fat mass leaves the
/// engine's absolute output (litres of O2 per minute) essentially unchanged
/// while shrinking the denominator, so relative VO2max (and therefore VDOT)
/// scales with the inverse of mass: VDOT' = VDOT × (m₀ / m₁). The experimental
/// anchor is Cureton &amp; Sparling's added-load studies, where each 1% of
/// added mass cost close to 1% of relative VO2max and a measurable slice of
/// 12-minute-run distance.
///
/// The scaling only describes fat-mass change. Starve off muscle and the
/// numerator falls with the denominator. Cureton and Sparling tested 7.5%
/// added weight for one test. Up to 16 Dec 2026 the adjustment stopped at
/// ±10% of current mass. Neb asked that day for the model to answer past
/// that and say so: <see cref="Disclaimer"/> names a change past the tested
/// 7.5%, and the page shows it beside the number. It is symmetric: gaining
/// mass costs exactly what losing it buys.
///
/// Citations: <see cref="Citations.CuretonSparling"/>, <see cref="Citations.DanielsVdot"/>.
/// </remarks>
public static class BodyMass
{
    /// <summary>The share of body mass Cureton and Sparling changed: 7.5% added for one test.</summary>
    public const double TestedFraction = 0.075;

    /// <summary>Pounds as kilograms, for text: the models hold pounds and every line the page prints is metric.</summary>
    public static double Kg(double pounds) => pounds / PoundsPerKg;

    /// <summary>
    /// The VDOT after moving from <paramref name="currentKg"/> to
    /// <paramref name="targetKg"/>, all else equal.
    /// </summary>
    public static double AdjustVdot(double vdot, double currentKg, double targetKg)
    {
        if (vdot <= 0) throw new ArgumentOutOfRangeException(nameof(vdot));
        if (currentKg <= 0) throw new ArgumentOutOfRangeException(nameof(currentKg));
        if (targetKg <= 0) throw new ArgumentOutOfRangeException(nameof(targetKg));

        return vdot * (currentKg / targetKg);
    }

    /// <summary>Whether a move from one mass to another is past the change the research tested.</summary>
    public static bool BeyondEvidence(double currentKg, double targetKg) =>
        currentKg > 0 && Math.Abs(targetKg / currentKg - 1) > TestedFraction + 1e-9;

    /// <summary>
    /// What the page says when a race weight is past the tested change; null
    /// when it is within it.
    /// </summary>
    public static string? Disclaimer(double currentKg, double targetKg)
    {
        if (!BeyondEvidence(currentKg, targetKg)) return null;
        var change = (targetKg / currentKg - 1) * 100;
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"Past the research: {targetKg:0.#} kg is {Math.Abs(change):0.0}% {(change < 0 ? "under" : "over")} today's {currentKg:0.#} kg. Cureton and Sparling tested 7.5% added weight for one test. Past that, the model assumes every kilogram changed is fat and that absolute VO2 holds, which no study has tested. Read these times as the best case.");
    }

    /// <summary>
    /// The weight running goals are raced at: the goal weight, or the weight
    /// that gives the body fat goal with today's lean mass held, whichever is
    /// lighter.
    /// </summary>
    /// <remarks>
    /// Body fat leads and weight follows (Neb, 16 Dec 2026). Lean mass is
    /// held, the same engine in a lighter body, which is what
    /// <see cref="AdjustVdot"/> assumes.
    /// </remarks>
    public static double? RaceWeightKg(double? goalWeightKg, double? weightKg, double? bodyFatPercent, double? bodyFatGoalPercent)
    {
        if (weightKg is { } w && bodyFatPercent is { } fat && bodyFatGoalPercent is { } goal
            && goal is > 0 and < 100 && fat is >= 0 and < 100)
        {
            var atGoal = w * (1 - fat / 100) / (1 - goal / 100);
            return goalWeightKg is { } g ? Math.Min(g, atGoal) : atGoal;
        }

        return goalWeightKg;
    }

    /// <summary>
    /// A lifetime best re-scored at the weight the athlete intends to race at.
    /// </summary>
    /// <remarks>
    /// A past peak is a performance, and a performance was run at a bodyweight.
    /// Scoring it as though it belonged to no weight at all is what let the
    /// race-weight factor raise the starting fitness toward a ceiling that
    /// stayed put. That shrank the reclaim runway and made the model
    /// <i>less</i> optimistic the lighter the athlete planned to race, exactly
    /// backwards. The mark and the anchor get the same treatment, clamp and
    /// caveat included.
    ///
    /// Null weights mean the athlete has not said what the peak was set at, so
    /// the peak is returned untouched rather than guessed at.
    /// </remarks>
    public static double? AtRaceWeight(double? peakVdot, double? peakWeightKg, double? raceWeightKg)
    {
        if (peakVdot is not { } peak) return null;
        if (peakWeightKg is not { } setAt || raceWeightKg is not { } racing) return peakVdot;
        return AdjustVdot(peak, setAt, racing);
    }

    public const double PoundsPerKg = 2.2046226218;

    public static double PoundsToKg(double pounds) => pounds / PoundsPerKg;
}
