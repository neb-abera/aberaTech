using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using aberaTech.Fitness.Sync;
using aberaTech.Fitness.Withings;
using aberaTech.Server.Tests.Admin;
using aberaTech.Server.Tests.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// The Withings scale, read by the dev box from Withings' own web app, and the
/// DXA scans that put its body fat on the DXA scale. Withings' API and its
/// Apple Health sync both need Withings+ for an account made after 12 Oct 2026,
/// and Neb's was made on 16 Dec 2026, so the box reads his own session.
/// </summary>
public sealed class WithingsTests
{
    private const string Token = "box-token-for-withings";

    // Two steps on the scale on 15 June in New York, one at 06:10 and one at
    // 06:40, a goal the user typed (category 2), and a step on 14 June at
    // 23:30 New York time, which is 15 June in UTC. Values and units are as
    // Withings sends them: value × 10^unit.
    private const string Measures = """
        {"status":0,"body":{"updatetime":1781524800,"timezone":"America/New_York","more":0,"offset":0,
         "measuregrps":[
          {"grpid":1,"date":1781518200,"category":1,"measures":[{"value":79400,"type":1,"unit":-3},{"value":1912,"type":6,"unit":-2}]},
          {"grpid":2,"date":1781520000,"category":1,"measures":[{"value":79250,"type":1,"unit":-3},{"value":1890,"type":6,"unit":-2},{"value":1498,"type":8,"unit":-2}]},
          {"grpid":3,"date":1781520000,"category":2,"measures":[{"value":75000,"type":1,"unit":-3}]},
          {"grpid":4,"date":1781494200,"category":1,"measures":[{"value":80100,"type":1,"unit":-3}]},
          {"grpid":5,"date":1781521000,"category":1,"attrib":2,"measures":[{"value":70000,"type":1,"unit":-3}]}
         ]}}
        """;

    [Fact]
    public void A_measure_reads_as_value_times_ten_to_its_unit_and_goals_and_typed_weights_are_left_out()
    {
        var page = WithingsMeasures.Parse(Measures);

        Assert.Equal(3, page.Groups.Count);
        var last = page.Groups.Single(g => g.Taken == Instant.FromUnixTimeSeconds(1781520000));
        Assert.Equal(79.25, last.Measures[WithingsMeasures.Weight], 3);
        Assert.Equal(18.90, last.Measures[WithingsMeasures.FatRatio], 2);
        Assert.Equal("America/New_York", page.TimeZone);
    }

    [Fact]
    public void One_weigh_in_a_day_in_the_accounts_zone_the_last_step_of_the_morning()
    {
        var page = WithingsMeasures.Parse(Measures);
        var daily = WithingsWeighIns.Daily(page.Groups, page.TimeZone);

        Assert.Equal(
            [new ScaleWeighIn(new LocalDate(2026, 6, 14), 80.1, null), new ScaleWeighIn(new LocalDate(2026, 6, 15), 79.25, 18.9)],
            daily);
    }

    [Fact]
    public void A_refused_session_or_a_page_that_is_not_Withings_says_so()
    {
        var error = Assert.Throws<WithingsException>(() => WithingsMeasures.Parse("""{"status":401,"body":{}}"""));
        Assert.Equal("Withings refused the box's session. Sign in to app.withings.com in the box's Chrome.", error.Message);

        error = Assert.Throws<WithingsException>(() => WithingsMeasures.Parse("<html>sign in</html>"));
        Assert.Equal("Withings' answer was not JSON.", error.Message);
    }

    private static BodyMetric Scale(LocalDate date, double fat, string source = BodyFatCalibration.Withings) =>
        new() { Id = Guid.NewGuid(), Date = date, WeightKg = 78, BodyFatPercent = fat, BodyFatSource = source };

    [Fact]
    public void The_offset_is_DXA_minus_the_scale_on_the_scan_morning()
    {
        var scan = new DxaScan { Id = Guid.NewGuid(), Date = new LocalDate(2026, 12, 16), BodyFatPercent = 22.4 };
        var metrics = new[] { Scale(new LocalDate(2026, 12, 15), 18.0), Scale(new LocalDate(2026, 12, 16), 19.1) };

        var offset = BodyFatCalibration.Offset([scan], metrics);

        Assert.Equal(new BodyFatOffset(new LocalDate(2026, 12, 16), 22.4, new LocalDate(2026, 12, 16), 19.1), offset);
        Assert.Equal(3.3, offset!.Points, 2);
    }

    [Fact]
    public void Without_a_same_day_reading_the_one_before_the_scan_pairs_and_beyond_two_days_none_does()
    {
        var scan = new DxaScan { Id = Guid.NewGuid(), Date = new LocalDate(2026, 12, 16), BodyFatPercent = 22 };

        var before = BodyFatCalibration.Offset([scan], [Scale(new LocalDate(2026, 12, 15), 19), Scale(new LocalDate(2026, 12, 17), 20)]);
        Assert.Equal(new LocalDate(2026, 12, 15), before!.ScaleDate);

        Assert.Null(BodyFatCalibration.Offset([scan], [Scale(new LocalDate(2026, 12, 13), 19)]));
    }

    [Fact]
    public void The_newest_scan_that_pairs_sets_the_offset()
    {
        var early = new DxaScan { Id = Guid.NewGuid(), Date = new LocalDate(2026, 12, 16), BodyFatPercent = 22 };
        var late = new DxaScan { Id = Guid.NewGuid(), Date = new LocalDate(2027, 3, 1), BodyFatPercent = 14 };
        var metrics = new[] { Scale(new LocalDate(2026, 12, 16), 19), Scale(new LocalDate(2027, 3, 1), 12) };

        Assert.Equal(2, BodyFatCalibration.Offset([early, late], metrics)!.Points, 2);
    }

    [Fact]
    public void Scale_body_fat_moves_by_the_offset_and_a_typed_one_stays()
    {
        var offset = new BodyFatOffset(new LocalDate(2026, 12, 16), 22.4, new LocalDate(2026, 12, 16), 19.1);
        var typed = new BodyMetric { Id = Guid.NewGuid(), Date = new LocalDate(2026, 12, 10), WeightKg = 78, BodyFatPercent = 18 };
        var phone = Scale(new LocalDate(2026, 12, 11), 18.5, BodyFatCalibration.AppleHealth);
        var scale = Scale(new LocalDate(2026, 12, 20), 18.7);

        var applied = BodyFatCalibration.Apply([typed, phone, scale], offset);

        Assert.Equal([18.0, 21.8, 22.0], applied.Select(m => m.BodyFatPercent!.Value).Select(v => Math.Round(v, 2)));
        Assert.Equal(18.7, scale.BodyFatPercent);
    }

    // ---------------------------------------------------------------- routes

    private static FitnessApp App() => new(builder =>
    {
        builder.UseSetting("Admin:GoogleClientId", "test-client");
        builder.UseSetting("Admin:GoogleClientSecret", "test-secret");
        builder.UseSetting("Admin:AllowedEmails:0", "owner@example.com");
    });

    /// <summary>The site with a box: the heartbeat and the box's read routes answer.</summary>
    private static FitnessApp BoxApp() => new(builder =>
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
    public async Task A_DXA_scan_logged_on_the_Data_tab_sets_the_offset_from_that_mornings_weigh_in()
    {
        using var app = App();
        await app.SeedAsync(database =>
        {
            database.BodyMetrics.Add(Scale(new LocalDate(2026, 6, 14), 19.1));
            return Task.CompletedTask;
        });
        var client = app.Factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        var logged = await client.PostAsJsonAsync("/api/fitness/dxa-scans", new { date = "2026-06-14", bodyFatPercent = 22.4 }, ct);
        Assert.Equal(HttpStatusCode.OK, logged.StatusCode);

        var calibration = await client.GetFromJsonAsync<JsonElement>("/api/fitness/body-fat-calibration", ct);
        var offset = calibration.GetProperty("offset");
        Assert.Equal(3.3, offset.GetProperty("points").GetDouble(), 2);
        Assert.Equal("2026-06-14", offset.GetProperty("scaleDate").GetString());
        var id = calibration.GetProperty("scans")[0].GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/fitness/dxa-scans/{id}", ct)).StatusCode);
        calibration = await client.GetFromJsonAsync<JsonElement>("/api/fitness/body-fat-calibration", ct);
        Assert.Equal(JsonValueKind.Null, calibration.GetProperty("offset").ValueKind);
    }

    [Fact]
    public async Task The_DXA_row_weighs_what_the_scan_weighed_not_the_morning_weigh_in()
    {
        // 16 Dec 2026: the scale read 173.4 lb that morning. The scan read
        // 174.0 lb total, 26.6% fat. The DXA row is the scan's record.
        using var app = App();
        await app.SeedAsync(database =>
        {
            var morning = Scale(new LocalDate(2026, 6, 14), 21.72);
            morning.WeightKg = 78.667;
            database.BodyMetrics.Add(morning);
            return Task.CompletedTask;
        });
        var client = app.Factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        var logged = await client.PostAsJsonAsync("/api/fitness/dxa-scans", new { date = "2026-06-14", bodyFatPercent = 26.6, weightKg = 174.0 * 0.45359237 }, ct);
        Assert.Equal(HttpStatusCode.OK, logged.StatusCode);

        var calibration = await client.GetFromJsonAsync<JsonElement>("/api/fitness/body-fat-calibration", ct);
        Assert.Equal(78.925, calibration.GetProperty("scans")[0].GetProperty("weightKg").GetDouble(), 3);

        var summary = await client.GetFromJsonAsync<JsonElement>("/api/fitness/summary", ct);
        var dxa = summary.GetProperty("readiness").GetProperty("body").GetProperty("latestDxa");
        Assert.Equal("2026-06-14", dxa.GetProperty("date").GetString());
        Assert.Equal(26.6, dxa.GetProperty("bodyFatPercent").GetDouble(), 2);
        Assert.Equal(78.925, dxa.GetProperty("weightKg").GetDouble(), 3);
    }

    [Fact]
    public async Task A_scan_logged_without_its_weight_takes_the_weigh_in_nearest_it()
    {
        using var app = App();
        await app.SeedAsync(database =>
        {
            var morning = Scale(new LocalDate(2026, 6, 14), 21.72);
            morning.WeightKg = 78.667;
            database.BodyMetrics.Add(morning);
            return Task.CompletedTask;
        });
        var client = app.Factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        await client.PostAsJsonAsync("/api/fitness/dxa-scans", new { date = "2026-06-14", bodyFatPercent = 26.6 }, ct);

        var summary = await client.GetFromJsonAsync<JsonElement>("/api/fitness/summary", ct);
        var dxa = summary.GetProperty("readiness").GetProperty("body").GetProperty("latestDxa");
        Assert.Equal(78.667, dxa.GetProperty("weightKg").GetDouble(), 3);
    }

    [Theory]
    [InlineData("2026-06-17", 20, "The scan date cannot be in the future.")]
    [InlineData("16 Dec", 20, "The scan date is yyyy-mm-dd.")]
    [InlineData("2026-06-14", 75, "Body fat is 2 to 60 percent.")]
    [InlineData("2026-06-14", 20, "The scan's weight is 30 to 250 kg.", 300.0)]
    public async Task An_impossible_scan_is_refused_with_the_reason(string date, double fat, string reason, double? weightKg = null)
    {
        using var app = App();
        var response = await app.Factory.CreateClient().PostAsJsonAsync(
            "/api/fitness/dxa-scans", new { date, bodyFatPercent = fat, weightKg }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(reason, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_heartbeat_orders_a_read_and_the_box_read_stores_the_scales_weigh_ins_once()
    {
        // The setup weight Withings dated 2018 rides along with June's.
        var old = Instant.FromUtc(2018, 6, 30, 21, 33).ToUnixTimeSeconds();
        var measures = Measures.Replace("\"grpid\":4,\"date\":1781494200", $"\"grpid\":4,\"date\":{old}", StringComparison.Ordinal);
        using var app = BoxApp();
        await app.SeedAsync(async d => await d.Database.EnsureCreatedAsync());
        await app.SeedAsync(d =>
        {
            // A body fat typed on the Log tab the day before stays.
            d.BodyMetrics.Add(new BodyMetric { Id = Guid.NewGuid(), Date = new LocalDate(2026, 6, 14), WeightKg = 80, BodyFatPercent = 20 });
            return Task.CompletedTask;
        });
        using var box = app.Factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        var first = await (await box.SendAsync(Post("/api/devbox/heartbeat", new { sessions = 0 }), ct)).Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.True(first.GetProperty("withings").GetBoolean());
        var second = await (await box.SendAsync(Post("/api/devbox/heartbeat", new { sessions = 0 }), ct)).Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.False(second.GetProperty("withings").GetBoolean());

        using var refused = await box.SendAsync(Post("/api/devbox/withings", new { measures }, "not-the-token"), ct);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);

        using var read = await box.SendAsync(Post("/api/devbox/withings", new { measures }), ct);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal("1 new or changed, 0 already here. Newest weigh-in 2026-06-15.",
            (await read.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("outcome").GetString());

        using (var scope = app.Factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<FitnessDbContext>();
            var metrics = await database.BodyMetrics.AsNoTracking().OrderBy(m => m.Date).ToListAsync(ct);
            Assert.Equal([new LocalDate(2026, 6, 14), new LocalDate(2026, 6, 15)], metrics.Select(m => m.Date));
            Assert.Equal((80.0, 20.0, (string?)null), (metrics[0].WeightKg, metrics[0].BodyFatPercent!.Value, metrics[0].BodyFatSource));
            Assert.Equal((79.25, 18.9, BodyFatCalibration.Withings), (metrics[1].WeightKg, metrics[1].BodyFatPercent!.Value, metrics[1].BodyFatSource));
            var state = await database.SyncStates.AsNoTracking().SingleAsync(s => s.Source == WithingsScaleImport.SyncSource, ct);
            Assert.NotNull(state.LastSuccessAt);
        }

        // The same answer again changes nothing: one row a day, no duplicates.
        using var again = await box.SendAsync(Post("/api/devbox/withings", new { measures }), ct);
        Assert.Equal("0 new or changed, 1 already here. Newest weigh-in 2026-06-15.",
            (await again.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("outcome").GetString());
    }

    [Theory]
    [InlineData("signed-out", null, "signed out of Withings")]
    [InlineData(null, "{\"status\":401,\"body\":{}}", "refused the box's session")]
    public async Task A_read_that_fails_is_recorded_and_stores_nothing(string? error, string? measures, string reason)
    {
        using var app = BoxApp();
        await app.SeedAsync(async d => await d.Database.EnsureCreatedAsync());
        using var box = app.Factory.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        using var failed = await box.SendAsync(Post("/api/devbox/withings", new { measures, error }), ct);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, failed.StatusCode);

        using var scope = app.Factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<FitnessDbContext>();
        var state = await database.SyncStates.AsNoTracking().SingleAsync(s => s.Source == WithingsScaleImport.SyncSource, ct);
        Assert.Null(state.LastSuccessAt);
        Assert.Contains(reason, state.LastOutcome, StringComparison.Ordinal);
        Assert.Empty(await database.BodyMetrics.ToListAsync(ct));
    }
}
