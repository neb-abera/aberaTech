using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// The Goals tab's data, end to end: the workbook read from a file the way
/// production reads it from OneDrive, scored against the log.
/// </summary>
public sealed class GoalEndpointTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("goals-workbook").FullName;

    private string WorkbookPath => Path.Combine(_directory, "physical fitness goals.xlsx");

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private FitnessApp App(bool withWorkbook = true)
    {
        if (withWorkbook) File.WriteAllBytes(WorkbookPath, WorkbookFixture.Build());
        return new FitnessApp(builder => builder.UseSetting("OneDrive:LocalWorkbookPath", WorkbookPath));
    }

    private static async Task SeedAsync(FitnessApp app)
    {
        await app.SeedAsync(FitnessSeed.AthleteAsync);
        await app.SeedAsync(database =>
        {
            database.AftResults.Add(new AftResult
            {
                Id = Guid.NewGuid(),
                Date = new LocalDate(2026, 4, 3),
                DeadliftKg = 300 / BodyMass.PoundsPerKg,
                HandReleasePushUps = 44,
                SprintDragCarrySeconds = 104,
                PlankSeconds = 120,
                TwoMileSeconds = 16 * 60 + 49
            });

            // A lift the workbook does not track: it must not surface.
            var session = new Activity
            {
                Id = Guid.NewGuid(),
                Source = "hevy",
                Sport = "strength",
                Name = "Arms",
                StartedAt = FitnessApp.Now - Duration.FromDays(3),
                DurationSeconds = 1800
            };
            database.Activities.Add(session);
            database.StrengthSets.Add(new StrengthSet { Id = Guid.NewGuid(), ActivityId = session.Id, Exercise = "Concentration Curl", SetIndex = 0, WeightKg = 9, Reps = 10 });
            return Task.CompletedTask;
        });
    }

    private static async Task<JsonElement> GoalsAsync(FitnessApp app)
    {
        var client = app.Factory.CreateClient();
        var response = await client.GetAsync("/api/fitness/goals", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// scripts/up-live.sh reads the owner's workbook from production with the
    /// digest key, so a preview off his own machines shows his real goals.
    /// The bytes come back as stored, and nothing without the key gets them.
    /// </summary>
    [Fact]
    public async Task The_workbook_is_served_as_stored_to_the_digest_key_alone()
    {
        const string key = "0123456789abcdef0123456789abcdef-test";
        File.WriteAllBytes(WorkbookPath, WorkbookFixture.Build());
        using var app = new FitnessApp(builder => builder
            .UseSetting("OneDrive:LocalWorkbookPath", WorkbookPath)
            .UseSetting("Fitness:DigestKey", key));
        var client = app.Factory.CreateClient();
        var cancellationToken = TestContext.Current.CancellationToken;

        var anonymous = await client.GetAsync("/api/fitness/goals/workbook.xlsx", cancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        using var wrong = new HttpRequestMessage(HttpMethod.Get, "/api/fitness/goals/workbook.xlsx");
        wrong.Headers.Authorization = new("Bearer", key + "x");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(wrong, cancellationToken)).StatusCode);

        using var keyed = new HttpRequestMessage(HttpMethod.Get, "/api/fitness/goals/workbook.xlsx");
        keyed.Headers.Authorization = new("Bearer", key);
        var response = await client.SendAsync(keyed, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal(await File.ReadAllBytesAsync(WorkbookPath, cancellationToken), await response.Content.ReadAsByteArrayAsync(cancellationToken));
    }

    /// <summary>Without a digest key the route is not there at all.</summary>
    [Fact]
    public async Task The_workbook_route_needs_a_digest_key_configured()
    {
        using var app = App();
        var response = await app.Factory.CreateClient().GetAsync("/api/fitness/goals/workbook.xlsx", TestContext.Current.CancellationToken);
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", response.Content.Headers.ContentType?.MediaType);
    }

    [Theory]
    [InlineData(7)]
    [InlineData(13)]
    [InlineData(20)]
    [InlineData(30)]
    public async Task A_lifetime_goal_the_projection_beats_has_a_date_it_is_reached(double hours)
    {
        File.WriteAllBytes(WorkbookPath, WorkbookFixture.Build(WorkbookFixture.WithLifetime()));
        using var app = new FitnessApp(builder => builder.UseSetting("OneDrive:LocalWorkbookPath", WorkbookPath));
        await SeedAsync(app);

        var client = app.Factory.CreateClient();
        var goals = await client.GetFromJsonAsync<JsonElement>($"/api/fitness/goals?weeklyHours={hours}", TestContext.Current.CancellationToken);
        var row = goals.GetProperty("sections")[0].GetProperty("rows")[0];
        var forecast = row.GetProperty("forecast");
        var projected = forecast.GetProperty("projected").GetDouble();
        var reach = forecast.GetProperty("reachOn");
        TestContext.Current.TestOutputHelper?.WriteLine($"{hours} h: {projected} reach {reach} {forecast.GetProperty("evidence").GetString()}");

        // A central projection that beats the goal within the horizon reached
        // it on some day, and the page names that day.
        if (projected <= row.GetProperty("goal").GetDouble())
        {
            Assert.Equal(JsonValueKind.String, reach.ValueKind);
        }
    }

    [Fact]
    public async Task A_lifetime_goal_has_no_due_date_and_is_read_over_five_years()
    {
        // Neb, 2026-12-14: the 3200 m in 9:30 is his primary goal, for life.
        File.WriteAllBytes(WorkbookPath, WorkbookFixture.Build(WorkbookFixture.WithLifetime()));
        using var app = new FitnessApp(builder => builder.UseSetting("OneDrive:LocalWorkbookPath", WorkbookPath));
        await SeedAsync(app);

        var goals = await GoalsAsync(app);
        var first = goals.GetProperty("sections")[0];
        Assert.Equal("Lifetime goal", first.GetProperty("name").GetString());

        var row = first.GetProperty("rows")[0];
        Assert.Equal("run-3200m", row.GetProperty("metric").GetString());
        Assert.True(row.GetProperty("lifetime").GetBoolean());
        Assert.Equal("D", row.GetProperty("goalColumn").GetString());
        Assert.Equal(570, row.GetProperty("goal").GetDouble(), precision: 1);

        // The same trajectory, read over the years: the peak, the chance within
        // five years, and the hours that reach it in that time.
        var forecast = row.GetProperty("forecast");
        Assert.Equal(JsonValueKind.Number, forecast.GetProperty("probability").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, forecast.GetProperty("projected").ValueKind);
        var evidence = forecast.GetProperty("evidence").GetString()!;
        // 9:30 in advanced spikes is 9:44 by the tables: VDOT 65.7, not 67.5.
        Assert.StartsWith("Needs VDOT 65.7 in advanced spikes", evidence);
        Assert.Contains("the trajectory peaks at", evidence);
        Assert.Contains("within 5 years", evidence);

        // Every other row keeps its due date and its chance.
        var fiveMile = goals.GetProperty("sections")[1].GetProperty("rows")[0];
        Assert.False(fiveMile.GetProperty("lifetime").GetBoolean());
    }

    [Fact]
    public async Task Sections_follow_the_workbook_with_strength_split_out()
    {
        using var app = App();
        await SeedAsync(app);
        var goals = await GoalsAsync(app);

        Assert.Equal("file", goals.GetProperty("source").GetProperty("origin").GetString());
        Assert.Equal("2027-12-31", goals.GetProperty("dueOn").GetString());

        var names = goals.GetProperty("sections").EnumerateArray().Select(s => s.GetProperty("name").GetString()).ToArray();
        Assert.Equal(["Run calculator", "Army Fitness Test", "FBI Physical Fitness Test", "Body composition", "Strength"], names);

        var rows = goals.GetProperty("sections").EnumerateArray().Sum(s => s.GetProperty("rows").GetArrayLength());
        Assert.Equal(19, rows);
    }

    [Fact]
    public async Task The_aft_is_scored_on_its_tables_now_and_at_the_goals()
    {
        using var app = App();

        // The card alone, so today's total is the card's: 91 + 87 + 93 + 74 + 83.
        await app.SeedAsync(database =>
        {
            database.Settings.Add(new AthleteSettings { Id = 1, BirthYear = 1992, Female = false, StartVdot = 35.4, ReferenceHr = 152 });
            database.AftResults.Add(new AftResult
            {
                Id = Guid.NewGuid(),
                Date = new LocalDate(2026, 4, 3),
                DeadliftKg = 300 / BodyMass.PoundsPerKg,
                HandReleasePushUps = 44,
                SprintDragCarrySeconds = 104,
                PlankSeconds = 120,
                TwoMileSeconds = 16 * 60 + 49
            });
            return Task.CompletedTask;
        });
        var goals = await GoalsAsync(app);

        var aft = goals.GetProperty("sections").EnumerateArray().Single(s => s.GetProperty("test").GetString() == "aft");
        Assert.Equal(428, aft.GetProperty("pointsNow").GetInt32());
        Assert.Equal(500, aft.GetProperty("pointsGoal").GetInt32());
        Assert.Equal(500, aft.GetProperty("pointsMax").GetInt32());

        var labels = aft.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("label").GetString()).ToArray();
        Assert.Contains("HR pushups", labels);
        Assert.DoesNotContain("Push-ups", labels);
    }

    [Fact]
    public async Task The_fbi_push_ups_are_their_own_event_with_their_own_points()
    {
        using var app = App();
        await SeedAsync(app);
        var goals = await GoalsAsync(app);

        var fbi = goals.GetProperty("sections").EnumerateArray().Single(s => s.GetProperty("test").GetString() == "fbi");
        var rows = fbi.GetProperty("rows").EnumerateArray().ToDictionary(r => r.GetProperty("label").GetString()!);

        Assert.Equal(["Pull-ups", "300m sprint", "Push-ups", "1.5m run"], rows.Keys);
        Assert.Equal(10, rows["Push-ups"].GetProperty("pointsGoal").GetInt32());
        Assert.Equal(7, rows["Pull-ups"].GetProperty("pointsGoal").GetInt32());
        Assert.Equal(10, rows["300m sprint"].GetProperty("pointsGoal").GetInt32());
        Assert.Equal(10, rows["1.5m run"].GetProperty("pointsGoal").GetInt32());
        Assert.Equal(37, fbi.GetProperty("pointsGoal").GetInt32());
    }

    [Fact]
    public async Task Training_push_ups_never_stand_for_a_test_and_a_training_pull_up_to_standard_counts()
    {
        using var app = App();
        await SeedAsync(app);
        await app.SeedAsync(database =>
        {
            var session = new Activity
            {
                Id = Guid.NewGuid(),
                Source = "hevy",
                Sport = "strength",
                Name = "Upper",
                StartedAt = FitnessApp.Now - Duration.FromDays(1),
                DurationSeconds = 1800
            };
            database.Activities.Add(session);
            // Metronome push-ups to failure, then on the knees: training, not the test.
            database.StrengthSets.Add(new StrengthSet { Id = Guid.NewGuid(), ActivityId = session.Id, Exercise = "Push Up", SetIndex = 0, WeightKg = 0, Reps = 12 });
            database.StrengthSets.Add(new StrengthSet { Id = Guid.NewGuid(), ActivityId = session.Id, Exercise = "Pull Up", SetIndex = 1, WeightKg = 0, Reps = 13 });
            return Task.CompletedTask;
        });
        var goals = await GoalsAsync(app);

        var fbi = goals.GetProperty("sections").EnumerateArray().Single(s => s.GetProperty("test").GetString() == "fbi");
        var rows = fbi.GetProperty("rows").EnumerateArray().ToDictionary(r => r.GetProperty("label").GetString()!);

        Assert.Equal(JsonValueKind.Null, rows["Push-ups"].GetProperty("current").ValueKind);
        Assert.Equal(JsonValueKind.Null, rows["Push-ups"].GetProperty("pointsNow").ValueKind);

        var pullUps = rows["Pull-ups"].GetProperty("current");
        Assert.Equal("Measured", pullUps.GetProperty("basis").GetString());
        Assert.True(pullUps.GetProperty("value").GetDouble() >= 13);
    }

    [Fact]
    public async Task The_goals_tab_sets_the_running_hours_alone()
    {
        using var app = App();
        await SeedAsync(app);
        var client = app.Factory.CreateClient();

        var response = await client.PutAsJsonAsync("/api/fitness/settings/available-hours", new { hours = 8.5 });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var goals = await GoalsAsync(app);
        Assert.Equal(8.5, goals.GetProperty("weeklyHours").GetDouble());

        var refused = await client.PutAsJsonAsync("/api/fitness/settings/available-hours", new { hours = 41 });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task An_fbi_test_sets_the_fbi_push_ups_and_scores_the_events_run()
    {
        using var app = App();
        await SeedAsync(app);
        var client = app.Factory.CreateClient();

        var saved = await client.PostAsJsonAsync("/api/fitness/fbi",
            new { date = "2026-06-10", pullUps = (int?)null, sprint300mSeconds = 44.1, pushUps = 52, run1_5MileSeconds = (double?)null });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var result = await saved.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, result.GetProperty("eventsRun").GetInt32());
        Assert.Equal(5, result.GetProperty("pushUpPoints").GetInt32());

        var goals = await GoalsAsync(app);
        var fbi = goals.GetProperty("sections").EnumerateArray().Single(s => s.GetProperty("test").GetString() == "fbi");
        var pushUps = fbi.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("label").GetString() == "Push-ups");
        Assert.Equal(52, pushUps.GetProperty("current").GetProperty("value").GetDouble());
        Assert.Equal("Measured", pushUps.GetProperty("current").GetProperty("basis").GetString());
        Assert.Equal(5, pushUps.GetProperty("pointsNow").GetInt32());

        var empty = await client.PostAsJsonAsync("/api/fitness/fbi", new { date = "2026-06-11" });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }

    [Fact]
    public async Task A_fast_stretch_in_training_counts_toward_a_run_goal_and_a_slow_one_does_not()
    {
        using var app = App();
        await SeedAsync(app);

        // An easy run whose fastest 2 miles is slower than the reading already held.
        await app.SeedAsync(database =>
        {
            database.Activities.Add(new Activity
            {
                Id = Guid.NewGuid(),
                Source = "test",
                Sport = "run",
                Name = "Easy",
                StartedAt = FitnessApp.Now - Duration.FromDays(4),
                DurationSeconds = 3600,
                DistanceMeters = 9000,
                Best2MileSeconds = 20 * 60,
                RecordsVersion = 2
            });
            return Task.CompletedTask;
        });
        var before = await GoalsAsync(app);
        string Basis(JsonElement goals) => goals.GetProperty("sections").EnumerateArray().SelectMany(s => s.GetProperty("rows").EnumerateArray())
            .Single(r => r.GetProperty("label").GetString() == "2 mile run").GetProperty("current").GetProperty("evidence").GetString()!;
        Assert.DoesNotContain("inside a training run", Basis(before));

        // A track session with a 2-mile stretch at 12:00 beats it.
        await app.SeedAsync(database =>
        {
            database.Activities.Add(new Activity
            {
                Id = Guid.NewGuid(),
                Source = "test",
                Sport = "run",
                Name = "Track",
                StartedAt = FitnessApp.Now - Duration.FromDays(2),
                DurationSeconds = 2400,
                DistanceMeters = 8000,
                Best2MileSeconds = 12 * 60,
                RecordsVersion = 2
            });
            return Task.CompletedTask;
        });
        var after = await GoalsAsync(app);
        Assert.Contains("fastest 2 mi inside a training run", Basis(after));
    }

    [Fact]
    public async Task A_timed_race_at_a_goals_distance_is_measured_and_other_distances_stay_modeled()
    {
        // On 2026-12-03 a 5-mile time trial entered on the Log tab showed on
        // the Goals tab as "41:16 modeled", as if he had never run it.
        using var app = App();
        await SeedAsync(app);
        var client = app.Factory.CreateClient();
        var date = FitnessApp.Now.InUtc().Date.PlusDays(-1).ToString("yyyy-MM-dd", null);

        var saved = await client.PostAsJsonAsync("/api/fitness/races",
            new { date, name = "5 miler timed race", distanceMeters = 5 * 1609.344, seconds = 2476.0 },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);

        var goals = await GoalsAsync(app);
        JsonElement Current(string label) => goals.GetProperty("sections").EnumerateArray()
            .SelectMany(s => s.GetProperty("rows").EnumerateArray())
            .First(r => r.GetProperty("label").GetString() == label).GetProperty("current");

        var fiveMile = Current("5 mile run");
        Assert.Equal("Measured", fiveMile.GetProperty("basis").GetString());
        Assert.Equal(2476, fiveMile.GetProperty("value").GetDouble(), precision: 6);
        Assert.Contains("5 miler timed race", fiveMile.GetProperty("evidence").GetString());
        Assert.Equal(date, fiveMile.GetProperty("on").GetString());

        Assert.Equal("Modeled", Current("10 mile run").GetProperty("basis").GetString());
    }

    [Fact]
    public async Task Each_event_shows_every_published_standard_with_its_source_and_level()
    {
        using var app = App();
        await SeedAsync(app);
        var goals = await GoalsAsync(app);

        var rows = goals.GetProperty("sections").EnumerateArray()
            .SelectMany(s => s.GetProperty("rows").EnumerateArray())
            .ToDictionary(r => r.GetProperty("label").GetString()!);

        // The pull-up goal is Evoke's 15; the FBI's 10-point row is 20 for men.
        var pullUps = Assert.Single(rows["Pull-ups"].GetProperty("standards").EnumerateArray());
        Assert.Equal("FBI", pullUps.GetProperty("source").GetString());
        Assert.Equal("max (10 pts)", pullUps.GetProperty("level").GetString());
        Assert.Equal(20, pullUps.GetProperty("value").GetDouble());

        // Evoke's coaches' standards, and only theirs: the 15 pull-ups were a forum poster's.
        Assert.DoesNotContain(rows["Pull-ups"].GetProperty("standards").EnumerateArray(), x => x.GetProperty("source").GetString() == "Evoke");
        var deadlift = rows["Max 3 rep deadlift"].GetProperty("standards").EnumerateArray().ToList();
        Assert.Contains(deadlift, x => x.GetProperty("source").GetString() == "Evoke" && x.GetProperty("value").GetDouble() == 350);
        Assert.Contains(deadlift, x => x.GetProperty("source").GetString() == "AFT");

        // An AFT event carries the Army's 100-point standard for the due-date age band.
        var pushUps = Assert.Single(rows["HR pushups"].GetProperty("standards").EnumerateArray());
        Assert.Equal("AFT", pushUps.GetProperty("source").GetString());
    }

    [Fact]
    public async Task A_lift_the_workbook_does_not_name_appears_nowhere()
    {
        using var app = App();
        await SeedAsync(app);
        var goals = await GoalsAsync(app);

        Assert.DoesNotContain("Curl", goals.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Every_mapped_row_carries_a_forecast_for_the_due_date()
    {
        using var app = App();
        await SeedAsync(app);
        var goals = await GoalsAsync(app);

        var rows = goals.GetProperty("sections").EnumerateArray().SelectMany(s => s.GetProperty("rows").EnumerateArray()).ToArray();
        Assert.All(rows, r => Assert.NotEqual(JsonValueKind.Null, r.GetProperty("forecast").ValueKind));

        var twoMile = rows.Single(r => r.GetProperty("label").GetString() == "2 mile run");
        Assert.Equal("trajectory", twoMile.GetProperty("forecast").GetProperty("method").GetString());
        Assert.Equal(735, twoMile.GetProperty("goal").GetDouble(), precision: 1);
    }

    [Fact]
    public async Task A_missing_workbook_says_why_and_shows_no_invented_goals()
    {
        using var app = App(withWorkbook: false);
        await SeedAsync(app);
        var goals = await GoalsAsync(app);

        Assert.False(string.IsNullOrWhiteSpace(goals.GetProperty("source").GetProperty("error").GetString()));
        Assert.Equal(0, goals.GetProperty("sections").GetArrayLength());
    }

    [Fact]
    public async Task Out_of_range_weeks_are_refused()
    {
        using var app = App();
        await SeedAsync(app);
        var response = await app.Factory.CreateClient().GetAsync("/api/fitness/goals?weeklyHours=99", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static IEnumerable<JsonElement> Forecasts(JsonElement goals) =>
        goals.GetProperty("sections").EnumerateArray()
            .SelectMany(s => s.GetProperty("rows").EnumerateArray())
            .Select(r => r.GetProperty("forecast"))
            .Where(f => f.ValueKind == JsonValueKind.Object);

    [Fact]
    public async Task The_goals_say_when_they_were_modeled_and_from_which_workouts()
    {
        using var app = App();
        await SeedAsync(app);
        var goals = await GoalsAsync(app);

        Assert.Equal(FitnessApp.Now.ToString("uuuu-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
            goals.GetProperty("modeledAt").GetString());

        // The seed logs a run a day back; the Hevy session is three days back.
        var through = LocalDatePattern(goals.GetProperty("workoutsThrough").GetString()!);
        Assert.InRange(through, (FitnessApp.Now - Duration.FromDays(3)).InUtc().Date, FitnessApp.Now.InUtc().Date);

        var trajectory = Forecasts(goals).First(f => f.GetProperty("method").GetString() == "trajectory");
        // A running forecast reads the runs, so its data end at the last run.
        Assert.InRange(LocalDatePattern(trajectory.GetProperty("dataThrough").GetString()!),
            (FitnessApp.Now - Duration.FromDays(3)).InUtc().Date, through);
    }

    [Fact]
    public async Task A_stale_anchor_marks_every_running_forecast_as_needing_a_time_trial()
    {
        using var app = App();
        await SeedAsync(app);
        await app.SeedAsync(async database =>
        {
            var row = await database.Settings.SingleAsync(TestContext.Current.CancellationToken);
            row.VdotMeasuredOn = FitnessApp.Now.InUtc().Date.PlusDays(-(Highlights.AnchorStaleAfterDays + 30));
        });
        var goals = await GoalsAsync(app);

        var running = Forecasts(goals).Where(f => f.GetProperty("method").GetString() == "trajectory").ToArray();
        Assert.NotEmpty(running);
        Assert.All(running, f => Assert.Contains(
            $"a new race or time trial, because the anchor of {FitnessApp.Now.InUtc().Date.PlusDays(-(Highlights.AnchorStaleAfterDays + 30)):yyyy-MM-dd} is {Highlights.AnchorStaleAfterDays + 30} days old",
            f.GetProperty("needsData").GetString()));
    }

    [Fact]
    public async Task A_fresh_anchor_asks_no_time_trial_and_a_goal_with_no_history_asks_for_readings()
    {
        using var app = App();
        await SeedAsync(app);
        var goals = await GoalsAsync(app);

        var running = Forecasts(goals).Where(f => f.GetProperty("method").GetString() == "trajectory").ToArray();
        // A fresh anchor needs no new one. The seed has no race, so the
        // evidence of how he responds to training still asks for one.
        Assert.All(running, f => Assert.DoesNotContain("a new race or time trial", f.GetProperty("needsData").GetString() ?? ""));

        var bare = Forecasts(goals).Where(f => f.GetProperty("method").GetString() == "none").ToArray();
        Assert.NotEmpty(bare);
        Assert.All(bare, f => Assert.Contains(f.GetProperty("needsData").GetString(), new[]
        {
            "a model for this event; none is built yet",
            "a weight plan on the bodyweight goal page: its start date and pounds a week",
        }));
    }

    [Fact]
    public async Task Every_number_names_its_source_and_a_modeled_one_its_model()
    {
        using var app = App();
        await SeedAsync(app);
        var goals = await GoalsAsync(app);

        var rows = goals.GetProperty("sections").EnumerateArray()
            .SelectMany(s => s.GetProperty("rows").EnumerateArray())
            .ToArray();
        var standings = rows.Select(r => r.GetProperty("current"))
            .Where(c => c.ValueKind == JsonValueKind.Object)
            .ToArray();

        Assert.NotEmpty(standings);
        Assert.All(standings, c => Assert.False(string.IsNullOrWhiteSpace(c.GetProperty("source").GetString())));
        Assert.All(standings.Where(c => c.GetProperty("basis").GetString() == "Modeled"),
            c => Assert.False(string.IsNullOrWhiteSpace(c.GetProperty("model").GetString())));
        Assert.All(standings.Where(c => c.GetProperty("basis").GetString() == "Measured"),
            c => Assert.Equal(JsonValueKind.Null, c.GetProperty("model").ValueKind));

        var aftPushUps = rows.Single(r => r.GetProperty("label").GetString() == "HR pushups").GetProperty("current");
        Assert.Equal("an AFT entered on the Data tab", aftPushUps.GetProperty("source").GetString());

        var trajectory = Forecasts(goals).First(f => f.GetProperty("method").GetString() == "trajectory");
        Assert.StartsWith("Banister impulse-response training model (Banister 1975, Busso 2003)", trajectory.GetProperty("model").GetString());
        Assert.StartsWith("runs from ", trajectory.GetProperty("sources").GetString());
        Assert.Contains("the VDOT typed into your profile on ", trajectory.GetProperty("sources").GetString());
        Assert.True(LocalDatePattern(trajectory.GetProperty("dataFrom").GetString()!) <= LocalDatePattern(trajectory.GetProperty("dataThrough").GetString()!));

        // No forecast is a straight line through past readings.
        Assert.DoesNotContain(Forecasts(goals), f => f.GetProperty("method").GetString() == "trend");
        Assert.DoesNotContain(Forecasts(goals), f => (f.GetProperty("model").GetString() ?? "").Contains("straight line"));
    }

    private static LocalDate LocalDatePattern(string text) =>
        NodaTime.Text.LocalDatePattern.Iso.Parse(text).Value;

    private static JsonElement GoalRow(JsonElement goals, int row) =>
        goals.GetProperty("sections").EnumerateArray()
            .SelectMany(s => s.GetProperty("rows").EnumerateArray())
            .Single(r => r.GetProperty("row").GetInt32() == row);

    [Fact]
    public async Task A_goal_set_on_the_page_is_saved_into_the_workbook()
    {
        using var app = App();
        await SeedAsync(app);
        var client = app.Factory.CreateClient();

        var response = await client.PutAsJsonAsync("/api/fitness/goals/workbook/8", new { value = 70 }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(70, GoalRow(await GoalsAsync(app), 8).GetProperty("goal").GetDouble());
        using var file = File.OpenRead(WorkbookPath);
        Assert.Equal(70, aberaTech.Fitness.Workbook.GoalWorkbook.Parse(file).Rows.Single(r => r.Row == 8).Goal.Number);
    }

    [Fact]
    public async Task A_save_goes_to_the_copy_and_leaves_a_read_only_workbook_alone()
    {
        // With a copy path, as under make up, a save lands in the copy and
        // the page reads the copy from then on. The fixture stays as committed.
        File.WriteAllBytes(WorkbookPath, WorkbookFixture.Build());
        var before = File.ReadAllBytes(WorkbookPath);
        var copy = Path.Combine(_directory, "scratch", "goals.xlsx");
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        using var app = new FitnessApp(builder => builder
            .UseSetting("OneDrive:LocalWorkbookPath", WorkbookPath)
            .UseSetting("OneDrive:LocalWorkbookCopyPath", copy));
        await SeedAsync(app);
        var client = app.Factory.CreateClient();
        Assert.True((await GoalsAsync(app)).GetProperty("source").GetProperty("canWrite").GetBoolean());

        var response = await client.PutAsJsonAsync("/api/fitness/goals/workbook/8", new { value = 70 }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(before, File.ReadAllBytes(WorkbookPath));
        using (var file = File.OpenRead(copy))
        {
            Assert.Equal(70, aberaTech.Fitness.Workbook.GoalWorkbook.Parse(file).Rows.Single(r => r.Row == 8).Goal.Number);
        }

        var goals = await GoalsAsync(app);
        Assert.Equal(70, GoalRow(goals, 8).GetProperty("goal").GetDouble());
        Assert.Equal(copy, goals.GetProperty("source").GetProperty("path").GetString());
    }

    [Fact]
    public async Task A_copy_with_no_folder_is_not_offered_for_edit()
    {
        // A workbook the server cannot write is read, offered for no save,
        // and a save that comes anyway gets a plain sentence. A missing
        // folder refuses root too, so this never skips: the CI stage runs as
        // root and tolerates no skipped test.
        File.WriteAllBytes(WorkbookPath, WorkbookFixture.Build());
        var copy = Path.Combine(_directory, "missing", "goals.xlsx");
        using var app = new FitnessApp(builder => builder
            .UseSetting("OneDrive:LocalWorkbookPath", WorkbookPath)
            .UseSetting("OneDrive:LocalWorkbookCopyPath", copy));
        await SeedAsync(app);
        Assert.False((await GoalsAsync(app)).GetProperty("source").GetProperty("canWrite").GetBoolean());

        var response = await app.Factory.CreateClient().PutAsJsonAsync("/api/fitness/goals/workbook/8", new { value = 70 }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        var error = body.GetProperty("error").GetString();
        Assert.Equal("The goals file on this server cannot be written, so the goal was not saved.", error);
        Assert.DoesNotContain(".xlsx", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_time_goal_is_sent_in_seconds_and_stored_as_a_time()
    {
        using var app = App();
        await SeedAsync(app);
        var client = app.Factory.CreateClient();

        var response = await client.PutAsJsonAsync("/api/fitness/goals/workbook/3", new { value = 33 * 60 }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(1980, GoalRow(await GoalsAsync(app), 3).GetProperty("goal").GetDouble(), 1);
    }

    [Fact]
    public async Task A_time_goal_the_sheet_writes_as_TIME_keeps_its_formula()
    {
        // His sheet writes most run goals as =TIME(h,m,s). A save from the
        // page keeps that form, so the sheet reads the same afterward.
        using var app = App();
        await SeedAsync(app);
        var column = GoalRow(await GoalsAsync(app), 3).GetProperty("goalColumn").GetString()!;
        SetFormula(WorkbookPath, $"{column}3", "TIME(0,34,0)", 34.0 / 1440);
        var client = app.Factory.CreateClient();

        var response = await client.PutAsJsonAsync("/api/fitness/goals/workbook/3", new { value = 32 * 60 + 30 }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var file = File.OpenRead(WorkbookPath);
        var cell = aberaTech.Fitness.Workbook.GoalWorkbook.Parse(file).Rows.Single(r => r.Row == 3);
        var saved = column == "D" ? cell.Ideal : cell.Goal;
        Assert.Equal("TIME(0,32,30)", saved.Formula);
        Assert.Equal(1950, saved.Number!.Value * 86400, 3);
    }

    private static void SetFormula(string path, string reference, string formula, double cached)
    {
        using var document = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(path, true);
        var part = document.WorkbookPart!.WorksheetParts.First();
        var cell = part.Worksheet!.Descendants<DocumentFormat.OpenXml.Spreadsheet.Cell>().Single(c => c.CellReference == reference);
        cell.DataType = null;
        cell.CellFormula = new DocumentFormat.OpenXml.Spreadsheet.CellFormula(formula);
        cell.CellValue = new DocumentFormat.OpenXml.Spreadsheet.CellValue(cached);
        part.Worksheet!.Save();
    }

    [Fact]
    public async Task Saving_the_body_fat_goal_drops_the_copy_stored_on_the_page()
    {
        using var app = App();
        await SeedAsync(app);
        await app.SeedAsync(database =>
        {
            database.Goals.Add(new Goal { Id = Guid.NewGuid(), Metric = SelectionReadiness.Metrics.BodyFat, TargetValue = 12, TargetDate = new LocalDate(2027, 12, 31) });
            return Task.CompletedTask;
        });
        var client = app.Factory.CreateClient();

        var response = await client.PutAsJsonAsync("/api/fitness/goals/workbook/17", new { value = 11 }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var row = GoalRow(await GoalsAsync(app), 17);
        Assert.Equal(11, row.GetProperty("goal").GetDouble());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("goalBasisLabel").ValueKind);
    }

    [Fact]
    public async Task Saving_the_bodyweight_goal_moves_the_weight_plan_goal_too()
    {
        using var app = App();
        await SeedAsync(app);
        var client = app.Factory.CreateClient();

        var response = await client.PutAsJsonAsync("/api/fitness/goals/workbook/16", new { value = 160 }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        double? kg = null;
        await app.SeedAsync(async database => kg = (await database.Settings.SingleAsync(s => s.Id == 1)).GoalWeightKg);
        Assert.Equal(160, kg!.Value * BodyMass.PoundsPerKg, 3);
        Assert.Equal(160, GoalRow(await GoalsAsync(app), 16).GetProperty("goal").GetDouble(), 1);
    }

    [Fact]
    public async Task An_impossible_goal_is_refused_and_says_why()
    {
        using var app = App();
        await SeedAsync(app);
        var client = app.Factory.CreateClient();

        var response = await client.PutAsJsonAsync("/api/fitness/goals/workbook/17", new { value = 1 }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Contains("between 3 and 50", body.GetProperty("error").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_row_the_sheet_does_not_hold_is_not_found()
    {
        using var app = App();
        await SeedAsync(app);
        var client = app.Factory.CreateClient();

        var response = await client.PutAsJsonAsync("/api/fitness/goals/workbook/2", new { value = 10 }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}

/// <summary>
/// Microsoft's redirect back to the callback carries no owner cookie: the
/// cookie is SameSite=Strict and the navigation is cross-site. On 2026-11-03
/// the callback answered 401 there, and iPhone Safari offered the empty body
/// as a download.
/// </summary>
public sealed class OneDriveCallbackTests
{
    private static FitnessApp OwnerOnlyApp() => new(builder =>
    {
        builder.UseSetting("Fitness:DevelopmentOwner", "false");
        builder.UseSetting("Fitness:AllowedEmails:0", "owner@example.com");
        builder.UseSetting("Admin:GoogleClientId", "test-client");
        builder.UseSetting("Admin:GoogleClientSecret", "test-secret");
        builder.UseSetting("Admin:AllowedEmails:0", "owner@example.com");
        builder.UseSetting("OneDrive:ClientId", "client");
        builder.UseSetting("OneDrive:ClientSecret", "secret");
    });

    private static HttpClient NoRedirects(FitnessApp app) =>
        app.Factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task The_connect_route_stays_the_owners()
    {
        using var app = OwnerOnlyApp();
        var response = await NoRedirects(app).GetAsync(new Uri("/api/fitness/onedrive/connect", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/fitness/onedrive/callback?code=abc&state=forged")]
    [InlineData("/api/fitness/onedrive/callback?error=access_denied")]
    public async Task Without_the_owner_cookie_the_callback_answers_with_a_redirect_to_the_page(string path)
    {
        using var app = OwnerOnlyApp();
        var response = await NoRedirects(app).GetAsync(new Uri(path, UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/fitness?onedrive=refused", response.Headers.Location?.OriginalString);
    }

}
