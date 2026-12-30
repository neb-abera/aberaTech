using System.Net;
using System.Text;
using System.Text.Json;
using aberaTech.Fitness.IntervalsIcu;
using aberaTech.Fitness.Plan;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>The running plan, from the intervals.icu calendar to the page. Every run here is invented.</summary>
public sealed class RunPlanTests
{
    private const string Calendar = """
        [
          {"id":4,"start_date_local":"2026-06-17T07:00:00","type":"Run","category":"WORKOUT","name":"Repetitions 47 min (7.1 km)",
           "description":"- Easy, 8.0-9.0 km/h 20m 6:40-7:30/km Pace\n\nReps 6x\n- Run 200 in 60 s, 12.0 km/h 200mtr 4:55-5:05/km Pace press lap intensity=interval\n- Jog 200 in 90 s, 8.0 km/h 200mtr press lap intensity=recovery\n\n- Easy, 8.0-9.0 km/h 10m 6:40-7:30/km Pace"},
          {"id":1,"start_date_local":"2026-06-01T07:00:00","type":"Run","category":"WORKOUT","name":"Old hill session","description":"- Hills 30m"},
          {"id":2,"start_date_local":"2026-06-14T07:00:00","type":"Run","category":"WORKOUT","name":"Long run 50 min (7.5 km)","description":"- Long, easy, 8.0-9.0 km/h 50m 6:40-7:30/km Pace"},
          {"id":3,"start_date_local":"2026-06-15T07:00:00","type":"Ride","category":"WORKOUT","name":"Spin 40 min (20 km)","description":""},
          {"id":5,"start_date_local":"2026-06-18T07:00:00","type":"Run","category":"NOTE","name":"Easy 30 min (4 km)","description":""}
        ]
        """;

    [Fact]
    public async Task The_owner_reads_the_plans_runs_in_date_order_with_every_step()
    {
        var icu = new Answer(() => Json(Calendar));
        using var app = App(icu);
        using var client = app.Factory.CreateClient();

        using var plan = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/plan"));

        Assert.True(plan.RootElement.GetProperty("configured").GetBoolean());
        var runs = plan.RootElement.GetProperty("runs").EnumerateArray().ToList();
        Assert.Equal(["2026-06-14", "2026-06-17"], runs.Select(r => r.GetProperty("date").GetString()));

        Assert.Equal("Long run", runs[0].GetProperty("kind").GetString());
        Assert.Equal(50, runs[0].GetProperty("minutes").GetInt32());
        Assert.Equal(7.5, runs[0].GetProperty("kilometers").GetDouble());

        var sets = runs[1].GetProperty("sets").EnumerateArray().ToList();
        Assert.Equal([1, 6, 1], sets.Select(s => s.GetProperty("times").GetInt32()));

        // The window asked for: a year back and two ahead of 15 June 2026.
        Assert.EndsWith("/events?oldest=2025-06-15&newest=2028-06-14", icu.Asked.Single().ToString());
    }

    [Theory]
    [InlineData("- Easy, 8.0-9.0 km/h 20m 6:40-7:30/km Pace", "Easy", 1200, null, 8.0, 9.0, 400, 450, null)]
    [InlineData("- Long, easy, 8.0-9.0 km/h 1h 6:40-7:30/km Pace", "Long, easy", 3600, null, 8.0, 9.0, 400, 450, null)]
    [InlineData("- Run 200 in 60 s, 12.0 km/h 200mtr 4:55-5:05/km Pace press lap intensity=interval", "Run 200 in 60 s", null, 200, 12.0, 12.0, 295, 305, "interval")]
    [InlineData("- Jog 200 in 90 s, 8.0 km/h 200mtr press lap intensity=recovery", "Jog 200 in 90 s", null, 200, 8.0, 8.0, null, null, "recovery")]
    [InlineData("- Stride, light and quick 20s intensity=interval", "Stride, light and quick", 20, null, null, null, null, null, "interval")]
    [InlineData("- Steady 2km 5:00/km Pace", "Steady", null, 2000, null, null, 300, 300, null)]
    public void A_step_keeps_its_time_or_distance_its_treadmill_speed_and_its_pace(
        string line, string text, int? seconds, int? meters, double? low, double? high, int? fast, int? slow, string? intensity)
    {
        var step = PlannedRuns.Sets(line).Single().Steps.Single();

        Assert.Equal(new PlannedStep(text, seconds, meters, low, high, fast, slow, intensity), step);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Feel good today")]
    [InlineData("Reps 8x")]
    [InlineData("- ")]
    public void A_line_that_is_no_step_is_left_out(string description) =>
        Assert.Empty(PlannedRuns.Sets(description));

    /// <summary>Seeded damage: any text reads without an error, and every step it yields holds a number.</summary>
    [Fact]
    public void Any_description_reads_without_an_error()
    {
        const string sample =
            "Reps 6x\n- Run 200 in 60 s, 12.0 km/h 200mtr 4:55-5:05/km Pace press lap intensity=interval\n\n- Easy, 8.0-9.0 km/h 10m 6:40-7:30/km Pace";
        const string pieces = "- \n:.,/=x0123456789hmskPace\u0660\u00e9\ud83d\0";
        var random = new Random(20261229);
        for (var round = 0; round < 5000; round++)
        {
            var text = new StringBuilder(sample);
            for (var edit = random.Next(1, 12); edit > 0; edit--)
            {
                var at = random.Next(text.Length);
                if (random.Next(3) == 0) text.Remove(at, random.Next(1, Math.Min(20, text.Length - at) + 1));
                else text.Insert(at, pieces[random.Next(pieces.Length)]);
                if (text.Length == 0) text.Append('-');
            }

            foreach (var step in PlannedRuns.Sets(text.ToString()).SelectMany(set => set.Steps))
                Assert.True(step.Seconds is >= 0 ^ step.Meters is >= 0, text.ToString());
        }
    }

    [Fact]
    public async Task A_second_visit_does_not_ask_intervals_icu_again()
    {
        var icu = new Answer(() => Json(Calendar));
        using var app = App(icu);
        using var client = app.Factory.CreateClient();

        await client.GetStringAsync("/api/fitness/plan");
        await client.GetStringAsync("/api/fitness/plan");

        Assert.Single(icu.Asked);
    }

    [Theory]
    [InlineData("outage")]
    [InlineData("garbage")]
    [InlineData("timeout")]
    public async Task A_failed_read_says_so_and_is_not_kept(string failure)
    {
        var icu = new Answer(failure switch
        {
            "outage" => () => new HttpResponseMessage(HttpStatusCode.BadGateway),
            "garbage" => () => Json("<html>"),
            _ => () => throw new TaskCanceledException("HttpClient.Timeout")
        });
        using var app = App(icu);
        using var client = app.Factory.CreateClient();

        using var failed = await client.GetAsync("/api/fitness/plan");
        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        Assert.Contains("intervals.icu did not send the plan.", await failed.Content.ReadAsStringAsync());

        icu.Respond = () => Json(Calendar);
        using var answered = await client.GetAsync("/api/fitness/plan");
        Assert.Equal(HttpStatusCode.OK, answered.StatusCode);
    }

    [Fact]
    public async Task Without_a_key_the_page_is_told_the_plan_is_not_connected()
    {
        using var app = new FitnessApp();
        using var client = app.Factory.CreateClient();

        using var plan = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/plan"));

        Assert.False(plan.RootElement.GetProperty("configured").GetBoolean());
        Assert.Empty(plan.RootElement.GetProperty("runs").EnumerateArray());
    }

    private static FitnessApp App(Answer icu) => new(builder =>
    {
        builder.UseSetting("IntervalsIcu:ApiKey", "icu-key");
        builder.ConfigureTestServices(services =>
            services.AddHttpClient<IntervalsIcuClient>().ConfigurePrimaryHttpMessageHandler(() => icu));
    });

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class Answer(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        public Func<HttpResponseMessage> Respond { get; set; } = respond;
        public List<Uri> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!);
            return Task.FromResult(Respond());
        }
    }
}
