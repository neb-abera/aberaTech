using System.Net;
using System.Net.Http.Json;
using aberaTech.Fitness.Api;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using aberaTech.Server.Tests.Support;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Npgsql;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// A filed prediction is what the models said before they knew. It is kept
/// as said, and scored only by a test he ran and named near its date.
/// </summary>
public sealed class PredictionFilingTests
{
    private static readonly LocalDate Due = new(2028, 12, 31);

    private static FiledRow Row(
        string metric = SelectionReadiness.Metrics.RunTwoMile,
        double? predicted = 660, double? low = 630, double? high = 700, double? goal = 574,
        double? probability = 0.2, bool lowerIsBetter = true) =>
        new(metric, "secondary", 12, "2 mile run", metric, "s", lowerIsBetter, goal, "2028-12-31",
            predicted, low, high, probability, null, OutlookMethod.Trajectory, "", null, "2026-12-22", null);

    private static FiledCheckpoint Point(string on = "2027-06-14") =>
        new(on, "The week reaches 72 km", 52.2, 49.2, 54.3, 716, 691, 754, 160);

    private static ScoringEvidence Evidence(
        IReadOnlyList<RaceResult>? races = null,
        IReadOnlyList<AftResult>? aft = null,
        Dictionary<string, List<DatedValue>>? histories = null) =>
        new(races ?? [], aft ?? [], [], histories ?? [], 0);

    private static RaceResult Race(LocalDate date, double meters, double seconds) =>
        new() { Id = Guid.NewGuid(), Date = date, Name = "time trial", DistanceMeters = meters, Seconds = seconds };

    [Fact]
    public void A_value_waits_before_its_date_then_for_14_days_then_goes_unscored()
    {
        Assert.Equal("pending", PredictionFilings.StatusWithout(Due, Due.PlusDays(-1)));
        Assert.Equal("awaiting", PredictionFilings.StatusWithout(Due, Due));
        Assert.Equal("awaiting", PredictionFilings.StatusWithout(Due, Due.PlusDays(14)));
        Assert.Equal("unscored", PredictionFilings.StatusWithout(Due, Due.PlusDays(15)));
    }

    [Fact]
    public void A_race_at_the_goal_distance_within_14_days_scores_the_goal()
    {
        var race = Race(Due.PlusDays(-10), 2 * Vdot.MileMeters, 650);
        var result = PredictionFilings.Score(Row(), Evidence(races: [race]), Due.PlusDays(20));

        Assert.Equal("scored", result.Status);
        Assert.Equal(650, result.Actual);
        Assert.Equal(-10, result.Error);
        Assert.True(result.Inside);
        Assert.False(result.Met);
    }

    [Fact]
    public void A_race_outside_the_window_or_at_another_distance_scores_nothing()
    {
        var early = Race(Due.PlusDays(-15), 2 * Vdot.MileMeters, 650);
        var longer = Race(Due, 5 * Vdot.MileMeters, 1800);
        var result = PredictionFilings.Score(Row(), Evidence(races: [early, longer]), Due.PlusDays(20));

        Assert.Equal("unscored", result.Status);
        Assert.Null(result.Actual);
    }

    [Fact]
    public void The_AFT_two_mile_scores_the_AFT_two_mile_row()
    {
        var aft = new AftResult { Id = Guid.NewGuid(), Date = Due, TwoMileSeconds = 560 };
        var result = PredictionFilings.Score(Row(), Evidence(aft: [aft]), Due.PlusDays(1));

        Assert.Equal("scored", result.Status);
        Assert.True(result.Met);
        Assert.False(result.Inside);
    }

    [Fact]
    public void The_best_test_in_the_window_scores_in_the_row_s_own_direction()
    {
        var deadlift = SelectionReadiness.Metrics.DeadliftTripleLb;
        var histories = new Dictionary<string, List<DatedValue>>
        {
            [deadlift] = [new DatedValue(Due.PlusDays(-3), 340), new DatedValue(Due.PlusDays(2), 355)],
        };
        var row = Row(deadlift, predicted: 361, low: 342, high: 378, goal: 350, lowerIsBetter: false);
        var result = PredictionFilings.Score(row, Evidence(histories: histories), Due.PlusDays(30));

        Assert.Equal(355, result.Actual);
        Assert.True(result.Met);
        Assert.True(result.Inside);
    }

    [Fact]
    public void A_plan_checkpoint_scores_by_the_best_race_s_VDOT_near_its_date()
    {
        var on = new LocalDate(2027, 6, 14);
        var fiveMile = Race(on.PlusDays(5), 5 * Vdot.MileMeters, 1800);
        var mile = Race(on.PlusDays(-30), Vdot.MileMeters, 300);
        var result = PredictionFilings.Score(Point(), Evidence(races: [fiveMile, mile]), on.PlusDays(30));

        var vdot = Vdot.FromRace(5 * Vdot.MileMeters, 30);
        Assert.Equal("scored", result.Status);
        Assert.Equal(vdot, result.Actual!.Value, 6);
        Assert.Equal(vdot - 52.2, result.Error!.Value, 6);
        Assert.Equal(vdot is >= 49.2 and <= 54.3, result.Inside);
    }

    [Fact]
    public void The_lifetime_run_is_primary_the_other_runs_secondary_the_rest_tertiary()
    {
        Assert.Equal("primary", PredictionFilings.TierOf(true, OutlookMethod.Trajectory));
        Assert.Equal("secondary", PredictionFilings.TierOf(false, OutlookMethod.Trajectory));
        Assert.Equal("tertiary", PredictionFilings.TierOf(false, "progression"));
    }

    [Theory]
    [InlineData("https://www.notion.so/Filed-prediction-123", true)]
    [InlineData("https://app.notion.com/p/4363731a4cfa81bf", true)]
    [InlineData("http://www.notion.so/x", false)]
    [InlineData("https://notion.example.com/x", false)]
    [InlineData("javascript:alert(1)", false)]
    public void Only_a_Notion_page_link_is_kept(string url, bool kept) =>
        Assert.Equal(kept, PredictionFilings.IsNotionUrl(url));

    [Fact]
    public async Task A_filing_cannot_be_changed_or_deleted_and_links_Notion_once()
    {
        using var app = new FitnessApp();
        var id = Guid.NewGuid();
        await app.SeedAsync(db =>
        {
            db.Filings.Add(new PredictionFiling
            {
                Id = id, FiledAt = FitnessApp.Now, FiledOn = FitnessApp.Now.InUtc().Date, Json = "{\"version\":1}",
            });
            return Task.CompletedTask;
        });

        using (var scope = app.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FitnessDbContext>();
            var filing = await db.Filings.SingleAsync(f => f.Id == id);
            filing.Json = "{}";
            await Assert.ThrowsAsync<FilingLockedException>(() => db.SaveChangesAsync());
        }

        using (var scope = app.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FitnessDbContext>();
            db.Filings.Remove(await db.Filings.SingleAsync(f => f.Id == id));
            await Assert.ThrowsAsync<FilingLockedException>(() => db.SaveChangesAsync());
        }

        using var client = app.Factory.CreateClient();
        var first = await client.PutAsJsonAsync($"/api/fitness/predictions/filings/{id}/notion",
            new FilingNotionUpdate("https://www.notion.so/Filed-prediction-1"));
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);

        var second = await client.PutAsJsonAsync($"/api/fitness/predictions/filings/{id}/notion",
            new FilingNotionUpdate("https://www.notion.so/Another"));
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);

        var refused = await client.PutAsJsonAsync($"/api/fitness/predictions/filings/{id}/notion",
            new FilingNotionUpdate("https://evil.example/x"));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);

        var listed = await client.GetAsync("/api/fitness/predictions/filings");
        Assert.True(listed.IsSuccessStatusCode, await listed.Content.ReadAsStringAsync());
        var list = await listed.Content.ReadFromJsonAsync<FilingDto[]>();
        Assert.Equal("https://www.notion.so/Filed-prediction-1", Assert.Single(list!).NotionUrl);
        Assert.Equal("{\"version\":1}", (await ReadJson(app, id)));
    }

    [Fact]
    public async Task No_route_edits_or_deletes_a_filing()
    {
        using var app = new FitnessApp();
        using var client = app.Factory.CreateClient();
        var id = Guid.NewGuid();

        var delete = await client.DeleteAsync($"/api/fitness/predictions/filings/{id}");
        var put = await client.PutAsJsonAsync($"/api/fitness/predictions/filings/{id}", new { json = "{}" });

        Assert.Contains(delete.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
        Assert.Contains(put.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
    }

    [PostgresFact]
    public void Postgres_refuses_a_change_or_a_delete_below_the_application()
    {
        using var database = new TestDatabase("filings");
        var options = new DbContextOptionsBuilder<FitnessDbContext>()
            .UseNpgsql(database.ConnectionString, npgsql => npgsql.UseNodaTime())
            .Options;
        using (var context = new FitnessDbContext(options)) context.Database.Migrate();

        var id = Guid.NewGuid();
        TestDatabase.Execute(database.ConnectionString,
            $"INSERT INTO \"Filings\" (\"Id\", \"FiledAt\", \"FiledOn\", \"Json\") VALUES ('{id}', now(), current_date, '{{}}')");

        Assert.Throws<PostgresException>(() => TestDatabase.Execute(database.ConnectionString,
            $"UPDATE \"Filings\" SET \"Json\" = '[]' WHERE \"Id\" = '{id}'"));
        Assert.Throws<PostgresException>(() => TestDatabase.Execute(database.ConnectionString,
            $"DELETE FROM \"Filings\" WHERE \"Id\" = '{id}'"));

        TestDatabase.Execute(database.ConnectionString,
            $"UPDATE \"Filings\" SET \"NotionUrl\" = 'https://www.notion.so/a' WHERE \"Id\" = '{id}'");
        Assert.Throws<PostgresException>(() => TestDatabase.Execute(database.ConnectionString,
            $"UPDATE \"Filings\" SET \"NotionUrl\" = 'https://www.notion.so/b' WHERE \"Id\" = '{id}'"));
    }

    private static async Task<string> ReadJson(FitnessApp app, Guid id)
    {
        using var scope = app.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FitnessDbContext>();
        return (await db.Filings.AsNoTracking().SingleAsync(f => f.Id == id)).Json;
    }
}

/// <summary>Filing end to end: the workbook read as production reads it, the models run once, the result kept.</summary>
public sealed class PredictionFilingEndpointTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("filing-workbook").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task Filing_keeps_every_forecast_goal_with_its_range_and_the_plan_s_checkpoints()
    {
        var path = Path.Combine(_directory, "physical fitness goals.xlsx");
        File.WriteAllBytes(path, WorkbookFixture.Build(WorkbookFixture.WithLifetime()));
        using var app = new FitnessApp(builder => builder.UseSetting("OneDrive:LocalWorkbookPath", path));
        await app.SeedAsync(FitnessSeed.AthleteAsync);
        using var client = app.Factory.CreateClient();

        var plan = new FilingPlanRequest("Daniels' 45-mile 1,500 m to 2-mile plan", 3.4, 8.0, 19, 45, "2026-12-14", "2027-05-30");
        var response = await client.PostAsJsonAsync("/api/fitness/predictions/filings", new FilePredictionRequest(plan),
            TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var filing = (await response.Content.ReadFromJsonAsync<FilingDto>(TestContext.Current.CancellationToken))!;

        var rows = filing.Filing.Rows;
        Assert.NotEmpty(rows);
        Assert.Equal("primary", rows[0].Tier);
        Assert.Equal(SelectionReadiness.Metrics.Run3200m, rows[0].Metric);
        Assert.Equal(rows.OrderBy(r => r.Tier switch { "primary" => 0, "secondary" => 1, _ => 2 }).Select(r => r.Key), rows.Select(r => r.Key));

        foreach (var row in rows.Where(r => r.Low is not null))
        {
            Assert.True(row.Low <= row.Predicted && row.Predicted <= row.High, $"{row.Label}: {row.Low} {row.Predicted} {row.High}");
            Assert.True(row.High > row.Low, row.Label);
        }

        Assert.Contains(rows, r => r.Tier == "secondary" && r.Low is not null);
        Assert.All(filing.Results, r => Assert.Equal("pending", r.Status));

        var checkpoints = filing.Filing.Plan!.Checkpoints;
        Assert.Equal(["2026-12-14", "2027-05-30"], checkpoints.Take(2).Select(c => c.On));
        // The plan's path runs on to the lifetime goal's date.
        Assert.Equal(rows[0].DueOn, checkpoints[^1].On);
        Assert.All(checkpoints, c => Assert.True(c.Fast3200 <= c.Seconds3200 && c.Seconds3200 <= c.Slow3200));

        var listed = await client.GetFromJsonAsync<FilingDto[]>("/api/fitness/predictions/filings", TestContext.Current.CancellationToken);
        Assert.Equal(filing.Id, Assert.Single(listed!).Id);
        Assert.Equal(JsonSerializer.Serialize(filing.Filing), JsonSerializer.Serialize(listed![0].Filing));
    }

    [Fact]
    public async Task A_filing_records_every_factor_and_the_week_it_assumed()
    {
        // Neb, 2026-12-23: file it so the model factors are included, and
        // say which weekly running hours it used.
        var path = Path.Combine(_directory, "physical fitness goals.xlsx");
        File.WriteAllBytes(path, WorkbookFixture.Build(WorkbookFixture.WithLifetime()));
        using var app = new FitnessApp(builder => builder.UseSetting("OneDrive:LocalWorkbookPath", path));
        await app.SeedAsync(FitnessSeed.AthleteAsync);
        using var client = app.Factory.CreateClient();

        var plan = new FilingPlanRequest("Daniels' 45-mile 1,500 m to 2-mile plan", 3.4, 8.1, 19, 45, "2026-12-14", "2027-05-30");
        var response = await client.PostAsJsonAsync("/api/fitness/predictions/filings", new FilePredictionRequest(plan, 8.1),
            TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var document = (await response.Content.ReadFromJsonAsync<FilingDto>(TestContext.Current.CancellationToken))!.Filing;

        Assert.Equal(2, document.Version);
        Assert.Equal(ModelFactors.All.Select(f => f.Id), document.Factors!.Select(f => f.Id));
        Assert.Contains(document.Factors!, f => f.Id == ModelFactors.RaceWeight && f.On);
        Assert.Contains(document.Factors!, f => f.Id == ModelFactors.CrossTraining && f.On);
        Assert.Equal(8.1, document.WeeklyHours, precision: 6);
        Assert.Equal(8.1, document.Week!.RunningHours, precision: 6);
        Assert.Contains("Daniels", document.Week.Basis);
        Assert.True(document.Week.LoggedRunningHours > 0);
        // He is on the plan while his week rises. No stage calls it a build before the plan.
        Assert.Equal("The week reaches 72 km", document.Plan!.Checkpoints[0].Stage);
        // The week rises from the running the log shows, without the cardio's credit.
        Assert.Equal(Math.Round(document.Week.LoggedRunningHours, 1), document.Plan.StartHours, precision: 6);
    }

    [Fact]
    public async Task The_plan_s_climb_carries_the_lifting_the_goals_carry()
    {
        // 2026-12-23: the plan's checkpoints counted running alone while the
        // goal rows beside them counted the log's lifting too.
        using var app = new FitnessApp();
        await app.SeedAsync(FitnessSeed.AthleteAsync);
        using var scope = app.Factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<FitnessDbContext>();
        var cache = scope.ServiceProvider.GetRequiredService<PosteriorCache>();
        var ct = TestContext.Current.CancellationToken;

        Task<PredictionDto> At(TrainingDose? alongside) => FitnessReports.PredictionsAsync(
            database, new TrainingDose(EasyHours: 8.1), 1.0, null, [Vdot.Meters3200], [12], 2026, cache, ct,
            startHours: 3.1, rampPerWeek: 0.04, splitTotal: true, alongside: alongside);

        var running = await At(null);
        var lifting = await At(new TrainingDose(StrengthHours: 2.3));
        Assert.True(lifting.Checkpoints[0].Vdot > running.Checkpoints[0].Vdot + 0.1,
            $"{lifting.Checkpoints[0].Vdot} vs {running.Checkpoints[0].Vdot}");
        // Only the running ramps. Lifting from the first week does not
        // shorten the build.
        Assert.True(running.RampMonths > 3, running.RampMonths.ToString());
        Assert.Equal(running.RampMonths, lifting.RampMonths, precision: 6);
    }

    [Fact]
    public async Task A_running_week_past_40_hours_is_refused()
    {
        using var app = new FitnessApp();
        using var client = app.Factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/fitness/predictions/filings", new FilePredictionRequest(null, 41),
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_plan_that_ends_before_its_build_is_refused()
    {
        using var app = new FitnessApp();
        using var client = app.Factory.CreateClient();
        var plan = new FilingPlanRequest("Daniels", 3.4, 8, 19, 45, "2027-06-14", "2027-01-01");
        var response = await client.PostAsJsonAsync("/api/fitness/predictions/filings", new FilePredictionRequest(plan),
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
