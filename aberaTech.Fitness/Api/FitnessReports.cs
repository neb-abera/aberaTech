using System.Globalization;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using aberaTech.Fitness.Plan;
using aberaTech.Fitness.Sync;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace aberaTech.Fitness.Api;

/// <summary>
/// The athlete as the model sees them: an anchor, a fitted set of parameters,
/// the week they are currently training, and the history all three came from.
/// </summary>
internal sealed record AthleteSnapshot(
    AthleteSettings Row,
    double AnchorVdot,
    double? ReclaimVdot,
    TrainingDose MeasuredDose,
    int MeasuredSessions,
    double MeasuredWeeks,
    FitResult Fit,
    double? DeficiencySpread,
    double? EasyPaceSecPerKm,
    IReadOnlyList<MonthlyAerobicPoint> Trend,
    IReadOnlyList<FitObservation> Observations,
    EvidenceWindow Evidence,
    TrainingDose? CrossDose = null,
    IReadOnlyList<CardioWeek>? Cardio = null);

/// <summary>Builds the analysis and prediction views out of stored data and the domain models.</summary>
public static class FitnessReports
{
    /// <summary>Weeks of log that count as "the week you are on now".</summary>
    private const double RecentWeeks = 8;

    /// <summary>Distances every projection reports unless the caller names others.</summary>
    public static IReadOnlyList<double> DefaultDistances { get; } =
        [1.5 * Vdot.MileMeters, 2 * Vdot.MileMeters, 5 * Vdot.MileMeters];

    /// <summary>Horizons every projection reports unless the caller names others.</summary>
    public static IReadOnlyList<double> DefaultHorizons { get; } = [0, 3, 6, 12, 18, 24];

    public static async Task<SummaryDto> SummaryAsync(
        FitnessDbContext database, IClock clock, CancellationToken cancellationToken)
    {
        var history = await TrainingHistory.LoadAsync(database, cancellationToken);
        var evidence = await ReadinessEvidence.LoadAsync(database, cancellationToken);
        var predictions = await database.Predictions.AsNoTracking().ToListAsync(cancellationToken);
        var syncs = await database.SyncStates.AsNoTracking().ToListAsync(cancellationToken);

        var newestFiling = await database.Filings.AsNoTracking()
            .OrderByDescending(f => f.FiledAt)
            .FirstOrDefaultAsync(cancellationToken);

        // Enough days for the week he ate and for the weigh-ins they are checked against.
        var newest = database.LoseItDays
            .OrderByDescending(d => d.Date)
            .Select(d => d.Date)
            .Take(WeightCheck.WindowDays + WeightCheck.RateStaleAfterDays + CalorieCheck.WindowDays);
        // However long ago the dev box last read a budget, the days since are set against it.
        var budgeted = database.LoseItDays
            .Where(d => d.BudgetKcal != null)
            .OrderByDescending(d => d.Date)
            .Select(d => d.Date)
            .Take(CalorieDays.ExtraDays);
        var loseItDays = await database.LoseItDays.AsNoTracking()
            .Where(d => newest.Contains(d.Date) || budgeted.Contains(d.Date))
            .ToListAsync(cancellationToken);
        var restingRate = await database.RestingRates.AsNoTracking()
            .OrderByDescending(r => r.Date)
            .FirstOrDefaultAsync(cancellationToken);

        return Summary(history, evidence, predictions, clock.GetCurrentInstant(), syncs, newestFiling, loseItDays, restingRate);
    }

    /// <summary>The energy of each day's recorded workouts, by the athlete's own day.</summary>
    private static Dictionary<LocalDate, double> WorkoutKcal(IEnumerable<Activity> activities) =>
        activities
            .Where(a => a.LocalDay is not null && a.Kcal is not null)
            .GroupBy(a => a.LocalDay!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(a => a.Kcal!.Value));

    /// <summary>The summary, from a log that has already been read.</summary>
    internal static SummaryDto Summary(
        TrainingHistory history,
        ReadinessEvidence evidence,
        IReadOnlyList<LockedPrediction> predictions,
        Instant now,
        IReadOnlyList<SyncState>? syncs = null,
        PredictionFiling? newestFiling = null,
        IReadOnlyList<LoseItDay>? loseItDays = null,
        RestingRate? restingRate = null)
    {
        var row = history.Row;
        var settings = SettingsOf(row);
        var weight = evidence.LatestWeight;

        var zone = DateTimeZoneProviders.Tzdb["Etc/UTC"];
        var today = now.InZone(zone).Date;

        var trend = AerobicAnalysis.MonthlyTrend(SteadyRuns(history.Activities, row), settings.ReferenceHr);

        var weeks = WeeklyVolumes(
            history.Activities.Where(a => a.Sport == "run" || a.Sport == "ruck").ToList(), zone);
        var days = DailyVolumes(
            history.Activities.Where(a => a.Sport == "run" || a.Sport == "ruck").ToList(), zone, today);

        var strength = StrengthTrend(evidence.Sets, zone);

        var highlights = Highlights.Build(
            trend,
            days.Select(d => new DayMinutes(LocalDatePattern(d.Date), d.Minutes)).ToArray(),
            strength.Select(s => new E1RmPoint(LocalDatePattern(s.Date), s.Exercise, s.E1RmKg)).ToArray(),
            today);

        double? spread = null;
        if (settings.LtSecondsPerKm is { } lt && trend.Count > 0)
        {
            spread = AerobicAnalysis.DeficiencySpread(trend[^1].MedianNormalizedSecPerKm, lt);
        }

        var paces = PlanTargets.For(settings.StartVdot, PlanTargets.Grade(row.TreadmillGradePercent))
            .Select(p => new TrainingPaceDto(
                p.Zone, p.Name, p.Purpose,
                p.PaceFast, p.PaceSlow, p.KmhLow, p.KmhHigh,
                p.Zone == "R" ? [.. PlanTargets.RepeatMeters.Select(p.Repeat)] : null))
            .ToArray();

        var (measured, sessions, lapSplit) = MeasuredDose(history.Activities, row, now);
        var (tests, suggestion) = FieldTestsIn(history.Activities, row, today);
        var durability = DurabilityOf(history.Activities, row, today);

        // Added in any order: Takeaways puts them in the order they are read.
        var findings = highlights.ToList();
        findings.AddRange(SyncSchedule.StaleFindings(syncs ?? [], now));
        var phoneQuiet = SyncSchedule.PhoneQuiet(syncs ?? [], now);
        if (phoneQuiet is not null) findings.Add(phoneQuiet);
        var scaleUnread = SyncSchedule.ScaleUnread(syncs ?? [], now);
        if (scaleUnread is not null) findings.Add(scaleUnread);
        var readiness = ReadinessReports.Build(history, evidence, trend, today);
        var plan = WeightPlanOf(row);
        var weighIns = evidence.BodyMetrics.Select(m => new DatedValue(m.Date, m.WeightKg * BodyMass.PoundsPerKg)).ToArray();
        var diary = (loseItDays ?? []).Select(d => new StoredDay(d.Date, d.FoodKcal, d.ExerciseKcal, d.BudgetKcal, d.EerKcal)).ToArray();
        var logged = CalorieDays.Fill(diary, WorkoutKcal(history.Activities));
        var calories = CalorieCheck.Read(
            plan,
            logged,
            weighIns,
            FatFreeMassOf(readiness.Body.LatestDxa),
            restingRate is null ? null : new MeasuredRestingRate(restingRate.Date, restingRate.KcalPerDay),
            today,
            foodOnly: diary.Length > 0 && logged.Count == 0);
        findings.AddRange(calories?.Findings ?? []);
        var trajectory = WeightTrajectory.Read(plan, weighIns, today);
        findings.AddRange(WeightCheck.Findings(
            plan, weighIns, today, phoneQuiet is not null || scaleUnread is not null, caloriesRead: calories?.Steps.Count > 0));
        if (Highlights.Anchor(row.VdotMeasuredOn, today) is { } anchor) findings.Add(anchor);
        if (suggestion is not null) findings.Add(Suggested(suggestion));
        findings.AddRange(Durability.Highlights(durability));

        // The ledger's discipline: something locked ahead of the next test,
        // and every due prediction scored.
        var ledger = predictions
            .Select(l => new LedgerEntry(l.Id, l.MadeOn, l.TargetDate, l.DistanceMeters, l.PredictedSeconds, l.ActualSeconds))
            .OrderBy(l => l.TargetDate)
            .ToArray();
        findings.AddRange(Ledger.Highlights(ledger, null, today, PredictionFilings.HasPending(newestFiling, today)));

        var summary = new SummaryDto(
            settings with { CurrentWeightKg = weight?.WeightKg },
            trend.Select(p => new AerobicPointDto(
                $"{p.Year:0000}-{p.Month:00}", p.MedianNormalizedSecPerKm, p.RunCount, p.IndoorRuns, p.GradedRuns)).ToArray(),
            weeks,
            days,
            strength,
            Takeaways.Order(findings).Select(h => new HighlightDto(h.Kind, h.Headline, h.Evidence, h.Positive)).ToArray(),
            paces,
            Dose(measured),
            Steps(SessionMix.Explain(measured, RecentWeeks, sessions, lapSplit)),
            spread,
            history.Activities.Count,
            readiness,
            tests.Select(t => new FieldTestDto(
                t.Kind, t.ActivityId, t.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                t.SecPerKm, t.AverageHr, t.DriftPercent, t.Indoor, t.Evidence)).ToArray(),
            suggestion is null
                ? null
                : new ThresholdSuggestionDto(
                    suggestion.AetHr, suggestion.LtHr, suggestion.LtSecPerKm, suggestion.Reason, suggestion.Basis),
            new DurabilityDto(
                durability.AcuteLoad,
                durability.ChronicLoad,
                durability.Acwr,
                durability.Monotony,
                durability.WeeklyStrain,
                durability.ImpactStreakDays,
                durability.RestDaysLast7,
                durability.DaysOfLog,
                durability.Days.Select(d => new DailyLoadDto(d.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), d.Load, d.Impact)).ToArray(),
                Steps(durability.Steps)),
            AnchorOf(history),
            (history.Efforts ?? []).Select(e => new EffortDto(
                e.Id?.ToString(),
                e.Kind.ToString(),
                IsoDate(e.Date),
                e.Name,
                e.DistanceMeters,
                e.Seconds,
                e.AltitudeMeters,
                e.Vdot,
                ReferenceEquals(e, history.Anchor?.Effort),
                e.Kind == EffortKind.Entered,
                e.Note)).ToArray(),
            (history.Skipped ?? []).Select(s => new SkippedTestDto(s.ActivityId.ToString(), IsoDate(s.Date), s.Name, s.Reason)).ToArray(),
            PlacesOf(history, today),
            Calories: calories is null ? null : new CaloriesDto(calories.Reading, calories.Notes, Steps(calories.Steps)),
            Weight: trajectory is null ? null : WeightOf(trajectory),
            Budget: BudgetOf(loseItDays));

        return summary with { Digest = DigestReports.Compose(summary, today) };
    }

    /// <summary>The weight forecast in kilograms, as the page reads it.</summary>
    private static WeightDto WeightOf(WeightTrajectoryReading read) =>
        new(read.Reading,
            read.Notes,
            BodyMass.Kg(read.GoalLb),
            read.State is { } state ? IsoDate(state.LevelOn) : null,
            read.State is { } level ? BodyMass.Kg(level.LevelLb) : null,
            [.. read.WeighIns.Select(w => new WeighInDto(IsoDate(w.Date), BodyMass.Kg(w.Value)))],
            [.. read.Paths.Select(p => new WeightPathDto(p.Name, BodyMass.Kg(p.LbPerWeek), Iso(p.On), Iso(p.Earliest), Iso(p.Latest)))],
            Steps(read.Steps));

    private static string? Iso(LocalDate? date) => date is { } day ? IsoDate(day) : null;

    /// <summary>The weight plan he set in Lose It, in the pounds the weight model works in.</summary>
    internal static WeightPlan? WeightPlanOf(AthleteSettings row) =>
        row is { WeightPlanStartedOn: { } started, WeightPlanKgPerWeek: { } perWeek, GoalWeightKg: { } goalKg }
            ? new WeightPlan(started, perWeek * BodyMass.PoundsPerKg, goalKg * BodyMass.PoundsPerKg)
            : null;

    /// <summary>What the scan weighed that was not fat; null without a scan, or without a weight near its day.</summary>
    private static FatFreeMass? FatFreeMassOf(DxaReadingDto? scan) =>
        scan is { WeightKg: { } kg }
            ? new FatFreeMass(LocalDatePattern(scan.Date), BodyComposition.LeanMassKg(kg, scan.BodyFatPercent))
            : null;

    /// <summary>A test on the log that disagrees with the thresholds in use, as something to act on.</summary>
    private static Highlight Suggested(ThresholdSuggestion suggestion)
    {
        var values = new List<string>();
        if (suggestion.AetHr is { } aet) values.Add(Text($"aerobic threshold {aet} bpm"));
        if (suggestion.LtHr is { } lt) values.Add(Text($"lactate threshold {lt} bpm"));
        if (suggestion.LtSecPerKm is { } pace) values.Add(Text($"lactate threshold pace {Format.Pace(pace)}/km"));
        return new Highlight("threshold-suggestion",
            $"A test suggests a new {string.Join(", ", values)}",
            $"{suggestion.Reason} Apply it on the Data tab.",
            Positive: false);
    }

    private static string IsoDate(LocalDate date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static AnchorDto? AnchorOf(TrainingHistory history)
    {
        if (history.Anchor is not { } anchor) return null;
        var effort = anchor.Effort;
        return new AnchorDto(
            anchor.Vdot,
            anchor.On is { } on ? IsoDate(on) : null,
            effort?.Kind.ToString() ?? "Default",
            effort?.Name,
            effort is { Kind: not EffortKind.TypedVdot } ? effort.DistanceMeters : null,
            effort is { Kind: not EffortKind.TypedVdot } ? effort.Seconds : null,
            effort is { Kind: not EffortKind.TypedVdot } ? effort.AltitudeMeters : null,
            anchor.Floor,
            anchor.Why,
            effort is { Kind: EffortKind.Recording, Id: { } id }
                ? ActivityLinks.For(history.Activities.FirstOrDefault(a => a.Id == id))
                : null);
    }

    private static IReadOnlyList<PlaceDto> PlacesOf(TrainingHistory history, LocalDate today)
    {
        var places = history.Places ?? [];
        var current = places
            .Where(p => p.Since is null || p.Since <= today)
            .OrderByDescending(p => p.Since ?? LocalDate.MinIsoValue)
            .FirstOrDefault();
        return places.Select(p => new PlaceDto(
            p.Id.ToString(),
            p.Since is { } since ? IsoDate(since) : null,
            p.Place,
            p.AltitudeMeters,
            ReferenceEquals(p, current))).ToArray();
    }

    /// <summary>The athlete's age this year, for the ageing in the trajectory; null when no birth year is recorded.</summary>
    internal static double? AgeOf(AthleteSettings row, int currentYear) =>
        row.BirthYear is { } born && ModelFactors.IsOn(row.DisabledFactors, ModelFactors.Ageing) ? currentYear - born : null;

    public static async Task<PredictionDto> PredictionsAsync(
        FitnessDbContext database,
        TrainingDose plan,
        double compliance,
        double? targetWeightKg,
        IReadOnlyList<double> distances,
        IReadOnlyList<double> horizons,
        int currentYear,
        PosteriorCache cache,
        CancellationToken cancellationToken,
        double? startHours = null,
        double rampPerWeek = 0,
        bool splitTotal = false,
        TrainingDose? alongside = null)
    {
        var athlete = await PosteriorSnapshotAsync(database, cache, currentYear, cancellationToken);
        var row = athlete.Row;
        var currentWeight = (await database.BodyMetrics.AsNoTracking().OrderByDescending(m => m.Date)
            .FirstOrDefaultAsync(cancellationToken))?.WeightKg;

        var altitudePenalty = Altitude.Penalty(row.HomeAltitudeMeters);
        var trace = new CalculationTrace();

        // The weight every number below is quoted at: what the athlete asked
        // for, or what they weigh now.
        var raceWeight = ModelFactors.IsOn(row.DisabledFactors, ModelFactors.RaceWeight)
            ? targetWeightKg ?? currentWeight
            : currentWeight;

        var startVdot = athlete.AnchorVdot;
        if (raceWeight is { } target && currentWeight is { } current && Math.Abs(target - current) > 0.01)
        {
            startVdot = BodyMass.AdjustVdot(startVdot, current, target);
            trace.Add(
                "Race weight, on the anchor",
                Text($"VDOT {athlete.AnchorVdot:0.0} × {current:0.0} ÷ {target:0.0} kg (absolute VO2 preserved)"),
                Text($"VDOT {startVdot:0.0}"),
                Citations.CuretonSparling.Id);
            if (BodyMass.Disclaimer(current, target) is { } beyond)
            {
                trace.Add("Race weight, past the research", beyond, "best case", Citations.CuretonSparling.Id);
            }
        }

        // And on the ceiling. A lifetime best was run at a bodyweight too, so
        // moving the anchor without moving the peak shrinks the reclaim runway
        // and makes racing lighter look worse than racing heavy.
        var reclaimVdot = BodyMass.AtRaceWeight(athlete.ReclaimVdot, athlete.Row.PastPeakWeightKg, raceWeight);
        if (reclaimVdot is { } reclaimed && athlete.ReclaimVdot is { } asRun
            && Math.Abs(reclaimed - asRun) > 0.01 && athlete.Row.PastPeakWeightKg is { } peakWeight
            && raceWeight is { } racing)
        {
            trace.Add(
                "Race weight, on the reclaimable peak",
                Text($"VDOT {asRun:0.0} × {peakWeight:0.0} ÷ {racing:0.0} kg (the best was set at {peakWeight:0.#} kg)"),
                Text($"VDOT {reclaimed:0.0}"),
                Citations.CuretonSparling.Id);
        }
        else if (athlete.ReclaimVdot is not null && athlete.Row.PastPeakWeightKg is null)
        {
            trace.Add(
                "Race weight, on the reclaimable peak",
                "not applied: the weight the lifetime best was set at is not recorded",
                "peak left as run",
                Citations.CuretonSparling.Id);
        }

        var massFactor = raceWeight is { } raceKg && currentWeight is { } nowKg
            ? BodyMass.AdjustVdot(1, nowKg, raceKg)
            : 1;
        var p = new TrajectoryParameters(
            startVdot, reclaimVdot, athlete.Fit.RatePerMonth.Value, athlete.Fit.Responsiveness.Value,
            AgeOf(athlete.Row, currentYear), massFactor);
        if (Math.Abs(massFactor - 1) > 1e-6)
        {
            trace.Add(
                "Race weight, on the ceiling",
                Text($"every ceiling a week supports × {massFactor:0.000}"),
                "the same absolute VO2 carried by less weight",
                Citations.CuretonSparling.Id);
        }

        var limits = LimitsFor(athlete, athlete.Fit.Responsiveness.Value);

        // A week given as a total is split the way the trainability card and
        // the Goals tab split it: within this athlete's recovery budget and
        // intensity cap, at his responsiveness. An elite athlete's default
        // limits put 0.4 VDOT between the Forecast's ceiling and the card's.
        if (splitTotal)
        {
            plan = DoseResponse.Allocate(plan.RunningHours, limits).Dose with { StrengthHours = plan.StrengthHours };
        }

        // The lifting and cardio the log shows ride along with the running,
        // as the Goals tab's week carries them. They are trained every week
        // from the first: only the running ramps.
        var steady = alongside?.Scale(compliance);
        var ramped = plan.Scale(compliance);
        plan = plan.Plus(alongside);

        var effective = ramped.Plus(steady);

        // The plan is projected as written unless a build-up was asked for.
        // Reading the starting week off the log answers a question nobody
        // asked when the log records years of not training.
        var schedule = rampPerWeek > 0 && startHours is { } from
            ? new DoseSchedule(
                ramped,
                DoseResponse.Allocate(from * compliance, limits).Dose,
                rampPerWeek,
                steady)
            : DoseSchedule.Constant(effective);
        var allocation = new DoseResponse.Allocation(
            effective,
            DoseResponse.Marginal(effective, TrainingZone.Easy, p.Responsiveness),
            0);

        // A week stated as hours is the hours trained. Compliance is a
        // written plan's, so the step shows only when it scales something.
        if (compliance < 1)
        {
            trace.Add(
                "Compliance",
                Text($"{plan.RunningHours:0.0} h planned × {Format.Percent(compliance)} kept"),
                Text($"{effective.RunningHours:0.0} h/week actually trained"),
                Citations.CogganPmc.Id);
        }

        trace
            .AddRange(DoseResponse.Explain(effective, p.Responsiveness))
            .Add(
                "Starting point",
                rampPerWeek > 0 && startHours is { } stated
                    ? Text($"building from the {stated:0.0} h/week you said you are on, at {Format.Percent(rampPerWeek)} a week")
                    : "the plan as written, trained in full from the first week",
                rampPerWeek > 0 && startHours is not null
                    ? Text($"{schedule.MonthsToFullDose():0.0} months of ramp")
                    : "no ramp",
                Citations.GabbettWorkload.Id)
            .AddRange(athlete.Fit.Steps);

        var curve = new List<BandDto>();
        for (double m = 0; m <= 30; m += 0.5)
        {
            curve.Add(BandOf(Forecast.At(p, athlete.Fit, schedule, m)));
        }

        var checkpoints = horizons
            .Select(m =>
            {
                var band = Forecast.At(p, athlete.Fit, schedule, m);
                return new CheckpointDto(
                    m, band.Vdot, band.Low, band.High,
                    distances.Select(d => Race(d, band, row.HomeAltitudeMeters)).ToArray());
            })
            .ToArray();

        var goals = new List<GoalOutlookDto>();
        foreach (var goal in await database.Goals.AsNoTracking().OrderBy(g => g.Metric).ToListAsync(cancellationToken))
        {
            if (GoalDistanceMeters(goal) is not { } distance) continue;

            var targetVdot = Vdot.FromRace(
                distance, Altitude.ToSeaLevel(goal.TargetValue, row.HomeAltitudeMeters) / 60.0);
            var monthsAway = MonthsUntil(goal.TargetDate);
            var report = Feasibility.Assess(
                Context(athlete, p, plan.RunningHours),
                new GoalRequest(distance, goal.TargetValue, Math.Max(0.5, monthsAway)),
                athlete.EasyPaceSecPerKm);

            goals.Add(new GoalOutlookDto(
                goal.Metric,
                goal.Label ?? Label(goal.Metric, distance),
                distance,
                goal.TargetValue,
                targetVdot,
                goal.TargetDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                monthsAway,
                Trajectory.MonthsToReach(p, schedule, targetVdot),
                Forecast.Probability(p, athlete.Fit, schedule, targetVdot, Math.Max(0.5, monthsAway)),
                report.Verdict.ToString(),
                report.Headline));
        }

        var assumptions = Assumptions(athlete, p, altitudePenalty, row);

        return new PredictionDto(
            Dose(plan),
            Dose(athlete.MeasuredDose),
            Dose(effective),
            // At race weight the curve levels off this much higher (VdotAt).
            Trajectory.Ceiling(p, effective) * p.MassFactor,
            allocation.HourPrice,
            allocation.StrainPrice,
            schedule.MonthsToFullDose(),
            athlete.AnchorVdot,
            startVdot,
            reclaimVdot,
            altitudePenalty * 100,
            curve,
            checkpoints,
            goals,
            FitOf(athlete),
            RealityCheck(athlete, p, schedule),
            Steps(trace.Steps),
            assumptions);
    }

    /// <summary>The full assessment of one goal, from any distance and any date.</summary>
    public static async Task<FeasibilityDto> GoalAsync(
        FitnessDbContext database,
        double distanceMeters,
        double targetSeconds,
        double monthsAvailable,
        double availableHours,
        int currentYear,
        PosteriorCache cache,
        CancellationToken cancellationToken)
    {
        var athlete = await PosteriorSnapshotAsync(database, cache, currentYear, cancellationToken);
        var currentWeight = (await database.BodyMetrics.AsNoTracking().OrderByDescending(m => m.Date)
            .FirstOrDefaultAsync(cancellationToken))?.WeightKg;

        // A goal is raced at the goal weight, as on the Goals tab.
        var p = new TrajectoryParameters(
            athlete.AnchorVdot,
            athlete.ReclaimVdot,
            athlete.Fit.RatePerMonth.Value,
            athlete.Fit.Responsiveness.Value,
            AgeOf(athlete.Row, currentYear),
            ModelFactors.IsOn(athlete.Row.DisabledFactors, ModelFactors.RaceWeight)
            && currentWeight is { } nowKg && athlete.Row.GoalWeightKg is { } raceKg
                ? BodyMass.AdjustVdot(1, nowKg, raceKg)
                : 1);

        var report = Feasibility.Assess(
            Context(athlete, p, availableHours),
            new GoalRequest(distanceMeters, targetSeconds, monthsAvailable),
            athlete.EasyPaceSecPerKm);

        return new FeasibilityDto(
            report.Verdict.ToString(),
            report.Headline,
            report.Detail,
            report.BindingConstraint,
            distanceMeters,
            targetSeconds,
            monthsAvailable,
            report.TargetVdot,
            report.StartVdot,
            report.Grade,
            report.GradeBand,
            report.RecordEquivalentSeconds,
            report.RecordHolder,
            report.CeilingReachable,
            report.Prescription is { } prescription
                ? new PrescriptionDto(
                    Dose(prescription.Dose),
                    prescription.HourPrice,
                    prescription.StrainPrice,
                    prescription.RampMonths,
                    prescription.WeeklyMiles)
                : null,
            report.MonthsAtHoursAvailable,
            report.EarliestMonths,
            report.ProbabilityByDate,
            report.MonthsForEvenOdds,
            report.AchievableSecondsByDate,
            Steps(report.Steps).Concat(Steps(athlete.Fit.Steps)).ToArray());
    }

    /// <summary>
    /// The athlete as the solver needs them: the cached posterior plus the
    /// fixed facts every what-if holds constant.
    /// </summary>
    public static async Task<SolverContext> SolverContextAsync(
        FitnessDbContext database,
        PosteriorCache cache,
        int currentYear,
        CancellationToken cancellationToken)
    {
        var athlete = await SnapshotAsync(database, currentYear, cancellationToken);
        var posterior = await PosteriorAsync(athlete, cache, cancellationToken);

        var mass = (await database.BodyMetrics.AsNoTracking().OrderByDescending(m => m.Date)
            .FirstOrDefaultAsync(cancellationToken))?.WeightKg;

        return new SolverContext(
            posterior,
            athlete.AnchorVdot,
            athlete.ReclaimVdot,
            athlete.MeasuredDose,
            mass,
            athlete.Row.HomeAltitudeMeters,
            LimitsFor(athlete),
            athlete.Row.PastPeakWeightKg,
            AgeOf(athlete.Row, currentYear),
            athlete.CrossDose,
            athlete.Cardio);
    }

    /// <summary>
    /// The posterior for this athlete, from the cache the solver shares. One
    /// set of priors for every caller, so every view reads the same draws.
    /// </summary>
    internal static Task<PosteriorSamples> PosteriorAsync(
        AthleteSnapshot athlete, PosteriorCache cache, CancellationToken cancellationToken)
    {
        var observations = athlete.Observations;
        return cache.GetAsync(
            observations,
            new Posterior.Priors(
                observations.Count > 0 ? observations[0].ObservedVdot : athlete.AnchorVdot,
                ResponsivenessSd: ModelFit.ResponsivenessSdFor(athlete.Row.DisabledFactors)),
            athlete.ReclaimVdot,
            cancellationToken);
    }

    /// <summary>
    /// The athlete with responsiveness from the posterior median, as the
    /// solver, the fan, and the trainability card read it.
    /// </summary>
    internal static async Task<AthleteSnapshot> WithPosteriorAsync(
        AthleteSnapshot athlete, PosteriorCache cache, CancellationToken cancellationToken) =>
        athlete with { Fit = athlete.Fit.WithPosterior(await PosteriorAsync(athlete, cache, cancellationToken)) };

    internal static async Task<AthleteSnapshot> PosteriorSnapshotAsync(
        FitnessDbContext database, PosteriorCache cache, int currentYear, CancellationToken cancellationToken) =>
        await WithPosteriorAsync(
            await SnapshotAsync(database, currentYear, cancellationToken), cache, cancellationToken);

    /// <summary>
    /// What this athlete's week is allowed to be: their own recovery budget and
    /// the intensity their base can carry, rather than an elite athlete's.
    /// </summary>
    internal static DoseLimits LimitsFor(AthleteSnapshot athlete, double responsiveness = 1.0) =>
        new(
            athlete.Row.SustainedWeeklyHours is { } sustained
                ? DoseResponse.StrainFor(sustained)
                : DoseResponse.EliteStrain,
            responsiveness,
            DoseResponse.IntensityCapFor(athlete.DeficiencySpread));

    private static AthleteContext Context(AthleteSnapshot athlete, TrajectoryParameters p, double availableHours) =>
        new(
            p,
            athlete.Fit,
            athlete.MeasuredDose,
            availableHours,
            AgeOf(athlete.Row, DateTime.UtcNow.Year) is { } age ? (int)age : null,
            athlete.Row.Female ?? false,
            athlete.Row.HomeAltitudeMeters);

    /// <summary>
    /// Assembles the athlete: the measured anchor, the reclaimable peak, the
    /// week they are training now, and the model fitted to the evidence.
    /// </summary>
    /// <remarks>
    /// Which history is evidence of how this athlete responds to training is
    /// one rule, <see cref="Evidence.For"/>, and every view reads it through
    /// here: the Forecast, the Goals tab, feasibility, the trainability card,
    /// the solver, and the digest. On 2026-12-14 the solver left history out
    /// by default while the Forecast and the Goals tab fitted nine sporadic
    /// months, and no view used the 5-mile time trial as evidence at all.
    /// </remarks>
    internal static async Task<AthleteSnapshot> SnapshotAsync(
        FitnessDbContext database, int currentYear, CancellationToken cancellationToken) =>
        Snapshot(
            await TrainingHistory.LoadAsync(database, cancellationToken),
            SystemClock.Instance.GetCurrentInstant(),
            currentYear);

    /// <summary>The same athlete, from a log that has already been read.</summary>
    internal static AthleteSnapshot Snapshot(TrainingHistory history, Instant now, int currentYear)
    {
        var row = history.Row;

        var trend = AerobicAnalysis.MonthlyTrend(SteadyRuns(history.Activities, row), row.ReferenceHr);

        var (measured, sessions, _) = MeasuredDose(history.Activities, row, now);
        var evidence = EvidenceOf(history);
        var observations = Observations(history.Activities, row, evidence, now);

        var fit = ModelFit.Fit(
            observations,
            new ModelFit.Priors(
                observations.Count > 0 ? observations[0].ObservedVdot : row.StartVdot,
                ResponsivenessSd: ModelFit.ResponsivenessSdFor(row.DisabledFactors)));

        // How far the aerobic threshold lags the lactate threshold, which is
        // what decides how much of a week should be spent above easy.
        double? spread = null;
        if (row.LtSecondsPerKm is { } lt && trend.Count > 0)
        {
            spread = AerobicAnalysis.DeficiencySpread(trend[^1].MedianNormalizedSecPerKm, lt);
        }

        var easyPace = TrainingPaces.For(row.StartVdot).Single(b => b.Zone == "E");

        return new AthleteSnapshot(
            row,
            row.StartVdot,
            ReclaimVdotFrom(row, currentYear),
            measured,
            sessions,
            RecentWeeks,
            fit,
            spread,
            (easyPace.FastSecPerKm + easyPace.SlowSecPerKm) / 2,
            trend,
            observations,
            evidence,
            CrossDose(history.Activities, row, now),
            CrossOn(row) ? SessionMix.Cardio(RecentSessions(history.Activities, now), RecentWeeks) : []);
    }

    /// <summary>The evidence rule, applied to this log.</summary>
    internal static EvidenceWindow EvidenceOf(TrainingHistory history)
    {
        var zone = DateTimeZoneProviders.Tzdb["Etc/UTC"];
        var runDays = history.Activities
            .Where(a => a.Sport == "run")
            .Select(a => a.StartedAt.InZone(zone).Date)
            .ToArray();
        return Evidence.For(history.Efforts ?? [], runDays);
    }

    /// <summary>
    /// What the fit and the posterior read: every race and named time trial
    /// inside the evidence, and the months of steady running after the
    /// start test, timed in months from it.
    /// </summary>
    /// <remarks>
    /// A race or time trial is scored at its sea-level equivalent by the
    /// altitude of where it was run, over the distance it was entered at: a
    /// certified course at its course distance. Normalized pace is a fitness
    /// signal, not a race result, so it is turned into a score by ratio to
    /// the most recent month and raised to the elasticity of VDOT with
    /// respect to speed (<see cref="Vdot.SpeedElasticity"/>), computed at the
    /// athlete's own pace rather than assumed to be one. Pace months enter
    /// once <see cref="ModelFit.MinimumObservations"/> of them are inside the
    /// evidence, enough to estimate the proxy's scale and scatter.
    /// </remarks>
    private static IReadOnlyList<FitObservation> Observations(
        IReadOnlyList<Activity> activities,
        AthleteSettings row,
        EvidenceWindow evidence,
        Instant now)
    {
        if (evidence.Since is not { } since) return [];

        var zone = DateTimeZoneProviders.Tzdb["Etc/UTC"];
        var today = now.InZone(zone).Date;
        var bands = Bands(row);

        double MonthsFrom(LocalDate date) => Period.Between(since, date, PeriodUnits.Days).Days / 30.4375;

        // The week trained in a month, over the part of it inside the evidence.
        TrainingDose DoseIn(int year, int month)
        {
            var first = new LocalDate(year, month, 1);
            var from = first < since ? since : first;
            var last = first.PlusMonths(1).PlusDays(-1);
            var to = last > today ? today : last;
            var weeks = Math.Max(1, (Period.Between(from, to, PeriodUnits.Days).Days + 1) / 7.0);

            var sessions = activities
                .Where(a =>
                {
                    var date = a.StartedAt.InZone(zone).Date;
                    return date >= from && date <= to;
                })
                .Select(Session)
                .ToArray();
            return SessionMix.WeeklyDose(sessions, weeks, row.StartVdot, bands, CrossOn(row));
        }

        var observations = evidence.Tests
            .Select(test => new FitObservation(
                MonthsFrom(test.Date), test.Vdot, DoseIn(test.Date.Year, test.Date.Month), ObservationKind.TimeTrial))
            .ToList();

        var trend = AerobicAnalysis.MonthlyTrend(
            SteadyRuns(activities, row).Where(r => evidence.Covers(r.Date)), row.ReferenceHr);

        if (trend.Count >= ModelFit.MinimumObservations)
        {
            var reference = trend[^1].MedianNormalizedSecPerKm;
            var elasticity = Vdot.SpeedElasticity(5000, reference * 5 / 60.0);

            foreach (var point in trend)
            {
                var first = new LocalDate(point.Year, point.Month, 1);
                var from = first < since ? since : first;
                var to = point.LastRun ?? first.PlusMonths(1).PlusDays(-1);
                var middle = from.PlusDays(Period.Between(from, to, PeriodUnits.Days).Days / 2);

                observations.Add(new FitObservation(
                    MonthsFrom(middle),
                    row.StartVdot * Math.Pow(reference / point.MedianNormalizedSecPerKm, elasticity),
                    DoseIn(point.Year, point.Month)));
            }
        }

        return observations.OrderBy(o => o.Months).ToArray();
    }

    /// <summary>The week the athlete is actually training, read out of the log.</summary>
    private static (TrainingDose Dose, int Sessions, int LapSplit) MeasuredDose(
        IReadOnlyList<Activity> activities, AthleteSettings row, Instant now)
    {
        var sessions = RecentSessions(activities, now);
        var lapSplit = sessions.Count(s => s.Sport == "run" && SessionMix.LapsDescribe(s));

        return (SessionMix.WeeklyDose(sessions, RecentWeeks, row.StartVdot, Bands(row), CrossOn(row)), sessions.Length, lapSplit);
    }

    private static LoggedSession[] RecentSessions(IReadOnlyList<Activity> activities, Instant now)
    {
        var since = now.Minus(Duration.FromDays(RecentWeeks * 7));
        return activities.Where(a => a.StartedAt >= since).Select(Session).ToArray();
    }

    private static bool CrossOn(AthleteSettings row) => ModelFactors.IsOn(row.DisabledFactors, ModelFactors.CrossTraining);

    /// <summary>The bike, ski erg, and rower of the recent weeks, as running; none when the switch is off.</summary>
    private static TrainingDose CrossDose(IReadOnlyList<Activity> activities, AthleteSettings row, Instant now) =>
        CrossOn(row)
            ? SessionMix.CrossDose(RecentSessions(activities, now), RecentWeeks, row.StartVdot, Bands(row))
            : new TrainingDose();

    private static RealityCheckDto RealityCheck(
        AthleteSnapshot athlete, TrajectoryParameters p, DoseSchedule schedule)
    {
        double? measured = null;
        var days = 0;
        // Measured over the evidence only, as the fit is: months before the
        // start test are not a training response.
        var trend = athlete.Trend
            .Where(t => athlete.Evidence.Since is { } since
                        && t.Year * 12 + t.Month >= since.Year * 12 + since.Month)
            .ToArray();
        if (trend.Length >= 2)
        {
            var first = trend[0];
            var last = trend[^1];
            measured = (first.MedianNormalizedSecPerKm - last.MedianNormalizedSecPerKm)
                       / first.MedianNormalizedSecPerKm * 100;
            days = ((last.Year - first.Year) * 12 + (last.Month - first.Month)) * 30;
        }

        var now = Vdot.MinutesFor(2 * Vdot.MileMeters, p.StartVdot);
        var inNinety = Vdot.MinutesFor(2 * Vdot.MileMeters, Trajectory.VdotAt(p, schedule, 3));

        return new RealityCheckDto(measured, days, (now - inNinety) / now * 100);
    }

    private static IReadOnlyList<string> Assumptions(
        AthleteSnapshot athlete, TrajectoryParameters p, double altitudePenalty, AthleteSettings row)
    {
        var assumptions = new List<string>
        {
            Text($"Fitness climbs towards a ceiling set by the training week, zone by zone with each zone saturating; the split is the one that maximises that ceiling [banister-impulse-response, seiler-polarized, ronnestad-strength]."),
            "Race equivalencies via Daniels VDOT [daniels-vdot].",
            Text($"Recovery is priced: an hour at threshold costs 2.5 easy hours and an hour of intervals 4.5, and the week is built from your logged volume at 8% a week rather than started at [coggan-training-load, gabbett-workload].")
        };

        var moved = athlete.Fit.RateShift is { Moved: true } || athlete.Fit.ResponsivenessShift is { Moved: true };
        assumptions.Add(moved
            ? Text($"Approach rate and responsiveness sampled from {athlete.Fit.Observations} observations in the evidence, {athlete.Fit.TimeTrials} of them races or time trials [seber-wild-nls].")
            : Text($"Your data has not yet moved the approach rate or responsiveness from the average, so both are the literature priors. The evidence holds {athlete.Fit.Observations} observation(s), {athlete.Fit.TimeTrials} of them races or time trials [seber-wild-nls]."));

        if (athlete.ReclaimVdot is { } reclaim)
        {
            assumptions.Add(Text(
                $"You have held VDOT {reclaim:0.0} before (age-adjusted [wma-age-grading]); fitness up to that level is reclaimed at {Retraining.ReclaimRateMultiplier:0.0}× the de-novo rate [mujika-retraining, muscle-memory]."));
        }

        if (altitudePenalty > 0)
        {
            assumptions.Add(Text(
                $"Times shown for your home altitude ({row.HomeAltitudeMeters:0} m): aerobic races run ~{Format.Percent(altitudePenalty, 1)} slower there than at sea level [peronnet-altitude]."));
        }

        assumptions.Add(row.SustainedWeeklyHours is { } sustained
            ? Text($"Ceilings are planned against your own recovery budget: the {sustained:0.#} h/week you have held for a month without breaking down [gabbett-workload].")
            : "No sustained week recorded, so ceilings assume a full-time endurance athlete's recovery budget. That budget is generous. Record the biggest week you have held for a month and every ceiling below becomes yours [gabbett-workload].");

        assumptions.Add(row.Female is null
            ? "Sex is unstated, so targets are graded against the open men's record book, the most permissive bound available [wma-age-grading]."
            : Text($"Targets are graded against the {(row.Female.Value ? "women's" : "men's")} record book, age-adjusted [wma-age-grading]."));

        return assumptions;
    }

    private static BandDto BandOf(Band band) =>
        new(band.Months, band.Vdot, band.Low, band.High, band.StandardDeviation);

    /// <summary>A band in VDOT, expressed as the race times it stands for.</summary>
    private static RaceTimeDto Race(double distanceMeters, Band band, double altitudeMeters)
    {
        double Seconds(double vdot) =>
            Altitude.AtAltitude(Vdot.MinutesFor(distanceMeters, vdot) * 60, altitudeMeters);

        // A higher VDOT is a faster time, so the band inverts.
        return new RaceTimeDto(distanceMeters, Seconds(band.Vdot), Seconds(band.High), Seconds(band.Low));
    }

    private static DoseDto Dose(TrainingDose dose) =>
        new(
            dose.EasyHours, dose.ThresholdHours, dose.IntervalHours, dose.StrengthHours,
            dose.RunningHours, dose.Strain, dose.EasyShare,
            TrainingDose.Zones
                .Select(z => new ZoneHoursDto(
                    z.ToString(),
                    dose[z],
                    TrainingDose.StrainWeight(z) * dose[z],
                    DoseResponse.Marginal(dose, z)))
                .ToArray());

    private static FitDto FitOf(AthleteSnapshot athlete)
    {
        var fit = athlete.Fit;
        static PriorShiftDto? Prior(PriorShift? shift) =>
            shift is null ? null : new PriorShiftDto(shift.PriorMean, shift.PriorSd, shift.Moved);

        return new(
            fit.StartVdot.Value,
            fit.RatePerMonth.Value,
            fit.RateRange?.Low ?? fit.RatePerMonth.Interval().Low,
            fit.RateRange?.High ?? fit.RatePerMonth.Interval().High,
            fit.Responsiveness.Value,
            fit.ResponsivenessRange?.Low ?? fit.Responsiveness.Interval().Low,
            fit.ResponsivenessRange?.High ?? fit.Responsiveness.Interval().High,
            fit.ResidualSd,
            fit.RSquared,
            fit.Observations,
            fit.DataWeight,
            Steps(fit.Steps),
            fit.TimeTrials,
            Prior(fit.RateShift),
            Prior(fit.ResponsivenessShift),
            EvidenceOf(athlete.Evidence));
    }

    internal static EvidenceDto EvidenceOf(EvidenceWindow evidence) =>
        new(
            evidence.Since?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            evidence.StartTest?.Name,
            evidence.Why,
            Evidence.BreakDays,
            evidence.Tests
                .Select(t => new EvidenceTestDto(
                    t.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    t.Name, t.DistanceMeters, t.Seconds, t.AltitudeMeters, t.Vdot))
                .ToArray(),
            evidence.Months
                .Select(m => new EvidenceMonthDto(Text($"{m.Year:0000}-{m.Month:00}"), m.Runs, m.Counts, m.Why))
                .ToArray());

    private static IReadOnlyList<StepDto> Steps(IReadOnlyList<CalculationStep> steps) =>
        steps.Select(s => new StepDto(s.Label, s.Expression, s.Value, s.CitationId)).ToArray();

    private static double MonthsUntil(LocalDate date)
    {
        var today = SystemClock.Instance.GetCurrentInstant().InZone(DateTimeZoneProviders.Tzdb["Etc/UTC"]).Date;
        return Period.Between(today, date, PeriodUnits.Days).Days / 30.4375;
    }

    /// <summary>The distance a goal is over: the one it stores, or the one its key implies.</summary>
    internal static double? GoalDistanceMeters(Goal goal) =>
        goal.DistanceMeters ?? RunGoalDistanceMeters(goal.Metric);

    internal static double? RunGoalDistanceMeters(string metric) => metric switch
    {
        "run-1.5mi" => 1.5 * Vdot.MileMeters,
        "run-2mi" => 2 * Vdot.MileMeters,
        "run-5mi" => 5 * Vdot.MileMeters,
        "run-10mi" => 10 * Vdot.MileMeters,
        _ => null
    };

    private static string Label(string metric, double distanceMeters) => metric switch
    {
        "run-1.5mi" => "1.5-mile run",
        "run-2mi" => "2-mile run",
        "run-5mi" => "5-mile run",
        "run-10mi" => "10-mile run",
        _ => Text($"{Format.Distance(distanceMeters)} run")
    };

    /// <summary>
    /// Genetic trainability on this athlete's record: the belief the model
    /// started from, what his runs moved it to, and what each end of that
    /// range buys on his saved week. The scale places those numbers in
    /// HERITAGE, the study behind the belief.
    /// </summary>
    internal static (IReadOnlyList<FactorRowDto> Steps, IReadOnlyList<FactorRowDto> Scale) Trainability(
        AthleteSettings row, SolverContext context)
    {
        static FactorRowDto Line(string label, string expression, string value, Citation? cited = null) =>
            new(label, expression, value, cited is null ? null : $"{cited.Work} ({cited.Year})", cited?.Url);
        static string Time(double vdot) => $"3200 m in {Format.Clock(Vdot.MinutesFor(3200, vdot) * 60)}";
        static string Evidence(PosteriorSamples posterior)
        {
            var paceMonths = posterior.Observations - posterior.TimeTrials;
            return Text($"{posterior.TimeTrials} race(s) or time trial(s) and {paceMonths} month(s) of steady running in the evidence");
        }

        var on = ModelFactors.IsOn(row.DisabledFactors, ModelFactors.Trainability);
        var sd = ModelFit.ResponsivenessSdFor(row.DisabledFactors);
        var (median, low, high) = context.Posterior.Summary(d => d.Responsiveness);
        var hours = row.AvailableHoursPerWeek;

        // The ceiling a week supports at a given trainability, the same
        // arithmetic as the Forecast's training week.
        double CeilingAt(double r) => DoseResponse.Ceiling(
            DoseResponse.Allocate(hours, context.Limits with { Responsiveness = r }).Dose
                with { StrengthHours = Math.Round(context.LoggedDose.StrengthHours, 2) },
            r);

        var steps = new List<FactorRowDto>
        {
            Line("Starting belief",
                on ? "switch on: HERITAGE's spread" : "switch off: near the average person",
                Text($"{1.0:0.00} ± {sd:0.00}"),
                on ? Citations.HeritageGenomic : null),
            context.Posterior.ResponsivenessShift is { Moved: false }
                ? Line("What your data says",
                    Text($"{Evidence(context.Posterior)}. It has not yet moved this from the average"),
                    Text($"{median:0.00} ({low:0.00} to {high:0.00}), the same as the starting belief"))
                : Line("What your data says",
                    Text($"{Evidence(context.Posterior)}, middle 80%"),
                    Text($"{median:0.00} ({low:0.00} to {high:0.00})")),
        };
        foreach (var (label, r) in new[] { ("Low end", low), ("Middle", median), ("High end", high) })
        {
            var ceiling = CeilingAt(r);
            steps.Add(Line(
                Text($"{label}, {r:0.00}"),
                Text($"your {hours:0.#} h week supports VDOT {ceiling:0.0}"),
                Time(ceiling)));
        }

        var heritage = Citations.HeritageGenomic;
        IReadOnlyList<FactorRowDto> scale =
        [
            Line("Average gain", "about 400 ml/min of VO2max", "1.00", heritage),
            Line("One SD below and above", "about 200 and 600 ml/min", "0.50 and 1.50", heritage),
            Line("Fewest favorable gene variants", "9 or fewer of 21, gained 221 ml/min", "0.55", heritage),
            Line("Most favorable gene variants", "19 or more of 21, gained 604 ml/min", "1.51", heritage),
            Line("Whole range", "−114 to +1,097 ml/min", "−0.29 to 2.74", heritage),
            Line("The model's limits", "a value outside is never used", "0.30 to 3.00"),
        ];
        return (steps, scale);
    }

    /// <summary>The age-adjusted reclaimable peak from stored settings, if any.</summary>
    internal static double? ReclaimVdotFrom(AthleteSettings row, int currentYear)
    {
        if (row.PastPeakDistanceMeters is not { } distance || row.PastPeakSeconds is not { } seconds
            || !ModelFactors.IsOn(row.DisabledFactors, ModelFactors.PastPeak))
        {
            return null;
        }

        var peakVdot = Vdot.FromRace(distance, Altitude.ToSeaLevel(seconds, row.PastPeakAltitudeMeters ?? row.HomeAltitudeMeters) / 60.0);

        if (row is { BirthYear: { } birthYear, PastPeakYear: { } peakYear }
            && ModelFactors.IsOn(row.DisabledFactors, ModelFactors.Ageing))
        {
            return Retraining.AgeAdjustedPeak(
                peakVdot,
                ageAtPeak: Math.Max(0, peakYear - birthYear),
                ageNow: Math.Max(peakYear - birthYear, currentYear - birthYear));
        }

        return peakVdot;
    }

    /// <summary>
    /// The runs the aerobic trend may read pace-at-heart-rate from: steady
    /// efforts below the lactate threshold, judged by heart rate and, where
    /// the watch recorded laps, by how evenly they were run. A treadmill
    /// run carries the incline it was set to, so its pace is read as the
    /// flat run of the same cost.
    /// </summary>
    private static IReadOnlyList<SteadyRun> SteadyRuns(IReadOnlyList<Activity> activities, AthleteSettings row)
    {
        var zone = DateTimeZoneProviders.Tzdb["Etc/UTC"];
        var bands = Bands(row);

        return MeasuredRuns(activities)
            .Where(a => SessionMix.IsSteady(Session(a), bands))
            .Select(a =>
            {
                var date = a.StartedAt.InZone(zone).Date;
                var indoor = a.Indoor == true;
                return new SteadyRun(
                    date,
                    a.DistanceMeters!.Value,
                    a.DurationSeconds,
                    a.AverageHr!.Value,
                    indoor,
                    TreadmillGrade.For(indoor, date, a.Name, row.TreadmillGradePercent, row.TreadmillGradeSince));
            })
            .ToArray();
    }

    /// <summary>The recent load, day by day, through the same zone split the dose uses.</summary>
    private static DurabilityReport DurabilityOf(
        IReadOnlyList<Activity> activities, AthleteSettings row, LocalDate today)
    {
        var zone = DateTimeZoneProviders.Tzdb["Etc/UTC"];

        // The log is held oldest first.
        Instant? first = activities.Count > 0 ? activities[0].StartedAt : null;

        var since = today.PlusDays(-(Durability.ChronicDays + Durability.StreakLimit + 30)).AtStartOfDayInZone(zone).ToInstant();
        var recent = activities.Where(a => a.StartedAt >= since);

        var bands = Bands(row);
        var sessions = recent
            .Select(a => new LoadedSession(a.StartedAt.InZone(zone).Date, a.Sport, SessionMix.Split(Session(a), row.StartVdot, bands)))
            .ToList();

        // The log may be older than the window; the ratio's waiting period is
        // about the log's age, not the window's.
        if (first is { } earliest && earliest.InZone(zone).Date < (sessions.Count > 0 ? sessions.Min(s => s.Date) : today))
        {
            sessions.Add(new LoadedSession(earliest.InZone(zone).Date, "other", new TrainingDose()));
        }

        return Durability.Build(sessions, today);
    }

    /// <summary>Runs with both a distance and a heart rate: the ones a pace can be read from.</summary>
    private static IEnumerable<Activity> MeasuredRuns(IReadOnlyList<Activity> activities) =>
        activities.Where(a => a.Sport == "run" && a.DistanceMeters != null && a.AverageHr != null);

    /// <summary>An activity as the classifier sees it, laps and all.</summary>
    private static LoggedSession Session(Activity activity) =>
        new(
            activity.Sport,
            activity.DistanceMeters,
            activity.DurationSeconds,
            activity.Laps
                .OrderBy(l => l.Index)
                .Select(l => new LoggedLap(l.DistanceMeters, l.Seconds, l.AverageHr, l.Intensity))
                .ToArray(),
            activity.Indoor,
            activity.AverageHr);

    private static HeartRateBands Bands(AthleteSettings row) => new(row.ReferenceHr, row.LtHr);

    /// <summary>The field tests the log contains, and what they say the thresholds are.</summary>
    internal static (IReadOnlyList<FieldTest> Tests, ThresholdSuggestion? Suggestion) FieldTestsIn(
        IReadOnlyList<Activity> activities, AthleteSettings row, LocalDate today)
    {
        var zone = DateTimeZoneProviders.Tzdb["Etc/UTC"];

        var candidates = MeasuredRuns(activities).Select(a => new FieldTestRun(
            a.Id,
            a.StartedAt.InZone(zone).Date,
            a.Name,
            a.DistanceMeters,
            a.DurationSeconds,
            a.AverageHr,
            a.Indoor,
            a.Laps.OrderBy(l => l.Index).Select(l => new LoggedLap(l.DistanceMeters, l.Seconds, l.AverageHr, l.Intensity)).ToArray(),
            a.FirstHalfHr is { } first && a.SecondHalfHr is { } second
                ? new RecordingHalves(first, second, a.FirstHalfMetersPerSecond, a.SecondHalfMetersPerSecond, a.HalvesSeconds)
                : null,
            TreadmillGrade.For(a.Indoor == true, a.StartedAt.InZone(zone).Date, a.Name, row.TreadmillGradePercent, row.TreadmillGradeSince)));

        var bands = Bands(row);
        var tests = FieldTests.Detect(candidates, bands, row.StartVdot);
        return (tests, FieldTests.Suggest(tests, bands, row.LtSecondsPerKm, today));
    }

    private static SettingsDto SettingsOf(AthleteSettings row)
    {
        return new SettingsDto(
            row.ReferenceHr,
            row.LtSecondsPerKm,
            row.PlanMinutesPerWeek,
            row.StartVdot,
            row.VdotMeasuredOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            null,
            row.BirthYear,
            row.Female,
            row.AvailableHoursPerWeek,
            row.SustainedWeeklyHours,
            row.PastPeakDistanceMeters,
            row.PastPeakSeconds,
            row.PastPeakYear,
            row.PastPeakWeightKg,
            row.GoalWeightKg,
            BodyMass.TestedFraction,
            row.HomeAltitudeMeters,
            row.LtHr,
            row.TreadmillGradePercent,
            row.TreadmillGradeSince?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            row.AnchorDistanceMeters,
            row.AnchorSeconds,
            row.WeightPlanStartedOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            row.WeightPlanKgPerWeek,
            row.DisabledFactors,
            row.HeightCm);
    }

    /// <summary>The newest day Lose It gave a budget for; null when none has been read.</summary>
    private static BudgetDto? BudgetOf(IReadOnlyList<LoseItDay>? days) =>
        (days ?? [])
            .Where(d => d.BudgetKcal is not null)
            .OrderByDescending(d => d.Date)
            .Select(d => new BudgetDto(d.BudgetKcal!.Value, IsoDate(d.Date)))
            .FirstOrDefault();

    /// <summary>Days kept for the rolling windows: 26 weeks, the span the weekly chart shows.</summary>
    internal const int DailyVolumeDays = 182;

    /// <summary>
    /// Endurance minutes per day for the last <see cref="DailyVolumeDays"/>
    /// days, ending today. A rolling seven- or 28-day window is then a sum
    /// over consecutive entries, with no calendar edge splitting a block.
    /// </summary>
    internal static IReadOnlyList<DayVolumeDto> DailyVolumes(List<Activity> endurance, DateTimeZone zone, LocalDate today)
    {
        var first = today.PlusDays(-(DailyVolumeDays - 1));
        var byDay = endurance
            .Select(a => (Day: a.StartedAt.InZone(zone).Date, a.DurationSeconds))
            .Where(a => a.Day >= first && a.Day <= today)
            .GroupBy(a => a.Day)
            .ToDictionary(g => g.Key, g => g.Sum(a => a.DurationSeconds) / 60.0);

        var days = new List<DayVolumeDto>(DailyVolumeDays);
        for (var day = first; day <= today; day = day.PlusDays(1))
        {
            days.Add(new DayVolumeDto(
                day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                byDay.TryGetValue(day, out var minutes) ? Math.Round(minutes, 1) : 0));
        }

        return days;
    }

    private static IReadOnlyList<WeekVolumeDto> WeeklyVolumes(List<Activity> endurance, DateTimeZone zone)
    {
        if (endurance.Count == 0) return [];

        static LocalDate WeekStart(LocalDate date) =>
            date.PlusDays(-(((int)date.DayOfWeek - 1 + 7) % 7));

        var byWeek = endurance
            .GroupBy(a => WeekStart(a.StartedAt.InZone(zone).Date))
            .ToDictionary(g => g.Key, g => g.Sum(a => a.DurationSeconds) / 60.0);

        var first = byWeek.Keys.Min();
        var last = byWeek.Keys.Max();

        var weeks = new List<WeekVolumeDto>();
        for (var week = first; week <= last; week = week.PlusDays(7))
        {
            weeks.Add(new WeekVolumeDto(
                week.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                byWeek.TryGetValue(week, out var minutes) ? Math.Round(minutes, 1) : 0));
        }

        return weeks;
    }

    /// <summary>The lifts the goals workbook names; any other exercise stays in the log and raises nothing.</summary>
    internal static readonly string[] TrackedLifts = ["deadlift", "bench press", "back squat"];

    private static IReadOnlyList<E1RmDto> StrengthTrend(IReadOnlyList<DatedSet> sets, DateTimeZone zone)
    {
        return sets
            .Where(x => OneRepMax.IsEstimable(x.Set.WeightKg, x.Set.Reps))
            .Where(x => TrackedLifts.Any(lift => ReadinessReports.IsLift(x.Set.Exercise, lift)))
            .GroupBy(x => (Exercise: x.Set.Exercise, Date: x.StartedAt.InZone(zone).Date))
            .Select(g => new E1RmDto(
                g.Key.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                g.Key.Exercise,
                Math.Round(g.Max(x => OneRepMax.Epley(x.Set.WeightKg, x.Set.Reps)), 1)))
            .OrderBy(e => e.Date)
            .ToArray();
    }

    private static LocalDate LocalDatePattern(string isoDate)
    {
        var parts = isoDate.Split('-');
        return new LocalDate(
            int.Parse(parts[0], CultureInfo.InvariantCulture),
            int.Parse(parts[1], CultureInfo.InvariantCulture),
            int.Parse(parts[2], CultureInfo.InvariantCulture));
    }

    private static string Text(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
