using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using aberaTech.Fitness.Domain;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// When the goals are due, and what sets them. Neb, 2026-12-14: every goal
/// but the lifetime goal is due at the end of 2028. The lifetime goal has no
/// time limit, five years where one is needed. The 5-mile, 10-mile, and
/// 12-mile ruck goals are pinned to the 3200 m goal's equivalents.
/// </summary>
public sealed class GoalDatesTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("goal-dates").FullName;

    private string WorkbookPath => Path.Combine(_directory, "physical fitness goals.xlsx");

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    /// <summary>The standard sheet, with the 3200 m in 9:30 as a lifetime goal in row 3.</summary>
    private FitnessApp App(bool lifetime = true)
    {
        var lines = lifetime
            ? WorkbookFixture.Standard()
                .Select(l => l.Row >= 3 ? l with { Row = l.Row + 1 } : l)
                .Append(new WorkbookFixture.Line(3, WorkbookFixture.Cells(
                    ("A", "Lifetime goal"), ("B", "3200 m run"), ("C", "untested"), ("D", WorkbookFixture.Time(0, 9, 30)))))
                .OrderBy(l => l.Row)
                .ToArray()
            : WorkbookFixture.Standard();
        File.WriteAllBytes(WorkbookPath, WorkbookFixture.Build(lines));
        return new FitnessApp(builder => builder.UseSetting("OneDrive:LocalWorkbookPath", WorkbookPath));
    }

    private static async Task<JsonElement> GoalsAsync(FitnessApp app)
    {
        var response = await app.Factory.CreateClient().GetAsync("/api/fitness/goals", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
    }

    private static JsonElement Row(JsonElement goals, string metric) =>
        goals.GetProperty("sections").EnumerateArray()
            .SelectMany(s => s.GetProperty("rows").EnumerateArray())
            .Single(r => r.GetProperty("metric").GetString() == metric);

    private static Task StoreDueAsync(FitnessApp app, LocalDate due) =>
        app.SeedAsync(async database =>
        {
            var row = await database.Settings.FindAsync([1], TestContext.Current.CancellationToken);
            row!.GoalsDueOn = due;
            await database.SaveChangesAsync(TestContext.Current.CancellationToken);
        });

    [Fact]
    public async Task The_stored_due_date_wins_over_the_sheet_header()
    {
        using var app = App(lifetime: false);
        await app.SeedAsync(FitnessSeed.AthleteAsync);

        var before = await GoalsAsync(app);
        Assert.Equal("2027-12-31", before.GetProperty("dueOn").GetString());
        Assert.Equal("sheet", before.GetProperty("dueSource").GetString());

        await StoreDueAsync(app, new LocalDate(2028, 12, 31));

        var after = await GoalsAsync(app);
        Assert.Equal("2028-12-31", after.GetProperty("dueOn").GetString());
        Assert.Equal("settings", after.GetProperty("dueSource").GetString());
        Assert.Equal("2028-12-31", Row(after, SelectionReadiness.Metrics.RunFiveMile).GetProperty("forecast").GetProperty("dueOn").GetString());

        // Points at the goal are read at the age on the due date: born 1992,
        // 36 at the end of 2028.
        var aft = after.GetProperty("sections").EnumerateArray().Single(s => s.GetProperty("test").GetString() == "aft");
        Assert.Contains($"and {Aft.AgeBands[Aft.AgeBandIndex(36)]} on the due date", aft.GetProperty("scoringNote").GetString());
    }

    [Fact]
    public async Task The_goals_tab_sets_the_due_date_alone()
    {
        using var app = App(lifetime: false);
        await app.SeedAsync(FitnessSeed.AthleteAsync);
        var client = app.Factory.CreateClient();
        var token = TestContext.Current.CancellationToken;

        var saved = await client.PutAsJsonAsync("/api/fitness/settings/goals-due", new { dueOn = "2028-12-31" }, token);
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        var goals = await GoalsAsync(app);
        Assert.Equal("2028-12-31", goals.GetProperty("dueOn").GetString());
        Assert.Equal("settings", goals.GetProperty("dueSource").GetString());

        // A past date, one past 30 years, or no date at all is refused and changes nothing.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/fitness/settings/goals-due", new { dueOn = "2026-01-01" }, token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/fitness/settings/goals-due", new { dueOn = "2060-01-01" }, token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/fitness/settings/goals-due", new { dueOn = "end of 2028" }, token)).StatusCode);
        Assert.Equal("2028-12-31", (await GoalsAsync(app)).GetProperty("dueOn").GetString());

        // Clearing it returns to the sheet's year.
        var cleared = await client.PutAsJsonAsync("/api/fitness/settings/goals-due", new { dueOn = (string?)null }, token);
        Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        goals = await GoalsAsync(app);
        Assert.Equal("2027-12-31", goals.GetProperty("dueOn").GetString());
        Assert.Equal("sheet", goals.GetProperty("dueSource").GetString());
    }

    [Fact]
    public async Task A_lifetime_goal_is_read_at_five_years_whatever_the_due_date()
    {
        using var app = App();
        await app.SeedAsync(FitnessSeed.AthleteAsync);
        await StoreDueAsync(app, new LocalDate(2028, 12, 31));

        var goals = await GoalsAsync(app);
        Assert.Equal(5, goals.GetProperty("lifetimeHorizonYears").GetInt32());

        var lifetime = Row(goals, SelectionReadiness.Metrics.Run3200m);
        Assert.True(lifetime.GetProperty("lifetime").GetBoolean());
        var forecast = lifetime.GetProperty("forecast");
        var today = FitnessApp.Now.InUtc().Date;
        Assert.Equal(
            today.PlusDays((int)Math.Round(60 * 30.4375)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            forecast.GetProperty("dueOn").GetString());
        var evidence = forecast.GetProperty("evidence").GetString()!;
        Assert.Contains("within 5 years", evidence);
        Assert.DoesNotContain("10 years", evidence);
    }

    [Fact]
    public async Task The_five_mile_ten_mile_and_ruck_goals_are_pinned_to_the_3200m_goal()
    {
        using var app = App();
        await app.SeedAsync(FitnessSeed.AthleteAsync);
        var goals = await GoalsAsync(app);

        var vdot = Vdot.FromRace(Vdot.Meters3200, 9.5);
        Assert.Equal(67.5, vdot, precision: 1);

        var fiveMile = Row(goals, SelectionReadiness.Metrics.RunFiveMile);
        Assert.Equal(Math.Round(Vdot.MinutesFor(5 * Vdot.MileMeters, vdot) * 60), fiveMile.GetProperty("goal").GetDouble());
        Assert.Equal(34 * 60, fiveMile.GetProperty("sheetGoal").GetDouble(), precision: 1);
        Assert.Equal("pinned to 3200 m goal", fiveMile.GetProperty("goalBasisLabel").GetString());
        Assert.Contains("VDOT 67.5", fiveMile.GetProperty("goalBasis").GetString());
        Assert.Equal(vdot, Vdot.FromRace(5 * Vdot.MileMeters, fiveMile.GetProperty("goal").GetDouble() / 60), precision: 1);

        var tenMile = Row(goals, SelectionReadiness.Metrics.RunTenMile);
        Assert.Equal(Math.Round(Vdot.MinutesFor(10 * Vdot.MileMeters, vdot) * 60), tenMile.GetProperty("goal").GetDouble());
        Assert.Equal(vdot, Vdot.FromRace(10 * Vdot.MileMeters, tenMile.GetProperty("goal").GetDouble() / 60), precision: 1);

        // The ruck at the newest weigh-in, 81.4 kg, which the forecast reads a
        // ruck target with: the model inverted gives the same VDOT back.
        var ruck = Row(goals, SelectionReadiness.Metrics.RuckTwelveMileAt35);
        var body = 84 - 26 * 0.1;
        var load = 35 / BodyMass.PoundsPerKg;
        Assert.Equal(Math.Round(LoadCarriage.PredictSeconds(vdot, body, load, 12 * Vdot.MileMeters)), ruck.GetProperty("goal").GetDouble());
        Assert.Equal(vdot, GateOutlook.RuckVdot(body, load, ruck.GetProperty("goal").GetDouble()), precision: 1);
        Assert.Equal("pinned to 3200 m goal", ruck.GetProperty("goalBasisLabel").GetString());
        Assert.Contains("Pandolf", ruck.GetProperty("goalBasis").GetString());

        // The lifetime row keeps the sheet's goal.
        var lifetime = Row(goals, SelectionReadiness.Metrics.Run3200m);
        Assert.Equal(570, lifetime.GetProperty("goal").GetDouble(), precision: 1);
        Assert.Equal(JsonValueKind.Null, lifetime.GetProperty("sheetGoal").ValueKind);
    }

    [Fact]
    public async Task Without_a_lifetime_run_goal_the_sheet_goals_stand()
    {
        using var app = App(lifetime: false);
        await app.SeedAsync(FitnessSeed.AthleteAsync);
        var goals = await GoalsAsync(app);

        var fiveMile = Row(goals, SelectionReadiness.Metrics.RunFiveMile);
        Assert.Equal(34 * 60, fiveMile.GetProperty("goal").GetDouble(), precision: 1);
        Assert.Equal(JsonValueKind.Null, fiveMile.GetProperty("sheetGoal").ValueKind);
    }
}
