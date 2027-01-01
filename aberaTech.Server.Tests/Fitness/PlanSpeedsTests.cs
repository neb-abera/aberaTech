using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using aberaTech.Fitness.IntervalsIcu;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// The planned runs and the pace table, read from one app with one VDOT and
/// one incline. A step with a pace letter carries the table's numbers for
/// that letter. Every run and every value here is invented.
/// </summary>
public sealed class PlanSpeedsTests
{
    /// <summary>
    /// A calendar written at an older VDOT, so its numbers are stale. The
    /// test clock reads 15 June 2026: one run is before it and three are on
    /// or after it.
    /// </summary>
    private const string Stale = """
        [
          {"id":1,"start_date_local":"2026-06-14T07:00:00","type":"Run","category":"WORKOUT","name":"Q1 L 50 min (7.5 km)",
           "description":"- Long, easy, incline 1, 8.0-9.0 km/h 50m 6:40-7:30/km Pace"},
          {"id":2,"start_date_local":"2026-06-15T07:00:00","type":"Run","category":"WORKOUT","name":"E day 38 min (5.9 km)",
           "description":"- Easy, incline 1, 8.0-9.0 km/h 30m 6:40-7:30/km Pace\n\nReps 6x\n- Stride, light and quick 20s intensity=interval\n- Walk or jog to full recovery 60s intensity=recovery"},
          {"id":3,"start_date_local":"2026-06-17T07:00:00","type":"Run","category":"WORKOUT","name":"Q2 R 47 min (7.1 km)",
           "description":"- Easy, incline 1, 8.0-9.0 km/h 20m 6:40-7:30/km Pace\n\nReps 6x\n- Run 200 in 60 s, incline 1, 12.0 km/h 200mtr 4:55-5:05/km Pace press lap intensity=interval\n- Jog 200 in 90 s, incline 1, 8.0 km/h 200mtr press lap intensity=recovery\n\n- Moderate, incline 1, 8.5-8.6 km/h 10m 6:59-7:04/km Pace"},
          {"id":4,"start_date_local":"2026-06-18T07:00:00","type":"Run","category":"WORKOUT","name":"E day 30 min (5 km)",
           "description":"- Tempo, incline 1, 10.0 km/h 30m 6:00/km Pace"}
        ]
        """;

    [Theory]
    [InlineData(null)]
    [InlineData(2.0)]
    public async Task A_run_from_today_on_carries_the_tables_numbers_for_each_pace_letter(double? incline)
    {
        using var app = await AppAsync(Stale, incline);
        using var client = app.Factory.CreateClient();

        var table = await TableAsync(client);
        var steps = await StepsAsync(client, "/api/fitness/plan", "2026-06-15", "2026-06-17");
        var grade = (incline ?? 1).ToString("0.#", CultureInfo.InvariantCulture);

        var lettered = steps.Where(s => s.GetProperty("zone").ValueKind == JsonValueKind.String).ToList();
        Assert.Equal(["E", "E", "R", "Mod"], lettered.Select(s => s.GetProperty("zone").GetString()));

        foreach (var step in lettered)
        {
            var row = table[step.GetProperty("zone").GetString()!];
            Assert.Equal(row.GetProperty("fastSecPerKm").GetDouble(), step.GetProperty("paceFast").GetDouble());
            Assert.Equal(row.GetProperty("slowSecPerKm").GetDouble(), step.GetProperty("paceSlow").GetDouble());
            Assert.EndsWith($", incline {grade}", step.GetProperty("text").GetString());

            // A repetition is run at one speed, the slow end of the band.
            var one = step.GetProperty("zone").GetString() == "R";
            Assert.Equal(row.GetProperty("kmhLow").GetDouble(), step.GetProperty("kmhLow").GetDouble());
            Assert.Equal(row.GetProperty(one ? "kmhLow" : "kmhHigh").GetDouble(), step.GetProperty("kmhHigh").GetDouble());
        }

        // The stale calendar said 8.0 to 9.0 km/h for Easy. The table does not.
        Assert.NotEqual(8.0, table["E"].GetProperty("kmhLow").GetDouble());
    }

    [Fact]
    public async Task A_repetitions_time_is_the_tables_time_for_its_distance()
    {
        using var app = await AppAsync(Stale);
        using var client = app.Factory.CreateClient();

        var table = await TableAsync(client);
        var steps = await StepsAsync(client, "/api/fitness/plan", "2026-06-17");
        var repetition = steps.Single(s => s.GetProperty("zone").GetString() == "R");
        var listed = table["R"].GetProperty("repeats").EnumerateArray().Single(r => r.GetProperty("meters").GetInt32() == 200);

        Assert.Equal(
            $"Run 200 in {listed.GetProperty("slowSeconds").GetInt32()} s, incline 1",
            repetition.GetProperty("text").GetString());
        Assert.NotEqual(60, listed.GetProperty("slowSeconds").GetInt32());
    }

    [Fact]
    public async Task A_run_before_today_keeps_the_calendars_numbers()
    {
        using var app = await AppAsync(Stale);
        using var client = app.Factory.CreateClient();

        var step = (await StepsAsync(client, "/api/fitness/plan", "2026-06-14")).Single();

        Assert.Equal("E", step.GetProperty("zone").GetString());
        Assert.Equal("Long, easy, incline 1", step.GetProperty("text").GetString());
        Assert.Equal([8.0, 9.0], Speeds(step));
        Assert.Equal([400, 450], Paces(step));
    }

    [Fact]
    public async Task A_step_with_no_pace_letter_keeps_its_text_and_its_speed()
    {
        using var app = await AppAsync(Stale);
        using var client = app.Factory.CreateClient();

        var steps = await StepsAsync(client, "/api/fitness/plan", "2026-06-15", "2026-06-17");
        var plain = steps.Where(s => s.GetProperty("zone").ValueKind == JsonValueKind.Null).ToList();

        Assert.Equal(
            ["Stride, light and quick", "Walk or jog to full recovery", "Jog 200 in 90 s, incline 1"],
            plain.Select(s => s.GetProperty("text").GetString()));
        Assert.All(plain, s => Assert.False(s.GetProperty("unknown").GetBoolean()));
        Assert.Equal([8.0, 8.0], Speeds(plain[2]));
    }

    [Fact]
    public async Task A_step_the_site_does_not_know_keeps_the_calendars_numbers_and_is_marked()
    {
        using var app = await AppAsync(Stale);
        using var client = app.Factory.CreateClient();

        var step = (await StepsAsync(client, "/api/fitness/plan", "2026-06-18")).Single();

        Assert.True(step.GetProperty("unknown").GetBoolean());
        Assert.Equal(JsonValueKind.Null, step.GetProperty("zone").ValueKind);
        Assert.Equal("Tempo, incline 1", step.GetProperty("text").GetString());
        Assert.Equal([10.0, 10.0], Speeds(step));
        Assert.Equal([360, 360], Paces(step));
    }

    [Fact]
    public async Task The_plan_says_how_many_runs_the_calendar_has_behind()
    {
        using var app = await AppAsync(Stale);
        using var client = app.Factory.CreateClient();

        using var plan = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/plan"));
        var behind = plan.RootElement.GetProperty("behind");
        var table = await TableAsync(client);

        // 15 and 17 June. The run of 18 June holds no step the site knows.
        Assert.Equal(2, behind.GetProperty("runs").GetInt32());
        Assert.Equal("Easy, incline 1", behind.GetProperty("was").GetProperty("text").GetString());
        Assert.Equal([8.0, 9.0], Speeds(behind.GetProperty("was")));
        Assert.Equal(
            [table["E"].GetProperty("kmhLow").GetDouble(), table["E"].GetProperty("kmhHigh").GetDouble()],
            Speeds(behind.GetProperty("now")));
        Assert.Equal(Speeds(behind.GetProperty("now")), Speeds(behind.GetProperty("gives")));
        Assert.Equal("Easy, incline 1", behind.GetProperty("gives").GetProperty("text").GetString());
    }

    /// <summary>
    /// A calendar of one run, written from the pace table itself. Its 400
    /// takes the table's seconds plus the seconds given.
    /// </summary>
    private static async Task<(string Calendar, int Seconds)> WrittenFromTheTableAsync(int secondsOff)
    {
        Dictionary<string, JsonElement> table;
        using (var first = await AppAsync(Stale))
        using (var reader = first.Factory.CreateClient())
        {
            table = await TableAsync(reader);
        }

        static string Clock(JsonElement row, string end)
        {
            var seconds = (int)row.GetProperty(end).GetDouble();
            return $"{seconds / 60}:{seconds % 60:00}";
        }

        static string Kmh(JsonElement row, string end) =>
            row.GetProperty(end).GetDouble().ToString("0.0", CultureInfo.InvariantCulture);

        var easy = table["E"];
        var repetition = table["R"];
        var seconds = repetition.GetProperty("repeats").EnumerateArray()
            .Single(r => r.GetProperty("meters").GetInt32() == 400).GetProperty("slowSeconds").GetInt32();
        var description =
            $"- Easy, incline 1, {Kmh(easy, "kmhLow")}-{Kmh(easy, "kmhHigh")} km/h 30m {Clock(easy, "fastSecPerKm")}-{Clock(easy, "slowSecPerKm")}/km Pace"
            + "\\n\\nReps 4x\\n"
            + $"- Run 400 in {seconds + secondsOff} s, incline 1, {Kmh(repetition, "kmhLow")} km/h 400mtr {Clock(repetition, "fastSecPerKm")}-{Clock(repetition, "slowSecPerKm")}/km Pace press lap intensity=interval";
        return (
            $$"""[{"id":9,"start_date_local":"2026-06-16T07:00:00","type":"Run","category":"WORKOUT","name":"Q2 R 40 min (6 km)","description":"{{description}}"}]""",
            seconds);
    }

    [Fact]
    public async Task A_calendar_written_at_todays_vdot_has_no_run_behind()
    {
        var (current, _) = await WrittenFromTheTableAsync(0);

        using var app = await AppAsync(current);
        using var client = app.Factory.CreateClient();
        using var plan = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/plan"));

        Assert.Equal(0, plan.RootElement.GetProperty("behind").GetProperty("runs").GetInt32());
        Assert.Equal(JsonValueKind.Null, plan.RootElement.GetProperty("behind").GetProperty("was").ValueKind);
        Assert.Equal(JsonValueKind.Null, plan.RootElement.GetProperty("behind").GetProperty("gives").ValueKind);
    }

    [Fact]
    public async Task A_repetition_time_one_second_off_is_named_with_the_time_the_table_gives()
    {
        var (calendar, seconds) = await WrittenFromTheTableAsync(1);

        using var app = await AppAsync(calendar);
        using var client = app.Factory.CreateClient();
        using var plan = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/plan"));
        var behind = plan.RootElement.GetProperty("behind");

        // No Easy step differs, so the step named is the repetition.
        Assert.Equal(1, behind.GetProperty("runs").GetInt32());
        Assert.Equal($"Run 400 in {seconds + 1} s, incline 1", behind.GetProperty("was").GetProperty("text").GetString());
        Assert.Equal($"Run 400 in {seconds} s, incline 1", behind.GetProperty("gives").GetProperty("text").GetString());
        Assert.Equal("E", behind.GetProperty("now").GetProperty("zone").GetString());
    }

    [Fact]
    public async Task A_distance_estimate_from_today_on_follows_the_vdot_and_an_older_one_stays()
    {
        using var app = await AppAsync(Stale);
        using var client = app.Factory.CreateClient();
        var easy = (await TableAsync(client))["E"];

        using var plan = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/plan"));
        var runs = plan.RootElement.GetProperty("runs").EnumerateArray().ToDictionary(r => r.GetProperty("date").GetString()!);

        // 30 minutes at the speed halfway between the two ends of Easy, then
        // 6 strides and walks of 80 s at the slow end of Easy.
        var fast = easy.GetProperty("fastSecPerKm").GetDouble();
        var slow = easy.GetProperty("slowSecPerKm").GetDouble();
        var expected = Math.Round(1800 * (1 / fast + 1 / slow) / 2 + 6 * 80 / slow, 1, MidpointRounding.AwayFromZero);
        Assert.Equal(expected, runs["2026-06-15"].GetProperty("kilometers").GetDouble());
        Assert.NotEqual(5.9, expected);
        Assert.Equal(38, runs["2026-06-15"].GetProperty("minutes").GetInt32());
        Assert.Equal(7.5, runs["2026-06-14"].GetProperty("kilometers").GetDouble());

        // The 50 minute long run, read as of its own day. Halfway between the
        // two speeds is farther than halfway between the two paces.
        using var dayBefore = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/plan?today=2026-06-14"));
        var longRun = dayBefore.RootElement.GetProperty("runs").EnumerateArray()
            .Single(r => r.GetProperty("date").GetString() == "2026-06-14");
        var bySpeed = Math.Round(3000 * (1 / fast + 1 / slow) / 2, 1, MidpointRounding.AwayFromZero);
        var byPace = Math.Round(3000 / ((fast + slow) / 2), 1, MidpointRounding.AwayFromZero);
        Assert.NotEqual(byPace, bySpeed);
        Assert.Equal(bySpeed, longRun.GetProperty("kilometers").GetDouble());
    }

    [Fact]
    public async Task The_readers_own_day_sets_today_when_it_is_within_a_day_of_the_servers()
    {
        using var app = await AppAsync(Stale);
        using var client = app.Factory.CreateClient();

        // West of UTC it can still be 14 June: that run is today's.
        var evening = (await StepsAsync(client, "/api/fitness/plan?today=2026-06-14", "2026-06-14")).Single();
        Assert.NotEqual([8.0, 9.0], Speeds(evening));

        // A day the server's clock cannot be near is ignored, and so is text that is no day.
        var far = (await StepsAsync(client, "/api/fitness/plan?today=2026-06-01", "2026-06-14")).Single();
        Assert.Equal([8.0, 9.0], Speeds(far));
        var garbled = (await StepsAsync(client, "/api/fitness/plan?today=next%20week", "2026-06-14")).Single();
        Assert.Equal([8.0, 9.0], Speeds(garbled));
    }

    [Fact]
    public async Task A_new_vdot_moves_the_plan_and_the_table_together()
    {
        using var app = await AppAsync(Stale);
        using var client = app.Factory.CreateClient();
        var before = (await StepsAsync(client, "/api/fitness/plan", "2026-06-15"))[0];

        // A typed VDOT is a write, and a write drops both stored pages.
        using var saved = await client.PatchAsync(
            "/api/fitness/settings",
            new StringContent("""{"startVdot":52,"vdotMeasuredOn":"2026-06-15"}""", Encoding.UTF8, "application/json"));
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());

        var easy = (await TableAsync(client))["E"];
        var after = (await StepsAsync(client, "/api/fitness/plan", "2026-06-15"))[0];

        Assert.NotEqual(Speeds(before), Speeds(after));
        Assert.Equal([easy.GetProperty("kmhLow").GetDouble(), easy.GetProperty("kmhHigh").GetDouble()], Speeds(after));
    }

    [Fact]
    public async Task The_plan_and_the_summary_each_name_the_vdot_and_incline_they_were_made_from()
    {
        // A page holding both can tell an answer made before a save from one
        // made after it, and read both again.
        using var app = await AppAsync(Stale, incline: 2.0);
        using var client = app.Factory.CreateClient();

        using var plan = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/plan?today=2026-06-15"));
        using var summary = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/summary"));
        var settings = summary.RootElement.GetProperty("settings");

        Assert.Equal(settings.GetProperty("startVdot").GetDouble(), plan.RootElement.GetProperty("vdot").GetDouble());
        Assert.Equal(settings.GetProperty("treadmillGradePercent").GetDouble(), plan.RootElement.GetProperty("gradePercent").GetDouble());
    }

    [Fact]
    public async Task The_made_up_calendar_serves_a_plan_whose_every_step_is_known()
    {
        using var app = MadeUp("Development");
        await app.SeedAsync(FitnessSeed.AthleteAsync);
        using var client = app.Factory.CreateClient();

        using var plan = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/plan?today=2026-06-15"));
        var root = plan.RootElement;

        Assert.True(root.GetProperty("configured").GetBoolean());
        Assert.Equal(FakeIntervalsIcu.DaysBack + FakeIntervalsIcu.DaysAhead + 1, root.GetProperty("runs").GetArrayLength());
        // Its text is older than the VDOT on file, the case it is there to show.
        Assert.Equal(FakeIntervalsIcu.DaysAhead + 1, root.GetProperty("behind").GetProperty("runs").GetInt32());
        Assert.Equal(0, root.GetProperty("behind").GetProperty("unknownSteps").GetInt32());

        // It is a calendar to read. No sync is offered from it.
        using var me = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/me"));
        Assert.False(me.RootElement.GetProperty("intervalsIcu").GetBoolean());
    }

    [Fact]
    public void The_made_up_calendar_is_read_in_Development_only_and_never_beside_a_key()
    {
        Assert.True(new IntervalsIcuOptions { Fake = true }.ReadsFake(development: true));
        Assert.False(new IntervalsIcuOptions { Fake = true }.ReadsFake(development: false));
        Assert.False(new IntervalsIcuOptions { Fake = false }.ReadsFake(development: true));
        Assert.False(new IntervalsIcuOptions { Fake = true, ApiKey = "icu-key" }.ReadsFake(development: true));
    }

    private static FitnessApp MadeUp(string environment) => new(builder =>
    {
        builder.UseEnvironment(environment);
        builder.UseSetting("IntervalsIcu:Fake", "true");
        builder.ConfigureTestServices(services =>
            services.AddHttpClient<IntervalsIcuClient>()
                .ConfigurePrimaryHttpMessageHandler(() => new FakeIntervalsIcu(() => new LocalDate(2026, 6, 15))));
    });

    private static async Task<FitnessApp> AppAsync(string calendar, double? incline = null)
    {
        var icu = new Answer(calendar);
        var app = new FitnessApp(builder =>
        {
            builder.UseSetting("IntervalsIcu:ApiKey", "icu-key");
            builder.ConfigureTestServices(services =>
                services.AddHttpClient<IntervalsIcuClient>().ConfigurePrimaryHttpMessageHandler(() => icu));
        });
        await app.SeedAsync(async database =>
        {
            await FitnessSeed.AthleteAsync(database);
            await database.SaveChangesAsync();
            var row = await database.Settings.FindAsync(1);
            row!.TreadmillGradePercent = incline;
            row.TreadmillGradeSince = incline is null ? null : new LocalDate(2026, 1, 1);
        });
        return app;
    }

    /// <summary>The pace table's rows, by pace letter.</summary>
    private static async Task<Dictionary<string, JsonElement>> TableAsync(HttpClient client)
    {
        using var summary = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/summary"));
        return summary.RootElement.GetProperty("trainingPaces").EnumerateArray()
            .ToDictionary(p => p.GetProperty("zone").GetString()!, p => p.Clone());
    }

    /// <summary>Every step of the runs on these dates, in order.</summary>
    private static async Task<List<JsonElement>> StepsAsync(HttpClient client, string url, params string[] dates)
    {
        using var plan = JsonDocument.Parse(await client.GetStringAsync(url));
        return plan.RootElement.GetProperty("runs").EnumerateArray()
            .Where(r => dates.Contains(r.GetProperty("date").GetString()))
            .SelectMany(r => r.GetProperty("sets").EnumerateArray())
            .SelectMany(s => s.GetProperty("steps").EnumerateArray())
            .Select(s => s.Clone())
            .ToList();
    }

    private static double[] Speeds(JsonElement step) =>
        [step.GetProperty("kmhLow").GetDouble(), step.GetProperty("kmhHigh").GetDouble()];

    private static int[] Paces(JsonElement step) =>
        [step.GetProperty("paceFast").GetInt32(), step.GetProperty("paceSlow").GetInt32()];

    private sealed class Answer(string calendar) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(calendar, Encoding.UTF8, "application/json"),
            });
    }
}
