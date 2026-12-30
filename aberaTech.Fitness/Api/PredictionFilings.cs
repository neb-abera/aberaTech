using System.Globalization;
using System.Text.Json;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using aberaTech.Fitness.OneDrive;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace aberaTech.Fitness.Api;

/// <summary>The plan a filing forecasts, as the intervals.icu calendar holds it.</summary>
/// <param name="Name">The plan the calendar builds to, such as Daniels' 97 km (60-mile) 1,500 m to 2-mile plan.</param>
/// <param name="StartHours">The running hours a week the log shows now.</param>
/// <param name="TargetHours">The calendar's largest week, in hours.</param>
/// <param name="StartMiles">The running miles a week the log shows now.</param>
/// <param name="TargetMiles">The calendar's largest week, in miles.</param>
/// <param name="BuildEndsOn">The Sunday after the calendar's last week.</param>
/// <param name="PlanEndsOn">The last day of the plan's 24 weeks.</param>
public sealed record FilingPlanRequest(
    string Name,
    double StartHours,
    double TargetHours,
    int StartMiles,
    int TargetMiles,
    string BuildEndsOn,
    string PlanEndsOn);

/// <param name="WeeklyHours">The running week to file at. Null files at the Forecast's week.</param>
public sealed record FilePredictionRequest(FilingPlanRequest? Plan, double? WeeklyHours = null);

/// <summary>One model factor as it stood when the filing was made.</summary>
public sealed record FiledFactor(string Id, string Name, bool On);

/// <summary>The week every goal was forecast at: running, and what rode along beside it.</summary>
/// <param name="RunningHours">The running hours a week the forecast assumes.</param>
/// <param name="LoggedRunningHours">The running the log's last eight weeks show, for comparison.</param>
/// <param name="LiftingHours">The lifting a week from the log, carried beside the running.</param>
/// <param name="Cardio">The bike, air bike, ski erg, and rower a week from the log, each with the running it counts as.</param>
public sealed record FiledWeek(
    double RunningHours,
    string Basis,
    double LoggedRunningHours,
    double LiftingHours,
    IReadOnlyList<CardioWeek> Cardio);

public sealed record FilingNotionUpdate(string Url);

/// <summary>One goal as the filing said it.</summary>
/// <param name="Tier">primary (the lifetime run), secondary (the other runs), or tertiary.</param>
public sealed record FiledRow(
    string Key,
    string Tier,
    int Row,
    string Label,
    string Metric,
    string Unit,
    bool LowerIsBetter,
    double? Goal,
    string? DueOn,
    double? Predicted,
    double? Low,
    double? High,
    double? Probability,
    string? ReachOn,
    string Method,
    string Evidence,
    string? Model,
    string? DataThrough,
    double? HoursToReach);

/// <summary>The plan's forecast at one date: fitness and the 3200 m it gives, with the middle 80%.</summary>
public sealed record FiledCheckpoint(
    string On,
    string Stage,
    double Vdot,
    double VdotLow,
    double VdotHigh,
    double Seconds3200,
    double Fast3200,
    double Slow3200,
    double? WeightLb);

public sealed record FiledPlan(
    string Name,
    double StartHours,
    double TargetHours,
    double RampPerWeek,
    int StartMiles,
    int TargetMiles,
    string WeightBasis,
    IReadOnlyList<FiledCheckpoint> Checkpoints);

/// <summary>The filing as stored: what every model said, and what it assumed.</summary>
public sealed record FiledPredictionDocument(
    int Version,
    string FiledAt,
    string FiledOn,
    double WeeklyHours,
    string WeekBasis,
    string? DueOn,
    IReadOnlyList<string> FactorsOff,
    string? WorkoutsThrough,
    string? RaceWeightNote,
    IReadOnlyList<FiledRow> Rows,
    FiledPlan? Plan,
    IReadOnlyList<string> NotFiled,
    IReadOnlyList<FiledFactor>? Factors = null,
    FiledWeek? Week = null);

/// <summary>How a filed value stands against what happened.</summary>
/// <param name="Status">pending (before its date), awaiting (in the 14 days after it, no test yet), scored, or unscored (no named test within 14 days).</param>
public sealed record FilingResultDto(
    string Key,
    string Status,
    double? Actual,
    string? ActualOn,
    string? ActualSource,
    double? Error,
    bool? Inside,
    bool? Met);

public sealed record FilingScoreDto(int Scored, int Total, int Held, double? Brier);

public sealed record FilingDto(
    string Id,
    string FiledAt,
    string FiledOn,
    string? NotionUrl,
    FiledPredictionDocument Filing,
    IReadOnlyList<FilingResultDto> Results,
    FilingScoreDto Score);

/// <summary>
/// Filed predictions: the Athlete console's forecasts for every goal and for
/// the plan, kept as they were said and scored by the tests that follow.
/// </summary>
/// <remarks>
/// Neb asked on 2026-12-20 for a formal, dated prediction of his goals and
/// his plan, and on 2026-12-22 chose to see it inside each goal under the
/// live Forecast. The Forecast is worked out again on every read. A filing is
/// worked out once and never again, so it can be checked.
///
/// Each value is scored by a test he ran and named, within
/// <see cref="WindowDays"/> days of its date: the error, whether the middle
/// 80% held it, and for the goal chances the Brier score, a proper scoring
/// rule (Gneiting and Raftery 2007).
/// </remarks>
public static class PredictionFilings
{
    /// <summary>A test this many days either side of a date scores it.</summary>
    public const int WindowDays = 14;

    /// <summary>2 added every factor by name and the week split (2026-12-23). Version 1 filings lack both.</summary>
    public const int DocumentVersion = 2;

    /// <summary>Kilometers in a mile. Neb reads distances in SI (2026-12-21).</summary>
    private const double MileKm = 1.609344;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapPredictionFilings(this IEndpointRouteBuilder api)
    {
        api.MapGet("/predictions/filings", async (
            FitnessDbContext database, IClock clock, CancellationToken cancellationToken) =>
        {
            var filings = await database.Filings.AsNoTracking()
                .OrderByDescending(f => f.FiledAt)
                .ToListAsync(cancellationToken);
            if (filings.Count == 0) return Results.Ok(Array.Empty<FilingDto>());

            var today = clock.GetCurrentInstant().InUtc().Date;
            var evidence = await ScoringEvidence.LoadAsync(database, today, cancellationToken);
            return Results.Ok(filings.Select(f => Dto(f, evidence, today)).ToArray());
        });

        api.MapPost("/predictions/filings", async (
            FilePredictionRequest request,
            FitnessDbContext database,
            IWorkbookSource source,
            PosteriorCache cache,
            IClock clock,
            CancellationToken cancellationToken) =>
        {
            if (request.Plan is { } plan && Invalid(plan) is { } why) return Fail(why);
            if (request.WeeklyHours is <= 0 or > 40) return Fail("The running week is 0 to 40 hours.");

            var now = clock.GetCurrentInstant();
            var document = await BuildAsync(database, source, cache, now, request.Plan, cancellationToken, request.WeeklyHours);
            if (document.Rows.Count == 0)
            {
                return Fail("Nothing to file: the goals workbook could not be read, or no goal has a forecast.");
            }

            var filing = new PredictionFiling
            {
                Id = Guid.NewGuid(),
                FiledAt = now,
                FiledOn = now.InUtc().Date,
                Json = JsonSerializer.Serialize(document, Json),
            };
            database.Filings.Add(filing);
            await database.SaveChangesAsync(cancellationToken);

            var today = now.InUtc().Date;
            var evidence = await ScoringEvidence.LoadAsync(database, today, cancellationToken);
            return Results.Ok(Dto(filing, evidence, today));
        });

        // The one write after the insert: the Notion page, once.
        api.MapPut("/predictions/filings/{id:guid}/notion", async (
            Guid id,
            FilingNotionUpdate update,
            FitnessDbContext database,
            CancellationToken cancellationToken) =>
        {
            if (!IsNotionUrl(update.Url)) return Fail("A Notion page link starts https://www.notion.so/ or https://app.notion.com/.");

            var filing = await database.Filings.SingleOrDefaultAsync(f => f.Id == id, cancellationToken);
            if (filing is null) return Results.NotFound();
            if (filing.NotionUrl is not null)
            {
                return Results.Text("This filing already links its Notion page. A filing is read only.", "text/plain",
                    statusCode: StatusCodes.Status409Conflict);
            }

            filing.NotionUrl = update.Url.Trim();
            await database.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        });

        return api;
    }

    internal static bool IsNotionUrl(string? url) =>
        url is not null
        && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.Host is "www.notion.so" or "notion.so" or "app.notion.com"
        && url.Length <= 512;

    private static string? Invalid(FilingPlanRequest plan)
    {
        if (string.IsNullOrWhiteSpace(plan.Name) || plan.Name.Length > 128) return "The plan needs a name.";
        if (plan.StartHours is <= 0 or > 40 || plan.TargetHours is <= 0 or > 40) return "Plan hours are 0 to 40 a week.";
        if (plan.StartMiles is < 0 or > 200 || plan.TargetMiles is < 0 or > 200) return "Plan distances are 0 to 322 km a week.";
        if (ParseDate(plan.BuildEndsOn) is not { } build || ParseDate(plan.PlanEndsOn) is not { } end) return "Plan dates look like 2027-06-14.";
        return end <= build ? "The plan ends after the build does." : null;
    }

    /// <summary>The filing: every goal the models forecast, and the plan's checkpoints.</summary>
    internal static async Task<FiledPredictionDocument> BuildAsync(
        FitnessDbContext database,
        IWorkbookSource source,
        PosteriorCache cache,
        Instant now,
        FilingPlanRequest? plan,
        CancellationToken cancellationToken,
        double? weeklyHours = null)
    {
        OutlookReports.Frame? frame = null;
        var goals = await GoalReports.BuildAsync(
            database, source, weeklyHours, 1.0, cache, now, cancellationToken, ranges: true, onFrame: f => frame = f);

        var rows = new List<FiledRow>();
        var notFiled = new List<string>();
        foreach (var row in goals.Sections.SelectMany(s => s.Rows))
        {
            var forecast = row.Forecast;
            if (row.Metric is not { } metric || forecast is null || (forecast.Projected is null && forecast.Probability is null))
            {
                notFiled.Add(row.Label);
                continue;
            }

            rows.Add(new FiledRow(
                metric,
                TierOf(row.Lifetime, forecast.Method),
                row.Row,
                row.Label,
                metric,
                row.Unit,
                row.LowerIsBetter,
                row.Goal,
                forecast.DueOn,
                forecast.Projected,
                forecast.Low,
                forecast.High,
                forecast.Probability,
                forecast.ReachOn,
                forecast.Method,
                forecast.Evidence,
                forecast.Model,
                forecast.DataThrough,
                forecast.HoursToReach));
        }

        var settings = await database.Settings.AsNoTracking().SingleOrDefaultAsync(s => s.Id == 1, cancellationToken);
        var disabled = settings?.DisabledFactors ?? [.. ModelFactors.OffByDefault];
        var factors = ModelFactors.All
            .Select(f => new FiledFactor(f.Id, f.Name, ModelFactors.IsOn(disabled, f.Id)))
            .ToArray();
        var basis = weeklyHours is { } named && plan is not null && Math.Abs(named - plan.TargetHours) < 0.05
            ? $"the week of {plan.Name}, {plan.TargetMiles * Vdot.MileMeters / 1000:0} km at Easy pace"
            : goals.WeekBasis;
        var week = frame is null ? null : WeekOf(frame, goals.WeeklyHours, basis);
        var filedPlan = plan is not null && frame is not null
            ? await PlanAsync(database, cache, now, plan, frame, goals.DueOn, cancellationToken,
                rows.FirstOrDefault(r => r.Tier == "primary")?.DueOn)
            : null;

        return new FiledPredictionDocument(
            DocumentVersion,
            now.ToString("uuuu-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            Iso(now.InUtc().Date),
            goals.WeeklyHours,
            basis,
            goals.DueOn,
            disabled.Order(StringComparer.Ordinal).ToArray(),
            goals.WorkoutsThrough,
            goals.RaceWeightNote,
            rows.OrderBy(r => TierRank(r.Tier)).ToArray(),
            filedPlan,
            notFiled,
            factors,
            week);
    }

    /// <summary>The running the forecast assumed, and the lifting and cardio the log carries beside it.</summary>
    internal static FiledWeek WeekOf(OutlookReports.Frame frame, double runningHours, string basis)
    {
        var athlete = frame.Athlete;
        var cross = athlete.CrossDose?.RunningHours ?? 0;
        return new FiledWeek(
            Math.Round(runningHours, 2),
            basis,
            Math.Round(Math.Max(0, athlete.MeasuredDose.RunningHours - cross), 2),
            Math.Round(athlete.MeasuredDose.StrengthHours, 2),
            athlete.Cardio ?? []);
    }

    /// <summary>The lifetime run is primary, the other runs secondary, the rest tertiary. Neb, 2026-12-22.</summary>
    internal static string TierOf(bool lifetime, string method) =>
        lifetime ? "primary"
        : method == OutlookMethod.Trajectory ? "secondary"
        : "tertiary";

    private static int TierRank(string tier) => tier switch { "primary" => 0, "secondary" => 1, _ => 2 };

    /// <summary>
    /// The plan's forecast at the end of the build, the end of the plan, and
    /// the goals' due date, from the Forecast tab's engine. The hours rise
    /// from the log's week to the plan's by the build's end. The weight at
    /// each date is the weight plan's, when the race weight switch is on: a
    /// forecast follows his plan.
    /// </summary>
    private static async Task<FiledPlan> PlanAsync(
        FitnessDbContext database,
        PosteriorCache cache,
        Instant now,
        FilingPlanRequest plan,
        OutlookReports.Frame frame,
        string? dueOn,
        CancellationToken cancellationToken,
        string? lifetimeDueOn = null)
    {
        var today = now.InUtc().Date;
        var buildEnds = ParseDate(plan.BuildEndsOn)!.Value;
        var planEnds = ParseDate(plan.PlanEndsOn)!.Value;
        var weeks = Math.Max(1, Period.Between(today, buildEnds, PeriodUnits.Days).Days / 7.0);
        // The build starts from the running the log shows. The client's
        // number counts the bike and ergs as running too, and those ride
        // along beside the build already.
        var logged = WeekOf(frame, plan.TargetHours, "").LoggedRunningHours;
        var startHours = logged > 0 ? logged : plan.StartHours;
        var ramp = plan.TargetHours > startHours
            ? Math.Min(0.5, Math.Pow(plan.TargetHours / startHours, 1 / weeks) - 1)
            : 0;

        var stops = new List<(LocalDate On, string Stage)>
        {
            (buildEnds, Text($"End of the mileage build, {Math.Round(plan.TargetMiles * MileKm)} km a week")),
            (planEnds, Text($"End of {plan.Name}, week 24")),
        };
        if (ParseDate(dueOn) is { } due && due > planEnds) stops.Add((due, "Secondary goals due"));
        // Neb, 2026-12-25: he is losing weight and training more each month,
        // so the lifetime goal is read on that path too, beside the goal row's
        // steady week at race weight.
        if (ParseDate(lifetimeDueOn) is { } lifetime && lifetime > stops[^1].On)
        {
            stops.Add((lifetime, "Lifetime goal read, on the plan's path"));
        }

        var context = frame.Context;
        var weighIns = context.Histories.GetValueOrDefault(SelectionReadiness.Metrics.BodyweightLb) ?? [];
        var weightState = context.WeightPlan is { } weightPlan ? WeightForecast.Fit(weightPlan, weighIns) : null;
        var raceWeightOn = ModelFactors.IsOn(frame.Athlete.Row.DisabledFactors, ModelFactors.RaceWeight);

        var checkpoints = new List<FiledCheckpoint>();
        foreach (var (on, stage) in stops)
        {
            var months = Period.Between(today, on, PeriodUnits.Days).Days / 30.4375;
            double? weightLb = raceWeightOn && weightState is not null && context.WeightPlan is { } wp
                ? WeightForecast.At(weightState, wp.GoalLb, on).Projected
                : null;
            var prediction = await FitnessReports.PredictionsAsync(
                database,
                new TrainingDose(plan.TargetHours, 0, 0, 0),
                1.0,
                weightLb / BodyMass.PoundsPerKg,
                [Vdot.Meters3200],
                [months],
                today.Year,
                cache,
                cancellationToken,
                startHours,
                ramp,
                splitTotal: true,
                alongside: frame.Context.Alongside);
            var point = prediction.Checkpoints[0];
            var race = point.Races[0];
            checkpoints.Add(new FiledCheckpoint(
                Iso(on), stage, point.Vdot, point.Low, point.High, race.Seconds, race.FastSeconds, race.SlowSeconds,
                weightLb is { } lb ? Math.Round(lb, 1) : null));
        }

        var basis = raceWeightOn
            ? weightState is null
                ? "today's weight: the weight plan has no weigh-ins to read yet"
                : "the weight plan's weight on each date, from Lose It's plan and the weigh-ins since it began"
            : "today's weight: the race weight switch is off";

        return new FiledPlan(plan.Name, Math.Round(startHours, 1), plan.TargetHours, ramp, plan.StartMiles, plan.TargetMiles, basis, checkpoints);
    }

    internal static FiledPredictionDocument? Read(PredictionFiling filing)
    {
        try
        {
            // A document stored by an older version may lack a list. Read it
            // as empty, so a filing never fails to show.
            return JsonSerializer.Deserialize<FiledPredictionDocument>(filing.Json, Json) is { } read
                ? read with
                {
                    Rows = read.Rows ?? [],
                    FactorsOff = read.FactorsOff ?? [],
                    NotFiled = read.NotFiled ?? [],
                    Plan = read.Plan is { } plan ? plan with { Checkpoints = plan.Checkpoints ?? [] } : null,
                }
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Whether a filing still holds a prediction whose date has not come.</summary>
    internal static bool HasPending(PredictionFiling? filing, LocalDate today)
    {
        if (filing is null || Read(filing) is not { } document) return false;
        // ISO dates sort as text.
        var day = Iso(today);
        return document.Rows.Select(r => r.DueOn).Append(document.DueOn)
            .Any(due => due is not null && string.CompareOrdinal(due, day) > 0);
    }

    internal static FilingDto Dto(PredictionFiling filing, ScoringEvidence evidence, LocalDate today)
    {
        var document = Read(filing) ?? new FiledPredictionDocument(
            DocumentVersion, "", Iso(filing.FiledOn), 0, "", null, [], null, null, [], null, []);

        var results = new List<FilingResultDto>();
        foreach (var row in document.Rows) results.Add(Score(row, evidence, today));
        foreach (var point in document.Plan?.Checkpoints ?? []) results.Add(Score(point, evidence, today));

        var scored = results.Where(r => r.Status == "scored").ToArray();
        var chances = document.Rows
            .Select(r => (Row: r, Result: results.First(x => x.Key == r.Key)))
            .Where(p => p.Row.Probability is not null && p.Result.Met is not null)
            .Select(p => Math.Pow(p.Row.Probability!.Value - (p.Result.Met!.Value ? 1 : 0), 2))
            .ToArray();

        return new FilingDto(
            filing.Id.ToString(),
            filing.FiledAt.ToString("uuuu-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            Iso(filing.FiledOn),
            filing.NotionUrl,
            document,
            results,
            new FilingScoreDto(scored.Length, results.Count, scored.Count(r => r.Inside == true),
                chances.Length > 0 ? chances.Average() : null));
    }

    /// <summary>A goal's filed value against the best named test near its date.</summary>
    internal static FilingResultDto Score(FiledRow row, ScoringEvidence evidence, LocalDate today)
    {
        if (ParseDate(row.DueOn) is not { } due) return new FilingResultDto(row.Key, "pending", null, null, null, null, null, null);

        var best = evidence.Near(row.Metric, due, row.LowerIsBetter);
        if (best is null) return new FilingResultDto(row.Key, StatusWithout(due, today), null, null, null, null, null, null);

        var (on, value, sourceName) = best.Value;
        bool? inside = row.Low is { } low && row.High is { } high ? value >= low && value <= high : null;
        bool? met = row.Goal is { } goal ? row.LowerIsBetter ? value <= goal : value >= goal : null;
        return new FilingResultDto(row.Key, "scored", value, Iso(on), sourceName,
            row.Predicted is { } said ? value - said : null, inside, met);
    }

    /// <summary>A plan checkpoint's fitness against the best race or time trial near its date, as VDOT.</summary>
    internal static FilingResultDto Score(FiledCheckpoint point, ScoringEvidence evidence, LocalDate today)
    {
        var key = "plan:" + point.On;
        if (ParseDate(point.On) is not { } on) return new FilingResultDto(key, "pending", null, null, null, null, null, null);

        var best = evidence.RaceVdotNear(on);
        if (best is null) return new FilingResultDto(key, StatusWithout(on, today), null, null, null, null, null, null);

        var (date, vdot, sourceName) = best.Value;
        return new FilingResultDto(key, "scored", vdot, Iso(date), sourceName,
            vdot - point.Vdot, vdot >= point.VdotLow && vdot <= point.VdotHigh, null);
    }

    internal static string StatusWithout(LocalDate due, LocalDate today) =>
        today < due ? "pending"
        : today <= due.PlusDays(WindowDays) ? "awaiting"
        : "unscored";

    private static LocalDate? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var parsed = NodaTime.Text.LocalDatePattern.Iso.Parse(value.Trim());
        return parsed.Success ? parsed.Value : null;
    }

    private static string Iso(LocalDate date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static IResult Fail(string message) =>
        Results.Text(message, "text/plain", statusCode: StatusCodes.Status400BadRequest);
}

/// <summary>
/// The named tests a filing is scored by: races and time trials, the AFT and
/// FBI tests, and every dated reading the log keeps by metric. A training run
/// is never a test.
/// </summary>
internal sealed class ScoringEvidence(
    IReadOnlyList<RaceResult> races,
    IReadOnlyList<AftResult> aft,
    IReadOnlyList<FbiResult> fbi,
    IReadOnlyDictionary<string, List<DatedValue>> histories,
    double homeAltitudeMeters)
{
    /// <summary>A race this long or longer, and no longer than a marathon, anchors fitness.</summary>
    private const double ShortestRace = 1609.344;

    private const double LongestRace = 42195;

    public static async Task<ScoringEvidence> LoadAsync(FitnessDbContext database, LocalDate today, CancellationToken cancellationToken)
    {
        var history = await TrainingHistory.LoadAsync(database, cancellationToken);
        var evidence = await ReadinessEvidence.LoadAsync(database, cancellationToken);
        var readings = ReadinessReports.Gather(history, evidence, [], today);
        var races = await database.RaceResults.AsNoTracking().ToListAsync(cancellationToken);
        return new ScoringEvidence(races, evidence.AftResults, evidence.FbiResults ?? [], readings.Histories,
            history.Row.HomeAltitudeMeters);
    }

    private bool InWindow(LocalDate date, LocalDate due) =>
        date >= due.PlusDays(-PredictionFilings.WindowDays) && date <= due.PlusDays(PredictionFilings.WindowDays);

    /// <summary>The best result for a metric within the window, with its date and source.</summary>
    public (LocalDate On, double Value, string Source)? Near(string metric, LocalDate due, bool lowerIsBetter)
    {
        var candidates = new List<(LocalDate, double, string)>();

        if (histories.TryGetValue(metric, out var dated))
        {
            candidates.AddRange(dated.Where(d => InWindow(d.Date, due)).Select(d => (d.Date, d.Value, "the log")));
        }

        if (GoalReports.RunMeters(metric) is { } meters)
        {
            candidates.AddRange(races
                .Where(r => InWindow(r.Date, due) && Math.Abs(r.DistanceMeters - meters) <= meters * 0.01)
                .Select(r => (r.Date, r.Seconds, r.Name)));
        }

        if (metric == SelectionReadiness.Metrics.RunTwoMile)
        {
            candidates.AddRange(aft.Where(r => InWindow(r.Date, due) && r.TwoMileSeconds > 0)
                .Select(r => (r.Date, r.TwoMileSeconds, "AFT")));
        }

        if (metric == SelectionReadiness.Metrics.RunOneAndHalfMile)
        {
            candidates.AddRange(fbi.Where(r => InWindow(r.Date, due) && r.Run1_5MileSeconds is > 0)
                .Select(r => (r.Date, r.Run1_5MileSeconds!.Value, "FBI test")));
        }

        if (candidates.Count == 0) return null;
        return lowerIsBetter ? candidates.MinBy(c => c.Item2) : candidates.MaxBy(c => c.Item2);
    }

    /// <summary>The best race or time trial within the window, as sea-level VDOT.</summary>
    public (LocalDate On, double Vdot, string Source)? RaceVdotNear(LocalDate on)
    {
        var scored = races
            .Where(r => InWindow(r.Date, on) && r.DistanceMeters is >= ShortestRace and <= LongestRace && r.Seconds > 0)
            .Select(r => (r.Date,
                Vdot.FromRace(r.DistanceMeters, Altitude.ToSeaLevel(r.Seconds, r.AltitudeMeters ?? homeAltitudeMeters) / 60),
                r.Name))
            .ToArray();
        return scored.Length == 0 ? null : scored.MaxBy(s => s.Item2);
    }
}
