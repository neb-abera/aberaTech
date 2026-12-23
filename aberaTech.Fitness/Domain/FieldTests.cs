using System.Text.RegularExpressions;
using NodaTime;

namespace aberaTech.Fitness.Domain;

/// <summary>A logged run with what a field test is read from.</summary>
public sealed record FieldTestRun(
    Guid ActivityId,
    LocalDate Date,
    string Name,
    double? DistanceMeters,
    double Seconds,
    int? AverageHr,
    bool? Indoor,
    IReadOnlyList<LoggedLap> Laps,
    RecordingHalves? Halves = null,
    double GradePercent = 0);

/// <summary>The recording's settled time split in two: each half's average heart rate and speed.</summary>
/// <param name="Seconds">How much of the recording the halves cover, when it is less than all of it.</param>
public sealed record RecordingHalves(
    double FirstHr, double SecondHr, double? FirstMetersPerSecond, double? SecondMetersPerSecond, double? Seconds = null);

/// <summary>A field test the log turned out to contain.</summary>
/// <param name="Kind">aet or threshold.</param>
/// <param name="SecPerKm">The pace held, over the part of the run that is the measurement. A drift test on an incline gives the flat pace of the same cost.</param>
/// <param name="GradePercent">The treadmill incline the test was run at; 0 outdoors.</param>
/// <param name="AverageHr">The heart rate held, likewise.</param>
/// <param name="DriftPercent">Pace-to-heart-rate decoupling between the halves, when laps allowed it.</param>
/// <param name="Evidence">How it was recognized and what it showed, in one sentence.</param>
public sealed record FieldTest(
    string Kind,
    Guid ActivityId,
    LocalDate Date,
    double SecPerKm,
    int AverageHr,
    double? DriftPercent,
    bool Indoor,
    string Evidence,
    double GradePercent = 0);

/// <summary>What the latest tests say the profile's thresholds should be.</summary>
/// <param name="AetHr">A new aerobic-threshold heart rate, or null to leave it.</param>
/// <param name="LtHr">A new lactate-threshold heart rate, or null to leave it.</param>
/// <param name="LtSecPerKm">A new lactate-threshold pace, or null to leave it.</param>
/// <param name="Reason">Why, in a sentence.</param>
/// <param name="Basis">The citation id the rule comes from.</param>
public sealed record ThresholdSuggestion(int? AetHr, int? LtHr, double? LtSecPerKm, string Reason, string Basis);

/// <summary>
/// Finds the field tests the athlete ran and named, so the thresholds the
/// models run on are measured by the protocol written for them.
/// </summary>
/// <remarks>
/// <b>A test counts only when its name says it was one.</b> A training run
/// is not a test, however close it sat to a threshold: it has no settled
/// warm-up, no fixed speed, and no intent to measure. Until 2026-11-04 an
/// unnamed steady run near the AeT heart rate, or a tempo run at threshold
/// pace, was read as a test and moved the thresholds. Neb ruled that out.
///
/// <b>Aerobic-threshold test.</b> Evoke's heart-rate drift test (Military
/// Athlete Foundational Plan, weeks 3 and 13 and Block 2 test week): warm up
/// at least 10 to 15 minutes at nose-breathing effort, find the pace where
/// the heart rate holds within 2 to 3 beats for 3 minutes, then run 60
/// minutes on a treadmill at 2% without touching the speed, or 30 to 45
/// minutes on a flat loop or track outdoors. The warm-up is saved as its
/// own activity first. The recording is read over its settled time: the
/// climb to a steady heart rate at the start, and after any stop, is left
/// out, because Evoke starts the test only once the heart rate holds.
/// Indoors the belt holds the pace, so the drift is the rise in heart rate
/// between the halves. Outdoors it is Friel's pace-to-heart-rate decoupling.
/// 5% or less and the starting heart rate was at or below the AeT. More and
/// it was above it (Johnston; Friel).
///
/// <b>Lactate-threshold test.</b> Evoke's 5-mile time trial: an even,
/// all-out effort of twenty to fifty minutes after a full warm-up. Evoke
/// reads it from the point the heart rate levels off to the end: "Drag your
/// cursor over the graph from that point forward and see what your average
/// heart rate is." The recording gives that point to the second, by the
/// same settled-heart-rate rule the drift test uses. A run with laps and no
/// recording starts at the first lap whose heart rate the next lap holds
/// within <see cref="LapLevelBpm"/> bpm. Until 2026-12-23 this read the
/// final 20 minutes, Friel's rule for his 30-minute test, which drops time
/// Evoke counts.
///
/// Citations: <see cref="Citations.UphillAthleteHrDrift"/>,
/// <see cref="Citations.EvokeFiveMileLt"/>, <see cref="Citations.MaffetoneMaf"/>.
/// </remarks>
public static class FieldTests
{
    public const string AetKind = "aet";
    public const string ThresholdKind = "threshold";

    /// <summary>How close to the AeT heart rate an unnamed run has to sit to be read as a test.</summary>
    public const int AetHrTolerance = 5;

    /// <summary>The shortest run that can be an aerobic-threshold test.</summary>
    public const double MinimumAetSeconds = 30 * 60;

    /// <summary>Decoupling at or below this puts the heart rate at or below the aerobic threshold.</summary>
    public const double DriftLimit = 0.05;

    /// <summary>When drift says the heart rate was too high, this is how far to lower it.</summary>
    public const int DriftStepDown = 5;

    /// <summary>Bounds of a continuous lactate-threshold effort.</summary>
    public const double MinimumThresholdSeconds = 18 * 60;
    public const double MaximumThresholdSeconds = 50 * 60;

    /// <summary>From laps alone, the heart rate has leveled off at the first lap the next one holds within this many bpm.</summary>
    public const int LapLevelBpm = 2;

    /// <summary>The leveled-off part of a threshold test has to last this long to be the measurement.</summary>
    public const double MinimumLeveledSeconds = 10 * 60;

    /// <summary>Each half of a drift test has to be at least this long to mean anything.</summary>
    public const double MinimumHalfSeconds = 10 * 60;

    /// <summary>Tests older than this no longer speak for the profile.</summary>
    public const int SuggestionWindowDays = 120;

    private static readonly Regex AetName = new(
        @"\b(maf[- ]test|aet[- ]test|aerobic[- ]threshold[- ]test|(hr|heart[- ]rate)[- ]drift([- ]test)?|drift[- ]test)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Whether a run is named as a heart-rate drift test.</summary>
    public static bool IsDriftTestName(string? name) => !string.IsNullOrWhiteSpace(name) && AetName.IsMatch(name);

    private static readonly Regex ThresholdName = new(
        @"\b(lthr|lactate[- ]threshold[- ]test|lt[- ]test|threshold[- ]test|time[- ]trial|tt|30[- ]?min(ute)?[- ]test)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Every test in the runs given, oldest first.</summary>
    public static IReadOnlyList<FieldTest> Detect(IEnumerable<FieldTestRun> runs, HeartRateBands bands, double vdot)
    {
        return runs
            .Select(TestPart)
            .Select(run => AsThresholdTest(run, bands, vdot) ?? AsAetTest(run, bands))
            .Where(test => test is not null)
            .Select(test => test!)
            .OrderBy(test => test.Date)
            .ToArray();
    }

    /// <summary>
    /// The run as far as the test goes: when the watch marked warm-up or
    /// cool-down laps, the laps between them, with their time, distance and
    /// heart rate. The halves already cover only that part, since the import
    /// reads them between the same laps.
    /// </summary>
    public static FieldTestRun TestPart(FieldTestRun run)
    {
        if (TestSpans.Of(run.Laps) is not { } span) return run;
        var laps = run.Laps.Skip(span.First).Take(span.Last - span.First + 1).ToArray();
        return run with
        {
            Seconds = span.Seconds,
            DistanceMeters = span.Meters ?? run.DistanceMeters,
            AverageHr = span.AverageHr ?? run.AverageHr,
            Laps = laps
        };
    }

    /// <summary>The newest drift test that held inside the 5% line, when it is recent enough to stand on.</summary>
    public static FieldTest? LatestAet(IReadOnlyList<FieldTest> tests, LocalDate today) =>
        tests.LastOrDefault(t => t.Kind == AetKind
                                 && t.Date >= today.PlusDays(-SuggestionWindowDays)
                                 && t.DriftPercent is <= DriftLimit);

    public static FieldTest? AsAetTest(FieldTestRun run, HeartRateBands bands)
    {
        if (run.DistanceMeters is not > 0 || run.Seconds < MinimumAetSeconds) return null;
        if (run.AverageHr is not { } recorded || recorded <= 0) return null;

        if (!AetName.IsMatch(run.Name)) return null;

        var indoor = run.Indoor == true;

        // The whole recording first, as Evoke reads it in TrainingPeaks; laps
        // only for a run imported before the halves were kept.
        var fromRecording = HalvesDrift(run.Halves, indoor);
        var drift = fromRecording ?? (indoor ? HeartRateDrift(run.Laps) : Drift(run.Laps));

        // The settled time, when the halves cover less than the recording.
        var settled = fromRecording is not null && run.Halves!.Seconds is { } covered && covered < run.Seconds - 30
            ? covered
            : (double?)null;
        var readFrom = fromRecording is null ? "read from the laps"
            : settled is null ? "read from the full recording"
            : $"read from the {settled / 60:0} min at a settled heart rate, with the {(run.Seconds - settled) / 60:0} min of climb after each start left out";
        if (fromRecording is not null && indoor)
        {
            readFrom += $" ({run.Halves!.FirstHr:0.0} bpm in the first half, {run.Halves.SecondHr:0.0} in the second)";
        }

        // The heart rate held is the settled time's, when that is what was read.
        var hr = settled is null ? recorded : (int)Math.Round((run.Halves!.FirstHr + run.Halves.SecondHr) / 2);
        // An incline costs more than the belt speed shows. The goal is a
        // flat pace, so the test is read as the flat run of the same cost.
        // On 2026-11-24 his test at 4.5 mph and 2% stood as 13:18 a mile
        // against a goal written for the flat.
        var belt = run.Seconds / (run.DistanceMeters.Value / 1000.0);
        var grade = indoor ? run.GradePercent : 0;
        var pace = run.Seconds / (TreadmillGrade.FlatEquivalentMeters(run.DistanceMeters.Value, grade) / 1000.0);
        var how = indoor
            ? "Named as a heart-rate drift test, indoors (drift is the heart-rate rise at a fixed belt speed)"
            : "Named as a heart-rate drift test, outdoors (drift is pace-to-heart-rate decoupling)";
        var verdict = drift switch
        {
            null => "the file carried neither second-by-second records nor laps, so drift could not be read",
            <= DriftLimit => $"drift {drift:0.0%} {readFrom}, inside the 5% line: {hr} bpm is at or below your AeT",
            _ => $"drift {drift:0.0%} {readFrom}, past the 5% line: {hr} bpm is above your AeT"
        };

        var held = grade > 0
            ? $"{Format.Pace(belt)}/km on the belt at {grade:0.#}%, which is {Format.Pace(pace)}/km flat,"
            : $"{Format.Pace(pace)}/km";
        return new FieldTest(
            AetKind, run.ActivityId, run.Date, pace, hr, drift, run.Indoor == true,
            $"{how}; {held} at {hr} bpm over {run.Seconds / 60:0} min; {verdict}.", grade);
    }

    public static FieldTest? AsThresholdTest(FieldTestRun run, HeartRateBands bands, double vdot)
    {
        if (run.DistanceMeters is not > 0) return null;
        if (run.Seconds < MinimumThresholdSeconds || run.Seconds > MaximumThresholdSeconds) return null;
        if (run.AverageHr is not { } hr || hr <= 0) return null;

        var pace = run.Seconds / (run.DistanceMeters.Value / 1000.0);
        if (!ThresholdName.IsMatch(run.Name)) return null;

        // Evoke: from where the heart rate leveled off to the end.
        var leveled = FromRecording(run) ?? FromLaps(run.Laps);
        var ltHr = leveled?.Hr ?? hr;
        var ltPace = leveled?.SecPerKm ?? pace;
        const string how = "Named as a threshold test";
        var climb = leveled is { } c ? Math.Max(0, run.Seconds - c.Seconds) : 0;
        var window = leveled switch
        {
            null => "whole run (the heart rate never held level for 10 min)",
            { } l when climb < 30 => $"whole {l.Seconds / 60:0} min, level from the start ({l.Source})",
            { } l => $"{l.Seconds / 60:0} min from where the heart rate leveled off, with the first {climb / 60:0} min of climb left out ({l.Source})"
        };

        return new FieldTest(
            ThresholdKind, run.ActivityId, run.Date, ltPace, ltHr, null, run.Indoor == true,
            $"{how}; {Format.Pace(ltPace)}/km at {ltHr} bpm over the {window}.");
    }

    /// <summary>
    /// What the most recent tests say the profile should read, or null when
    /// they agree with it already.
    /// </summary>
    public static ThresholdSuggestion? Suggest(
        IReadOnlyList<FieldTest> tests, HeartRateBands current, double? currentLtSecPerKm, LocalDate today)
    {
        var since = today.PlusDays(-SuggestionWindowDays);
        var aet = tests.LastOrDefault(t => t.Kind == AetKind && t.Date >= since);
        var lt = tests.LastOrDefault(t => t.Kind == ThresholdKind && t.Date >= since);

        int? aetHr = null;
        var reasons = new List<string>();
        var basis = Citations.UphillAthleteHrDrift.Id;

        if (aet is not null)
        {
            if (aet.DriftPercent is > DriftLimit)
            {
                var lowered = aet.AverageHr - DriftStepDown;
                if (lowered < current.AetHr)
                {
                    aetHr = lowered;
                    reasons.Add($"The {aet.Date:yyyy-MM-dd} test drifted {aet.DriftPercent:0.0%} at {aet.AverageHr} bpm, so that is above your AeT; lower it {DriftStepDown} bpm and retest.");
                }
            }
            else if (aet.AverageHr > current.AetHr + 2)
            {
                aetHr = aet.AverageHr;
                reasons.Add(aet.DriftPercent is { } drift
                    ? $"The {aet.Date:yyyy-MM-dd} test held {aet.AverageHr} bpm with {drift:0.0%} drift, so your AeT is at least that."
                    : $"The {aet.Date:yyyy-MM-dd} test was run at {aet.AverageHr} bpm; without laps its drift is unknown, so take it only if the effort stayed conversational.");
            }
        }

        int? ltHr = null;
        double? ltPace = null;
        if (lt is not null)
        {
            if (current.LtHr is null || Math.Abs(lt.AverageHr - current.LtHr.Value) > 2)
            {
                ltHr = lt.AverageHr;
            }

            if (currentLtSecPerKm is not { } pace || Math.Abs(lt.SecPerKm - pace) / pace > 0.02)
            {
                ltPace = lt.SecPerKm;
            }

            if (ltHr is not null || ltPace is not null)
            {
                basis = Citations.EvokeFiveMileLt.Id;
                reasons.Add($"The {lt.Date:yyyy-MM-dd} threshold test held {Format.Pace(lt.SecPerKm)}/km at {lt.AverageHr} bpm from where its heart rate leveled off.");
            }
        }

        if (aetHr is null && ltHr is null && ltPace is null) return null;
        return new ThresholdSuggestion(aetHr, ltHr, ltPace, string.Join(" ", reasons), basis);
    }

    /// <summary>
    /// Friel's decoupling: how much the speed-per-heartbeat of the second half
    /// fell short of the first. Null when the laps cannot make two halves.
    /// </summary>
    public static double? Drift(IReadOnlyList<LoggedLap> laps)
    {
        var usable = laps.Where(l => l.Seconds > 0 && l.DistanceMeters is > 0 && l.AverageHr is > 0).ToArray();
        if (usable.Length < 2) return null;

        var total = usable.Sum(l => l.Seconds);
        var first = new List<LoggedLap>();
        var second = new List<LoggedLap>();
        var elapsed = 0.0;
        foreach (var lap in usable)
        {
            (elapsed < total / 2 ? first : second).Add(lap);
            elapsed += lap.Seconds;
        }

        if (first.Count == 0 || second.Count == 0) return null;
        if (first.Sum(l => l.Seconds) < MinimumHalfSeconds || second.Sum(l => l.Seconds) < MinimumHalfSeconds) return null;

        var early = SpeedPerBeat(first);
        var late = SpeedPerBeat(second);
        return (early - late) / early;
    }

    /// <summary>
    /// Drift from the recording's two halves. Indoors the belt holds the
    /// speed, so it is the heart-rate rise. Outdoors it is pace-to-heart-rate
    /// decoupling: speed per beat in the first half against the second.
    /// </summary>
    public static double? HalvesDrift(RecordingHalves? halves, bool indoor)
    {
        if (halves is null || halves.FirstHr <= 0 || halves.SecondHr <= 0) return null;
        if (indoor) return (halves.SecondHr - halves.FirstHr) / halves.FirstHr;
        if (halves.FirstMetersPerSecond is not > 0 || halves.SecondMetersPerSecond is not > 0) return null;

        var early = halves.FirstMetersPerSecond.Value / halves.FirstHr;
        var late = halves.SecondMetersPerSecond.Value / halves.SecondHr;
        return (early - late) / early;
    }

    /// <summary>
    /// The rise in average heart rate from the first half to the second, for
    /// a test run at one fixed treadmill speed. A watch's indoor pace is an
    /// estimate, so the belt's constant speed stands in for it.
    /// </summary>
    public static double? HeartRateDrift(IReadOnlyList<LoggedLap> laps)
    {
        var usable = laps.Where(l => l.Seconds > 0 && l.AverageHr is > 0).ToArray();
        if (usable.Length < 2) return null;

        var total = usable.Sum(l => l.Seconds);
        var first = new List<LoggedLap>();
        var second = new List<LoggedLap>();
        var elapsed = 0.0;
        foreach (var lap in usable)
        {
            (elapsed < total / 2 ? first : second).Add(lap);
            elapsed += lap.Seconds;
        }

        if (first.Sum(l => l.Seconds) < MinimumHalfSeconds || second.Sum(l => l.Seconds) < MinimumHalfSeconds) return null;

        static double Hr(List<LoggedLap> half) => half.Sum(l => l.AverageHr!.Value * l.Seconds) / half.Sum(l => l.Seconds);
        return (Hr(second) - Hr(first)) / Hr(first);
    }

    private static double SpeedPerBeat(List<LoggedLap> laps)
    {
        var seconds = laps.Sum(l => l.Seconds);
        var meters = laps.Sum(l => l.DistanceMeters!.Value);
        var hr = laps.Sum(l => l.AverageHr!.Value * l.Seconds) / seconds;
        return meters / seconds / hr;
    }

    /// <summary>
    /// The recording's settled time, when the import found the heart rate
    /// leveled off after a climb: its average heart rate and pace.
    /// </summary>
    private static (int Hr, double SecPerKm, double Seconds, string Source)? FromRecording(FieldTestRun run)
    {
        if (run.Halves is not { Seconds: { } settled } h) return null;
        if (settled < MinimumLeveledSeconds || settled >= run.Seconds - 30) return null;
        if (h.FirstMetersPerSecond is not > 0 || h.SecondMetersPerSecond is not > 0) return null;

        // The halves split the settled time evenly, so their means are its means.
        var hr = (h.FirstHr + h.SecondHr) / 2;
        var speed = (h.FirstMetersPerSecond.Value + h.SecondMetersPerSecond.Value) / 2;
        return ((int)Math.Round(hr), 1000 / speed, settled, "read from the recording");
    }

    /// <summary>
    /// From laps alone: the laps from the first one whose heart rate the next
    /// lap holds within <see cref="LapLevelBpm"/> bpm, to the end.
    /// </summary>
    private static (int Hr, double SecPerKm, double Seconds, string Source)? FromLaps(IReadOnlyList<LoggedLap> laps)
    {
        var usable = laps.Where(l => l.Seconds > 0 && l.DistanceMeters is > 0 && l.AverageHr is > 0).ToArray();
        if (usable.Length < 2) return null;

        for (var i = 0; i < usable.Length - 1; i++)
        {
            if (Math.Abs(usable[i + 1].AverageHr!.Value - usable[i].AverageHr!.Value) > LapLevelBpm) continue;

            var taken = usable.Skip(i).ToArray();
            var seconds = taken.Sum(l => l.Seconds);
            if (seconds < MinimumLeveledSeconds) return null;
            var meters = taken.Sum(l => l.DistanceMeters!.Value);
            var hr = taken.Sum(l => l.AverageHr!.Value * l.Seconds) / seconds;
            return ((int)Math.Round(hr), seconds / (meters / 1000.0), seconds, "read from the laps");
        }

        return null;
    }

    private static LoggedSession Session(FieldTestRun run) =>
        new("run", run.DistanceMeters, run.Seconds, run.Laps, run.Indoor, run.AverageHr);
}
