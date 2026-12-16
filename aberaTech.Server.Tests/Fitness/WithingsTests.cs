using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using aberaTech.Fitness.Sync;
using aberaTech.Fitness.Withings;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// The Withings scale read from Withings' own API, and the DXA scans that put
/// its body fat on the DXA scale. Neb, 2026-12-15: the Withings app writes body
/// fat to Apple Health only with a Withings+ subscription, so abera.tech reads
/// the scale's cloud directly.
/// </summary>
public sealed class WithingsTests
{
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
          {"grpid":4,"date":1781494200,"category":1,"measures":[{"value":80100,"type":1,"unit":-3}]}
         ]}}
        """;

    [Fact]
    public void A_measure_reads_as_value_times_ten_to_its_unit_and_goals_are_left_out()
    {
        var page = WithingsClient.ParseMeasures(Measures);

        Assert.Equal(3, page.Groups.Count);
        var last = page.Groups.Single(g => g.Taken == Instant.FromUnixTimeSeconds(1781520000));
        Assert.Equal(79.25, last.Measures[WithingsClient.Weight], 3);
        Assert.Equal(18.90, last.Measures[WithingsClient.FatRatio], 2);
        Assert.Equal("America/New_York", page.TimeZone);
        Assert.False(page.More);
    }

    [Fact]
    public void One_weigh_in_a_day_in_the_accounts_zone_the_last_step_of_the_morning()
    {
        var page = WithingsClient.ParseMeasures(Measures);
        var daily = WithingsWeighIns.Daily(page.Groups, page.TimeZone);

        Assert.Equal(
            [new ScaleWeighIn(new LocalDate(2026, 6, 14), 80.1, null), new ScaleWeighIn(new LocalDate(2026, 6, 15), 79.25, 18.9)],
            daily);
    }

    [Fact]
    public void A_refused_grant_says_to_connect_again()
    {
        var error = Assert.Throws<WithingsException>(() => WithingsClient.ParseTokens("""{"status":503,"error":"Invalid Params"}"""));
        Assert.Equal("Withings answered status 503.", error.Message);

        error = Assert.Throws<WithingsException>(() => WithingsClient.ParseMeasures("""{"status":401,"body":{}}"""));
        Assert.Equal("Withings refused the stored sign-in. Connect Withings again.", error.Message);
    }

    [Fact]
    public void A_token_answer_gives_the_rotated_refresh_token_and_the_user()
    {
        var tokens = WithingsClient.ParseTokens("""
            {"status":0,"body":{"userid":363,"access_token":"a1","refresh_token":"r2","scope":"user.metrics","expires_in":10800,"token_type":"Bearer"}}
            """);
        Assert.Equal(new WithingsTokens("a1", "r2", 10800, "363"), tokens);
    }

    [Fact]
    public void The_authorize_link_asks_for_body_metrics_only()
    {
        var url = WithingsClient.AuthorizeRedirect("client", "https://abera.tech/api/fitness/withings/callback", "sealed");
        Assert.Equal(
            "https://account.withings.com/oauth2_user/authorize2?response_type=code&client_id=client&scope=user.metrics"
            + "&redirect_uri=https%3A%2F%2Fabera.tech%2Fapi%2Ffitness%2Fwithings%2Fcallback&state=sealed",
            url);
    }

    [Fact]
    public void Withings_is_due_hourly()
    {
        var now = FitnessApp.Now;
        Assert.True(SyncSchedule.IsDue(SyncSchedule.WithingsSource, null, null, now));
        Assert.False(SyncSchedule.IsDue(SyncSchedule.WithingsSource, now - Duration.FromMinutes(59), now - Duration.FromMinutes(59), now));
        Assert.True(SyncSchedule.IsDue(SyncSchedule.WithingsSource, now - Duration.FromMinutes(60), now - Duration.FromMinutes(60), now));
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

    private static FitnessApp App(WithingsFake? fake = null) => new(builder =>
    {
        builder.UseSetting("Withings:ClientId", "client");
        builder.UseSetting("Withings:ClientSecret", "secret");
        builder.UseSetting("Admin:GoogleClientId", "test-client");
        builder.UseSetting("Admin:GoogleClientSecret", "test-secret");
        builder.UseSetting("Admin:AllowedEmails:0", "owner@example.com");
        if (fake is not null)
        {
            builder.ConfigureTestServices(services =>
                services.AddHttpClient<WithingsClient>().ConfigurePrimaryHttpMessageHandler(() => fake));
        }
    });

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

    [Theory]
    [InlineData("2026-06-17", 20, "The scan date cannot be in the future.")]
    [InlineData("16 Dec", 20, "The scan date is yyyy-mm-dd.")]
    [InlineData("2026-06-14", 75, "Body fat is 2 to 60 percent.")]
    public async Task An_impossible_scan_is_refused_with_the_reason(string date, double fat, string reason)
    {
        using var app = App();
        var response = await app.Factory.CreateClient().PostAsJsonAsync(
            "/api/fitness/dxa-scans", new { date, bodyFatPercent = fat }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(reason, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("/api/fitness/withings/callback?code=abc&state=forged")]
    [InlineData("/api/fitness/withings/callback?error=access_denied")]
    public async Task Without_the_owner_cookie_the_callback_answers_with_a_redirect_to_the_page(string path)
    {
        using var app = new FitnessApp(builder =>
        {
            builder.UseSetting("Fitness:DevelopmentOwner", "false");
            builder.UseSetting("Fitness:AllowedEmails:0", "owner@example.com");
            builder.UseSetting("Admin:GoogleClientId", "test-client");
            builder.UseSetting("Admin:GoogleClientSecret", "test-secret");
            builder.UseSetting("Admin:AllowedEmails:0", "owner@example.com");
            builder.UseSetting("Withings:ClientId", "client");
            builder.UseSetting("Withings:ClientSecret", "secret");
        });
        var client = app.Factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/fitness?withings=refused", response.Headers.Location?.OriginalString);

        var connect = await client.GetAsync(new Uri("/api/fitness/withings/connect", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, connect.StatusCode);
    }

    [Fact]
    public async Task A_sync_stores_the_scales_weigh_ins_keeps_the_rotated_token_and_drops_a_weigh_in_older_than_30_days()
    {
        // The setup weight Withings dated 2018 rides along with today's.
        var old = Instant.FromUtc(2018, 6, 30, 21, 33).ToUnixTimeSeconds();
        var fake = new WithingsFake(
            """{"status":0,"body":{"userid":363,"access_token":"a1","refresh_token":"rotated","expires_in":10800}}""",
            Measures.Replace("\"grpid\":4,\"date\":1781494200", $"\"grpid\":4,\"date\":{old}", StringComparison.Ordinal));
        using var app = App(fake);
        var ct = TestContext.Current.CancellationToken;

        await app.SeedAsync(database =>
        {
            var protector = app.Factory.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(WithingsSync.ProtectorPurpose);
            database.WithingsConnections.Add(new WithingsConnection { Id = 1, ProtectedRefreshToken = protector.Protect("first"), WithingsUserId = "363" });
            // A body fat typed on the Log tab the day before stays.
            database.BodyMetrics.Add(new BodyMetric { Id = Guid.NewGuid(), Date = new LocalDate(2026, 6, 14), WeightKg = 80, BodyFatPercent = 20 });
            return Task.CompletedTask;
        });

        var response = await app.Factory.CreateClient().PostAsync("/api/fitness/ingest/withings/sync", null, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("refresh_token=first", fake.Requests[0], StringComparison.Ordinal);
        Assert.Contains("lastupdate=", fake.Requests[1], StringComparison.Ordinal);

        using var scope = app.Factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<FitnessDbContext>();
        var metrics = await database.BodyMetrics.AsNoTracking().OrderBy(m => m.Date).ToListAsync(ct);
        Assert.Equal([new LocalDate(2026, 6, 14), new LocalDate(2026, 6, 15)], metrics.Select(m => m.Date));
        Assert.Equal((80.0, 20.0, (string?)null), (metrics[0].WeightKg, metrics[0].BodyFatPercent!.Value, metrics[0].BodyFatSource));
        Assert.Equal((79.25, 18.9, BodyFatCalibration.Withings), (metrics[1].WeightKg, metrics[1].BodyFatPercent!.Value, metrics[1].BodyFatSource));

        var connection = await database.WithingsConnections.AsNoTracking().SingleAsync(ct);
        var unsealed = app.Factory.Services.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector(WithingsSync.ProtectorPurpose).Unprotect(connection.ProtectedRefreshToken);
        Assert.Equal("rotated", unsealed);
        Assert.Equal(1781524800, connection.LastUpdate);

        var state = await database.SyncStates.AsNoTracking().SingleAsync(s => s.Source == SyncSchedule.WithingsSource, ct);
        Assert.Equal("1 new, 0 already here. Newest weigh-in 2026-06-15.", state.LastOutcome);
    }

    [Fact]
    public async Task A_sync_before_connecting_says_so_and_records_nothing()
    {
        using var app = App(new WithingsFake("{}", "{}"));
        var response = await app.Factory.CreateClient().PostAsync("/api/fitness/ingest/withings/sync", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal(WithingsSync.NotConnected, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>Answers the token call, then the measure call, and keeps what each request sent.</summary>
    internal sealed class WithingsFake(string token, string measures) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            var body = request.RequestUri!.AbsolutePath.EndsWith("/oauth2", StringComparison.Ordinal) ? token : measures;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        }
    }
}
