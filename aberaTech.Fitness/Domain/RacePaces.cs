using static System.FormattableString;

namespace aberaTech.Fitness.Domain;

/// <summary>The heart rate of one race: its average, then its peak at the finish.</summary>
/// <param name="Kind">
/// <see cref="Estimated"/> from the max heart rate, <see cref="Above"/> for a
/// race that ends before heart rate settles, or <see cref="Measured"/> for
/// the race the watch recorded.
/// </param>
/// <param name="Average">Beats per minute over the race. For <see cref="Above"/> the race runs above it.</param>
/// <param name="Peak">Beats per minute at the finish.</param>
public sealed record RaceHeartRate(string Kind, int? Average, int? Peak)
{
    public const string Estimated = "estimated";
    public const string Above = "above";
    public const string Measured = "measured";
}

/// <summary>The training pace a race pace sits nearest, and how near.</summary>
/// <param name="Zone">E, Mod, M, T, I, R, or LT for the measured lactate threshold.</param>
/// <param name="Gap">The distance in words, in whole seconds per km.</param>
public sealed record NearestPace(string Zone, string Gap);

/// <summary>One race distance: what to hold, and what it costs.</summary>
/// <param name="BeltKmh">The treadmill speed at the table's incline that costs the same as the flat pace.</param>
/// <param name="PercentVo2Max">The share of VO2max a race of this length is held at.</param>
/// <param name="Marathon">True for the marathon, whose time assumes marathon training.</param>
public sealed record RacePaceRow(
    string Label,
    double Meters,
    double Seconds,
    double SecPerKm,
    double BeltKmh,
    double PercentVo2Max,
    NearestPace Nearest,
    RaceHeartRate? HeartRate,
    bool Marathon);

/// <summary>The heart rate the watch recorded in the race the VDOT comes from.</summary>
public sealed record MeasuredRace(double Meters, int AverageHr, int? PeakHr);

/// <summary>The race paces table, the VDOT and incline behind it, and its arithmetic.</summary>
public sealed record RacePaceTable(
    double Vdot,
    double InclinePercent,
    IReadOnlyList<RacePaceRow> Rows,
    IReadOnlyList<CalculationStep> Steps);

/// <summary>
/// What to hold in a race at each distance, run fresh and all out.
/// </summary>
/// <remarks>
/// Each time is the one whose VDOT equals the athlete's, the same engine as
/// <see cref="PaceCalculator"/>. The share of VO2max is Daniels' curve for a
/// race of that length (<see cref="Vdot.SustainableFraction"/>). The belt
/// speed is the ACSM conversion in <see cref="TreadmillGrade"/>.
///
/// Heart rate comes from a logged max. The average is the line Esteve-Lanao
/// and colleagues fitted to trained men in races of 5 km to the marathon
/// (<see cref="Citations.EsteveLanaoRaceHeartRate"/>), and the peak is read
/// from the same paper's Figure 3. Three parts are this site's own and the
/// steps say so: the line used under 5 km, a peak equal to the max in a race
/// of 2 mile or less, and reading a race under ten minutes as above the
/// shortest settled average.
/// </remarks>
public static class RacePaces
{
    /// <summary>Heart rate settles near the race average within this long. The site's reading.</summary>
    public const double SettleMinutes = 10;

    /// <summary>The paper's line: average percent of max heart rate, by race time in days.</summary>
    public const double AverageIntercept = 93.819;
    public const double AverageSlopePerDay = 50.250;

    /// <summary>How near, in seconds per km, a neighboring band is named.</summary>
    public const int EndSeconds = 2;

    private const double SecondsPerDay = 86_400;

    /// <summary>The rows, by the labels of <see cref="PaceCalculator.Distances"/>.</summary>
    public static readonly IReadOnlyList<string> Labels =
    [
        "1,500 m", "1 mile", "3,200 m", "2 mile", "5 km", "5 mile", "10 km", "10 mile", "Half marathon", "Marathon",
    ];

    private const string MarathonLabel = "Marathon";

    /// <summary>The row the steps work through.</summary>
    private const string WorkedLabel = "3,200 m";

    public static RacePaceTable For(
        double vdot,
        double inclinePercent,
        double? ltSecPerKm = null,
        int? maxHr = null,
        MeasuredRace? measured = null)
    {
        if (!(vdot > 0)) throw new ArgumentOutOfRangeException(nameof(vdot));
        if (!(inclinePercent >= 0 && inclinePercent <= TreadmillGrade.MaxPercent))
        {
            throw new ArgumentOutOfRangeException(nameof(inclinePercent));
        }

        var zones = TrainingPaces.ForPlan(vdot);
        var cost = TreadmillGrade.FlatEquivalentMeters(1, inclinePercent);

        var timed = Labels
            .Select(label => PaceCalculator.Distances.Single(d => d.Label == label))
            .Select(d => (d.Label, d.Meters, Seconds: Vdot.MinutesFor(d.Meters, vdot) * 60))
            .ToArray();
        // The shortest race long enough for heart rate to settle.
        var settledSeconds = timed
            .Where(t => t.Seconds >= SettleMinutes * 60)
            .Select(t => (double?)t.Seconds)
            .FirstOrDefault() ?? timed[^1].Seconds;

        var rows = timed.Select(t =>
        {
            var secPerKm = t.Seconds / (t.Meters / 1000);
            return new RacePaceRow(
                t.Label,
                t.Meters,
                t.Seconds,
                secPerKm,
                3600 / secPerKm / cost,
                Vdot.SustainableFraction(t.Seconds / 60) * 100,
                Nearest(Whole(secPerKm), zones, ltSecPerKm),
                HeartRateOf(t.Meters, t.Seconds, settledSeconds, maxHr, measured),
                t.Label == MarathonLabel);
        }).ToArray();

        return new RacePaceTable(vdot, inclinePercent, rows, StepsOf(vdot, inclinePercent, cost, rows, maxHr, measured));
    }

    /// <summary>The average heart rate of a race lasting <paramref name="seconds"/>, as a percent of max.</summary>
    public static double AveragePercentOfMax(double seconds) =>
        AverageIntercept - AverageSlopePerDay * seconds / SecondsPerDay;

    /// <summary>
    /// The peak heart rate at the finish as a fraction of max: the whole max
    /// to 2 mile, 98% to 5 km, 97% to the half marathon, 94% beyond.
    /// </summary>
    public static double PeakFraction(double meters) => meters switch
    {
        <= 2 * Vdot.MileMeters => 1.00,
        <= 5000 => 0.98,
        <= 21_097.5 => 0.97,
        _ => 0.94,
    };

    /// <summary>
    /// The training pace nearest <paramref name="secPerKm"/>, compared in whole
    /// seconds per km. The lactate threshold is a point, listed after T.
    /// </summary>
    public static NearestPace Nearest(int secPerKm, IReadOnlyList<TrainingPace> zones, double? ltSecPerKm)
    {
        ArgumentNullException.ThrowIfNull(zones);

        int? lt = ltSecPerKm is { } pace ? Whole(pace) : null;
        if (lt == secPerKm) return new NearestPace(LtZone, "same pace");

        var bands = zones.Select(z => new Band(z.Zone, Whole(z.FastSecPerKm), Whole(z.SlowSecPerKm))).ToList();
        var holding = bands.Where(b => b.Holds(secPerKm)).ToArray();
        if (holding.Length > 0)
        {
            var first = holding[0];
            var also = string.Concat(holding.Skip(1).Select(b => $" and inside {b.Zone}"));
            return new NearestPace(first.Zone, Inside(secPerKm, first, bands) + also);
        }

        if (lt is { } point)
        {
            var after = bands.FindIndex(b => b.Zone == "T");
            bands.Insert(after < 0 ? bands.Count : after + 1, new Band(LtZone, point, point));
        }

        if (bands.Count == 0) throw new ArgumentException("No pace to compare against.", nameof(zones));

        // The smallest gap wins, and the first listed wins a tie.
        var nearest = bands[0];
        foreach (var band in bands.Skip(1))
        {
            if (band.GapTo(secPerKm) < nearest.GapTo(secPerKm)) nearest = band;
        }

        var direction = secPerKm > nearest.Slow ? "slower" : "faster";
        return new NearestPace(nearest.Zone, Invariant($"{nearest.GapTo(secPerKm)} s per km {direction}"));
    }

    private const string LtZone = "LT";

    private static string Inside(int secPerKm, Band band, IReadOnlyList<Band> bands)
    {
        var range = $"{Format.Pace(band.Fast)} to {Format.Pace(band.Slow)}";
        if (secPerKm == band.Slow) return $"slow edge of {range}";
        if (secPerKm == band.Fast) return $"fast edge of {range}";

        foreach (var next in bands.Where(b => !b.Holds(secPerKm)).OrderBy(b => b.GapTo(secPerKm)))
        {
            var gap = next.GapTo(secPerKm);
            if (gap > EndSeconds) break;
            var end = next.Fast > secPerKm ? "slow" : "fast";
            return Invariant($"{end} end, {gap} s from {next.Zone}");
        }

        return $"inside {range}";
    }

    private static RaceHeartRate? HeartRateOf(
        double meters, double seconds, double settledSeconds, int? maxHr, MeasuredRace? measured)
    {
        if (measured is not null && Math.Abs(measured.Meters - meters) < 0.5)
        {
            return new RaceHeartRate(RaceHeartRate.Measured, measured.AverageHr, measured.PeakHr);
        }

        if (maxHr is not { } max) return null;

        return seconds < SettleMinutes * 60
            ? new RaceHeartRate(RaceHeartRate.Above, AverageOf(max, settledSeconds), max)
            : new RaceHeartRate(RaceHeartRate.Estimated, AverageOf(max, seconds), Whole(max * PeakFraction(meters)));
    }

    private static int AverageOf(int max, double seconds) => Whole(max * AveragePercentOfMax(seconds) / 100);

    private static List<CalculationStep> StepsOf(
        double vdot,
        double inclinePercent,
        double cost,
        IReadOnlyList<RacePaceRow> rows,
        int? maxHr,
        MeasuredRace? measured)
    {
        var worked = rows.Single(r => r.Label == WorkedLabel);
        var minutes = worked.Seconds / 60;
        var trace = new CalculationTrace()
            .Add(
                Invariant($"{worked.Label}: race time"),
                Invariant($"the time over {worked.Meters:0} m whose VDOT equals {vdot:0.0}"),
                Invariant($"{Format.Clock(worked.Seconds)}, which is {Format.Pace(worked.SecPerKm)} per km"),
                Citations.DanielsVdot.Id)
            .Add(
                Invariant($"{worked.Label}: share of VO2max held"),
                Invariant($"0.8 + 0.1894393 × e^(-0.012778 × {minutes:0.00}) + 0.2989558 × e^(-0.1932605 × {minutes:0.00})"),
                Invariant($"{worked.PercentVo2Max:0}%"),
                Citations.DanielsVdot.Id)
            .Add(
                Invariant($"{worked.Label}: treadmill speed at {inclinePercent:0.#}% incline"),
                Invariant($"3600 ÷ {worked.SecPerKm:0.0} s per km ÷ (1 + 4.5 × {inclinePercent:0.#} ÷ 100)"),
                Invariant($"{worked.BeltKmh:0.0} km/h, and {3600 / worked.SecPerKm:0.0} km/h on the flat"),
                Citations.AcsmRunningEquation.Id)
            .Add(
                Invariant($"{worked.Label}: nearest training pace"),
                Invariant($"{Format.Pace(worked.SecPerKm)} per km against E, Mod, M, T, I, and R at VDOT {vdot:0.0}, and the logged LT pace"),
                $"{worked.Nearest.Zone}, {worked.Nearest.Gap}",
                Citations.DanielsIntensities.Id)
            .Add(
                "Wording of the nearest pace",
                Invariant($"whole seconds per km: inside a band, at its edge, within {EndSeconds} s of the next band, or the gap to the closest pace"),
                "the site's rule");

        if (maxHr is { } max)
        {
            var settled = rows.FirstOrDefault(r => r.Seconds >= SettleMinutes * 60) ?? rows[^1];
            var days = settled.Seconds / SecondsPerDay;
            trace
                .Add(
                    Invariant($"{settled.Label}: average heart rate"),
                    Invariant($"{max} × ({AverageIntercept:0.000} - {AverageSlopePerDay:0.000} × {days:0.00000} days) ÷ 100"),
                    Invariant($"{AverageOf(max, settled.Seconds)} bpm"),
                    Citations.EsteveLanaoRaceHeartRate.Id)
                .Add(
                    "Peak heart rate at the finish",
                    Invariant($"{max} × 98% in a 5 km, 97% from there to the half marathon, 94% in the marathon"),
                    Invariant($"{Whole(max * 0.98)}, {Whole(max * 0.97)}, and {Whole(max * 0.94)} bpm"),
                    Citations.EsteveLanaoRaceHeartRate.Id)
                .Add(
                    "Races shorter than 5 km",
                    "the same line for the average, and the whole max for the peak at 2 mile or less",
                    Invariant($"{max} bpm at the finish. The paper's shortest race is 5 km, so this part is the site's extension"))
                .Add(
                    Invariant($"Races under {SettleMinutes:0} minutes"),
                    Invariant($"heart rate is still rising at the finish, so the row reads above the {settled.Label} average"),
                    Invariant($"above {AverageOf(max, settled.Seconds)}, near {max} bpm. The {SettleMinutes:0} minutes is the site's reading"));
        }

        if (measured is not null && rows.FirstOrDefault(r => r.HeartRate?.Kind == RaceHeartRate.Measured) is { } race)
        {
            trace.Add(
                Invariant($"{race.Label}: heart rate in the race itself"),
                "the average over the timed part, then the highest reading",
                measured.PeakHr is { } peak
                    ? Invariant($"{measured.AverageHr} and {peak} bpm, as the watch recorded them")
                    : Invariant($"{measured.AverageHr} bpm, as the watch recorded it"));
        }

        return [.. trace.Steps];
    }

    private static int Whole(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);

    private readonly record struct Band(string Zone, int Fast, int Slow)
    {
        public bool Holds(int secPerKm) => secPerKm >= Fast && secPerKm <= Slow;

        public int GapTo(int secPerKm) => secPerKm < Fast ? Fast - secPerKm : secPerKm - Slow;
    }
}
