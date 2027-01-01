using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using aberaTech.Fitness.Sync;
using aberaTech.Server.Tests.Admin;
using aberaTech.Server.Tests.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// Lose It's weight plan, read by the box from Lose It's export (Neb, 16 Dec
/// 2026), at most once a day, at least once a week. Since 29 Dec 2026 the
/// daily totals come with it, for the calories check.
/// </summary>
public sealed class LoseItPlanTests
{
    private const string Token = "box-token-for-lose-it";

    // An export, cut to the rows that matter.
    private const string Profile = """
        Name,Value
        Birthday,06/15/1990
        Gender,Male
        Start Weight,181.0
        Current Weight,176.0
        Goal Weight,158.0
        Current EER,2150.4471928305314
        Start Date,11/02/2026
        """;

    private const string Days = """
        Date,Food cals,Exercise cals,Budget cals,EER
        01/16/2017,0.0,0.0,1600.25,2350.25
        11/17/2026,2480.0,1150.0,1790.5,2540.5
        12/15/2026,2110.0,560.0,1800.4,2550.4
        12/16/2026,520.0,0.0,1780.0,2150.4
        12/17/2026,0.0,0.0,1780.0,2150.4
        """;

    private static readonly LocalDate Today = new(2026, 12, 16);

    [Fact]
    public void The_plan_is_the_start_the_goal_and_the_newest_whole_step()
    {
        var (plan, problem) = LoseItPlanImport.Read(new LoseItExport(Profile, Days), Today);

        Assert.Null(problem);
        Assert.Equal(new LocalDate(2026, 11, 2), plan!.StartedOn);
        Assert.Equal(158.0, plan.GoalLb);
        // 2550.4 - 1800.4 = 750 kcal, three half-pound steps.
        Assert.Equal(1.5, plan.LbPerWeek);
        Assert.Equal(new LocalDate(2026, 12, 15), plan.RateOn);
        // 16 Dec: 2150.4 - 1780 = 370 kcal, no step. The budget is held at
        // the measured resting rate, which is reported and sets nothing.
        Assert.Equal((new LocalDate(2026, 12, 16), 1780.0), plan.Held);
        Assert.Contains("0.68 kg a week to 71.7 kg", LoseItPlanImport.Describe(plan));
        Assert.Contains("held above the plan's step", LoseItPlanImport.Describe(plan));
    }

    [Theory]
    [InlineData(750.0, 3)]
    [InlineData(250.4, 1)]
    [InlineData(370.4, null)]
    [InlineData(0.0, null)]
    public void A_step_is_a_whole_250_kcal(double gap, int? steps) =>
        Assert.Equal(steps, LoseItPlanImport.Step(gap));

    [Fact]
    public void An_export_without_a_start_or_a_goal_is_a_problem_not_a_plan()
    {
        Assert.NotNull(LoseItPlanImport.Read(new LoseItExport(null, Days), Today).Problem);
        Assert.NotNull(LoseItPlanImport.Read(new LoseItExport("Name,Value\nGoal Weight,158", Days), Today).Problem);
        Assert.NotNull(LoseItPlanImport.Read(new LoseItExport("Name,Value\nStart Date,11/02/2026", Days), Today).Problem);
    }

    [Fact]
    public void The_box_is_asked_at_most_once_a_day_and_started_after_six_days()
    {
        var now = Instant.FromUtc(2026, 12, 16, 12, 0);
        Assert.True(LoseItPlanImport.Due(null, now));

        var readToday = new SyncState { Source = "loseit", LastRunAt = now - Duration.FromHours(2), LastSuccessAt = now - Duration.FromHours(2) };
        Assert.False(LoseItPlanImport.Due(readToday, now));

        var readYesterday = new SyncState { Source = "loseit", LastRunAt = now - Duration.FromHours(25), LastSuccessAt = now - Duration.FromHours(25) };
        Assert.True(LoseItPlanImport.Due(readYesterday, now));

        // Asked an hour ago and no answer yet: not again until 4 hours pass.
        var asked = new SyncState { Source = "loseit", LastRunAt = now - Duration.FromHours(1), LastSuccessAt = now - Duration.FromDays(2) };
        Assert.False(LoseItPlanImport.Due(asked, now));

        var fiveDays = new SyncState { Source = "loseit", LastSuccessAt = now - Duration.FromDays(5) };
        var sixDays = new SyncState { Source = "loseit", LastSuccessAt = now - Duration.FromDays(6) };
        Assert.False(LoseItPlanImport.BoxStartDue(fiveDays, null, now));
        Assert.True(LoseItPlanImport.BoxStartDue(sixDays, null, now));
        Assert.True(LoseItPlanImport.BoxStartDue(null, null, now));

        var startedLately = new SyncState { Source = "loseit-box-start", LastRunAt = now - Duration.FromHours(3) };
        Assert.False(LoseItPlanImport.BoxStartDue(sixDays, startedLately, now));
    }

    // The test app's clock reads 15 Jun 2026 (FitnessApp.Now).
    // The export of an account set to metric: weights in kilograms, height in
    // centimeters, and the plan as a row.
    private const string MetricProfile = """
        Name,Value
        Height,178.0
        Start Weight,82.10021897
        Current Weight,79.83225712
        Goal Weight,69.85322498
        Current EER,2150.4471928305314
        Plan,1 kg per week
        Start Date,11/02/2026
        """;

    private const string MetricDays = """
        Date,Food cals,Exercise cals,Budget cals,EER
        12/16/2026,1420.0,1310.0,1050.4,2575.26
        12/17/2026,640.0,0.0,1050.4,2150.4
        """;

    [Fact]
    public void A_metric_export_reads_kilograms_and_the_plan_row()
    {
        var (plan, problem) = LoseItPlanImport.Read(new LoseItExport(MetricProfile, MetricDays), new LocalDate(2026, 12, 17));

        Assert.Null(problem);
        Assert.Equal(154.0, plan!.GoalLb, 1);
        Assert.Equal(BodyMass.PoundsPerKg, plan.LbPerWeek!.Value, 3);
        Assert.Null(plan.RateOn);
        // 2150.4 - 1050.4 is 1,100 kcal, the plan's own deficit, so nothing is held.
        Assert.Null(plan.Held);
        Assert.Contains("on Lose It's plan", LoseItPlanImport.Describe(plan));
    }

    [Theory]
    [InlineData("1 kg per week", 1.0, true)]
    [InlineData("1.5 lb per week", 1.5, false)]
    [InlineData("0.5 lbs per week", 0.5, false)]
    [InlineData("Maintain weight", null, null)]
    public void The_plan_row_gives_the_rate_and_its_unit(string text, double? perWeek, bool? metric)
    {
        var parsed = LoseItPlanImport.ParsePlan(text);
        Assert.Equal(perWeek, parsed?.PerWeek);
        Assert.Equal(metric, parsed?.Metric);
    }

    [Fact]
    public void A_metric_export_without_a_plan_row_is_read_by_its_height()
    {
        var profile = MetricProfile.Replace("Plan,1 kg per week\n", "", StringComparison.Ordinal);
        var (plan, _) = LoseItPlanImport.Read(new LoseItExport(profile, MetricDays), new LocalDate(2026, 12, 17));
        Assert.Equal(154.0, plan!.GoalLb, 1);
    }

    private const string JuneProfile = "Name,Value\nStart Weight,181.0\nGoal Weight,158.0\nStart Date,05/01/2026\n";
    private const string JuneDays = "Date,Food cals,Exercise cals,Budget cals,EER\n06/14/2026,2000,0,1800.4,2550.4\n06/20/2026,0,0,1780,2150.4\n";

    private static FitnessApp App() => new(builder =>
    {
        foreach (var (key, value) in ProbeSurfaceLimitsTests.Configured(DatabaseMigrationsTests.Unreachable))
        {
            if (!key.StartsWith("ConnectionStrings:", StringComparison.Ordinal)) builder.UseSetting(key, value);
        }

        builder.UseSetting("DevBox:SubscriptionId", "00000000-0000-0000-0000-00000000dead");
        builder.UseSetting("DevBox:HeartbeatToken", Token);
        builder.UseSetting("DevBox:Fake", "true");
    });

    private static HttpRequestMessage Post(string path, object body, string token = Token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    [Fact]
    public async Task The_heartbeat_orders_one_read_and_the_read_sets_the_plan_once()
    {
        using var app = App();
        await app.SeedAsync(async d => await d.Database.EnsureCreatedAsync());
        using var box = app.Factory.CreateClient();

        var first = await (await box.SendAsync(Post("/api/devbox/heartbeat", new { sessions = 0 }))).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(first.GetProperty("loseIt").GetBoolean());
        Assert.True(first.GetProperty("withings").GetBoolean());

        // The next minute's heartbeat does not ask again.
        var second = await (await box.SendAsync(Post("/api/devbox/heartbeat", new { sessions = 0 }))).Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(second.GetProperty("loseIt").GetBoolean());

        using var refused = await box.SendAsync(Post("/api/devbox/loseit", new { profile = JuneProfile, dailyCalories = JuneDays }, "not-the-token"));
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);

        using var read = await box.SendAsync(Post("/api/devbox/loseit", new { profile = JuneProfile, dailyCalories = JuneDays }));
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Contains("The profile was updated", (await read.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("outcome").GetString());

        using (var scope = app.Factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<FitnessDbContext>();
            var row = await database.Settings.SingleAsync();
            Assert.Equal(new LocalDate(2026, 5, 1), row.WeightPlanStartedOn);
            Assert.Equal(1.5 / BodyMass.PoundsPerKg, row.WeightPlanKgPerWeek!.Value, precision: 9);
            Assert.Equal(158 / BodyMass.PoundsPerKg, row.GoalWeightKg!.Value, precision: 9);
            // The plan only: no weigh-in is written. Those come through Apple Health.
            Assert.Empty(await database.BodyMetrics.ToListAsync());
        }

        // The same export again changes nothing.
        using var again = await box.SendAsync(Post("/api/devbox/loseit", new { profile = JuneProfile, dailyCalories = JuneDays }));
        Assert.Contains("already held it", (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("outcome").GetString());
    }

    /// <summary>The totals of the days that are over and belong to the plan. Today is still being eaten.</summary>
    [Fact]
    public void The_daily_totals_are_the_plans_finished_days()
    {
        const string days = """
            Date,Food cals,Exercise cals,Budget cals,EER
            11/30/2026,2500.0,0.0,1500.0,2300.0
            12/01/2026,1900.5,310.0,1200.0,2300.0
            12/02/2026,0.0,0.0,1200.0,2300.0
            12/03/2026,not a number,0.0,1200.0,2300.0
            12/04/2026,NaN,0.0,1200.0,2300.0
            12/05/2026,-5,0.0,1200.0,2300.0
            12/06/2026,700.0,0.0,1200.0,2300.0
            """;

        var read = LoseItPlanImport.DaysOf(new LoseItExport(null, days), new LocalDate(2026, 12, 1), new LocalDate(2026, 12, 6));

        Assert.Equal(
            [new LoggedDay(new LocalDate(2026, 12, 1), 1900.5, 310, 1200, 2300), new LoggedDay(new LocalDate(2026, 12, 2), 0, 0, 1200, 2300)],
            read);
        Assert.Empty(LoseItPlanImport.DaysOf(new LoseItExport(null, "Date,Budget cals,EER\n12/01/2026,1200,2300"), new LocalDate(2026, 12, 1), new LocalDate(2026, 12, 6)));
        // A row cut short before its exercise.
        Assert.Empty(LoseItPlanImport.DaysOf(new LoseItExport(null, "Date,Budget cals,EER,Food cals,Exercise cals\n12/01/2026,1200,2300,1800"), new LocalDate(2026, 12, 1), new LocalDate(2026, 12, 6)));
        Assert.Empty(LoseItPlanImport.DaysOf(new LoseItExport(null, null), new LocalDate(2026, 12, 1), new LocalDate(2026, 12, 6)));
    }

    /// <summary>A later export corrects a day and adds one. A day it leaves out stays as it was read.</summary>
    [Fact]
    public async Task The_read_keeps_the_daily_totals_and_the_page_and_its_text_show_them()
    {
        const string header = "Date,Food cals,Exercise cals,Budget cals,EER\n";
        using var app = App();
        await app.SeedAsync(async d => await d.Database.EnsureCreatedAsync());
        using var box = app.Factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        using var first = await box.SendAsync(Post("/api/devbox/loseit", new
        {
            profile = JuneProfile,
            dailyCalories = header + "04/30/2026,3000,0,1700,2450\n06/11/2026,1800,600,1200,1950\n06/12/2026,900,0,1200,1950\n06/15/2026,300,0,1200,1950\n",
        }), ct);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var second = await box.SendAsync(Post("/api/devbox/loseit", new
        {
            profile = JuneProfile,
            dailyCalories = header + "06/12/2026,1800,600,1200,1950\n06/13/2026,1800,600,1200,1950\n",
        }), ct);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        using (var scope = app.Factory.Services.CreateScope())
        {
            var days = await scope.ServiceProvider.GetRequiredService<FitnessDbContext>().LoseItDays.OrderBy(d => d.Date).ToListAsync(ct);
            Assert.Equal([11, 12, 13], days.Select(d => d.Date.Day));
            Assert.All(days, d => Assert.Equal(1800, d.FoodKcal));
        }

        const string line = "1,800 kcal a day eaten, 600 burned in exercise: on the budget of 1,200";
        var summary = await box.GetFromJsonAsync<JsonElement>("/api/fitness/summary", ct);
        var calories = summary.GetProperty("calories");
        Assert.Equal(line, calories.GetProperty("reading").GetString());
        Assert.NotEmpty(calories.GetProperty("steps").EnumerateArray());
        Assert.Contains($"  Calories: {line}. Averages of 3 logged days of 7", summary.GetProperty("digest").GetProperty("text").GetString());
    }

    /// <summary>The page, its text, and the goal page all read one forecast.</summary>
    [Fact]
    public async Task The_summary_and_its_text_say_when_the_goal_weight_is_reached()
    {
        using var app = App();
        await app.SeedAsync(async database =>
        {
            await database.Database.EnsureCreatedAsync();
            database.Settings.Add(new AthleteSettings { Id = 1, WeightPlanStartedOn = new LocalDate(2026, 6, 1), WeightPlanKgPerWeek = 1, GoalWeightKg = 72 });
            foreach (var (day, kg) in new[] { (1, 80.0), (8, 79.0), (15, 78.0) })
            {
                database.BodyMetrics.Add(new BodyMetric { Date = new LocalDate(2026, 6, day), WeightKg = kg });
            }

            await database.SaveChangesAsync();
        });
        using var client = app.Factory.CreateClient();

        var summary = await client.GetFromJsonAsync<JsonElement>("/api/fitness/summary", TestContext.Current.CancellationToken);

        var weight = summary.GetProperty("weight");
        var reading = weight.GetProperty("reading").GetString()!;
        Assert.Matches(@"^Trend 78\.0 kg, 72 kg about \d+ (July|August) at 0\.\d\d kg a week$", reading);
        Assert.Equal(["2026-06-01", "2026-06-08", "2026-06-15"], weight.GetProperty("weighIns").EnumerateArray().Select(w => w.GetProperty("date").GetString()));
        Assert.Equal(72, weight.GetProperty("goalKg").GetDouble(), precision: 2);
        Assert.Equal(["Expected", "Plan", "Scale so far"], weight.GetProperty("paths").EnumerateArray().Select(p => p.GetProperty("name").GetString()));
        Assert.Equal("2026-07-27", weight.GetProperty("paths")[1].GetProperty("on").GetString());
        Assert.NotEmpty(weight.GetProperty("steps").EnumerateArray());

        var text = summary.GetProperty("digest").GetProperty("text").GetString();
        Assert.Contains($"  Weight forecast: {reading}. Two chances in three", text);
        Assert.Contains("  Goal weight by rate: Expected ", text);
        Assert.Contains("Plan 1.00 kg a week, 2026-07-27", text);
    }

    /// <summary>The check reads the newest scan and the newest resting rate, each logged on the Data tab.</summary>
    [Fact]
    public async Task A_measured_resting_rate_is_logged_read_and_removed()
    {
        using var app = App();
        await app.SeedAsync(async database =>
        {
            await database.Database.EnsureCreatedAsync();
            database.Settings.Add(new AthleteSettings { Id = 1, WeightPlanStartedOn = new LocalDate(2026, 5, 1), WeightPlanKgPerWeek = 1, GoalWeightKg = 70 });
            database.DxaScans.Add(new DxaScan { Id = Guid.NewGuid(), Date = new LocalDate(2026, 5, 1), BodyFatPercent = 25, WeightKg = 80 });
            for (var day = 8; day <= 14; day++)
            {
                database.LoseItDays.Add(new LoseItDay { Date = new LocalDate(2026, 6, day), FoodKcal = 1500, ExerciseKcal = 600, BudgetKcal = 1200, EerKcal = 2300 });
            }

            await database.SaveChangesAsync();
        });
        using var client = app.Factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/fitness/resting-rates", new { date = "2026-05-01", kcalPerDay = 1750 }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/fitness/resting-rates", new { date = "2026-06-01", kcalPerDay = 1800 }, ct)).StatusCode);
        using var twice = await client.PostAsJsonAsync("/api/fitness/resting-rates", new { date = "2026-06-01", kcalPerDay = 1900 }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
        Assert.Equal("A resting rate is already logged for that day. Remove it first to replace it.", await twice.Content.ReadAsStringAsync(ct));

        var rates = await client.GetFromJsonAsync<JsonElement>("/api/fitness/resting-rates", ct);
        Assert.Equal(["2026-06-01", "2026-05-01"], rates.EnumerateArray().Select(r => r.GetProperty("date").GetString()));

        Assert.Contains("Food less exercise is 50% of the resting rate of 1,800, measured on 2026-06-01.", await Notes());

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/fitness/resting-rates/{rates[0].GetProperty("id").GetGuid()}", ct)).StatusCode);
        Assert.Contains("Food less exercise is 51% of the resting rate of 1,750, measured on 2026-05-01.", await Notes());
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/fitness/resting-rates/{Guid.NewGuid()}", ct)).StatusCode);

        async Task<string?[]> Notes() =>
            [.. (await client.GetFromJsonAsync<JsonElement>("/api/fitness/summary", ct)).GetProperty("calories").GetProperty("notes").EnumerateArray().Select(n => n.GetString())];
    }

    /// <summary>The body composition card works its energy availability from this, so the page holds no budget of its own.</summary>
    [Fact]
    public async Task The_newest_budget_read_from_lose_it_is_served_with_its_day()
    {
        using var app = App();
        await app.SeedAsync(async database =>
        {
            await database.Database.EnsureCreatedAsync();
            database.Settings.Add(new AthleteSettings { Id = 1 });
            database.LoseItDays.Add(new LoseItDay { Date = new LocalDate(2026, 6, 9), FoodKcal = 1500, ExerciseKcal = 600, BudgetKcal = 1200, EerKcal = 2300 });
            database.LoseItDays.Add(new LoseItDay { Date = new LocalDate(2026, 6, 12), FoodKcal = 1500, ExerciseKcal = 600, BudgetKcal = 1350, EerKcal = 2300 });
            // The iPhone's day: food alone, with no budget read yet.
            database.LoseItDays.Add(new LoseItDay { Date = new LocalDate(2026, 6, 14), FoodKcal = 1500 });
            await database.SaveChangesAsync();
        });
        using var client = app.Factory.CreateClient();

        var budget = (await client.GetFromJsonAsync<JsonElement>("/api/fitness/summary", TestContext.Current.CancellationToken)).GetProperty("budget");

        Assert.Equal(1350, budget.GetProperty("kcal").GetDouble());
        Assert.Equal("2026-06-12", budget.GetProperty("on").GetString());
    }

    [Fact]
    public async Task A_profile_with_no_budget_read_serves_none()
    {
        using var app = App();
        await app.SeedAsync(async database =>
        {
            await database.Database.EnsureCreatedAsync();
            database.Settings.Add(new AthleteSettings { Id = 1 });
            database.LoseItDays.Add(new LoseItDay { Date = new LocalDate(2026, 6, 14), FoodKcal = 1500 });
            await database.SaveChangesAsync();
        });
        using var client = app.Factory.CreateClient();

        var summary = await client.GetFromJsonAsync<JsonElement>("/api/fitness/summary", TestContext.Current.CancellationToken);

        Assert.Equal(JsonValueKind.Null, summary.GetProperty("budget").ValueKind);
    }

    /// <summary>A scan logged without a weight holds no fat-free mass, so the note asks for the weight.</summary>
    [Fact]
    public async Task A_scan_without_a_weight_gives_no_fat_free_mass()
    {
        using var app = App();
        await app.SeedAsync(async database =>
        {
            await database.Database.EnsureCreatedAsync();
            database.Settings.Add(new AthleteSettings { Id = 1, WeightPlanStartedOn = new LocalDate(2026, 5, 1), WeightPlanKgPerWeek = 1, GoalWeightKg = 70 });
            database.DxaScans.Add(new DxaScan { Id = Guid.NewGuid(), Date = new LocalDate(2026, 5, 1), BodyFatPercent = 25 });
            for (var day = 8; day <= 14; day++)
            {
                database.LoseItDays.Add(new LoseItDay { Date = new LocalDate(2026, 6, day), FoodKcal = 1500, ExerciseKcal = 600, BudgetKcal = 1200, EerKcal = 2300 });
            }

            await database.SaveChangesAsync();
        });
        using var client = app.Factory.CreateClient();

        var summary = await client.GetFromJsonAsync<JsonElement>("/api/fitness/summary", TestContext.Current.CancellationToken);

        Assert.Contains(
            "Food per kg of fat-free mass needs a DXA scan with a weight, on the Data tab.",
            summary.GetProperty("calories").GetProperty("notes").EnumerateArray().Select(n => n.GetString()));
    }

    [Theory]
    [InlineData("2026-06-17", 1800, "The test date cannot be in the future.")]
    [InlineData("16 Dec", 1800, "The test date is yyyy-mm-dd.")]
    [InlineData("2026-06-14", 180, "A resting rate is 800 to 4,000 kcal a day.")]
    public async Task An_impossible_resting_rate_is_refused_with_the_reason(string date, double kcalPerDay, string reason)
    {
        using var app = App();
        await app.SeedAsync(async d => await d.Database.EnsureCreatedAsync());
        using var client = app.Factory.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/fitness/resting-rates", new { date, kcalPerDay }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(reason, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_signed_out_box_is_recorded_and_the_plan_is_left_alone()
    {
        using var app = App();
        await app.SeedAsync(async d => await d.Database.EnsureCreatedAsync());
        using var box = app.Factory.CreateClient();

        using var failed = await box.SendAsync(Post("/api/devbox/loseit", new { error = "signed-out" }));
        Assert.True(failed.StatusCode == HttpStatusCode.UnprocessableEntity, await failed.Content.ReadAsStringAsync());

        using var scope = app.Factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<FitnessDbContext>();
        var state = await database.SyncStates.SingleAsync(s => s.Source == LoseItPlanImport.SyncSource);
        Assert.Null(state.LastSuccessAt);
        Assert.Contains("signed out of Lose It", state.LastOutcome);
        Assert.Null(await database.Settings.SingleOrDefaultAsync());
    }

    [Fact]
    public async Task A_parked_box_is_started_when_the_plan_is_six_days_old_and_not_again_soon()
    {
        using var app = App();
        await app.SeedAsync(async d => await d.Database.EnsureCreatedAsync());
        await app.SeedAsync(d =>
        {
            d.SyncStates.Add(new SyncState { Source = LoseItPlanImport.SyncSource, LastSuccessAt = FitnessApp.Now - Duration.FromDays(6) });
            return Task.CompletedTask;
        });

        var vm = new aberaTech.Server.DevBox.FakeDevBoxClient(TimeProvider.System);
        var starter = new aberaTech.Server.DevBox.BoxReadStarter(
            app.Factory.Services.GetRequiredService<IServiceScopeFactory>(), vm, new FitnessApp.FixedClock(FitnessApp.Now),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<aberaTech.Server.DevBox.BoxReadStarter>.Instance);

        Assert.True(await starter.RunOnceAsync(CancellationToken.None));
        Assert.Equal("starting", await vm.GetPowerStateAsync(CancellationToken.None));

        // Started once: the next hour's check does not start it again.
        vm.Park();
        Assert.False(await starter.RunOnceAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_box_read_within_six_days_is_left_parked()
    {
        using var app = App();
        await app.SeedAsync(async d => await d.Database.EnsureCreatedAsync());
        await app.SeedAsync(d =>
        {
            d.SyncStates.Add(new SyncState { Source = LoseItPlanImport.SyncSource, LastSuccessAt = FitnessApp.Now - Duration.FromDays(2) });
            d.SyncStates.Add(new SyncState { Source = WithingsScaleImport.SyncSource, LastSuccessAt = FitnessApp.Now - Duration.FromDays(1) });
            return Task.CompletedTask;
        });

        var vm = new aberaTech.Server.DevBox.FakeDevBoxClient(TimeProvider.System);
        var starter = new aberaTech.Server.DevBox.BoxReadStarter(
            app.Factory.Services.GetRequiredService<IServiceScopeFactory>(), vm, new FitnessApp.FixedClock(FitnessApp.Now),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<aberaTech.Server.DevBox.BoxReadStarter>.Instance);

        Assert.False(await starter.RunOnceAsync(CancellationToken.None));
        Assert.Equal("deallocated", await vm.GetPowerStateAsync(CancellationToken.None));
    }
}
