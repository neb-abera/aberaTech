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
/// 2026): the plan only, at most once a day, at least once a week.
/// </summary>
public sealed class LoseItPlanTests
{
    private const string Token = "box-token-for-lose-it";

    // His export of 16 Dec 2026, cut to the rows that matter.
    private const string Profile = """
        Name,Value
        Birthday,10/07/1991
        Gender,Male
        Start Weight,175.0
        Current Weight,170.2
        Goal Weight,165.0
        Current EER,2039.3006394315116
        Start Date,10/30/2026
        """;

    private const string Days = """
        Date,Food cals,Exercise cals,Budget cals,EER
        01/16/2017,0.0,0.0,1551.37,2301.37
        11/17/2026,2560.0,1210.0,1745.69,2495.69
        12/15/2026,2090.0,573.0,1714.15,2464.16
        12/16/2026,540.0,0.0,1670.0,2039.3
        12/17/2026,0.0,0.0,1670.0,2039.3
        """;

    private static readonly LocalDate Today = new(2026, 12, 16);

    [Fact]
    public void The_plan_is_the_start_the_goal_and_the_newest_whole_step()
    {
        var (plan, problem) = LoseItPlanImport.Read(new LoseItExport(Profile, Days), Today);

        Assert.Null(problem);
        Assert.Equal(new LocalDate(2026, 10, 30), plan!.StartedOn);
        Assert.Equal(165.0, plan.GoalLb);
        // 2464.16 - 1714.15 = 750 kcal, three half-pound steps.
        Assert.Equal(1.5, plan.LbPerWeek);
        Assert.Equal(new LocalDate(2026, 12, 15), plan.RateOn);
        // 16 Dec: 2039.3 - 1670 = 369 kcal, no step. The budget is held at
        // the measured resting rate, which is reported and sets nothing.
        Assert.Equal((new LocalDate(2026, 12, 16), 1670.0), plan.Held);
        Assert.Contains("0.68 kg a week to 74.8 kg", LoseItPlanImport.Describe(plan));
        Assert.Contains("held above the plan's step", LoseItPlanImport.Describe(plan));
    }

    [Theory]
    [InlineData(750.0, 3)]
    [InlineData(250.4, 1)]
    [InlineData(369.3, null)]
    [InlineData(0.0, null)]
    public void A_step_is_a_whole_250_kcal(double gap, int? steps) =>
        Assert.Equal(steps, LoseItPlanImport.Step(gap));

    [Fact]
    public void An_export_without_a_start_or_a_goal_is_a_problem_not_a_plan()
    {
        Assert.NotNull(LoseItPlanImport.Read(new LoseItExport(null, Days), Today).Problem);
        Assert.NotNull(LoseItPlanImport.Read(new LoseItExport("Name,Value\nGoal Weight,165", Days), Today).Problem);
        Assert.NotNull(LoseItPlanImport.Read(new LoseItExport("Name,Value\nStart Date,10/30/2026", Days), Today).Problem);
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
    // The export after the account changed to metric, 17 Dec 2026: weights in
    // kilograms, height in centimeters, and the plan as a row.
    private const string MetricProfile = """
        Name,Value
        Height,175.26
        Start Weight,79.37866475
        Current Weight,77.20142137399999
        Goal Weight,68.0388555
        Current EER,2039.3006394315116
        Plan,1 kg per week
        Start Date,10/30/2026
        """;

    private const string MetricDays = """
        Date,Food cals,Exercise cals,Budget cals,EER
        12/16/2026,1441.0,1335.0,939.301,2464.16
        12/17/2026,652.0,0.0,939.301,2039.3
        """;

    [Fact]
    public void A_metric_export_reads_kilograms_and_the_plan_row()
    {
        var (plan, problem) = LoseItPlanImport.Read(new LoseItExport(MetricProfile, MetricDays), new LocalDate(2026, 12, 17));

        Assert.Null(problem);
        Assert.Equal(150.0, plan!.GoalLb, 1);
        Assert.Equal(BodyMass.PoundsPerKg, plan.LbPerWeek!.Value, 3);
        Assert.Null(plan.RateOn);
        // 2039.3 - 939.3 is 1,100 kcal, the plan's own deficit, so nothing is held.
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
        Assert.Equal(150.0, plan!.GoalLb, 1);
    }

    private const string JuneProfile = "Name,Value\nStart Weight,175.0\nGoal Weight,165.0\nStart Date,05/01/2026\n";
    private const string JuneDays = "Date,Food cals,Exercise cals,Budget cals,EER\n06/14/2026,2000,0,1714.15,2464.16\n06/20/2026,0,0,1670,2039.3\n";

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
            Assert.Equal(165 / BodyMass.PoundsPerKg, row.GoalWeightKg!.Value, precision: 9);
            // The plan only: no weigh-in is written. Those come through Apple Health.
            Assert.Empty(await database.BodyMetrics.ToListAsync());
        }

        // The same export again changes nothing.
        using var again = await box.SendAsync(Post("/api/devbox/loseit", new { profile = JuneProfile, dailyCalories = JuneDays }));
        Assert.Contains("already held it", (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("outcome").GetString());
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
