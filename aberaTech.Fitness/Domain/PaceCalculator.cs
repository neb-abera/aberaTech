using static System.FormattableString;

namespace aberaTech.Fitness.Domain;

/// <summary>One distance's equivalent time, by each model.</summary>
/// <param name="Label">The distance as the athlete names it.</param>
/// <param name="Meters">The distance.</param>
/// <param name="DanielsSeconds">The time whose VDOT equals the athlete's.</param>
/// <param name="RiegelSeconds">Riegel's time, when a race was entered to scale from.</param>
/// <param name="Extrapolated">True under 1,500 m, where neither model was built to reach.</param>
public sealed record RaceEquivalent(
    string Label,
    double Meters,
    double DanielsSeconds,
    double? RiegelSeconds,
    bool Extrapolated);

/// <summary>The equivalents table, the VDOT behind it, and its arithmetic.</summary>
public sealed record RaceEquivalents(
    double Vdot,
    IReadOnlyList<RaceEquivalent> Races,
    IReadOnlyList<CalculationStep> Steps);

/// <summary>One way to run a set of reps: at Interval pace or at Repetition pace.</summary>
/// <param name="Zone">I or R.</param>
/// <param name="Name">Interval or Repetition.</param>
/// <param name="Fits">Whether Daniels' work-bout length allows this rep at this pace.</param>
/// <param name="WhyNot">The rule the rep breaks, when it does not fit.</param>
/// <param name="FastRepSeconds">The fast end of the target for one rep.</param>
/// <param name="SlowRepSeconds">The slow end of the target for one rep.</param>
/// <param name="RestLowSeconds">The short end of the recovery, when the rule gives a time.</param>
/// <param name="RestHighSeconds">The long end of the recovery, when the rule gives a time.</param>
/// <param name="Rest">The recovery rule in words.</param>
/// <param name="SessionMeters">Reps times rep distance.</param>
/// <param name="CapMeters">The most Daniels allows at this pace in one session.</param>
/// <param name="CapBasis">Which limit set the cap.</param>
/// <param name="WithinCap">Whether the session asked for is inside the cap.</param>
/// <param name="MaxReps">The most reps of this distance the cap allows.</param>
public sealed record IntervalOption(
    string Zone,
    string Name,
    bool Fits,
    string? WhyNot,
    double FastRepSeconds,
    double SlowRepSeconds,
    double? RestLowSeconds,
    double? RestHighSeconds,
    string Rest,
    double SessionMeters,
    double CapMeters,
    string CapBasis,
    bool WithinCap,
    int MaxReps);

/// <summary>Both ways to run the reps, and the arithmetic.</summary>
public sealed record IntervalTargets(
    double Vdot,
    IReadOnlyList<IntervalOption> Options,
    IReadOnlyList<CalculationStep> Steps);

/// <summary>
/// Race equivalents from one performance, and targets for a set of reps.
/// </summary>
/// <remarks>
/// Equivalents come from two models. Daniels: the time at each distance whose
/// VDOT equals the entered race's (<see cref="Vdot"/>). Riegel: the entered
/// time scaled by distance to the power 1.06. Both assume the athlete is
/// trained for every distance alike. Under 1,500 m neither holds: Daniels'
/// tables start at 1,500 m, and an 800 m is 25 to 40% anaerobic
/// (<see cref="Citations.HaugenMiddleDistance"/>).
///
/// Interval targets reuse the bands of <see cref="TrainingPaces"/>. The
/// work-bout lengths, recoveries, and session caps are Daniels' own
/// (<see cref="Citations.DanielsIntensities"/>).
/// </remarks>
public static class PaceCalculator
{
    /// <summary>Riegel's fatigue exponent.</summary>
    public const double RiegelExponent = 1.06;

    /// <summary>The shortest distance in Daniels' tables.</summary>
    public const double ShortestModeledMeters = 1500;

    /// <summary>Interval work bouts last 1 to 5 minutes.</summary>
    public const double IntervalMinSeconds = 60;
    public const double IntervalMaxSeconds = 300;

    /// <summary>Repetition work bouts last up to 2 minutes.</summary>
    public const double RepetitionMaxSeconds = 120;

    /// <summary>An Interval session is at most the lesser of 8% of the week and 10 km.</summary>
    public const double IntervalWeeklyShare = 0.08;
    public const double IntervalCapMeters = 10_000;

    /// <summary>A Repetition session is at most the lesser of 5% of the week and 5 miles.</summary>
    public const double RepetitionWeeklyShare = 0.05;
    public const double RepetitionCapMeters = 5 * Vdot.MileMeters;

    /// <summary>
    /// The distances every table shows. The client's pace table (core/paceTable.ts)
    /// adds 100 m and 200 m, which the formula does not reach.
    /// </summary>
    public static readonly IReadOnlyList<(string Label, double Meters)> Distances =
    [
        ("400 m", 400),
        ("800 m", 800),
        ("1 km", 1000),
        ("1,200 m", 1200),
        ("1,500 m", 1500),
        ("1,600 m", 1600),
        ("1 mile", Vdot.MileMeters),
        ("2 km", 2000),
        ("3,200 m", Vdot.Meters3200),
        ("2 mile", 2 * Vdot.MileMeters),
        ("5 km", 5000),
        ("5 mile", 5 * Vdot.MileMeters),
        ("10 km", 10_000),
        ("10 mile", 10 * Vdot.MileMeters),
        ("Half marathon", 21_097.5),
        ("Marathon", 42_195),
    ];

    /// <summary>Equivalents of one race: <paramref name="meters"/> in <paramref name="seconds"/>.</summary>
    public static RaceEquivalents FromRace(double meters, double seconds)
    {
        if (meters <= 0) throw new ArgumentOutOfRangeException(nameof(meters));
        if (seconds <= 0) throw new ArgumentOutOfRangeException(nameof(seconds));

        var minutes = seconds / 60.0;
        var speed = meters / minutes;
        var cost = -4.60 + 0.182258 * speed + 0.000104 * speed * speed;
        var fraction = Vdot.SustainableFraction(minutes);
        var vdot = Vdot.FromRace(meters, minutes);

        var trace = new CalculationTrace()
            .Add("Speed", Invariant($"{meters:0.#} m ÷ {minutes:0.00} min"), Invariant($"{speed:0.0} m/min"))
            .Add(
                "Oxygen cost of that speed",
                Invariant($"-4.60 + 0.182258 × {speed:0.0} + 0.000104 × {speed:0.0}²"),
                Invariant($"{cost:0.00} ml/kg/min"),
                Citations.DanielsVdot.Id)
            .Add(
                "Share of max held for that long",
                Invariant($"0.8 + 0.1894393 × e^(-0.012778 × {minutes:0.00}) + 0.2989558 × e^(-0.1932605 × {minutes:0.00})"),
                Invariant($"{fraction:0.0000}"),
                Citations.DanielsVdot.Id)
            .Add("VDOT", Invariant($"{cost:0.00} ÷ {fraction:0.0000}"), Invariant($"{vdot:0.0}"), Citations.DanielsVdot.Id)
            .Add(DanielsStep(vdot))
            .Add(
                "Riegel time at each distance",
                Invariant($"{Format.Clock(seconds)} × (distance ÷ {meters:0.#} m)^{RiegelExponent:0.00}"),
                "the Riegel column",
                Citations.Riegel.Id);

        var races = Distances
            .Select(d => new RaceEquivalent(
                d.Label,
                d.Meters,
                Vdot.MinutesFor(d.Meters, vdot) * 60,
                seconds * Math.Pow(d.Meters / meters, RiegelExponent),
                d.Meters < ShortestModeledMeters))
            .ToArray();

        return new RaceEquivalents(vdot, races, trace.Steps);
    }

    /// <summary>Equivalents of a VDOT already on file. Riegel needs a race, so its column is empty.</summary>
    public static RaceEquivalents FromVdot(double vdot)
    {
        if (vdot <= 0) throw new ArgumentOutOfRangeException(nameof(vdot));

        var races = Distances
            .Select(d => new RaceEquivalent(
                d.Label,
                d.Meters,
                Vdot.MinutesFor(d.Meters, vdot) * 60,
                null,
                d.Meters < ShortestModeledMeters))
            .ToArray();

        return new RaceEquivalents(vdot, races, [DanielsStep(vdot)]);
    }

    /// <summary>
    /// Targets for <paramref name="reps"/> reps of <paramref name="repMeters"/> at
    /// <paramref name="vdot"/>, with the cap a week of <paramref name="weeklyMeters"/> sets.
    /// </summary>
    public static IntervalTargets Intervals(double vdot, double repMeters, int reps, double? weeklyMeters)
    {
        if (vdot <= 0) throw new ArgumentOutOfRangeException(nameof(vdot));
        if (repMeters <= 0) throw new ArgumentOutOfRangeException(nameof(repMeters));
        if (reps <= 0) throw new ArgumentOutOfRangeException(nameof(reps));
        if (weeklyMeters is <= 0) throw new ArgumentOutOfRangeException(nameof(weeklyMeters));

        var bands = TrainingPaces.For(vdot);
        var trace = new CalculationTrace();

        var interval = Build(
            bands.Single(b => b.Zone == "I"), "95% to 100%", vdot, repMeters, reps, weeklyMeters,
            IntervalWeeklyShare, IntervalCapMeters, "10 km", trace);
        var repetition = Build(
            bands.Single(b => b.Zone == "R"), "105% to 110%", vdot, repMeters, reps, weeklyMeters,
            RepetitionWeeklyShare, RepetitionCapMeters, "8 km, Daniels' 5 miles", trace);

        return new IntervalTargets(vdot, [interval, repetition], trace.Steps);
    }

    private static IntervalOption Build(
        TrainingPace band,
        string share,
        double vdot,
        double repMeters,
        int reps,
        double? weeklyMeters,
        double weeklyShare,
        double fixedCapMeters,
        string fixedCapLabel,
        CalculationTrace trace)
    {
        var fast = repMeters / 1000.0 * band.FastSecPerKm;
        var slow = repMeters / 1000.0 * band.SlowSecPerKm;
        var isInterval = band.Zone == "I";

        trace.Add(
            $"{band.Name} pace",
            Invariant($"{share} of VDOT {vdot:0.0}, through the oxygen-cost curve"),
            $"{Format.Clock(band.FastSecPerKm)} to {Format.Clock(band.SlowSecPerKm)} per km",
            Citations.DanielsVdot.Id);
        trace.Add(
            $"{band.Name} rep",
            Invariant($"{repMeters:0.#} m × {Format.Clock(band.FastSecPerKm)} to {Format.Clock(band.SlowSecPerKm)} per km"),
            $"{Format.Clock(fast)} to {Format.Clock(slow)}");

        string? whyNot = null;
        if (isInterval && fast > IntervalMaxSeconds)
        {
            whyNot = $"Each rep would take {Format.Clock(fast)} or more. Daniels keeps Interval work bouts to 5 minutes. Run reps this long at Threshold pace.";
        }
        else if (isInterval && slow < IntervalMinSeconds)
        {
            whyNot = $"Each rep would take {Format.Clock(slow)} or less. Daniels' Interval work bouts last at least 1 minute. Run reps this short at Repetition pace.";
        }
        else if (!isInterval && slow > RepetitionMaxSeconds)
        {
            whyNot = $"Each rep would take up to {Format.Clock(slow)}. Daniels keeps Repetition work bouts to 2 minutes.";
        }

        double? restLow = null, restHigh = null;
        string rest;
        if (isInterval)
        {
            restLow = fast * 2 / 3;
            restHigh = slow;
            rest = $"Jog {Format.Clock(restLow.Value)} to {Format.Clock(restHigh.Value)}. Daniels: active recovery equal to the work bout or slightly less.";
            trace.Add(
                "Interval recovery",
                $"2/3 × {Format.Clock(fast)} to 1 × {Format.Clock(slow)}",
                $"{Format.Clock(restLow.Value)} to {Format.Clock(restHigh.Value)}",
                Citations.DanielsIntensities.Id);
        }
        else
        {
            rest = "Rest until you feel fully recovered. Daniels gives no time for it.";
            trace.Add("Repetition recovery", "no formula", "full recovery, by feel", Citations.DanielsIntensities.Id);
        }

        double cap;
        string basis;
        if (weeklyMeters is { } weekly && weeklyShare * weekly < fixedCapMeters)
        {
            cap = weeklyShare * weekly;
            basis = Invariant($"{weeklyShare * 100:0}% of {weekly / 1000:0.0} km a week");
        }
        else
        {
            cap = fixedCapMeters;
            basis = weeklyMeters is null
                ? $"{fixedCapLabel}, with no weekly distance entered"
                : $"{fixedCapLabel}";
        }

        var session = reps * repMeters;
        var maxReps = (int)Math.Floor(cap / repMeters + 1e-9);

        trace.Add(
            $"{band.Name} session cap",
            weeklyMeters is { } w
                ? Invariant($"lesser of {weeklyShare * 100:0}% × {w / 1000:0.0} km and {fixedCapLabel}")
                : $"{fixedCapLabel} (no weekly distance entered)",
            Invariant($"{cap / 1000:0.00} km, {maxReps} reps of {repMeters:0.#} m"),
            Citations.DanielsIntensities.Id);

        return new IntervalOption(
            band.Zone,
            band.Name,
            whyNot is null,
            whyNot,
            fast,
            slow,
            restLow,
            restHigh,
            rest,
            session,
            cap,
            basis,
            session <= cap + 1e-6,
            maxReps);
    }

    private static CalculationStep DanielsStep(double vdot) => new(
        "Daniels time at each distance",
        Invariant($"the time whose VDOT is {vdot:0.0}, found by bisection"),
        "the Daniels column",
        Citations.DanielsVdot.Id);
}
