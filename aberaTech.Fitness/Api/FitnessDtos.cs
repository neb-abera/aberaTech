namespace aberaTech.Fitness.Api;

public sealed record AerobicPointDto(string Month, double MedianSecPerKm, int Runs, int IndoorRuns = 0, int GradedRuns = 0);

/// <summary>A field test the log turned out to contain.</summary>
public sealed record FieldTestDto(
    string Kind,
    Guid ActivityId,
    string Date,
    double SecPerKm,
    int AverageHr,
    double? DriftPercent,
    bool Indoor,
    string Evidence);

/// <summary>What the latest tests say the profile's thresholds should read.</summary>
public sealed record ThresholdSuggestionDto(int? AetHr, int? LtHr, double? LtSecPerKm, string Reason, string Basis);

public sealed record WeekVolumeDto(string WeekStart, double Minutes);

/// <summary>Endurance minutes on one day, zero on a day with none, so a rolling sum is a plain window.</summary>
public sealed record DayVolumeDto(string Date, double Minutes);

public sealed record E1RmDto(string Date, string Exercise, double E1RmKg);

public sealed record HighlightDto(string Kind, string Headline, string Evidence, bool Positive);

/// <summary>One line of the arithmetic, on its way to the "show the maths" panel.</summary>
public sealed record StepDto(string Label, string Expression, string Value, string? CitationId);

public sealed record SettingsDto(
    int ReferenceHr,
    double? LtSecondsPerKm,
    double PlanMinutesPerWeek,
    double StartVdot,
    string? VdotMeasuredOn,
    double? CurrentWeightKg,
    int? BirthYear,
    bool? Female,
    double AvailableHoursPerWeek,
    double? SustainedWeeklyHours,
    double? PastPeakDistanceMeters,
    double? PastPeakSeconds,
    int? PastPeakYear,
    double? PastPeakWeightKg,
    double? GoalWeightKg,
    /// <summary>
    /// The clamp the server applies to a weight adjustment, served so the page
    /// can offer exactly the range the model will honor rather than a range
    /// that silently gets clamped to a different answer.
    /// </summary>
    double MaxWeightAdjustmentFraction,
    double HomeAltitudeMeters,
    /// <summary>The lactate-threshold heart rate, when a test has set it.</summary>
    int? LtHr = null,
    /// <summary>The incline treadmill runs are set to, from <see cref="TreadmillGradeSince"/> on.</summary>
    double? TreadmillGradePercent = null,
    string? TreadmillGradeSince = null,
    /// <summary>The race the anchor VDOT was scored from, when one was given.</summary>
    double? AnchorDistanceMeters = null,
    double? AnchorSeconds = null,
    /// <summary>The first day of the stated weight plan, and its loss in kilograms a week.</summary>
    string? WeightPlanStartedOn = null,
    double? WeightPlanKgPerWeek = null,
    /// <summary>The model factors turned off, by id. The catalog is at /factors.</summary>
    IReadOnlyList<string>? DisabledFactors = null);

/// <summary>A model factor, and whether it is on for this athlete.</summary>
/// <param name="About">What the factor is and why, a paragraph each, with the work each rests on.</param>
/// <param name="Steps">The factor on this athlete's own record.</param>
/// <param name="Scale">Where the factor's levels sit in the study behind it.</param>
public sealed record ModelFactorDto(
    string Id, string Name, string Effect, string WhenOff, string Source, string? SourceUrl, bool On,
    IReadOnlyList<FactorNoteDto>? About = null,
    IReadOnlyList<FactorRowDto>? Steps = null,
    IReadOnlyList<FactorRowDto>? Scale = null);

/// <summary>A paragraph about a factor, and the work it rests on.</summary>
public sealed record FactorNoteDto(string Text, string? Source, string? SourceUrl);

/// <summary>One line of a factor's table, and the work its number comes from.</summary>
public sealed record FactorRowDto(string Label, string Expression, string Value, string? Source, string? SourceUrl);

public sealed record TrainingPaceDto(
    string Zone,
    string Name,
    string Purpose,
    double FastSecPerKm,
    double SlowSecPerKm);

/// <summary>One zone of a training week, and what the next hour there is worth.</summary>
public sealed record ZoneHoursDto(string Zone, double Hours, double Strain, double MarginalVdotPerHour);

/// <summary>A training week, by intensity.</summary>
public sealed record DoseDto(
    double EasyHours,
    double ThresholdHours,
    double IntervalHours,
    double StrengthHours,
    double RunningHours,
    double Strain,
    double EasyShare,
    IReadOnlyList<ZoneHoursDto> Zones);

/// <summary>A projected fitness with the interval around it.</summary>
public sealed record BandDto(double Months, double Vdot, double Low, double High, double StandardDeviation);

/// <summary>A predicted race time, with the interval expressed back in seconds.</summary>
public sealed record RaceTimeDto(double DistanceMeters, double Seconds, double FastSeconds, double SlowSeconds);

public sealed record CheckpointDto(
    double Months,
    double Vdot,
    double Low,
    double High,
    IReadOnlyList<RaceTimeDto> Races);

/// <summary>A race or time trial the fit reads, scored at sea level.</summary>
public sealed record EvidenceTestDto(
    string Date, string Name, double DistanceMeters, double Seconds, double AltitudeMeters, double Vdot);

/// <summary>A month of running and whether the fit reads it.</summary>
public sealed record EvidenceMonthDto(string Month, int Runs, bool Counts, string Why);

/// <summary>Which history counts as evidence of dose-response, and why.</summary>
public sealed record EvidenceDto(
    string? Since,
    string? StartTest,
    string Why,
    int BreakDays,
    IReadOnlyList<EvidenceTestDto> Tests,
    IReadOnlyList<EvidenceMonthDto> Months);

/// <summary>One parameter's posterior beside the belief it started from.</summary>
public sealed record PriorShiftDto(double PriorMean, double PriorSd, bool Moved);

/// <summary>What fitting the model to the athlete's own history produced.</summary>
public sealed record FitDto(
    double StartVdot,
    double RatePerMonth,
    double RateLow,
    double RateHigh,
    double Responsiveness,
    double ResponsivenessLow,
    double ResponsivenessHigh,
    double ResidualSd,
    double RSquared,
    int Observations,
    double DataWeight,
    IReadOnlyList<StepDto> Steps,
    int TimeTrials = 0,
    PriorShiftDto? RatePrior = null,
    PriorShiftDto? ResponsivenessPrior = null,
    EvidenceDto? Evidence = null);

public sealed record GoalOutlookDto(
    string Metric,
    string Label,
    double DistanceMeters,
    double TargetValue,
    double TargetVdot,
    string TargetDate,
    double MonthsAway,
    double? MonthsToReach,
    double Probability,
    string Verdict,
    string Headline);

public sealed record RealityCheckDto(
    double? MeasuredPacePercent,
    int MeasuredOverDays,
    double ModelPacePercentNext90Days);

public sealed record PredictionDto(
    DoseDto Plan,
    DoseDto Measured,
    DoseDto Effective,
    double Ceiling,
    double HourPrice,
    double StrainPrice,
    double RampMonths,
    double StartVdot,
    double WeightAdjustedStartVdot,
    double? ReclaimVdot,
    double AltitudePenaltyPercent,
    IReadOnlyList<BandDto> Curve,
    IReadOnlyList<CheckpointDto> Checkpoints,
    IReadOnlyList<GoalOutlookDto> Goals,
    FitDto Fit,
    RealityCheckDto RealityCheck,
    IReadOnlyList<StepDto> Steps,
    IReadOnlyList<string> Assumptions);

/// <summary>One day's training load, in easy-hour equivalents.</summary>
public sealed record DailyLoadDto(string Date, double Load, bool Impact);

/// <summary>How the recent load is being carried.</summary>
public sealed record DurabilityDto(
    double AcuteLoad,
    double ChronicLoad,
    double? Acwr,
    double? Monotony,
    double? WeeklyStrain,
    int ImpactStreakDays,
    int RestDaysLast7,
    int DaysOfLog,
    IReadOnlyList<DailyLoadDto> Days,
    IReadOnlyList<StepDto> Steps);

public sealed record SummaryDto(
    SettingsDto Settings,
    IReadOnlyList<AerobicPointDto> AerobicTrend,
    IReadOnlyList<WeekVolumeDto> WeeklyVolume,
    IReadOnlyList<DayVolumeDto> DailyVolume,
    IReadOnlyList<E1RmDto> StrengthTrend,
    IReadOnlyList<HighlightDto> Highlights,
    IReadOnlyList<TrainingPaceDto> TrainingPaces,
    DoseDto MeasuredDose,
    IReadOnlyList<StepDto> MeasuredDoseSteps,
    double? DeficiencySpread,
    int ActivityCount,
    ReadinessDto Readiness,
    IReadOnlyList<FieldTestDto> FieldTests,
    ThresholdSuggestionDto? ThresholdSuggestion,
    DurabilityDto Durability,
    AerobicOutlookDto? AerobicOutlook = null,
    AnchorDto? Anchor = null,
    IReadOnlyList<EffortDto>? Efforts = null,
    IReadOnlyList<SkippedTestDto>? SkippedTests = null,
    IReadOnlyList<PlaceDto>? Places = null,
    DigestDto? Digest = null,
    CaloriesDto? Calories = null,
    WeightDto? Weight = null);

/// <summary>The weigh-ins since the plan began, and the day the goal weight is reached at each rate.</summary>
/// <param name="LevelKg">The trend weight on <paramref name="LevelOn"/>, where every path starts; null with no weigh-in.</param>
public sealed record WeightDto(
    string Reading,
    IReadOnlyList<string> Notes,
    double GoalKg,
    string? LevelOn,
    double? LevelKg,
    IReadOnlyList<WeighInDto> WeighIns,
    IReadOnlyList<WeightPathDto> Paths,
    IReadOnlyList<StepDto> Steps);

public sealed record WeighInDto(string Date, double Kg);

/// <param name="On">The day the goal is reached; null when the rate is not a loss.</param>
/// <param name="Earliest">The start of the two-in-three range, on the expected rate alone.</param>
public sealed record WeightPathDto(string Name, double KgPerWeek, string? On, string? Earliest, string? Latest);

/// <summary>What Lose It says he eats against its budget, what that rests on, and the arithmetic.</summary>
public sealed record CaloriesDto(string Reading, IReadOnlyList<string> Notes, IReadOnlyList<StepDto> Steps);

/// <summary>Where the projections start, and the test that set it.</summary>
/// <param name="Floor">True when the test was an AFT 2-mile: fitness is at least this.</param>
/// <param name="Link">The recorded activity on intervals.icu or Garmin Connect, when the anchor is one.</param>
public sealed record AnchorDto(double Vdot, string? On, string Kind, string? Name, double? DistanceMeters, double? Seconds, double? AltitudeMeters, bool Floor, string Why, string? Link = null);

/// <summary>One race, time trial, or AFT 2-mile, scored at its altitude.</summary>
/// <param name="Removable">True for a result entered by hand, which the page can take back.</param>
public sealed record EffortDto(string? Id, string Kind, string Date, string Name, double DistanceMeters, double Seconds, double AltitudeMeters, double Vdot, bool IsAnchor, bool Removable, string? Note);

/// <summary>A recording named as a test whose time could not be read.</summary>
public sealed record SkippedTestDto(string ActivityId, string Date, string Name, string Reason);

/// <summary>One place in the place log.</summary>
public sealed record PlaceDto(string Id, string? Since, string Place, double AltitudeMeters, bool Current);

/// <summary>The athlete's standing on one metric, and where the number came from.</summary>
/// <param name="Source">Where the data came from.</param>
/// <param name="Model">The model that made a modeled value, with its author and year.</param>
public sealed record StandingDto(string Metric, double Value, string Basis, string Evidence, string? On, string? Source = null, string? Model = null);

/// <summary>A month of rucking, as a median pace at the reference heart rate and load.</summary>
public sealed record RuckPointDto(string Month, double MedianSecPerKm, int Rucks);

/// <summary>One ruck with a known load, and the run fitness it implies.</summary>
public sealed record RuckMarchDto(
    string Date,
    double DistanceMeters,
    double Seconds,
    double LoadKg,
    int? AverageHr,
    double? ImpliedVdot);

/// <summary>Rucking, read through the load-carriage model.</summary>
public sealed record RuckReportDto(
    double ReferenceLoadKg,
    double RuckEfficiency,
    IReadOnlyList<RuckPointDto> Trend,
    IReadOnlyList<RuckMarchDto> Marches,
    double? PredictedTwelveMileAt45Seconds,
    double? PredictedTwelveMileAt35Seconds,
    /// <summary>Rucks in the log with no load recorded, which the models cannot read.</summary>
    int RucksWithoutLoad,
    IReadOnlyList<StepDto> Steps);

/// <summary>The best of one bodyweight movement on one day.</summary>
public sealed record BestSetDto(string Date, string Metric, double Value);

/// <summary>The calisthenics the gates count, out of the strength log.</summary>
public sealed record CalisthenicsDto(IReadOnlyList<BestSetDto> Latest, IReadOnlyList<BestSetDto> History);

/// <summary>One weigh-in, with what it says about lean mass when body fat was recorded.</summary>
public sealed record BodyPointDto(string Date, double WeightKg, double? BodyFatPercent, double? LeanMassKg);

/// <summary>Body composition, and the selection cohort's rate at it.</summary>
public sealed record BodyReportDto(
    IReadOnlyList<BodyPointDto> Points,
    double? LatestBodyFatPercent,
    double? LatestLeanMassKg,
    double? CohortRateByBodyFat,
    double? CohortRateByLeanMass,
    BodyFatTagDto? LatestBodyFatTag = null,
    DxaReadingDto? LatestDxa = null);

/// <summary>
/// Where the newest body fat number came from. Kind is "scale-corrected" (a
/// scale reading moved onto the DXA scale), "scale" (no DXA yet to correct
/// it), or "logged" (typed on the Log tab).
/// </summary>
public sealed record BodyFatTagDto(string Kind, string Label, string? ScaleSource, double? RawPercent, double? OffsetPoints, string? DxaDate);

/// <summary>The newest DXA scan, the source of truth for body fat, with its own total mass, or the weigh-in nearest it for a scan logged without one.</summary>
public sealed record DxaReadingDto(string Date, double BodyFatPercent, double? WeightKg);

public sealed record AftEventDto(string Event, string Name, double Raw, int Points);

/// <summary>One fitness test, scored on the published tables as of today.</summary>
public sealed record AftResultDto(
    string Id,
    string Date,
    double DeadliftKg,
    int HandReleasePushUps,
    double SprintDragCarrySeconds,
    double PlankSeconds,
    double TwoMileSeconds,
    int Total,
    int LowestEvent,
    bool MeetsCombatStandard,
    string AgeBand,
    /// <summary>Scored on the youngest band because no birth year is recorded.</summary>
    bool AgeAssumed,
    IReadOnlyList<AftEventDto> Events,
    IReadOnlyList<StepDto> Steps);

/// <summary>Rucking, calisthenics, body composition and the fitness tests, as the log sees them.</summary>
public sealed record ReadinessDto(
    RuckReportDto Ruck,
    CalisthenicsDto Calisthenics,
    BodyReportDto Body,
    IReadOnlyList<AftResultDto> AftResults);

public sealed record AftResultUpdate(
    string Date,
    double DeadliftKg,
    int HandReleasePushUps,
    double SprintDragCarrySeconds,
    double PlankSeconds,
    double TwoMileSeconds);

/// <summary>The load a ruck was carried at; null clears it.</summary>
public sealed record ActivityLoadUpdate(double? LoadKg);

/// <summary>The weekly plan a goal implies.</summary>
public sealed record PrescriptionDto(
    DoseDto Dose,
    double HourPrice,
    double StrainPrice,
    double RampMonths,
    double? WeeklyMiles);

/// <summary>Everything the engine can say about one goal.</summary>
public sealed record FeasibilityDto(
    string Verdict,
    string Headline,
    string Detail,
    string BindingConstraint,
    double DistanceMeters,
    double TargetSeconds,
    double MonthsAvailable,
    double TargetVdot,
    double StartVdot,
    double Grade,
    string GradeBand,
    double RecordEquivalentSeconds,
    string RecordHolder,
    double? CeilingReachable,
    PrescriptionDto? Prescription,
    double? MonthsAtHoursAvailable,
    double? EarliestMonths,
    double ProbabilityByDate,
    double? MonthsForEvenOdds,
    double? AchievableSecondsByDate,
    IReadOnlyList<StepDto> Steps);

/// <summary>A prediction written down before the fact, and how it turned out.</summary>
public sealed record LockedPredictionDto(
    string Id,
    string MadeOn,
    string TargetDate,
    double DistanceMeters,
    double PredictedSeconds,
    double PredictedFastSeconds,
    double PredictedSlowSeconds,
    double WeeklyHours,
    double Compliance,
    double? RaceMassKg,
    double? ActualSeconds,
    string? Note,
    /// <summary>pending, due, or scored.</summary>
    string Status,
    /// <summary>Signed error in seconds once scored: positive means slower than predicted.</summary>
    double? ErrorSeconds,
    /// <summary>Whether the outcome fell inside the interval that was quoted.</summary>
    bool? InsideInterval);

public sealed record LockPredictionRequest(
    string TargetDate,
    double DistanceMeters,
    double PredictedSeconds,
    double PredictedFastSeconds,
    double PredictedSlowSeconds,
    double WeeklyHours,
    double Compliance,
    double? RaceMassKg = null,
    string? Note = null);

public sealed record ScorePredictionRequest(double ActualSeconds, string? Note = null);

/// <summary>The running hours a week the Goals forecasts assume.</summary>
public sealed record AvailableHoursUpdate(double Hours);

/// <summary>The date the secondary goals are due, as yyyy-MM-dd; null returns to the sheet's column F year.</summary>
public sealed record GoalsDueUpdate(string? DueOn);

/// <summary>One week of the short-term outlook: median pace at the AeT heart rate and its run count.</summary>
public sealed record WeekPaceDto(string WeekStart, double MedianSecPerKm, int Runs);

/// <summary>A projected pace so many weeks ahead, with the paces the study's slower and faster groups give.</summary>
public sealed record PacePointDto(int WeeksAhead, double SecPerKm, double LowSecPerKm, double HighSecPerKm);

/// <summary>The drift test the outlook starts from: its date, its flat pace, and how it was run.</summary>
public sealed record AerobicAnchorDto(string Date, double SecPerKm, int AverageHr, double GradePercent, bool Indoor);

/// <summary>
/// The short-term AeT pace outlook: the latest drift test, carried ahead at
/// the rate a training study measured. Not ready without a recent test.
/// </summary>
/// <param name="Needs">What it is waiting for, when it is not ready.</param>
public sealed record AerobicOutlookDto(
    bool Ready,
    int ReferenceHr,
    AerobicAnchorDto? Anchor,
    string? Needs,
    IReadOnlyList<WeekPaceDto> Weeks,
    IReadOnlyList<PacePointDto> Ahead);

/// <summary>An FBI test as entered: any event may be blank, at least one is not.</summary>
public sealed record FbiResultUpdate(string Date, int? PullUps, double? Sprint300mSeconds, int? PushUps, double? Run1_5MileSeconds);

/// <summary>An FBI test as stored, with each event's points and the total of the events run.</summary>
public sealed record FbiResultDto(
    Guid Id, string Date, int? PullUps, double? Sprint300mSeconds, int? PushUps, double? Run1_5MileSeconds,
    int? PullUpPoints, int? SprintPoints, int? PushUpPoints, int? RunPoints, int Total, int EventsRun);
