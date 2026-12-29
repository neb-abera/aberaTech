using Microsoft.EntityFrameworkCore;
using System.Globalization;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using aberaTech.Fitness.OneDrive;
using aberaTech.Fitness.Workbook;
using NodaTime;

namespace aberaTech.Fitness.Api;

/// <summary>Where the goals came from, and whether the read worked.</summary>
public sealed record GoalSourceDto(
    string Origin,
    bool Configured,
    bool Connected,
    string? ReadAt,
    string? Modified,
    string? Error,
    string? SheetName,
    bool CanWrite = false,
    string? Path = null);

/// <summary>The forecast for one goal on its due date, from the training week the Plan tab states.</summary>
/// <param name="DataThrough">The date of the newest reading the forecast was made from.</param>
/// <param name="NeedsData">What the forecast still needs to be trusted, or null when its data are enough and current.</param>
/// <param name="DataFrom">The date of the oldest reading the forecast was made from.</param>
/// <param name="Sources">Where those readings came from.</param>
/// <param name="Model">The model that made the forecast, with its authors and years; null when nothing was forecast.</param>
/// <param name="DueOn">The date the forecast was asked about.</param>
/// <param name="ReachOn">The date the central projection first reaches the goal; null when no method could say or it does not.</param>
/// <param name="ReadyOn">The date the chance of the goal first reaches 80%.</param>
/// <param name="Steps">The arithmetic, line by line.</param>
/// <param name="Low">The low end of the middle 80% at the due date, in the row's unit; set only for a filing.</param>
/// <param name="High">The high end of that range.</param>
public sealed record GoalForecastDto(
    double? Probability,
    double? Projected,
    string Method,
    string Evidence,
    double? HoursToReach,
    string? DataThrough = null,
    string? NeedsData = null,
    string? DataFrom = null,
    string? Sources = null,
    string? Model = null,
    string? DueOn = null,
    string? ReachOn = null,
    string? ReadyOn = null,
    IReadOnlyList<StepDto>? Steps = null,
    double? Low = null,
    double? High = null,
    double? Plateau = null);

/// <summary>One essential workbook row, against the log.</summary>
/// <param name="Row">The sheet row, for "see row 7".</param>
/// <param name="Metric">The measurement it is read under; null when the console cannot measure it yet.</param>
/// <param name="Unit">s, s/mi, reps, lb, %, m.</param>
/// <param name="Goal">Column F, or column D when F is empty.</param>
/// <param name="GoalColumn">Which column the goal came from.</param>
/// <param name="Met">Whether the current value already meets the goal.</param>
/// <param name="PointsNow">Test points the current value earns, on a test row.</param>
/// <param name="PointsGoal">Test points the goal earns.</param>
/// <param name="Note">Column I, the athlete's evidence note.</param>
/// <param name="Lifetime">A row in the sheet's "Lifetime goal" group: it has no due date, so its forecast is read at <see cref="GoalReports.LifetimeHorizonYears"/> years from today.</param>
/// <param name="GoalBasisLabel">The short name of that source, such as 3200 m goal pace.</param>
/// <param name="GoalBasis">Where the goal comes from when another goal sets it, such as a 2-mile time equal to the lifetime 3200 m.</param>
/// <param name="SheetGoal">The sheet's own goal, when a pin to the lifetime goal replaced it.</param>
/// <param name="GoalEditable">Whether the goal can be changed on the page and saved into the workbook.</param>
/// <param name="GoalFormula">The goal cell's formula, when the sheet works the goal out.</param>
/// <summary>An outside standard for the same event, labeled with who sets it and at what level.</summary>
/// <param name="Source">FBI or AFT.</param>
/// <param name="Level">The level, such as max (10 pts).</param>
/// <param name="Value">The standard in the row's unit.</param>
/// <param name="Note">The table and the band it was read from.</param>
/// <param name="Display">The standard as written when the row's unit cannot carry it, such as 113.4 kg x5 on a one-rep-max row.</param>
public sealed record StandardDto(string Source, string Level, double Value, string Note, string? Display = null);

public sealed record GoalRowDto(
    int Row,
    string Label,
    string? Metric,
    string Unit,
    bool LowerIsBetter,
    double? Baseline,
    string? BaselineText,
    double? Goal,
    string GoalColumn,
    StandingDto? Current,
    bool? Met,
    int? PointsNow,
    int? PointsGoal,
    GoalForecastDto? Forecast,
    string? Note,
    IReadOnlyList<StandardDto>? Standards = null,
    bool Lifetime = false,
    string? GoalBasis = null,
    string? GoalBasisLabel = null,
    double? SheetGoal = null,
    bool GoalEditable = false,
    string? GoalFormula = null);

/// <summary>One group of rows: a section of the workbook, or a test scored the way its graders score it.</summary>
/// <param name="Test">aft or fbi for a test, null otherwise.</param>
/// <param name="PointsNow">The test total today, when every event has a current value.</param>
/// <param name="PointsGoal">The test total the goals add up to.</param>
/// <param name="PointsMax">The most the test awards.</param>
/// <param name="ScoringNote">How the points were read: the table, the band, the sex.</param>
public sealed record GoalSectionDto(
    string Name,
    string? Test,
    int? PointsNow,
    int? PointsGoal,
    int? PointsMax,
    string? ScoringNote,
    IReadOnlyList<GoalRowDto> Rows);

/// <param name="ModeledAt">When the forecasts were worked out. They are worked out again whenever the log or the sheet changes.</param>
/// <param name="WorkoutsThrough">The date of the newest workout in the log.</param>
/// <param name="DueSource">Where <paramref name="DueOn"/> comes from: settings, set on the Goals tab, or sheet, the year in the workbook's column F header.</param>
/// <param name="LifetimeHorizonYears">The years a lifetime goal is read over, since it has no due date.</param>
public sealed record GoalsDto(
    GoalSourceDto Source,
    string? DueOn,
    double WeeklyHours,
    string WeekBasis,
    IReadOnlyList<GoalSectionDto> Sections,
    string? ModeledAt = null,
    string? WorkoutsThrough = null,
    string? DueSource = null,
    int LifetimeHorizonYears = GoalReports.LifetimeHorizonYears,
    BodyCompositionDto? BodyComposition = null,
    string? RaceWeightNote = null);

/// <summary>One weight on the way to the body fat goal.</summary>
/// <param name="WeightLb">The weight.</param>
/// <param name="BodyFat">Body fat there, with 83% of each pound lost as fat (Heymsfield 2014).</param>
/// <param name="BodyFatLeanHeld">Body fat there, keeping all lean mass.</param>
/// <param name="On">When the weight comes at the rate from here, the Bodyweight row's model; null past ten years.</param>
/// <param name="OnPlanRate">When it comes at the plan's rate as dieters reach it; null past ten years.</param>
/// <param name="Label">What the row is: now, the bodyweight goal, or the weight a body fat goal needs.</param>
public sealed record BodyCompositionRowDto(
    double WeightLb,
    double BodyFat,
    double BodyFatLeanHeld,
    string? On,
    string? OnPlanRate,
    string? Label);

/// <summary>
/// Weight and body fat together: the body fat each weight gives from the
/// latest reading, and when each weight comes. Neb, 2026-12-17: make it
/// obvious that the two goals are tied, and what is possible.
/// </summary>
public sealed record BodyCompositionDto(
    string ReadingOn,
    double ReadingPercent,
    double ReadingWeightLb,
    double LeanLb,
    double TargetPercent,
    double WeightGoalLb,
    double NeededLb,
    double NeededLeanHeldLb,
    double LeanForGoalAtWeightGoalLb,
    double RateLbPerWeek,
    double PlanRateLbPerWeek,
    double PlanLbPerWeek,
    IReadOnlyList<BodyCompositionRowDto> Rows);

/// <summary>
/// The Goals tab: the workbook's essential rows, in its groups and order,
/// each with its current value, its source, its test points and its forecast
/// on the due date.
/// </summary>
internal static class GoalReports
{
    public const string AftTest = "aft";
    public const string FbiTest = "fbi";

    public static async Task<GoalsDto> BuildAsync(
        FitnessDbContext database,
        IWorkbookSource source,
        double? weeklyHours,
        double compliance,
        PosteriorCache cache,
        Instant now,
        CancellationToken cancellationToken,
        bool ranges = false,
        Action<OutlookReports.Frame>? onFrame = null)
    {
        var read = await source.ReadAsync(cancellationToken);
        var history = await TrainingHistory.LoadAsync(database, cancellationToken);
        var setHere = await database.Goals.AsNoTracking()
            .Where(g => g.Metric == SelectionReadiness.Metrics.BodyFat)
            .ToDictionaryAsync(g => g.Metric, g => g.TargetValue, cancellationToken);
        var evidence = await ReadinessEvidence.LoadAsync(database, cancellationToken);
        var posterior = await FitnessReports.PosteriorAsync(
            FitnessReports.Snapshot(history, now, now.InUtc().Date.Year), cache, cancellationToken);
        return Build(read, history, evidence, weeklyHours, compliance, now.InUtc().Date, now, posterior, setHere, ranges, onFrame);
    }

    internal static GoalsDto Build(
        WorkbookRead read,
        TrainingHistory history,
        ReadinessEvidence evidence,
        double? weeklyHours,
        double compliance,
        LocalDate today,
        Instant now,
        PosteriorSamples? posterior = null,
        IReadOnlyDictionary<string, double>? setHere = null,
        bool ranges = false,
        Action<OutlookReports.Frame>? onFrame = null)
    {
        var sourceDto = new GoalSourceDto(
            read.Origin,
            read.Configured,
            read.Connected,
            read.ReadAt?.ToString("uuuu-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            read.Modified?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            read.Error,
            read.Sheet?.SheetName,
            read.CanWrite,
            read.Path);

        var frame = OutlookReports.FrameFor(history, evidence, weeklyHours, compliance, today, now, posterior, BodyFatGoal(read.Sheet, setHere));
        onFrame?.Invoke(frame);
        var modeledAt = now.ToString("uuuu-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        LocalDate? lastWorkout = history.Activities.Count > 0
            ? history.Activities.Max(a => a.StartedAt.InUtc().Date)
            : null;
        var runs = history.Activities.Where(a => a.Sport == "run").ToArray();
        var runLog = new RunLog(
            runs.Length > 0 ? runs.Min(a => a.StartedAt.InUtc().Date) : null,
            runs.Length > 0 ? runs.Max(a => a.StartedAt.InUtc().Date) : null,
            runs.Select(a => ReadinessReports.SourceName(a.Source)).Distinct().Order(StringComparer.Ordinal).ToArray());
        var workoutsThrough = lastWorkout?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        if (read.Sheet is not { } sheet)
        {
            return new GoalsDto(sourceDto, null, frame.Hours, frame.Basis, [], modeledAt, workoutsThrough, RaceWeightNote: frame.RaceWeightNote);
        }

        // The date set on the Goals tab wins (Neb, 2026-12-14: the end of
        // 2028). The sheet's column F header year is the fallback.
        var row = history.Row;
        var (dueOn, dueSource) = row.GoalsDueOn is { } stored ? (stored, DueSettings)
            : sheet.GoalYear is { } year ? (new LocalDate(year, 12, 31), DueSheet)
            : ((LocalDate?)null, (string?)null);
        var months = dueOn is { } due ? Math.Max(0, Period.Between(today, due, PeriodUnits.Days).Days / 30.4375) : GateOutlook.DefaultHorizonMonths;

        var female = row.Female ?? false;
        var ageNow = row.BirthYear is { } born ? Math.Max(0, today.Year - born) : 0;
        var ageThen = row.BirthYear is { } b && dueOn is { } d ? Math.Max(0, d.Year - b) : ageNow;

        var sections = new List<(string Name, string? Test, List<GoalRowDto> Rows, List<(int? Now, int? Goal)> Points)>();
        var lifetimeRun = LifetimeRun(sheet.Rows);
        foreach (var workbookRow in sheet.Rows)
        {
            var definition = GoalCatalog.Find(workbookRow.Label);
            var sheetSection = GoalCatalog.SectionName(workbookRow.Group);
            var name = definition?.Section ?? sheetSection;
            var test = definition?.Section is null ? TestOf(workbookRow.Group) : null;

            var section = sections.FirstOrDefault(s => s.Name == name);
            if (section.Rows is null)
            {
                section = (name, test, [], []);
                sections.Add(section);
            }

            var pin = lifetimeRun is { } pinAnchor && !GoalCatalog.IsLifetime(workbookRow.Group)
                ? Pinned(pinAnchor, definition, frame.Context.BodyKg)
                : null;
            var set = SetHere(definition, row, setHere);
            var (dto, points) = RowFor(workbookRow, definition, test, frame, months, female, ageNow, ageThen, runLog, today, pin?.Seconds ?? set, ranges);
            if (set is { } setValue && pin is null)
            {
                // Tagged only when it differs from the sheet: a goal weight
                // that matches the sheet's number is not news.
                var sheetGoal = GoalCatalog.Read(workbookRow.Goal.Number is null && workbookRow.Ideal.Number is not null ? workbookRow.Ideal : workbookRow.Goal, definition!.Unit);
                if (sheetGoal is not { } said || Math.Abs(said - setValue) >= 0.05)
                {
                    dto = dto with
                    {
                        GoalBasisLabel = SetHereLabel,
                        GoalBasis = sheetGoal is { } sheetSaid
                            ? Text($"Set on this page. Your sheet says {sheetSaid:0.#}.")
                            : "Set on this page. Your sheet has none.",
                        SheetGoal = sheetGoal,
                    };
                }
            }

            if (pin is { } pinned)
            {
                dto = dto with { GoalBasis = pinned.Basis, GoalBasisLabel = PinnedLabel, SheetGoal = pinned.SheetGoal(workbookRow, definition!) };
            }
            else if (lifetimeRun is { } anchor && !dto.Lifetime && EqualTo(anchor, definition, dto.Goal) is { } basis)
            {
                dto = dto with { GoalBasis = basis, GoalBasisLabel = $"{anchor.Label.Replace(" run", "", StringComparison.Ordinal)} goal pace" };
            }

            section.Rows.Add(dto);
            section.Points.Add(points);
        }

        var fatGoal = sections.SelectMany(s => s.Rows)
            .FirstOrDefault(r => r.Metric == SelectionReadiness.Metrics.BodyFat)?.Goal;

        return new GoalsDto(
            sourceDto,
            dueOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            frame.Hours,
            frame.Basis,
            sections.Select(s => Section(s.Name, s.Test, s.Rows, s.Points, female, ageNow, ageThen)).ToArray(),
            modeledAt,
            workoutsThrough,
            dueSource,
            BodyComposition: fatGoal is { } percent ? BodyCompositionTable(frame.Context, percent) : null,
            RaceWeightNote: frame.RaceWeightNote);
    }

    /// <summary><see cref="GoalRowDto.GoalBasisLabel"/> for a goal set on the Goals tab.</summary>
    internal const string SetHereLabel = "set on this page";

    /// <summary>
    /// A body composition goal set on the Goals tab, which wins over the
    /// sheet. Neb, 2026-12-17: the body fat goal could not be changed on the
    /// page. The bodyweight goal is the profile's goal weight, which the
    /// weight plan stops at, so one number serves all three.
    /// </summary>
    private static double? SetHere(GoalDefinition? definition, AthleteSettings row, IReadOnlyDictionary<string, double>? setHere)
    {
        if (definition is null) return null;
        if (definition.Metric == SelectionReadiness.Metrics.BodyweightLb)
        {
            return row.GoalWeightKg is { } kg ? Math.Round(kg * BodyMass.PoundsPerKg, 1) : null;
        }

        return setHere is not null && setHere.TryGetValue(definition.Metric, out var value) ? value : null;
    }

    /// <summary>The weights between now and the body fat goal, each with its body fat and date.</summary>
    internal static BodyCompositionDto? BodyCompositionTable(OutlookContext context, double targetPercent)
    {
        if (context.WeightPlan is not { } plan || GateOutlook.LatestFat(context) is not { } reading) return null;
        var weighIns = context.Histories.GetValueOrDefault(SelectionReadiness.Metrics.BodyweightLb) ?? [];
        if (WeightForecast.Fit(plan, weighIns) is not { } state) return null;

        var needed = BodyFatForecast.WeightFor(reading, targetPercent);
        var held = BodyFatForecast.WeightFor(reading, targetPercent, leanShare: 0);
        var lean = reading.WeightLb * (1 - reading.Percent / 100);
        var marks = new List<(double Lb, string? Label)>
        {
            (state.LevelLb, "trend now"),
            (plan.GoalLb, "bodyweight goal"),
            (held, Text($"{targetPercent:0.#}% keeping all lean mass")),
            (needed, Text($"{targetPercent:0.#}% losing lean as most lifters do")),
        };
        // A row every 2.5 kg, so the page prints round kilograms.
        for (var kg = Math.Floor(BodyMass.Kg(state.LevelLb) / 2.5) * 2.5; kg * BodyMass.PoundsPerKg > needed; kg -= 2.5)
        {
            marks.Add((kg * BodyMass.PoundsPerKg, null));
        }

        string? On(int? days) => days is { } d ? Iso(state.LevelOn.PlusDays(d)) : null;
        var rows = marks
            .Where(m => m.Lb <= state.LevelLb + 0.05)
            .OrderByDescending(m => m.Lb)
            .ThenByDescending(m => m.Label is not null)
            .Aggregate(new List<(double Lb, string? Label)>(), (kept, m) =>
            {
                if (kept.Count > 0 && Math.Abs(kept[^1].Lb - m.Lb) < 1.0)
                {
                    if (kept[^1].Label is null && m.Label is not null) kept[^1] = m;
                }
                else kept.Add(m);
                return kept;
            })
            .Select(m => new BodyCompositionRowDto(
                Math.Round(m.Lb, 1),
                Math.Round(BodyFatForecast.At(reading, m.Lb), 1),
                Math.Round(100 - lean / m.Lb * 100, 1),
                On(WeightForecast.DaysAt(state, m.Lb, state.RateLbPerWeek)),
                On(WeightForecast.DaysAt(state, m.Lb, state.PriorLbPerWeek)),
                m.Label))
            .ToArray();

        return new BodyCompositionDto(
            Iso(reading.Date)!,
            reading.Percent,
            Math.Round(reading.WeightLb, 1),
            Math.Round(lean, 1),
            targetPercent,
            Math.Round(plan.GoalLb, 1),
            Math.Round(needed, 1),
            Math.Round(held, 1),
            Math.Round(plan.GoalLb * (1 - targetPercent / 100), 1),
            Math.Round(state.RateLbPerWeek, 2),
            Math.Round(state.PriorLbPerWeek, 2),
            Math.Round(plan.LbPerWeek, 2),
            rows);
    }

    /// <summary>
    /// The body fat goal race weight is worked from, in percent: the one set on
    /// the Goals tab when there is one, else the workbook's Body fat % row, so
    /// the running forecasts and the Body fat row read one goal.
    /// </summary>
    internal static double? BodyFatGoal(GoalSheet? sheet, IReadOnlyDictionary<string, double>? setHere = null)
    {
        if (setHere is not null && setHere.TryGetValue(SelectionReadiness.Metrics.BodyFat, out var set)) return set;
        if (sheet is null) return null;
        foreach (var row in sheet.Rows)
        {
            if (GoalCatalog.Find(row.Label) is { Metric: SelectionReadiness.Metrics.BodyFat } definition)
            {
                return GoalCatalog.Read(row.Goal, definition.Unit) ?? GoalCatalog.Read(row.Ideal, definition.Unit);
            }
        }

        return null;
    }

    /// <summary><see cref="GoalsDto.DueSource"/> when the date was set on the Goals tab.</summary>
    internal const string DueSettings = "settings";

    /// <summary><see cref="GoalsDto.DueSource"/> when the date is the sheet's column F header year.</summary>
    internal const string DueSheet = "sheet";

    private static readonly Dictionary<string, StandardDto> EvokeStandards = new()
    {
        [SelectionReadiness.Metrics.AerobicThresholdPace] = new("Evoke", "SFAS-ready", 480,
            "Jack Kuenzle, repeated by Scott Johnston (Evoke Endurance forum, 2023): at least below 4:58/km (an 8:00 mile) at aerobic threshold on the flat."),
        [SelectionReadiness.Metrics.DeadliftTripleLb] = new("Evoke", "SFAS-ready", 350,
            "Vince Paikowski, through Jack Kuenzle (Evoke Endurance forum, 2023): deadlift 158.8 kg (350 lb) for 3."),
        [SelectionReadiness.Metrics.BackSquatLb] = new("Evoke", "SFAS-ready", 250,
            "Vince Paikowski, through Jack Kuenzle (Evoke Endurance forum, 2023): back squat 113.4 kg (250 lb) for 5, about 132.3 kg as a one-rep max by Epley.",
            "113.4 kg ×5"),
    };

    private static string? TestOf(string sheetGroup) =>
        sheetGroup.TrimStart().StartsWith("AFT", StringComparison.OrdinalIgnoreCase) ? AftTest
        : sheetGroup.TrimStart().StartsWith("FBI", StringComparison.OrdinalIgnoreCase) ? FbiTest
        : null;

    private static (GoalRowDto Row, (int? Now, int? Goal) Points) RowFor(
        WorkbookRow workbookRow,
        GoalDefinition? definition,
        string? test,
        OutlookReports.Frame frame,
        double months,
        bool female,
        int ageNow,
        int ageThen,
        RunLog runLog,
        LocalDate today,
        double? pinnedGoal = null,
        bool ranges = false)
    {
        var unit = definition?.Unit ?? GoalUnit.Reps;
        var lifetime = GoalCatalog.IsLifetime(workbookRow.Group);
        var goalColumn = workbookRow.Goal.Number is null && workbookRow.Ideal.Number is not null ? "D" : "F";
        var goal = pinnedGoal ?? GoalCatalog.Read(goalColumn == "D" ? workbookRow.Ideal : workbookRow.Goal, unit);

        // A lifetime goal has no due date (Neb, 2026-12-14). Where a horizon
        // is needed it is five years, so its line is read at 60 months.
        if (lifetime) months = LifetimeHorizonYears * 12.0;
        var baseline = GoalCatalog.Read(workbookRow.Baseline, unit);

        if (definition is null)
        {
            return (new GoalRowDto(
                workbookRow.Row, workbookRow.Label, null, "", false,
                workbookRow.Baseline.Number, workbookRow.Baseline.Text,
                (goalColumn == "D" ? workbookRow.Ideal : workbookRow.Goal).Number, goalColumn,
                null, null, null, null, null, workbookRow.Evidence, Lifetime: lifetime), (null, null));
        }

        var current = frame.Readings.Measurements.GetValueOrDefault(definition.Metric);
        bool? met = current is not null && goal is { } g
            ? definition.LowerIsBetter ? current.Value <= g : current.Value >= g
            : null;

        int? pointsNow = null, pointsGoal = null;

        // A training set is a floor for the test, so it is not scored as one.
        var scored = current is { Basis: not Basis.Training } ? current : null;
        if (test == AftTest && definition.Aft is { } aftEvent)
        {
            pointsNow = scored is not null ? Aft.Points(aftEvent, scored.Value, ageNow, female) : null;
            pointsGoal = goal is { } ag ? Aft.Points(aftEvent, ag, ageThen, female) : null;
        }
        else if (test == FbiTest && definition.FbiEvent is { } fbiEvent)
        {
            pointsNow = scored is not null ? Fbi.Points(fbiEvent, scored.Value, female) : null;
            pointsGoal = goal is { } fg ? Fbi.Points(fbiEvent, fg, female) : null;
        }

        // Every published standard for the event, so a goal set from one
        // source (Evoke, say) still shows what the FBI or the Army asks for.
        var standards = new List<StandardDto>();
        var sex = female ? "women" : "men";
        if (definition.FbiEvent is { } fbiStandard)
        {
            standards.Add(new StandardDto("FBI", $"max ({Fbi.MaxPoints} pts)", Fbi.RawFor(fbiStandard, Fbi.MaxPoints, female),
                Text($"FBI Physical Fitness Test, {sex}: the {Fbi.MaxPoints}-point row, the most one event scores.")));
        }

        if (definition.Aft is { } aftStandard && Aft.HardestRawFor(aftStandard, Aft.MaxPoints, female) is { } aftMax)
        {
            standards.Add(new StandardDto("AFT", $"max ({Aft.MaxPoints} pts)", aftMax.Raw,
                Text($"Army Fitness Test, {sex}: the {Aft.MaxPoints}-point row on the hardest age band, {aftMax.Band}.")));
        }

        // Evoke's coaches' standards, attributed as verified word for word in
        // the Evoke forum thread on 2026-09-07. The thread's 5 mi in 35:00,
        // 15 pull-ups, and 80 push-ups were its original poster's, not
        // Evoke's, so they are not tagged.
        if (EvokeStandards.TryGetValue(definition.Metric, out var evoke)) standards.Add(evoke);

        GoalForecastDto? forecast = null;
        if (goal is { } target)
        {
            var requirement = new Requirement(
                definition.Metric,
                workbookRow.Label,
                definition.LowerIsBetter ? Comparison.AtMost : Comparison.AtLeast,
                target,
                UnitText(unit),
                Citations.NebFitnessGoals.Id);
            var line = GateOutlook.Line(requirement, months, frame.Context);
            var made = Provenance(line, definition.Metric, frame, runLog, today);

            // A lifetime goal is read over its horizon: the chance within five
            // years, the hours that reach it in five years, and when it is reached.
            if (lifetime) line = Lifetime(line, requirement, frame);
            LocalDate? On(double? ahead) => ahead is { } m ? today.PlusDays((int)Math.Round(m * 30.4375)) : null;
            forecast = new GoalForecastDto(line.Probability, line.Projected, line.Method, line.Evidence, line.HoursToReach,
                Iso(made.Through), made.Needs, Iso(made.From), made.Sources, made.Model,
                Iso(On(months)), Iso(On(line.ReachMonths)), Iso(On(line.ReadyInMonths)),
                line.Steps?.Select(s => new StepDto(s.Label, s.Expression, s.Value, s.CitationId)).ToArray())
            {
                Plateau = line.Plateau,
            };
            if (ranges && line.Probability is not null && line.Projected is { } center
                && Range(requirement, months, frame.Context, center) is { } range)
            {
                forecast = forecast with { Low = range.Low, High = range.High };
            }
        }

        return (new GoalRowDto(
            workbookRow.Row,
            workbookRow.Label,
            definition.Metric,
            UnitText(unit),
            definition.LowerIsBetter,
            baseline,
            workbookRow.Baseline.Number is null ? workbookRow.Baseline.Text : null,
            goal,
            goalColumn,
            current is null ? null : new StandingDto(current.Metric, current.Value, current.Basis.ToString(), current.Evidence,
                current.On?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), current.Source, current.Model),
            met,
            pointsNow,
            pointsGoal,
            forecast,
            workbookRow.Evidence,
            standards,
            lifetime,
            GoalEditable: GoalWorkbook.CanSet(GoalCell(workbookRow)),
            GoalFormula: GoalCell(workbookRow).Formula), (pointsNow, pointsGoal));
    }

    /// <summary>The share of outcomes a filed range holds: the middle 80%.</summary>
    internal const double RangeCoverage = 0.80;

    /// <summary>
    /// The middle 80% of a forecast at its date. A run reads the trajectory's
    /// band. A lift or a body goal reads its model's chance of each value:
    /// the value it gives a 10% chance of reaching or beating, and the value
    /// it gives a 90% chance, each found by bisection since the chance moves
    /// one way as the value gets harder. Null when no value within a factor
    /// of 2.5 of the projection gives the chance.
    /// </summary>
    internal static (double Low, double High)? Range(Requirement requirement, double months, OutlookContext context, double center)
    {
        if (center <= 0) return null;

        // A run is a function of VDOT, so its range is the trajectory's own
        // band at the date, each end turned into the row's unit.
        if (GateOutlook.TargetVdot(requirement, context) is not null)
        {
            var band = Forecast.At(context.P, context.Fit, context.Schedule, months, RangeCoverage);
            if (GateOutlook.ProjectedValue(requirement, band.Low, context) is not { } atLow
                || GateOutlook.ProjectedValue(requirement, band.High, context) is not { } atHigh) return null;
            return (Math.Min(atLow, atHigh), Math.Max(atLow, atHigh));
        }

        double Chance(double value) =>
            GateOutlook.Line(requirement with { Target = value }, months, context).Probability ?? double.NaN;

        double? Bound(double chance)
        {
            double low = center / 2.5, high = center * 2.5;
            var atLow = Chance(low) - chance;
            var atHigh = Chance(high) - chance;
            if (double.IsNaN(atLow) || double.IsNaN(atHigh) || Math.Sign(atLow) == Math.Sign(atHigh)) return null;
            for (var i = 0; i < 40 && high - low > center * 1e-5; i++)
            {
                var middle = (low + high) / 2;
                var atMiddle = Chance(middle) - chance;
                if (Math.Sign(atMiddle) == Math.Sign(atLow)) { low = middle; atLow = atMiddle; }
                else high = middle;
            }

            return (low + high) / 2;
        }

        var tail = (1 - RangeCoverage) / 2;
        if (Bound(tail) is not { } hard || Bound(1 - tail) is not { } easy) return null;
        return (Math.Min(hard, easy), Math.Max(hard, easy));
    }

    /// <summary>The cell a row's goal is read from: column F, or the Ideal column when F is empty.</summary>
    internal static WorkbookCell GoalCell(WorkbookRow row) =>
        row.Goal.Number is null && row.Ideal.Number is not null ? row.Ideal : row.Goal;

    /// <summary>The distance of each run the sheet sets a time for.</summary>
    internal static double? RunMeters(string metric) => metric switch
    {
        SelectionReadiness.Metrics.Run3200m => Vdot.Meters3200,
        SelectionReadiness.Metrics.RunTwoMile => 2 * Vdot.MileMeters,
        SelectionReadiness.Metrics.RunOneAndHalfMile => 1.5 * Vdot.MileMeters,
        SelectionReadiness.Metrics.RunFiveMile => 5 * Vdot.MileMeters,
        SelectionReadiness.Metrics.RunTenMile => 10 * Vdot.MileMeters,
        _ => null,
    };

    /// <summary>The lifetime run goal, as its label, time, and Daniels VDOT, when the sheet has one.</summary>
    private static (string Label, double Seconds, double Vdot)? LifetimeRun(IEnumerable<WorkbookRow> rows)
    {
        foreach (var row in rows)
        {
            if (!GoalCatalog.IsLifetime(row.Group) || GoalCatalog.Find(row.Label) is not { } definition) continue;
            if (RunMeters(definition.Metric) is not { } meters) continue;
            var cell = row.Goal.Number is null && row.Ideal.Number is not null ? row.Ideal : row.Goal;
            if (GoalCatalog.Read(cell, definition.Unit) is not { } seconds) continue;
            return (row.Label, seconds, Vdot.FromRace(meters, seconds / 60));
        }

        return null;
    }

    /// <summary>
    /// "Equal to ..." when a run goal sits at the lifetime run goal's VDOT, so
    /// a time set from it says so. Within 0.2 VDOT: a time rounded to the
    /// second moves VDOT by about 0.1 at these speeds.
    /// </summary>
    private static string? EqualTo((string Label, double Seconds, double Vdot) anchor, GoalDefinition? definition, double? goal)
    {
        if (definition is null || goal is not { } seconds || RunMeters(definition.Metric) is not { } meters) return null;
        var vdot = Vdot.FromRace(meters, seconds / 60);
        return Math.Abs(vdot - anchor.Vdot) <= 0.2
            ? Text($"Equal to the lifetime goal, {anchor.Label} in {Format.Clock(anchor.Seconds)}: both are VDOT {anchor.Vdot:0.0} on the Daniels tables.")
            : null;
    }

    /// <summary>
    /// The years a lifetime goal is asked over: the projection, the chance,
    /// and the hours are read at this horizon. Neb, 2026-12-14: no time
    /// limit, and five years where one is needed.
    /// </summary>
    public const int LifetimeHorizonYears = 5;

    /// <summary><see cref="GoalRowDto.GoalBasisLabel"/> for a goal pinned to the lifetime run goal.</summary>
    internal const string PinnedLabel = "pinned to 3200 m goal";

    private static readonly double TwelveMiles = 12 * Vdot.MileMeters;

    /// <summary>A goal set from the lifetime run goal's VDOT, the sentence that says how, and the sheet's own goal.</summary>
    private sealed record Pin(double Seconds, string Basis)
    {
        public double? SheetGoal(WorkbookRow row, GoalDefinition definition) =>
            GoalCatalog.Read(row.Goal.Number is null && row.Ideal.Number is not null ? row.Ideal : row.Goal, definition.Unit);
    }

    /// <summary>
    /// The 5-mile, 10-mile, and 12-mile ruck goals, pinned to the lifetime run
    /// goal (Neb, 2026-12-14): the time at the same Daniels VDOT, and for the
    /// ruck the time the load-carriage model gives at that VDOT, at the body
    /// mass the forecast reads a ruck target with. Without a body mass the
    /// ruck keeps the sheet's goal.
    /// </summary>
    private static Pin? Pinned((string Label, double Seconds, double Vdot) anchor, GoalDefinition? definition, double? bodyKg)
    {
        if (definition is null) return null;
        var goal = Text($"the lifetime goal, {anchor.Label} in {Format.Clock(anchor.Seconds)}, VDOT {anchor.Vdot:0.0} on the Daniels tables");
        switch (definition.Metric)
        {
            case SelectionReadiness.Metrics.RunFiveMile:
            case SelectionReadiness.Metrics.RunTenMile:
            {
                var meters = RunMeters(definition.Metric)!.Value;
                var seconds = Math.Round(Vdot.MinutesFor(meters, anchor.Vdot) * 60);
                return new Pin(seconds, Text($"Pinned to {goal}. The same VDOT runs the {meters / Vdot.MileMeters:0} mile in {Format.Clock(seconds)}."));
            }

            case SelectionReadiness.Metrics.RuckTwelveMileAt45:
            case SelectionReadiness.Metrics.RuckTwelveMileAt35:
            {
                if (bodyKg is not { } body) return null;
                var pounds = definition.Metric == SelectionReadiness.Metrics.RuckTwelveMileAt45 ? 45 : 35;
                var seconds = Math.Round(LoadCarriage.PredictSeconds(anchor.Vdot, body, pounds / BodyMass.PoundsPerKg, TwelveMiles));
                return new Pin(seconds, Text($"Pinned to {goal}. The Pandolf load-carriage model (1977) at that VDOT, {body:0.#} kg body weight, and {BodyMass.Kg(pounds):0.#} kg ({pounds} lb) carried gives the 12 mile in {Format.Clock(seconds)}."));
            }

            default:
                return null;
        }
    }

    /// <summary>
    /// A lifetime goal, read by the same trajectory over the athlete's years:
    /// the peak the stated week reaches and when, the date it reaches the
    /// goal, the chance of the goal within <see cref="LifetimeHorizonYears"/>
    /// years, and the weekly hours that reach it in that time. The ceiling
    /// ages with the athlete, so the curve rises, peaks, and falls.
    /// </summary>
    private static LineOutlook Lifetime(LineOutlook line, Requirement requirement, OutlookReports.Frame frame)
    {
        var context = frame.Context;
        if (line.Method != OutlookMethod.Trajectory || GateOutlook.TargetVdot(requirement, context) is not { } target)
        {
            return line with { Probability = null, HoursToReach = null };
        }

        var horizon = LifetimeHorizonYears * 12.0;
        var (peak, peakMonths) = Trajectory.Peak(context.P, context.Schedule);
        var reach = Trajectory.MonthsToReach(context.P, context.Schedule, target);
        var chance = Forecast.Probability(context.P, context.Fit, context.Schedule, target, horizon);
        var hours = Trajectory.HoursToReach(context.P, target, horizon, null, context.Limits, context.Alongside);
        var week = context.Schedule.Target.RunningHours;
        var age = context.P.AgeYears is { } a ? Text($" (age {a + peakMonths / 12:0})") : "";

        var spikes = requirement.Metric == SelectionReadiness.Metrics.Run3200m
            && ModelFactors.IsOn(context.DisabledFactors, ModelFactors.TrackSpikes)
            ? Text($" in advanced spikes, {(1 - ModelFactors.SpikeTimeFactor) * 100:0.0}% faster than the tables")
            : "";
        var evidence = Text($"Needs VDOT {target:0.0}{spikes}. From {context.P.StartVdot:0.0} at {week:0.0} h/week the trajectory peaks at {peak:0.0} in {peakMonths / 12:0.0} years{age}")
            + (context.P.AgeYears is null ? ", with no ageing (turned off, or no birth year recorded)" : Text($", its ceiling falling {Retraining.DeclinePerYear * 100:0.0}% a year past age {Retraining.PlateauEndAge}"))
            + (reach is { } r ? Text($", and reaches the goal in {r / 12:0.0} years") : ", short of the goal")
            + "; "
            + (hours is { } h ? Text($"{h:0.0} h/week reaches it within {LifetimeHorizonYears} years") : Text($"no sustainable week reaches it within {LifetimeHorizonYears} years") + MostSustainable(context))
            + ".";

        return line with
        {
            Probability = chance, HoursToReach = hours, ReachMonths = reach, Evidence = evidence,
            Plateau = GateOutlook.ProjectedValue(requirement, peak, context),
        };
    }

    /// <summary>The peak of the most training the recovery budget allows, for a goal no sustainable week reaches.</summary>
    private static string MostSustainable(OutlookContext context)
    {
        var most = context.Limits.MaxStrain / TrainingDose.StrainWeight(TrainingZone.Easy);
        var schedule = DoseSchedule.Constant(DoseResponse.Allocate(most, context.Limits).Dose);
        var (peak, at) = Trajectory.Peak(context.P, schedule);
        return Text($". Even the model's elite limit, {most:0.0} h/week, peaks at {peak:0.0} in {at / 12:0.0} years");
    }

    private static GoalSectionDto Section(
        string name, string? test, List<GoalRowDto> rows, List<(int? Now, int? Goal)> points, bool female, int ageNow, int ageThen)
    {
        if (test is null) return new GoalSectionDto(name, null, null, null, null, null, rows);

        var events = test == AftTest ? Aft.Events.Count : Fbi.Events.Count;
        var scored = points.Where(p => p.Now is not null || p.Goal is not null).ToArray();

        // A total is only a total when every event is in it.
        int? now = scored.Length == events && scored.All(p => p.Now is not null) ? scored.Sum(p => p.Now!.Value) : null;
        int? goal = scored.Length == events && scored.All(p => p.Goal is not null) ? scored.Sum(p => p.Goal!.Value) : null;
        var max = test == AftTest ? Aft.MaxPoints * events : Fbi.MaxPoints * events;

        var note = test == AftTest
            ? ageNow <= 0
                ? Text($"Army Fitness Test tables, {(female ? "women" : "men")}. No birth year is recorded, so points are read on the {Aft.AgeBands[0]} band. Today's total adds each event's best current reading.")
                : Text($"Army Fitness Test tables, {(female ? "women" : "men")}, age band {Aft.AgeBands[Aft.AgeBandIndex(ageNow)]} today and {Aft.AgeBands[Aft.AgeBandIndex(ageThen)]} on the due date. Today's total adds each event's best current reading.")
            : Text($"FBI special agent PFT tables, {(female ? "women" : "men")}: -2 to 10 points an event. Today's total adds each event's best current reading.");

        return new GoalSectionDto(name, test, now, goal, max, note, rows);
    }

    /// <summary>A reading older than this is too old to forecast from without a warning.</summary>
    internal const int TrendStaleAfterDays = 120;

    /// <summary>A weigh-in older than this no longer says where a cut stands.</summary>
    internal const int WeighInStaleAfterDays = 14;

    /// <summary>The runs in the log: their first and last dates and where they came from.</summary>
    internal sealed record RunLog(LocalDate? First, LocalDate? Last, IReadOnlyList<string> Sources);

    /// <summary>How a forecast was made: the dates and sources of its data, its model, and what it still needs.</summary>
    internal sealed record Made(LocalDate? From, LocalDate? Through, string? Sources, string? Model, string? Needs);

    internal const string TrajectoryModel =
        "Banister impulse-response training model (Banister 1975, Busso 2003) fitted to your runs by nonlinear least squares (Seber and Wild 1989), turned into times by Daniels and Gilbert VDOT (1979)";

    /// <summary>
    /// How a forecast was made. A trajectory line reads every run in the
    /// log, starts from the VDOT anchor, and fits its rate to the months of
    /// easy runs. It needs a time trial when the anchor is missing or past
    /// <see cref="Highlights.AnchorStaleAfterDays"/> days, and more months
    /// while fewer than <see cref="ModelFit.MinimumObservations"/> fitted it.
    /// A lift needs a set newer than <see cref="TrendStaleAfterDays"/> days. A
    /// body line reads the weigh-ins since the weight plan began, and body
    /// fat needs a reading taken since then.
    /// </summary>
    internal static Made Provenance(
        LineOutlook line, string metric, OutlookReports.Frame frame, RunLog runs, LocalDate today)
    {
        var history = frame.Readings.Histories.GetValueOrDefault(metric);
        var current = frame.Readings.Measurements.GetValueOrDefault(metric);
        LocalDate? first = history is { Count: > 0 } ? history.Min(h => h.Date) : current?.On;
        LocalDate? last = history is { Count: > 0 } ? history.Max(h => h.Date) : null;
        if (current?.On is { } on && (last is null || on > last)) last = on;

        switch (line.Method)
        {
            case OutlookMethod.Trajectory:
            {
                var needs = new List<string>();
                var anchoredOn = frame.Athlete.Row.VdotMeasuredOn;
                if (anchoredOn is not { } anchor)
                    needs.Add("a race or time trial at any distance, because the model starts from a default VDOT");
                else if (Period.Between(anchor, today, PeriodUnits.Days).Days is var age && age > Highlights.AnchorStaleAfterDays)
                    needs.Add(Text($"a new race or time trial, because the anchor of {anchor:yyyy-MM-dd} is {age} days old"));

                var evidence = frame.Athlete.Evidence;
                var months = evidence.Months.Count(m => m.Counts);
                if (evidence.Since is null)
                    needs.Add("a race or time trial since your last break, to start the evidence of how you respond to training");
                else if (months < ModelFit.MinimumObservations)
                    needs.Add(Text($"{ModelFit.MinimumObservations - months} more month{(ModelFit.MinimumObservations - months == 1 ? "" : "s")} of running after your test of {evidence.Since:yyyy-MM-dd} to fit your own response ({months} of {ModelFit.MinimumObservations}). Until then the rate is the literature's"));

                var sources = runs.Sources.Count > 0 ? $"runs from {string.Join(" and ", runs.Sources)}" : "no runs in the log yet";
                sources += ", and " + (frame.Athlete.Row.AnchorSource ?? (anchoredOn is null ? "the default VDOT" : Text($"the VDOT of {anchoredOn:yyyy-MM-dd}")));
                var model = metric is SelectionReadiness.Metrics.RuckTwelveMileAt45 or SelectionReadiness.Metrics.RuckTwelveMileAt35
                    ? TrajectoryModel + ", then the Pandolf load-carriage model (1977)"
                    : TrajectoryModel;

                return new Made(runs.First, runs.Last, sources, model, needs.Count == 0 ? null : string.Join("; ", needs));
            }

            case OutlookMethod.Progression:
            {
                var age = current?.On is { } measuredOn ? Period.Between(measuredOn, today, PeriodUnits.Days).Days : 0;
                return new Made(first, last, current?.Source, StrengthProgression.Model,
                    age > TrendStaleAfterDays
                        ? Text($"a current set, because the newest is {age} days old")
                        : null);
            }

            case OutlookMethod.Plan:
            {
                var plan = frame.Context.WeightPlan!;
                var weighIns = (frame.Readings.Histories.GetValueOrDefault(SelectionReadiness.Metrics.BodyweightLb) ?? [])
                    .Where(w => w.Date >= plan.StartedOn).ToArray();
                LocalDate? from = weighIns.Length > 0 ? weighIns.Min(w => w.Date) : null;
                LocalDate? through = weighIns.Length > 0 ? weighIns.Max(w => w.Date) : null;
                var sources = Text($"your weight plan from {plan.StartedOn:yyyy-MM-dd} on the bodyweight goal page, and {ReadinessReports.Sources.WeighIn}");

                if (metric == SelectionReadiness.Metrics.BodyFat)
                {
                    var reading = GateOutlook.LatestFat(frame.Context);
                    return new Made(reading?.Date ?? from, through, sources, BodyFatForecast.Model,
                        reading is { } fat && fat.Date < plan.StartedOn
                            ? Text($"a body fat reading taken since the plan began, because the newest is from {fat.Date:yyyy-MM-dd}")
                            : null);
                }

                return new Made(from, through, sources, WeightForecast.Model,
                    weighIns.Length < 2 || Period.Between(from!.Value, through!.Value, PeriodUnits.Days).Days < WeightForecast.MinimumSpanDays
                        ? Text($"two weigh-ins {WeightForecast.MinimumSpanDays} days apart since the plan began, to measure your own rate")
                        : through is { } newest && Period.Between(newest, today, PeriodUnits.Days).Days is var stale && stale > WeighInStaleAfterDays
                            ? Text($"a new weigh-in, because the newest is {stale} days old")
                            : null);
            }

            default:
                return new Made(first, last, current?.Source, null,
                    line.Method == OutlookMethod.Held
                        ? null
                        : metric is SelectionReadiness.Metrics.BodyweightLb or SelectionReadiness.Metrics.BodyFat
                            ? frame.Context.WeightPlan is null
                                ? "a weight plan on the bodyweight goal page: its start date and kilograms a week"
                                : metric == SelectionReadiness.Metrics.BodyFat
                                    ? "a body fat reading, entered with a weigh-in on the Data tab"
                                    : "a weigh-in since the plan began"
                            : "a model for this event; none is built yet");
        }
    }

    private static string? Iso(LocalDate? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string UnitText(GoalUnit unit) => unit switch
    {
        GoalUnit.Seconds => "s",
        GoalUnit.SecondsPerMile => "s/mi",
        GoalUnit.Reps => "reps",
        GoalUnit.Pounds => "lb",
        GoalUnit.Percent => "%",
        GoalUnit.Meters => "m",
        _ => ""
    };

    private static string Text(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// The goals report for a reader outside this project: the aberaTech app's
/// fitness view, at the stated week and full compliance, as the Goals tab
/// opens.
/// </summary>
public static class GoalsReport
{
    public static Task<GoalsDto> BuildAsync(
        FitnessDbContext database, IWorkbookSource source, PosteriorCache cache, Instant now, CancellationToken cancellationToken) =>
        GoalReports.BuildAsync(database, source, null, 1.0, cache, now, cancellationToken);
}
