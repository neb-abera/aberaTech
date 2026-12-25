namespace aberaTech.Fitness.Domain;

/// <summary>Tunable parameters of the fitness trajectory model.</summary>
/// <param name="StartVdot">Measured VDOT at the start of the projection.</param>
/// <param name="ReclaimVdot">
/// The age-adjusted lifetime peak (see <see cref="Retraining.AgeAdjustedPeak"/>),
/// or null for an athlete with no trained past. Fitness up to this level is
/// re-earned at <see cref="Retraining.ReclaimRateMultiplier"/> times the
/// de-novo rate.
/// </param>
/// <param name="RatePerMonth">
/// The de-novo approach rate k. The default 0.0676/month was fitted so a
/// steady dose reproduces the improvement rates in Evoke Endurance's published
/// aerobic-deficiency case studies; the athlete's own history refits it
/// (<see cref="ModelFit"/>).
/// </param>
/// <param name="Responsiveness">
/// The athlete's trainability, scaling every zone's ceiling contribution.
/// 1.0 is the generic athlete the dose-response constants were calibrated on.
/// </param>
/// <param name="AgeYears">
/// The athlete's age at the start, or null when it is not recorded. The
/// ceiling a dose supports falls by <see cref="Retraining.DeclinePerYear"/>
/// for each year past <see cref="Retraining.PlateauEndAge"/> the projection
/// runs into, so a forecast years out pays for the ageing on the way.
/// </param>
public sealed record TrajectoryParameters(
    double StartVdot,
    double? ReclaimVdot = null,
    double RatePerMonth = 0.0676,
    double Responsiveness = 1.0,
    double? AgeYears = null,
    double MassFactor = 1.0)
{
    // MassFactor: current weight over race weight. VDOT is oxygen per
    // kilogram, so racing lighter at the same absolute VO2 raises every
    // ceiling a dose supports by that ratio, not only the starting point
    // (Cureton and Sparling 1980). Without it the trajectory converged on
    // the ceiling at today's weight and a planned loss vanished from any
    // forecast more than a few months out.

    /// <summary>
    /// How much of today's ceiling a dose still supports <paramref name="months"/>
    /// from now: 1 until the plateau ends, then down by the World Masters
    /// Athletics rate each year. Today's ceiling is the one the athlete's own
    /// history fitted, so the factor is relative to now.
    /// </summary>
    public double AgeFactor(double months)
    {
        if (AgeYears is not { } age || months <= 0) return 1;
        double Past(double at) => Math.Max(0, at - Retraining.PlateauEndAge);
        var years = Past(age + months / 12) - Past(age);
        return Math.Pow(1 - Retraining.DeclinePerYear, years);
    }

    public static TrajectoryParameters Default { get; } = new(StartVdot: 37.0);

    public DoseLimits Limits(double maxStrain = DoseResponse.EliteStrain) =>
        new(maxStrain, Responsiveness);
}

/// <summary>
/// A training dose over time: what the athlete does now, what the plan builds
/// to, and how fast it is allowed to get there.
/// </summary>
/// <remarks>
/// A plan is not a step function. An athlete at four hours a week does not
/// train nine next Monday. Or rather, they can, and get hurt. Chronic load is
/// built by increments the body absorbs, so the schedule ramps geometrically
/// from where the athlete actually is, and every date this engine reports is
/// a date on the ramped path rather than on a dose nobody could start.
///
/// Citations: <see cref="Citations.GabbettWorkload"/>, <see cref="Citations.CogganPmc"/>.
/// </remarks>
/// <param name="Target">The week the plan builds to.</param>
/// <param name="Start">Where the athlete is now; null means starting at the target.</param>
/// <param name="RampPerWeek">Fractional weekly increase in volume while building.</param>
/// <param name="Steady">A dose trained in full every week from the first, outside the ramp: the lifting and cardio beside a running build.</param>
public sealed record DoseSchedule(TrainingDose Target, TrainingDose? Start = null, double RampPerWeek = 0.08, TrainingDose? Steady = null)
{
    /// <summary>Weeks per month, for turning a weekly ramp into a monthly one.</summary>
    public const double WeeksPerMonth = 52.0 / 12.0;

    /// <summary>
    /// The week a ramp begins from when the athlete has no logged training.
    /// </summary>
    /// <remarks>
    /// A percentage increase on nothing is nothing, so an athlete starting
    /// from zero would ramp forever and every goal would come back
    /// unreachable. Someone with no history does not add 8% to nothing, they
    /// go for a couple of runs. That is where the ramp actually starts.
    /// </remarks>
    public const double StandingStartHours = 1.5;

    public static DoseSchedule Constant(TrainingDose dose) => new(dose, dose);

    /// <summary>The week being trained <paramref name="months"/> from the start.</summary>
    public TrainingDose At(double months)
    {
        var ratio = StartingRatio();
        if (ratio >= 1) return Full;

        var grown = ratio * Math.Pow(1 + RampPerWeek, months * WeeksPerMonth);
        return Target.Scale(Math.Min(1, grown)).Plus(Steady);
    }

    /// <summary>The week once the ramp is done: the ramped dose and the steady one.</summary>
    public TrainingDose Full => Target.Plus(Steady);

    /// <summary>Months of ramping before the target week is being trained in full.</summary>
    public double MonthsToFullDose()
    {
        var ratio = StartingRatio();
        if (ratio >= 1) return 0;
        return Math.Log(1 / ratio) / Math.Log(1 + RampPerWeek) / WeeksPerMonth;
    }

    /// <summary>
    /// The same plan with a stretch of nothing in the middle of it: an injury,
    /// a deployment, a work crunch.
    /// </summary>
    /// <remarks>
    /// Compliance as a single fraction cannot express this. Eighty-five per
    /// cent spread evenly is not the same as three good weeks and one lost
    /// one, because what is lost during the gap decays several times faster
    /// than it was built. So the shape of the missed training matters as much
    /// as the amount, and only one of the two was expressible before.
    /// </remarks>
    public Func<double, TrainingDose> WithGap(double fromMonths, double months)
    {
        if (fromMonths < 0) throw new ArgumentOutOfRangeException(nameof(fromMonths));
        if (months < 0) throw new ArgumentOutOfRangeException(nameof(months));

        var nothing = new TrainingDose();
        return at => at >= fromMonths && at < fromMonths + months ? nothing : At(at);
    }

    /// <summary>What fraction of the target week the athlete starts on.</summary>
    private double StartingRatio()
    {
        if (Start is not { } start || Target.TotalHours <= 0) return 1;

        var from = Math.Max(start.TotalHours, Math.Min(StandingStartHours, Target.TotalHours));
        return from / Target.TotalHours;
    }
}

/// <summary>
/// Projects VDOT forward under a training dose, and solves the inverse
/// questions: when does a goal arrive, and what dose gets there by a date.
/// </summary>
/// <remarks>
/// The shape is the impulse-response view of training: fitness rises toward a
/// ceiling set by the training dose, fast at first and slower as the gap
/// closes (Banister et&#160;al. 1975; Busso 2003). Written as a differential
/// equation rather than a formula,
///
/// dV/dt = k(V)·(C(h(t)) − V),
///
/// which is the same curve when the dose is constant and still correct when it
/// is not: a ramping plan, a block of base work followed by a sharpening
/// block, or a return from a layoff. There is no closed form for a time-varying
/// dose, so it is integrated numerically with fourth-order Runge-Kutta at a
/// step of about a day and a half; against the constant-dose exponential it
/// agrees to nine decimal places, which is the test that keeps it honest.
///
/// A trained past speeds the climb. Up to the age-adjusted lifetime peak the
/// athlete is <i>reclaiming</i>, the retraining literature's fast lane
/// (<see cref="Retraining"/>). So k is multiplied by a factor that tapers
/// from <see cref="Retraining.ReclaimRateMultiplier"/> at the starting fitness
/// to 1 at the old peak. Beyond the peak is new territory at the de-novo rate.
///
/// Citations: <see cref="Citations.BanisterModel"/>,
/// <see cref="Citations.SeilerPolarized"/>, <see cref="Citations.MujikaRetraining"/>,
/// <see cref="Citations.UphillAthleteAet"/>.
/// </remarks>
public static class Trajectory
{
    /// <summary>
    /// Integration step, in months: about four days.
    /// </summary>
    /// <remarks>
    /// Fourth-order error goes as (k·h)⁴, and with k around 0.07 per month a
    /// step of an eighth of a month is accurate to roughly one part in 10¹².
    /// That is far past anything a VDOT is quoted to. It matters because the sampler
    /// runs this integration tens of thousands of times per fit, so a step
    /// finer than the dynamics need is paid for in seconds of waiting.
    /// </remarks>
    private const double Step = 0.125;

    /// <summary>Hours that actually happen: planned hours scaled by compliance.</summary>
    public static double EffectiveHours(double weeklyHours, double compliance)
    {
        if (weeklyHours < 0) throw new ArgumentOutOfRangeException(nameof(weeklyHours));
        if (compliance is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(compliance));
        return weeklyHours * compliance;
    }

    /// <summary>The VDOT a sustained dose supports in the limit.</summary>
    /// <remarks>
    /// Not floored at the starting fitness. It used to be, and that one call to
    /// Math.Max was the reason this model could not represent decline at all:
    /// with the ceiling pinned at or above where the athlete began, the gap
    /// driving the trajectory was never negative and the curve only ever went
    /// up. A week of training that supports less than the athlete currently
    /// holds is a week they get slower, which is the ordinary experience of
    /// stopping.
    /// </remarks>
    public static double Ceiling(TrajectoryParameters p, TrainingDose dose) =>
        DoseResponse.UntrainedCeiling + DoseResponse.Gain(dose, p.Responsiveness);

    /// <summary>The VDOT a sustained total of running hours supports, split optimally.</summary>
    public static double Ceiling(TrajectoryParameters p, double effectiveHours) =>
        Ceiling(p, DoseResponse.Allocate(effectiveHours, p.Limits()).Dose);

    /// <summary>How much faster fitness closes on the ceiling while old ground is being re-taken.</summary>
    public static double RateMultiplier(TrajectoryParameters p, double vdot)
    {
        if (p.ReclaimVdot is not { } reclaim || reclaim <= p.StartVdot) return 1;
        var reclaimed = Math.Clamp((reclaim - vdot) / (reclaim - p.StartVdot), 0, 1);
        return 1 + (Retraining.ReclaimRateMultiplier - 1) * reclaimed;
    }

    /// <summary>
    /// Projected VDOT after <paramref name="months"/> under any dose that
    /// varies with time: a ramp, a block plan, or the weeks an athlete
    /// actually trained.
    /// </summary>
    public static double VdotAt(TrajectoryParameters p, Func<double, TrainingDose> dose, double months)
    {
        if (months < 0) throw new ArgumentOutOfRangeException(nameof(months));

        var ceiling = CeilingOfTime(p, dose);
        var vdot = p.StartVdot;
        var elapsed = 0.0;
        while (elapsed < months - 1e-12)
        {
            var step = Math.Min(Step, months - elapsed);
            vdot = Advance(p, ceiling, elapsed, step, vdot);
            elapsed += step;
        }

        return vdot;
    }

    /// <summary>
    /// The ceiling as a function of time, computing each distinct week once.
    /// </summary>
    /// <remarks>
    /// A training week holds for weeks at a time, but Runge-Kutta asks for the
    /// dose four times a step. Evaluating the saturating ceiling (four
    /// exponentials) on every one of those was most of the cost of a fit.
    /// Training doses are records, so structural equality makes the memo a
    /// one-liner.
    /// </remarks>
    private static Func<double, double> CeilingOfTime(
        TrajectoryParameters p, Func<double, TrainingDose> dose)
    {
        var seen = new Dictionary<TrainingDose, double>();
        return time =>
        {
            var week = dose(time);
            if (!seen.TryGetValue(week, out var ceiling))
            {
                ceiling = Ceiling(p, week);
                seen[week] = ceiling;
            }

            return ceiling * p.AgeFactor(time) * p.MassFactor;
        };
    }

    /// <summary>Projected VDOT after <paramref name="months"/> under a schedule.</summary>
    public static double VdotAt(TrajectoryParameters p, DoseSchedule schedule, double months) =>
        VdotAt(p, schedule.At, months);

    /// <summary>
    /// The projection at each of several horizons, in one pass.
    /// </summary>
    /// <remarks>
    /// Asking <see cref="VdotAt(TrajectoryParameters, Func{double, TrainingDose}, double)"/>
    /// once per horizon integrates the same early months over and over, which
    /// is quadratic in the number of horizons. It does not matter for a table
    /// of five checkpoints and it matters enormously inside a sampler, where
    /// the likelihood evaluates every observation on every one of tens of
    /// thousands of proposals.
    /// </remarks>
    public static double[] VdotSeries(
        TrajectoryParameters p, Func<double, TrainingDose> dose, IReadOnlyList<double> months)
    {
        var ceiling = CeilingOfTime(p, dose);
        var results = new double[months.Count];
        var vdot = p.StartVdot;
        var elapsed = 0.0;

        for (var i = 0; i < months.Count; i++)
        {
            var target = months[i];
            if (target < elapsed - 1e-12)
            {
                throw new ArgumentException("Horizons must be ascending.", nameof(months));
            }

            while (elapsed < target - 1e-12)
            {
                var step = Math.Min(Step, target - elapsed);
                vdot = Advance(p, ceiling, elapsed, step, vdot);
                elapsed += step;
            }

            results[i] = vdot;
        }

        return results;
    }

    /// <summary>Projected VDOT under a constant dose held from the start.</summary>
    public static double VdotAt(TrajectoryParameters p, TrainingDose dose, double months) =>
        VdotAt(p, DoseSchedule.Constant(dose), months);

    /// <summary>Projected VDOT under a constant total of running hours, split optimally.</summary>
    public static double VdotAt(TrajectoryParameters p, double effectiveHours, double months) =>
        VdotAt(p, DoseResponse.Allocate(effectiveHours, p.Limits()).Dose, months);

    /// <summary>One Runge-Kutta step of dV/dt = k(V)·(C(h(t)) − V).</summary>
    private static double Advance(
        TrajectoryParameters p, Func<double, double> ceilingAt, double at, double step, double vdot)
    {
        double Slope(double time, double v)
        {
            var gap = ceilingAt(time) - v;

            // Gaining and losing run at different speeds, and the retraining
            // fast lane belongs only to the first. Applying it while fitness is
            // falling would make a lay-off cost more the better the athlete
            // used to be, which is backwards.
            var rate = gap >= 0
                ? p.RatePerMonth * RateMultiplier(p, v)
                : p.RatePerMonth * Retraining.DetrainingRateMultiplier;

            return rate * gap;
        }

        var k1 = Slope(at, vdot);
        var k2 = Slope(at + step / 2, vdot + step * k1 / 2);
        var k3 = Slope(at + step / 2, vdot + step * k2 / 2);
        var k4 = Slope(at + step, vdot + step * k3);
        return vdot + step * (k1 + 2 * k2 + 2 * k3 + k4) / 6;
    }

    /// <summary>
    /// Months until the projection reaches <paramref name="targetVdot"/>, or
    /// null when the schedule's ceiling never gets there.
    /// </summary>
    /// <remarks>
    /// The trajectory has no closed-form inverse, so this bisects on time; the
    /// curve is strictly increasing below its ceiling, which makes the bracket
    /// sound. Fifty years is comfortably past any horizon the UI shows and
    /// keeps the asymptote honest: near-ceiling goals report huge numbers
    /// rather than false precision.
    /// </remarks>
    public static double? MonthsToReach(TrajectoryParameters p, DoseSchedule schedule, double targetVdot)
    {
        if (targetVdot <= p.StartVdot) return 0;
        // The curve levels off at the ceiling times the mass factor (VdotAt),
        // so a goal only racing lighter reaches is still reached.
        if (Ceiling(p, schedule.Full) * p.MassFactor <= targetVdot) return null;

        // With ageing the curve rises, peaks, and falls, so the bracket ends
        // at the peak, where it is still increasing up to.
        var (peak, peakMonths) = Peak(p, schedule);
        if (peak < targetVdot) return null;

        double sooner = 0, later = peakMonths;
        for (var i = 0; i < 50; i++)
        {
            var mid = (sooner + later) / 2;
            if (VdotAt(p, schedule, mid) < targetVdot) sooner = mid; else later = mid;
        }

        return (sooner + later) / 2;
    }

    /// <summary>
    /// The highest VDOT the schedule reaches within <paramref name="horizonMonths"/>,
    /// and when. With ageing in the parameters the curve rises toward the
    /// ceiling and then falls with it, so the peak is a real maximum.
    /// </summary>
    public static (double Vdot, double Months) Peak(TrajectoryParameters p, DoseSchedule schedule, double horizonMonths = 600)
    {
        var horizons = Enumerable.Range(0, (int)horizonMonths + 1).Select(m => (double)m).ToArray();
        var series = VdotSeries(p, schedule.At, horizons);
        var best = 0;
        for (var i = 1; i < series.Length; i++) if (series[i] > series[best]) best = i;
        return (series[best], horizons[best]);
    }

    public static double? MonthsToReach(TrajectoryParameters p, double effectiveHours, double targetVdot) =>
        MonthsToReach(p, DoseSchedule.Constant(DoseResponse.Allocate(effectiveHours, p.Limits()).Dose), targetVdot);

    /// <summary>
    /// The inverse: the weekly running hours whose trajectory passes through
    /// <paramref name="targetVdot"/> at <paramref name="months"/>, ramped from
    /// <paramref name="from"/> if given. Null when no sustainable week does it
    /// in the time; zero when the target is already met. The lifting and the
    /// cross-training the week holds ride along, as it does in the forecast beside it.
    /// </summary>
    public static double? HoursToReach(
        TrajectoryParameters p,
        double targetVdot,
        double months,
        TrainingDose? from = null,
        DoseLimits? limits = null,
        TrainingDose? alongside = null)
    {
        if (months <= 0) throw new ArgumentOutOfRangeException(nameof(months));
        if (targetVdot <= p.StartVdot) return 0;

        var bounds = limits ?? p.Limits();
        var most = bounds.MaxStrain / TrainingDose.StrainWeight(TrainingZone.Easy);

        double Reached(double hours) =>
            VdotAt(p, new DoseSchedule(DoseResponse.Allocate(hours, bounds).Dose.Plus(alongside), from), months);

        if (Reached(most) < targetVdot) return null;
        if (Reached(0) >= targetVdot) return 0;

        double fewer = 0, more = most;
        for (var i = 0; i < 50; i++)
        {
            var mid = (fewer + more) / 2;
            if (Reached(mid) < targetVdot) fewer = mid; else more = mid;
        }

        return (fewer + more) / 2;
    }
}
