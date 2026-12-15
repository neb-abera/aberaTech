using System.Globalization;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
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
    IReadOnlyList<FitObservation> Observations);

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

        return Summary(history, evidence, predictions, clock.GetCurrentInstant(), syncs);
    }

    /// <summary>The summary, from a log that has already been read.</summary>
    internal static SummaryDto Summary(
        TrainingHistory history,
        ReadinessEvidence evidence,
        IReadOnlyList<LockedPrediction> predictions,
        Instant now,
        IReadOnlyList<SyncState>? syncs = null)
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
            weeks.Select(w => new WeekVolume(LocalDatePattern(w.WeekStart), w.Minutes)).ToArray(),
            settings.PlanMinutesPerWeek,
            strength.Select(s => new E1RmPoint(LocalDatePattern(s.Date), s.Exercise, s.E1RmKg)).ToArray(),
            today);

        double? spread = null;
        if (settings.LtSecondsPerKm is { } lt && trend.Count > 0)
        {
            spread = AerobicAnalysis.DeficiencySpread(trend[^1].MedianNormalizedSecPerKm, lt);
        }

        var paces = TrainingPaces.For(settings.StartVdot)
            .Select(p => new TrainingPaceDto(
                p.Zone, p.Name, p.Purpose,
                Math.Round(p.FastSecPerKm), Math.Round(p.SlowSecPerKm)))
            .ToArray();

        var (measured, sessions, lapSplit) = MeasuredDose(history.Activities, row, now);
        var (tests, suggestion) = FieldTestsIn(history.Activities, row, today);
        var durability = DurabilityOf(history.Activities, row, today);

        // The anchor's age belongs with the findings it quietly distorts.
        var findings = highlights.ToList();
        // A source that stopped syncing leaves every number below stale, so it leads.
        findings.InsertRange(0, SyncSchedule.StaleFindings(syncs ?? [], now));
        if (Highlights.Anchor(row.VdotMeasuredOn, today) is { } anchor) findings.Insert(0, anchor);
        findings.AddRange(Durability.Highlights(durability));

        // The ledger's discipline: something locked ahead of the next test,
        // and every due prediction scored.
        var ledger = predictions
            .Select(l => new LedgerEntry(l.Id, l.MadeOn, l.TargetDate, l.DistanceMeters, l.PredictedSeconds, l.ActualSeconds))
            .OrderBy(l => l.TargetDate)
            .ToArray();
        findings.AddRange(Ledger.Highlights(ledger, null, today));

        return new SummaryDto(
            settings with { CurrentWeightKg = weight?.WeightKg },
            trend.Select(p => new AerobicPointDto(
                $"{p.Year:0000}-{p.Month:00}", p.MedianNormalizedSecPerKm, p.RunCount, p.IndoorRuns, p.GradedRuns)).ToArray(),
            weeks,
            days,
            strength,
            findings.Select(h => new HighlightDto(h.Kind, h.Headline, h.Evidence, h.Positive)).ToArray(),
            paces,
            Dose(measured),
            Steps(SessionMix.Explain(measured, RecentWeeks, sessions, lapSplit)),
            spread,
            history.Activities.Count,
            ReadinessReports.Build(history, evidence, trend, today),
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
            Outlook(AerobicOutlook.Build(SteadyRuns(history.Activities, row), settings.ReferenceHr, today, FieldTests.LatestAet(tests, today)), settings.ReferenceHr),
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
            PlacesOf(history, today));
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

    private static AerobicOutlookDto Outlook(AerobicOutlookResult result, int referenceHr) =>
        new(
            result.Ready,
            referenceHr,
            result.Anchor is { } anchor
                ? new AerobicAnchorDto(
                    anchor.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), anchor.SecPerKm, anchor.AverageHr, anchor.GradePercent, anchor.Indoor)
                : null,
            result.Needs,
            result.Weeks.Select(w => new WeekPaceDto(w.WeekStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), w.MedianSecPerKm, w.Runs)).ToArray(),
            result.Ahead.Select(a => new PacePointDto(a.WeeksAhead, a.SecPerKm, a.LowSecPerKm, a.HighSecPerKm)).ToArray());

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
        CancellationToken cancellationToken,
        double? startHours = null,
        double rampPerWeek = 0,
        bool useHistory = true)
    {
        var athlete = await SnapshotAsync(database, currentYear, cancellationToken, useHistory);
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
                Text($"VDOT {athlete.AnchorVdot:0.0} × {current:0.0} ÷ {target:0.0} kg (absolute VO2 preserved, clamped to ±10%)"),
                Text($"VDOT {startVdot:0.0}"),
                Citations.CuretonSparling.Id);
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
                Text($"VDOT {asRun:0.0} × {peakWeight:0.0} ÷ {racing:0.0} kg (the best was set at {peakWeight * BodyMass.PoundsPerKg:0} lb)"),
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
            AgeOf(athlete.Row, currentYear), massFactor, UntrainedVdotFrom(row, currentYear, currentWeight));
        if (Math.Abs(massFactor - 1) > 1e-6)
        {
            trace.Add(
                "Race weight, on the ceiling",
                Text($"every ceiling a week supports × {massFactor:0.000}"),
                "the same absolute VO2 carried by less weight",
                Citations.CuretonSparling.Id);
        }

        var limits = LimitsFor(athlete, athlete.Fit.Responsiveness.Value);

        var effective = plan.Scale(compliance);

        // The plan is projected as written unless a build-up was asked for.
        // Reading the starting week off the log answers a question nobody
        // asked when the log records years of not training.
        var schedule = rampPerWeek > 0 && startHours is { } from
            ? new DoseSchedule(
                effective,
                DoseResponse.Allocate(from * compliance, limits).Dose,
                rampPerWeek)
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
            Trajectory.Ceiling(p, effective),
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
            FitOf(athlete.Fit),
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
        CancellationToken cancellationToken)
    {
        var athlete = await SnapshotAsync(database, currentYear, cancellationToken);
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
                : 1,
            UntrainedVdotFrom(athlete.Row, currentYear, currentWeight));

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
        CancellationToken cancellationToken,
        bool useHistory = true)
    {
        var athlete = await SnapshotAsync(database, currentYear, cancellationToken, useHistory);
        var observations = athlete.Observations;

        var posterior = await cache.GetAsync(
            observations,
            new Posterior.Priors(
                observations.Count > 0 ? observations[0].ObservedVdot : athlete.AnchorVdot,
                ResponsivenessSd: ModelFit.ResponsivenessSdFor(athlete.Row.DisabledFactors)),
            athlete.ReclaimVdot,
            cancellationToken);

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
            UntrainedVdotFrom(athlete.Row, currentYear, mass));
    }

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
    /// week they are training now, and the model fitted to their history.
    /// </summary>
    /// <param name="useHistory">
    /// Whether the imported months are evidence about how this athlete responds
    /// to training. For a returning athlete they are not: a period of almost no
    /// dose carries almost no information about dose-response, and what looks
    /// like improvement is detraining unwinding. Saying so explicitly beats
    /// having the model quietly fit to it.
    /// </param>
    internal static async Task<AthleteSnapshot> SnapshotAsync(
        FitnessDbContext database, int currentYear, CancellationToken cancellationToken,
        bool useHistory = true) =>
        Snapshot(
            await TrainingHistory.LoadAsync(database, cancellationToken),
            SystemClock.Instance.GetCurrentInstant(),
            currentYear,
            useHistory);

    /// <summary>The same athlete, from a log that has already been read.</summary>
    internal static AthleteSnapshot Snapshot(
        TrainingHistory history, Instant now, int currentYear, bool useHistory = true)
    {
        var row = history.Row;

        var trend = AerobicAnalysis.MonthlyTrend(SteadyRuns(history.Activities, row), row.ReferenceHr);

        var (measured, sessions, _) = MeasuredDose(history.Activities, row, now);
        var observations = useHistory
            ? Observations(history.Activities, row, trend)
            : [];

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
            observations);
    }

    /// <summary>
    /// The athlete's fitness month by month, in VDOT, from the pace they hold
    /// at a fixed heart rate.
    /// </summary>
    /// <remarks>
    /// Normalized pace is a fitness signal, not a race result, so it is turned
    /// into a score by ratio to the most recent month (the month the
    /// measured anchor belongs to) and raised to the elasticity of VDOT with
    /// respect to speed (<see cref="Vdot.SpeedElasticity"/>), computed at the
    /// athlete's own pace rather than assumed to be one.
    /// </remarks>
    private static IReadOnlyList<FitObservation> Observations(
        IReadOnlyList<Activity> activities,
        AthleteSettings row,
        IReadOnlyList<MonthlyAerobicPoint> trend)
    {
        if (trend.Count < ModelFit.MinimumObservations) return [];

        var zone = DateTimeZoneProviders.Tzdb["Etc/UTC"];
        var bands = Bands(row);

        var latest = trend[^1];
        var reference = latest.MedianNormalizedSecPerKm;
        var elasticity = Vdot.SpeedElasticity(5000, reference * 5 / 60.0);
        var first = trend[0];

        return trend
            .Select(point =>
            {
                var months = (point.Year - first.Year) * 12 + (point.Month - first.Month);
                var vdot = row.StartVdot * Math.Pow(reference / point.MedianNormalizedSecPerKm, elasticity);

                var sessions = activities
                    .Where(a =>
                    {
                        var date = a.StartedAt.InZone(zone).Date;
                        return date.Year == point.Year && date.Month == point.Month;
                    })
                    .Select(Session)
                    .ToArray();

                return new FitObservation(
                    months, vdot, SessionMix.WeeklyDose(sessions, DoseSchedule.WeeksPerMonth, row.StartVdot, bands));
            })
            .ToArray();
    }

    /// <summary>The week the athlete is actually training, read out of the log.</summary>
    private static (TrainingDose Dose, int Sessions, int LapSplit) MeasuredDose(
        IReadOnlyList<Activity> activities, AthleteSettings row, Instant now)
    {
        var since = now.Minus(Duration.FromDays(RecentWeeks * 7));

        var recent = activities.Where(a => a.StartedAt >= since);

        var sessions = recent.Select(Session).ToArray();
        var lapSplit = sessions.Count(s => s.Sport == "run" && SessionMix.LapsDescribe(s));

        return (SessionMix.WeeklyDose(sessions, RecentWeeks, row.StartVdot, Bands(row)), sessions.Length, lapSplit);
    }

    private static RealityCheckDto RealityCheck(
        AthleteSnapshot athlete, TrajectoryParameters p, DoseSchedule schedule)
    {
        double? measured = null;
        var days = 0;
        if (athlete.Trend.Count >= 2)
        {
            var first = athlete.Trend[0];
            var last = athlete.Trend[^1];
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

        assumptions.Add(athlete.Fit.Observations >= ModelFit.MinimumObservations
            ? Text($"Approach rate and responsiveness fitted to your own {athlete.Fit.Observations} months (R² {athlete.Fit.RSquared:0.00}, {Format.Percent(athlete.Fit.DataWeight)} of the answer from your data rather than the priors) [seber-wild-nls].")
            : Text($"Fewer than {ModelFit.MinimumObservations} months of imported runs, so the rate and responsiveness are the literature priors, not yours [seber-wild-nls]."));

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

    private static FitDto FitOf(FitResult fit) =>
        new(
            fit.StartVdot.Value,
            fit.RatePerMonth.Value,
            fit.RatePerMonth.StandardError,
            fit.Responsiveness.Value,
            fit.Responsiveness.StandardError,
            fit.ResidualSd,
            fit.RSquared,
            fit.Observations,
            fit.DataWeight,
            Steps(fit.Steps));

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
        _ => Text($"{distanceMeters / Vdot.MileMeters:0.##}-mile run")
    };

    /// <summary>
    /// The athlete's untrained level from his own low-training result, at his
    /// age now and at <paramref name="weightKgNow"/>; null without a result or
    /// with the factor off.
    /// </summary>
    internal static double? UntrainedVdotFrom(AthleteSettings row, int currentYear, double? weightKgNow)
    {
        if (!ModelFactors.IsOn(row.DisabledFactors, ModelFactors.NaturalAbility)) return null;
        return NaturalAbility(row, currentYear, weightKgNow)?.Applied;
    }

    /// <summary>
    /// The natural-ability arithmetic, each stage kept so the page can show it:
    /// the result's VDOT at sea level, less what its training bought, carried
    /// to today's age and weight, then the share of the gap to the population's
    /// untrained level that the athlete chose to apply.
    /// </summary>
    private static (double Raw, double Bought, double Aged, double Weighted, double Applied)? NaturalAbility(
        AthleteSettings row, int currentYear, double? weightKgNow)
    {
        if (row.UntrainedDistanceMeters is not { } distance || row.UntrainedSeconds is not { } seconds)
        {
            return null;
        }

        var raw = Vdot.FromRace(distance, Altitude.ToSeaLevel(seconds, row.HomeAltitudeMeters) / 60.0);

        // What the training behind it bought is not natural ability.
        var bought = row.UntrainedWeeklyHours > 0
            ? DoseResponse.Gain(DoseResponse.Allocate(row.UntrainedWeeklyHours).Dose)
            : 0;
        var aged = raw - bought;
        if (row is { BirthYear: { } born, UntrainedYear: { } year } && ModelFactors.IsOn(row.DisabledFactors, ModelFactors.Ageing))
        {
            aged = Retraining.AgeAdjustedPeak(aged, Math.Max(0, year - born), Math.Max(year - born, currentYear - born));
        }

        var weighted = BodyMass.AtRaceWeight(aged, row.UntrainedWeightKg, weightKgNow) ?? aged;
        var share = Math.Clamp(row.NaturalAbilityShare, 0, 1);
        var applied = DoseResponse.UntrainedCeiling + share * (weighted - DoseResponse.UntrainedCeiling);
        return (raw, bought, aged, weighted, applied);
    }

    /// <summary>
    /// The natural-ability factor on this athlete's record, line by line, for
    /// the factor's card. Every ceiling the forecast draws moves by the last
    /// line's offset.
    /// </summary>
    internal static IReadOnlyList<StepDto> NaturalAbilityScale(AthleteSettings row, int currentYear, double? weightKgNow)
    {
        var age = row.BirthYear is { } born ? currentYear - born : 30;
        var (decade, values) = FitnessNorms.RowFor(age);
        static string Time(double vdot) => $"3200 m in {Format.Clock(Vdot.MinutesFor(3200, vdot) * 60)}";
        string Where(double vdot) => FitnessNorms.Describe(vdot, age);
        string[] names = ["5th percentile", "10th percentile", "25th percentile", "50th percentile: average",
            "75th percentile: above average", "90th percentile: well above average", "95th percentile: top 5%"];

        var rows = new List<StepDto>();
        for (var i = 0; i < values.Length; i++)
        {
            rows.Add(new($"Men {decade} to {decade + 9}, {names[i]}", Text($"VO2max {values[i]:0.0}"), Time(values[i]), Citations.FriendNorms.Id));
        }

        var population = DoseResponse.UntrainedCeiling;
        rows.Add(new("0%: the model's default untrained level", Text($"VDOT {population:0.0}"), Where(population), null));
        if (NaturalAbility(row, currentYear, weightKgNow) is { } n)
        {
            rows.Add(new("100%: your own result, carried to today", Text($"VDOT {n.Weighted:0.0}"), Where(n.Weighted), null));
            rows.Add(new(Text($"{Math.Clamp(row.NaturalAbilityShare, 0, 1) * 100:0}%: your setting"), Text($"VDOT {n.Applied:0.0}"), Where(n.Applied), null));
        }

        return rows;
    }

    internal static IReadOnlyList<StepDto> NaturalAbilitySteps(AthleteSettings row, int currentYear, double? weightKgNow)
    {
        if (NaturalAbility(row, currentYear, weightKgNow) is not { } n)
        {
            return
            [
                new("Your result on little training", "none recorded", "the population's VDOT 38 is used", null),
            ];
        }

        var population = DoseResponse.UntrainedCeiling;
        static string Time(double vdot) => $"{Format.Clock(Vdot.MinutesFor(3200, vdot) * 60)} for 3200 m";
        var on = ModelFactors.IsOn(row.DisabledFactors, ModelFactors.NaturalAbility);
        var share = Math.Clamp(row.NaturalAbilityShare, 0, 1);
        return
        [
            new("Your result, at sea level", Text($"{row.UntrainedDistanceMeters:0} m in {Format.Clock(row.UntrainedSeconds ?? 0)}"), Text($"VDOT {n.Raw:0.0}"), null),
            new("Less what its training bought", Text($"{row.UntrainedWeeklyHours:0.#} h a week"), Text($"−{n.Bought:0.0} VDOT"), null),
            new("Carried to today's age and weight", "ageing and race weight, as those factors set", Text($"VDOT {n.Weighted:0.0} ({Time(n.Weighted)})"), null),
            new("The population's untrained level", "this site's assumption", Text($"VDOT {population:0.0} ({Time(population)})"), null),
            new("Share applied", Text($"{share * 100:0}% of the gap"), on ? Text($"VDOT {n.Applied:0.0}") : "off: VDOT 38.0", null),
            new("Every ceiling moves by", "untrained level minus 38", on ? Text($"{n.Applied - population:+0.0;-0.0} VDOT") : "0 VDOT", null),
        ];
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
            BodyMass.MaxAdjustmentFraction,
            row.HomeAltitudeMeters,
            row.LtHr,
            row.TreadmillGradePercent,
            row.TreadmillGradeSince?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            row.AnchorDistanceMeters,
            row.AnchorSeconds,
            row.WeightPlanStartedOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            row.WeightPlanKgPerWeek,
            row.DisabledFactors,
            row.UntrainedDistanceMeters,
            row.UntrainedSeconds,
            row.UntrainedYear,
            row.UntrainedWeightKg,
            row.UntrainedWeeklyHours,
            row.NaturalAbilityShare);
    }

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
    internal static readonly string[] TrackedLifts = ["deadlift", "bench press", "front squat", "back squat"];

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
