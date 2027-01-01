using aberaTech.Fitness.Domain;

namespace aberaTech.Fitness.Plan;

/// <summary>A repetition's time at the Repetition pace, fast end and slow end.</summary>
public sealed record RepeatTime(int Meters, int FastSeconds, int SlowSeconds);

/// <summary>
/// One pace of the plan as every page prints it: the road pace in whole
/// seconds per kilometer, and the treadmill speed at one incline.
/// </summary>
/// <param name="Zone">E, Mod, M, T, I, or R.</param>
/// <param name="PaceFast">The fast end of the band, whole seconds per kilometer.</param>
/// <param name="PaceSlow">The slow end of the band, whole seconds per kilometer.</param>
/// <param name="KmhLow">The belt speed for the slow end, to one decimal.</param>
/// <param name="KmhHigh">The belt speed for the fast end, to one decimal.</param>
/// <param name="FastSecPerKm">The fast end before rounding.</param>
/// <param name="SlowSecPerKm">The slow end before rounding.</param>
public sealed record PaceTarget(
    string Zone,
    string Name,
    string Purpose,
    int PaceFast,
    int PaceSlow,
    double KmhLow,
    double KmhHigh,
    double FastSecPerKm,
    double SlowSecPerKm)
{
    /// <summary>
    /// The time for a repetition of this many meters. It comes from the pace
    /// before rounding: a second lost on the kilometer is a second lost on
    /// every 400.
    /// </summary>
    public RepeatTime Repeat(int meters) => new(
        meters,
        PlanTargets.Whole(FastSecPerKm * meters / 1000),
        PlanTargets.Whole(SlowSecPerKm * meters / 1000));
}

/// <summary>
/// The one place a pace letter, a VDOT, and an incline become the numbers a
/// page prints: the pace table, each planned run's steps, and the text
/// written to the calendar. Two pages cannot disagree, because neither works
/// a number out itself.
/// </summary>
public static class PlanTargets
{
    /// <summary>The distances the pace table gives a repetition time for.</summary>
    public static readonly IReadOnlyList<int> RepeatMeters = [200, 400];

    public static IReadOnlyList<PaceTarget> For(double vdot, double gradePercent) =>
        [.. TrainingPaces.ForPlan(vdot).Select(band =>
        {
            var fast = Whole(band.FastSecPerKm);
            var slow = Whole(band.SlowSecPerKm);
            return new PaceTarget(
                band.Zone, band.Name, band.Purpose,
                fast, slow,
                Kmh(slow, gradePercent), Kmh(fast, gradePercent),
                band.FastSecPerKm, band.SlowSecPerKm);
        })];

    /// <summary>
    /// The belt speed at an incline that costs what a road pace costs, in
    /// km/h to one decimal, as a treadmill shows it. It starts from the
    /// whole-second pace, so a pace and the speed beside it are one number
    /// in two units.
    /// </summary>
    public static double Kmh(int paceSecPerKm, double gradePercent) =>
        Math.Round(
            3600.0 / TreadmillGrade.FlatEquivalentMeters(paceSecPerKm, gradePercent),
            1,
            MidpointRounding.AwayFromZero);

    /// <summary>The incline the plan's speeds are for: the saved one, else the training grade.</summary>
    public static double Grade(double? savedPercent) => savedPercent ?? TreadmillGrade.TrainingPercent;

    internal static int Whole(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
}
