using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using aberaTech.Fitness.Api;
using aberaTech.Fitness.Data;
using aberaTech.Server.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// Every fitness route, from the entry point inward, in production's shape:
/// Google sign-in configured and one address on the allowlist. A visitor with
/// no session is told to sign in, a visitor with a Google account that is not
/// the athlete's is refused, and the athlete gets the route's real answer.
/// </summary>
/// <remarks>
/// Health data, so the refusals are the point: the id in a route is never
/// enough, and neither is being signed in. The happy paths are here too, so
/// that a route cannot go dark (or start answering 500) without a test
/// noticing, and so that every route in the table has at least one caller.
/// </remarks>
public sealed class FitnessRouteAuthorizationTests : IAsyncLifetime
{
    private const string Owner = "owner@example.com";
    private const string Stranger = "someone.else@example.com";

    private static readonly Guid Ruck = FitnessSeed.Id(1, 5);
    private static readonly Guid Run = FitnessSeed.Id(1, 7);
    private static readonly Guid Lift = FitnessSeed.Id(1, 1);
    private static readonly Guid OldAft = FitnessSeed.Id(8, 1);
    private static readonly Guid ScoredPrediction = FitnessSeed.Id(9, 1);
    private static readonly Guid PendingPrediction = FitnessSeed.Id(9, 2);

    private readonly FitnessApp _app = new(SignInRequired);

    public async ValueTask InitializeAsync() => await _app.SeedAsync(FitnessSeed.AthleteAsync);

    public ValueTask DisposeAsync()
    {
        _app.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>Every route the fitness surface maps, with a real id where one is taken.</summary>
    public static IEnumerable<object[]> Routes =>
    [
        ["GET", "/api/fitness/summary"],
        ["GET", "/api/fitness/digest"],
        ["GET", "/api/fitness/plan"],
        ["GET", "/api/fitness/citations"],
        ["GET", "/api/fitness/factors"],
        ["GET", "/api/fitness/goals"],
        ["GET", "/api/fitness/predictions?weeklyHours=6&compliance=0.9"],
        ["GET", "/api/fitness/predictions/goal?distanceMeters=3218.688&targetSeconds=840&monthsAvailable=6"],
        ["POST", "/api/fitness/import"],
        ["GET", "/api/fitness/activities"],
        ["PUT", $"/api/fitness/activities/{FitnessSeed.Id(1, 5)}/load"],
        ["DELETE", $"/api/fitness/activities/{FitnessSeed.Id(1, 1)}"],
        ["POST", "/api/fitness/aft"],
        ["DELETE", $"/api/fitness/aft/{FitnessSeed.Id(8, 1)}"],
        ["PATCH", "/api/fitness/settings"],
        ["GET", "/api/fitness/thresholds"],
        ["POST", "/api/fitness/races"],
        ["DELETE", $"/api/fitness/races/{Guid.Empty}"],
        ["POST", "/api/fitness/places"],
        ["DELETE", $"/api/fitness/places/{Guid.Empty}"],
        ["POST", "/api/fitness/thresholds"],
        ["DELETE", $"/api/fitness/thresholds/{Guid.Empty}"],
        ["POST", "/api/fitness/body-metrics"],
        ["PUT", "/api/fitness/goals"],
        ["DELETE", "/api/fitness/goals/two-mile"],
        ["GET", "/api/fitness/ingest"],
        ["POST", "/api/fitness/ingest/hevy/sync"],
        ["POST", "/api/fitness/ingest/intervals-icu/sync"],
        ["GET", "/api/fitness/model"],
        ["POST", "/api/fitness/solve"],
        ["GET", "/api/fitness/calculator/equivalents?distanceMeters=42195&seconds=10200"],
        ["GET", "/api/fitness/calculator/intervals?vdot=57&repMeters=400&reps=8"],
        ["GET", "/api/fitness/race-paces"],
        ["POST", "/api/fitness/surface"],
        ["POST", "/api/fitness/measure"],
        ["GET", "/api/fitness/predictions/locked"],
        ["POST", "/api/fitness/predictions/locked"],
        ["POST", $"/api/fitness/predictions/locked/{FitnessSeed.Id(9, 2)}/actual"],
        ["DELETE", $"/api/fitness/predictions/locked/{FitnessSeed.Id(9, 1)}"],
        ["GET", "/api/fitness/predictions/filings"],
        ["POST", "/api/fitness/predictions/filings"],
        ["PUT", $"/api/fitness/predictions/filings/{FitnessSeed.Id(9, 3)}/notion"],
        ["GET", "/api/progress/plan"],
        ["PUT", "/api/progress/plan"],
        ["GET", "/api/progress/planner"],
        ["PUT", "/api/progress/planner"]
    ];

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task A_visitor_with_no_session_is_told_to_sign_in(string method, string path)
    {
        using var visitor = _app.Factory.CreateClient();

        using var response = await Send(visitor, method, path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task A_google_account_that_is_not_the_athlete_is_refused(string method, string path)
    {
        using var stranger = Stranger_();

        using var response = await Send(stranger, method, path);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task The_identity_route_is_the_one_a_visitor_may_read()
    {
        using var visitor = _app.Factory.CreateClient();

        var me = await visitor.GetFromJsonAsync<JsonElement>("/api/fitness/me");

        Assert.True(me.GetProperty("configured").GetBoolean());
        Assert.False(me.GetProperty("signedIn").GetBoolean());

        using var owner = Owner_();
        var self = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/me");
        Assert.True(self.GetProperty("signedIn").GetBoolean());
    }

    [Fact]
    public async Task Only_the_owner_is_told_which_sources_are_connected()
    {
        // This deployment has a Hevy key and an intervals.icu key
        // (SignInRequired). Which integrations a site runs is the owner's
        // to know. A visitor and a stranger get the same fields, all false.
        using var visitor = _app.Factory.CreateClient();
        using var stranger = Stranger_();
        foreach (var client in new[] { visitor, stranger })
        {
            var me = await client.GetFromJsonAsync<JsonElement>("/api/fitness/me");
            Assert.False(me.GetProperty("signedIn").GetBoolean());
            Assert.False(me.GetProperty("hevyApi").GetBoolean());
            Assert.False(me.GetProperty("intervalsIcu").GetBoolean());
            Assert.False(me.GetProperty("oneDrive").GetBoolean());
        }

        using var owner = Owner_();
        var self = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/me");
        Assert.True(self.GetProperty("hevyApi").GetBoolean());
        Assert.True(self.GetProperty("intervalsIcu").GetBoolean());
        Assert.False(self.GetProperty("oneDrive").GetBoolean());
    }

    // ------------------------------------------------------------ user B and user A's objects

    [Fact]
    public async Task A_stranger_cannot_delete_the_athletes_activity()
    {
        using var stranger = Stranger_();
        using var owner = Owner_();
        var before = await ActivityCountAsync(owner);

        using var refused = await stranger.DeleteAsync($"/api/fitness/activities/{Lift}");

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(before, await ActivityCountAsync(owner));
    }

    [Fact]
    public async Task A_stranger_cannot_write_a_load_onto_the_athletes_ruck()
    {
        using var stranger = Stranger_();
        using var owner = Owner_();

        using var refused = await stranger.PutAsJsonAsync($"/api/fitness/activities/{Ruck}/load", new { loadKg = 20 });

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Null((await ActivityAsync(owner, Ruck)).GetProperty("loadKg").Deserialize<double?>());
    }

    [Fact]
    public async Task A_stranger_cannot_delete_the_athletes_test_result()
    {
        using var stranger = Stranger_();

        using var refused = await stranger.DeleteAsync($"/api/fitness/aft/{OldAft}");

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(2, await CountAsync(database => database.AftResults.CountAsync()));
    }

    [Fact]
    public async Task A_stranger_can_neither_score_nor_delete_the_athletes_prediction()
    {
        using var stranger = Stranger_();
        using var owner = Owner_();

        using var scored = await stranger.PostAsJsonAsync(
            $"/api/fitness/predictions/locked/{PendingPrediction}/actual", new { actualSeconds = 2390 });
        using var deleted = await stranger.DeleteAsync($"/api/fitness/predictions/locked/{ScoredPrediction}");

        Assert.Equal(HttpStatusCode.Forbidden, scored.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, deleted.StatusCode);

        var ledger = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/predictions/locked");
        Assert.Equal(2, ledger.GetArrayLength());
        // Still unanswered: the ledger dates itself by the real clock, so the
        // seeded prediction reads as due rather than pending, but never scored.
        Assert.NotEqual("scored", Prediction(ledger, PendingPrediction).GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, Prediction(ledger, PendingPrediction).GetProperty("actualSeconds").ValueKind);
    }

    [Fact]
    public async Task A_stranger_cannot_read_a_document_the_athlete_saved()
    {
        using var owner = Owner_();
        using var stranger = Stranger_();
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PutAsync("/api/progress/plan", Json("{\"notes\":\"mine\"}"))).StatusCode);

        using var refused = await stranger.GetAsync("/api/progress/plan");

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.DoesNotContain("mine", await refused.Content.ReadAsStringAsync());
    }

    // ------------------------------------------------------------ the athlete's own answers

    [Fact]
    public async Task Citations_list_every_model_with_its_source()
    {
        using var owner = Owner_();

        var citations = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/citations");

        Assert.True(citations.GetArrayLength() >= 8);
        Assert.All(citations.EnumerateArray(), citation => Assert.False(string.IsNullOrWhiteSpace(citation.GetProperty("work").GetString())));
    }

    [Fact]
    public async Task Each_model_factor_is_a_switch_that_saves_and_refuses_a_name_it_does_not_know()
    {
        using var owner = Owner_();

        var before = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/factors");
        Assert.Equal(aberaTech.Fitness.Domain.ModelFactors.All.Count, before.GetArrayLength());
        // Every factor has a source behind it, so every one starts on.
        Assert.All(before.EnumerateArray(), f => Assert.True(f.GetProperty("on").GetBoolean()));
        // Trainability explains itself: his number, the study's scale, and the reasoning.
        var trainability = before.EnumerateArray().Single(f => f.GetProperty("id").GetString() == aberaTech.Fitness.Domain.ModelFactors.Trainability);
        Assert.Contains(trainability.GetProperty("steps").EnumerateArray(), r => r.GetProperty("label").GetString() == "What your data says");
        Assert.Equal(6, trainability.GetProperty("scale").GetArrayLength());
        Assert.Contains(trainability.GetProperty("about").EnumerateArray(), n => n.GetProperty("sourceUrl").GetString()?.Contains("28133739") == true);
        Assert.All(before.EnumerateArray(), f => Assert.False(string.IsNullOrWhiteSpace(f.GetProperty("source").GetString())));

        using var off = await owner.PatchAsJsonAsync("/api/fitness/settings", new { disabledFactors = new[] { aberaTech.Fitness.Domain.ModelFactors.Ageing } });
        Assert.Equal(HttpStatusCode.NoContent, off.StatusCode);
        var after = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/factors");
        Assert.False(after.EnumerateArray().Single(f => f.GetProperty("id").GetString() == aberaTech.Fitness.Domain.ModelFactors.Ageing).GetProperty("on").GetBoolean());
        Assert.True(after.EnumerateArray().Single(f => f.GetProperty("id").GetString() == aberaTech.Fitness.Domain.ModelFactors.PastPeak).GetProperty("on").GetBoolean());

        using var unknown = await owner.PatchAsJsonAsync("/api/fitness/settings", new { disabledFactors = new[] { "luck" } });
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
    }

    [Fact]
    public async Task The_training_week_and_the_trainability_card_read_one_responsiveness()
    {
        // On 2026-12-14 the Forecast's training week used the least-squares
        // 1.09 and the trainability card the posterior's 1.01. Both read the
        // posterior median now, so the week's ceiling is the card's middle row.
        using var owner = Owner_();
        var factors = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/factors");
        var hours = double.Parse(
            System.Text.RegularExpressions.Regex.Match(
                factors.EnumerateArray()
                    .Single(f => f.GetProperty("id").GetString() == aberaTech.Fitness.Domain.ModelFactors.Trainability)
                    .GetProperty("steps").EnumerateArray()
                    .Single(r => r.GetProperty("label").GetString()!.StartsWith("Middle, ", StringComparison.Ordinal))
                    .GetProperty("expression").GetString()!,
                @"your ([\d.]+) h week").Groups[1].Value,
            System.Globalization.CultureInfo.InvariantCulture);
        var middle = factors.EnumerateArray()
            .Single(f => f.GetProperty("id").GetString() == aberaTech.Fitness.Domain.ModelFactors.Trainability)
            .GetProperty("steps").EnumerateArray()
            .Single(r => r.GetProperty("label").GetString()!.StartsWith("Middle, ", StringComparison.Ordinal));
        var median = double.Parse(
            middle.GetProperty("label").GetString()!["Middle, ".Length..],
            System.Globalization.CultureInfo.InvariantCulture);

        // The week the page opens on: the saved running hours, with the
        // lifting the log shows, as the Forecast tab sends it.
        var logged = await owner.GetFromJsonAsync<JsonElement>(
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"/api/fitness/predictions?weeklyHours={hours}&compliance=1"));
        var strength = Math.Round(logged.GetProperty("measured").GetProperty("strengthHours").GetDouble(), 2);
        var prediction = await owner.GetFromJsonAsync<JsonElement>(
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"/api/fitness/predictions?weeklyHours={hours}&strengthHours={strength}&compliance=1"));
        var fit = prediction.GetProperty("fit");

        Assert.Equal(median, fit.GetProperty("responsiveness").GetDouble(), precision: 2);
        Assert.True(fit.GetProperty("responsivenessLow").GetDouble() < median);
        Assert.True(fit.GetProperty("responsivenessHigh").GetDouble() > median);
        Assert.Contains(fit.GetProperty("steps").EnumerateArray(), s =>
            s.GetProperty("label").GetString() == "Responsiveness"
            && s.GetProperty("expression").GetString()!.Contains("posterior draws", StringComparison.Ordinal));
        Assert.Contains(
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"VDOT {prediction.GetProperty("ceiling").GetDouble():0.0}"),
            middle.GetProperty("expression").GetString());
    }

    [Fact]
    public async Task Every_route_that_shows_a_model_parameter_shows_the_same_one()
    {
        // Neb's rule "One model, one set of inputs": views of one model never
        // disagree. On 2026-12-14 the Forecast read responsiveness 1.09 and
        // approach rate 0.132 while the solver read 1.01 and 0.066. Each route
        // below states the parameters in its own shape. They must agree.
        using var owner = Owner_();
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        static double Lead(string text) => double.Parse(
            System.Text.RegularExpressions.Regex.Match(text, @"-?\d+\.\d+").Value,
            System.Globalization.CultureInfo.InvariantCulture);

        var model = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/model");
        double Median(string name) => model.GetProperty("parameters").EnumerateArray()
            .Single(p => p.GetProperty("name").GetString() == name).GetProperty("median").GetDouble();
        var r = Median("Responsiveness");
        var k = Median("Approach rate");

        var sources = new List<(string Where, double R, double? K)>();

        var factors = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/factors");
        var card = factors.EnumerateArray()
            .Single(f => f.GetProperty("id").GetString() == aberaTech.Fitness.Domain.ModelFactors.Trainability)
            .GetProperty("steps").EnumerateArray().ToArray();
        sources.Add(("trainability card, Middle row",
            Lead(card.Single(row => row.GetProperty("label").GetString()!.StartsWith("Middle, ", StringComparison.Ordinal)).GetProperty("label").GetString()!),
            null));
        sources.Add(("trainability card, what your data says",
            Lead(card.Single(row => row.GetProperty("label").GetString() == "What your data says").GetProperty("value").GetString()!),
            null));

        var prediction = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/predictions?weeklyHours=7&compliance=1");
        var fit = prediction.GetProperty("fit");
        sources.Add(("Forecast fit", fit.GetProperty("responsiveness").GetDouble(), fit.GetProperty("ratePerMonth").GetDouble()));
        foreach (var source in new[] { ("Forecast trace", prediction.GetProperty("steps")),
                     ("Forecast fit trace", fit.GetProperty("steps")) })
        {
            var steps = source.Item2.EnumerateArray().ToArray();
            var rStep = steps.SingleOrDefault(s => s.GetProperty("label").GetString() == "Responsiveness");
            var kStep = steps.SingleOrDefault(s => s.GetProperty("label").GetString() == "Approach rate k");
            if (rStep.ValueKind == JsonValueKind.Undefined) continue;
            sources.Add((source.Item1, Lead(rStep.GetProperty("value").GetString()!),
                kStep.ValueKind == JsonValueKind.Undefined ? null : Lead(kStep.GetProperty("value").GetString()!)));
        }

        var goal = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/predictions/goal?distanceMeters=3200&targetSeconds=570&monthsAvailable=24");
        var goalSteps = goal.GetProperty("steps").EnumerateArray().ToArray();
        sources.Add(("goal feasibility trace",
            Lead(goalSteps.First(s => s.GetProperty("label").GetString() == "Responsiveness").GetProperty("value").GetString()!),
            Lead(goalSteps.First(s => s.GetProperty("label").GetString() == "Approach rate k").GetProperty("value").GetString()!)));

        Assert.True(sources.Count >= 5, string.Join(", ", sources.Select(s => s.Where)));
        Assert.All(sources, source =>
        {
            Assert.True(Math.Abs(source.R - r) < 0.006,
                string.Create(culture, $"{source.Where} shows responsiveness {source.R:0.000}, the solver {r:0.000}"));
            if (source.K is { } rate)
            {
                Assert.True(Math.Abs(rate - k) < 0.00006,
                    string.Create(culture, $"{source.Where} shows approach rate {rate:0.0000}, the solver {k:0.0000}"));
            }
        });
    }

    [Fact]
    public async Task Predictions_answer_a_named_week_and_refuse_an_impossible_one()
    {
        using var owner = Owner_();

        using var week = await owner.GetAsync("/api/fitness/predictions?weeklyHours=6&compliance=0.9");
        using var zones = await owner.GetAsync("/api/fitness/predictions?easyHours=4&thresholdHours=1&compliance=0.9");
        using var impossible = await owner.GetAsync("/api/fitness/predictions?weeklyHours=6&compliance=2");
        using var unnamed = await owner.GetAsync("/api/fitness/predictions?compliance=0.9");

        Assert.Equal(HttpStatusCode.OK, week.StatusCode);
        Assert.Equal(HttpStatusCode.OK, zones.StatusCode);
        Assert.Equal("application/json", week.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.BadRequest, impossible.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unnamed.StatusCode);
    }

    [Fact]
    public async Task A_goal_is_answered_over_any_distance_and_refused_out_of_range()
    {
        using var owner = Owner_();

        using var goal = await owner.GetAsync("/api/fitness/predictions/goal?distanceMeters=3218.688&targetSeconds=840&monthsAvailable=6");
        using var noTime = await owner.GetAsync("/api/fitness/predictions/goal?distanceMeters=3218.688&targetSeconds=840&monthsAvailable=0");

        Assert.Equal(HttpStatusCode.OK, goal.StatusCode);
        Assert.Contains("verdict", await goal.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, noTime.StatusCode);
    }

    [Fact]
    public async Task Activities_are_the_newest_fifty_and_say_how_many_there_are()
    {
        using var owner = Owner_();

        var page = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/activities");

        Assert.Equal(50, page.GetProperty("limit").GetInt32());
        Assert.Equal(50, page.GetProperty("activities").GetArrayLength());
        Assert.True(page.GetProperty("total").GetInt32() > 50);
    }

    [Fact]
    public async Task A_load_is_written_onto_a_ruck_and_only_a_ruck()
    {
        using var owner = Owner_();

        using var written = await owner.PutAsJsonAsync($"/api/fitness/activities/{Ruck}/load", new { loadKg = 20 });
        using var onARun = await owner.PutAsJsonAsync($"/api/fitness/activities/{Run}/load", new { loadKg = 20 });
        using var tooHeavy = await owner.PutAsJsonAsync($"/api/fitness/activities/{Ruck}/load", new { loadKg = 500 });
        using var unknown = await owner.PutAsJsonAsync($"/api/fitness/activities/{Guid.NewGuid()}/load", new { loadKg = 20 });

        Assert.Equal(HttpStatusCode.NoContent, written.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, onARun.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooHeavy.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(20, (await ActivityAsync(owner, Ruck)).GetProperty("loadKg").GetDouble());
    }

    [Fact]
    public async Task A_fitness_test_is_stored_and_scored_and_can_be_taken_back()
    {
        using var owner = Owner_();
        var result = new
        {
            date = "2026-06-01",
            deadliftKg = 140,
            handReleasePushUps = 40,
            sprintDragCarrySeconds = 100,
            plankSeconds = 180,
            twoMileSeconds = 900
        };

        using var scored = await owner.PostAsJsonAsync("/api/fitness/aft", result);
        using var undated = await owner.PostAsJsonAsync("/api/fitness/aft", new { deadliftKg = 140 });

        Assert.Equal(HttpStatusCode.OK, scored.StatusCode);
        Assert.Contains("events", await scored.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, undated.StatusCode);
        Assert.Equal(3, await CountAsync(database => database.AftResults.CountAsync()));

        using var deleted = await owner.DeleteAsync($"/api/fitness/aft/{OldAft}");
        using var gone = await owner.DeleteAsync($"/api/fitness/aft/{OldAft}");

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.Equal(2, await CountAsync(database => database.AftResults.CountAsync()));
    }

    [Fact]
    public async Task A_bad_import_is_undone_from_the_page()
    {
        using var owner = Owner_();
        var before = await ActivityCountAsync(owner);

        using var deleted = await owner.DeleteAsync($"/api/fitness/activities/{Lift}");
        using var gone = await owner.DeleteAsync($"/api/fitness/activities/{Lift}");

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.Equal(before - 1, await ActivityCountAsync(owner));
        Assert.Equal(0, await CountAsync(database => database.Set<StrengthSet>().CountAsync(set => set.ActivityId == Lift)));
    }

    private static string Day(int offset) =>
        FitnessApp.Now.InUtc().Date.PlusDays(offset).ToString("yyyy-MM-dd", null);

    private async Task<(AthleteSettings Settings, List<ThresholdEntry> Entries)> ThresholdStateAsync()
    {
        using var scope = _app.Factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<FitnessDbContext>();
        return (
            await database.Settings.AsNoTracking().SingleAsync(),
            await database.Thresholds.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task A_threshold_is_logged_alone_and_the_newest_test_is_in_use()
    {
        using var owner = Owner_();

        using var pace = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "lt-pace", value = 340.0, measuredOn = Day(-2) });
        var afterPace = await ThresholdStateAsync();

        // An older test, logged for the record, stays out of use.
        using var older = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "lt-pace", value = 360.0, measuredOn = Day(-30) });
        var afterOlder = await ThresholdStateAsync();

        Assert.Equal(HttpStatusCode.OK, pace.StatusCode);
        Assert.Equal(HttpStatusCode.OK, older.StatusCode);
        Assert.Equal(340, afterPace.Settings.LtSecondsPerKm);
        Assert.Equal(150, afterPace.Settings.ReferenceHr);
        Assert.Equal(172, afterPace.Settings.LtHr);
        Assert.Equal(340, afterOlder.Settings.LtSecondsPerKm);
        Assert.Equal(2, afterOlder.Entries.Count);

        var list = await owner.GetFromJsonAsync<List<ThresholdEntryDto>>("/api/fitness/thresholds");
        Assert.Equal([340.0, 360.0], list!.Select(e => e.Value));
        Assert.Equal([true, false], list!.Select(e => e.Current));
    }

    [Fact]
    public async Task A_threshold_nobody_has_or_out_of_order_is_refused()
    {
        using var owner = Owner_();

        using var low = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "aet-hr", value = 30.0, measuredOn = Day(-1) });
        using var belowAet = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "lt-hr", value = 145.0, measuredOn = Day(-1) });
        using var future = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "aet-hr", value = 150.0, measuredOn = Day(5) });
        using var undated = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "aet-hr", value = 150.0, measuredOn = "" });
        using var unknown = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "vo2", value = 50.0, measuredOn = Day(-1) });

        Assert.All(
            [low, belowAet, future, undated, unknown],
            response => Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode));
        Assert.Empty((await ThresholdStateAsync()).Entries);
    }

    [Fact]
    public async Task Removing_a_wrong_entry_brings_the_one_before_back()
    {
        using var owner = Owner_();

        using var first = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "aet-hr", value = 152.0, measuredOn = Day(-20) });
        using var wrong = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "aet-hr", value = 165.0, measuredOn = Day(-1) });
        var wrongId = (await ThresholdStateAsync()).Entries.Single(e => e.Value == 165).Id;
        var firstId = (await ThresholdStateAsync()).Entries.Single(e => e.Value == 152).Id;

        using var removed = await owner.DeleteAsync($"/api/fitness/thresholds/{wrongId}");
        var after = await ThresholdStateAsync();
        using var last = await owner.DeleteAsync($"/api/fitness/thresholds/{firstId}");

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(152, after.Settings.ReferenceHr);
        Assert.Equal(HttpStatusCode.BadRequest, last.StatusCode);
    }

    [Fact]
    public async Task A_max_heart_rate_is_logged_with_its_date_and_source_and_kept()
    {
        using var owner = Owner_();

        using var first = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "max-hr", value = 188.0, measuredOn = Day(-40), source = "highest recorded" });
        using var newer = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "max-hr", value = 190.0, measuredOn = Day(-3), source = "max test" });
        var state = await ThresholdStateAsync();

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, newer.StatusCode);
        // Logging a max moves neither threshold the zones read.
        Assert.Equal(150, state.Settings.ReferenceHr);
        Assert.Equal(172, state.Settings.LtHr);
        Assert.Equal(270, state.Settings.LtSecondsPerKm);

        var list = await owner.GetFromJsonAsync<List<ThresholdEntryDto>>("/api/fitness/thresholds");
        Assert.Equal([190.0, 188.0], list!.Select(e => e.Value));
        Assert.Equal([true, false], list!.Select(e => e.Current));
        Assert.Equal(["max test", "highest recorded"], list!.Select(e => e.Source));

        // Removing the newest brings the one before back, and the last can go too.
        using var removed = await owner.DeleteAsync($"/api/fitness/thresholds/{list![0].Id}");
        var after = await owner.GetFromJsonAsync<List<ThresholdEntryDto>>("/api/fitness/thresholds");
        using var last = await owner.DeleteAsync($"/api/fitness/thresholds/{list![1].Id}");

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal([true], after!.Select(e => e.Current));
        Assert.Equal(HttpStatusCode.NoContent, last.StatusCode);
    }

    [Fact]
    public async Task A_max_heart_rate_at_or_under_the_lt_heart_rate_is_refused()
    {
        using var owner = Owner_();

        // The seeded LT heart rate is 172.
        using var under = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "max-hr", value = 170.0, measuredOn = Day(-1) });
        using var equal = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "max-hr", value = 172.0, measuredOn = Day(-1) });
        using var fraction = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "max-hr", value = 188.5, measuredOn = Day(-1) });
        using var nobody = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "max-hr", value = 230.0, measuredOn = Day(-1) });
        var message = await under.Content.ReadAsStringAsync();

        Assert.All(
            [under, equal, fraction, nobody],
            response => Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode));
        Assert.Contains("max heart rate (170)", message, StringComparison.Ordinal);
        Assert.Contains("LT heart rate (172)", message, StringComparison.Ordinal);
        Assert.Empty((await ThresholdStateAsync()).Entries);

        // With a max on file, an LT heart rate at or above it is refused too.
        using var max = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "max-hr", value = 190.0, measuredOn = Day(-1) });
        using var above = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "lt-hr", value = 195.0, measuredOn = Day(-1) });
        using var below = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "lt-hr", value = 175.0, measuredOn = Day(-1) });

        Assert.Equal(HttpStatusCode.OK, max.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, above.StatusCode);
        Assert.Equal(HttpStatusCode.OK, below.StatusCode);
    }

    [Fact]
    public async Task The_race_paces_answer_the_ten_distances_with_their_math_and_sources()
    {
        using var owner = Owner_();

        var answer = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/race-paces");

        var summary = await SummaryAsync(owner);
        Assert.Equal(summary.GetProperty("anchor").GetProperty("vdot").GetDouble(), answer.GetProperty("vdot").GetDouble(), 6);
        // No incline is saved for this athlete, so the belt speed is at 1%.
        Assert.Equal(1, answer.GetProperty("inclinePercent").GetDouble());
        Assert.Equal(270, answer.GetProperty("ltSecondsPerKm").GetDouble());
        Assert.Equal(172, answer.GetProperty("ltHr").GetInt32());
        Assert.Equal(150, answer.GetProperty("aetHr").GetInt32());
        Assert.Equal(JsonValueKind.Null, answer.GetProperty("maxHeartRate").ValueKind);

        var rows = answer.GetProperty("rows").EnumerateArray().ToArray();
        Assert.Equal(
            ["1,500 m", "1 mile", "3,200 m", "2 mile", "5 km", "5 mile", "10 km", "10 mile", "Half marathon", "Marathon"],
            rows.Select(r => r.GetProperty("label").GetString()));
        var marathon = rows[^1];
        Assert.True(marathon.GetProperty("marathon").GetBoolean());
        Assert.Equal(JsonValueKind.Null, marathon.GetProperty("heartRate").ValueKind);
        Assert.Equal(
            3600 / marathon.GetProperty("secPerKm").GetDouble() / 1.045,
            marathon.GetProperty("beltKmh").GetDouble(),
            6);
        Assert.Equal("M", marathon.GetProperty("nearest").GetProperty("zone").GetString());
        Assert.NotEmpty(answer.GetProperty("steps").EnumerateArray());
        var sources = answer.GetProperty("sources").EnumerateArray()
            .Select(s => s.GetProperty("id").GetString()).ToArray();
        Assert.Contains("daniels-vdot", sources);
        Assert.Contains("daniels-intensities", sources);
        Assert.Contains("acsm-running-equation", sources);
        Assert.Contains("esteve-lanao-race-heart-rate", sources);
    }

    [Fact]
    public async Task A_logged_max_heart_rate_and_a_saved_incline_reach_the_race_paces()
    {
        using var owner = Owner_();
        using var max = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "max-hr", value = 190.0, measuredOn = Day(-3), source = "max test" });
        await _app.SeedAsync(async database =>
        {
            (await database.Settings.SingleAsync()).TreadmillGradePercent = 2;
            await database.SaveChangesAsync();
        });

        var answer = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/race-paces");

        var logged = answer.GetProperty("maxHeartRate");
        Assert.Equal(190, logged.GetProperty("value").GetInt32());
        Assert.Equal(Day(-3), logged.GetProperty("measuredOn").GetString());
        Assert.Equal("max test", logged.GetProperty("source").GetString());
        Assert.Equal(2, answer.GetProperty("inclinePercent").GetDouble());

        var marathon = answer.GetProperty("rows").EnumerateArray().Last();
        var heartRate = marathon.GetProperty("heartRate");
        Assert.Equal("estimated", heartRate.GetProperty("kind").GetString());
        var seconds = marathon.GetProperty("seconds").GetDouble();
        Assert.Equal(
            (int)Math.Round(190 * (93.819 - 50.250 * seconds / 86_400) / 100, MidpointRounding.AwayFromZero),
            heartRate.GetProperty("average").GetInt32());
        Assert.Equal(179, heartRate.GetProperty("peak").GetInt32());
        Assert.Equal(
            3600 / marathon.GetProperty("secPerKm").GetDouble() / 1.09,
            marathon.GetProperty("beltKmh").GetDouble(),
            6);
    }

    /// <summary>
    /// A 10 km entered by hand 5 days ago in 45:00, and the watch recording of
    /// a run that day. The recording carries no test name, as a certified
    /// course logged at its course distance does not.
    /// </summary>
    private async Task<JsonElement> TenKmRowAfterAsync(HttpClient owner, Action<Activity> shape)
    {
        using var max = await owner.PostAsJsonAsync("/api/fitness/thresholds", new { kind = "max-hr", value = 190.0, measuredOn = Day(-3), source = "max test" });
        using var raced = await owner.PostAsJsonAsync("/api/fitness/races", new
        {
            date = Day(-5), name = "Certified 10 km", distanceMeters = 10_000.0, seconds = 2700.0, altitudeMeters = 0.0,
        });
        await _app.SeedAsync(async database =>
        {
            var run = new Activity
            {
                Id = Guid.NewGuid(),
                Source = "test",
                Sport = "run",
                Name = "Morning Run",
                StartedAt = FitnessApp.Now.InUtc().Date.PlusDays(-5).AtMidnight().InUtc().ToInstant() + Duration.FromHours(12),
                DurationSeconds = 2700.4,
                DistanceMeters = 9_870,
                AverageHr = 171,
                MaxHr = 183,
            };
            shape(run);
            database.Activities.Add(run);
            await database.SaveChangesAsync();
        });

        var answer = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/race-paces");
        return answer.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("label").GetString() == "10 km");
    }

    [Fact]
    public async Task A_race_entered_by_hand_reads_its_heart_rate_from_the_recording_of_that_run()
    {
        using var owner = Owner_();

        var heartRate = (await TenKmRowAfterAsync(owner, _ => { })).GetProperty("heartRate");

        Assert.Equal("measured", heartRate.GetProperty("kind").GetString());
        Assert.Equal(171, heartRate.GetProperty("average").GetInt32());
        Assert.Equal(183, heartRate.GetProperty("peak").GetInt32());
    }

    [Fact]
    public async Task The_recording_of_an_entered_race_is_read_between_its_warm_up_and_its_cool_down()
    {
        using var owner = Owner_();

        var row = await TenKmRowAfterAsync(owner, run =>
        {
            run.DurationSeconds = 4500;
            run.DistanceMeters = 14_000;
            run.AverageHr = 160;
            run.Laps.Add(new Lap { Id = Guid.NewGuid(), ActivityId = run.Id, Index = 0, Seconds = 900, DistanceMeters = 2000, AverageHr = 140, Intensity = "warmup" });
            run.Laps.Add(new Lap { Id = Guid.NewGuid(), ActivityId = run.Id, Index = 1, Seconds = 2701, DistanceMeters = 9_870, AverageHr = 172, Intensity = "active" });
            run.Laps.Add(new Lap { Id = Guid.NewGuid(), ActivityId = run.Id, Index = 2, Seconds = 899, DistanceMeters = 2130, AverageHr = 150, Intensity = "cooldown" });
        });

        var heartRate = row.GetProperty("heartRate");
        Assert.Equal("measured", heartRate.GetProperty("kind").GetString());
        Assert.Equal(172, heartRate.GetProperty("average").GetInt32());
    }

    [Theory]
    [InlineData(2760.0, 0)]
    [InlineData(2700.4, 2)]
    public async Task A_run_that_is_not_the_entered_race_leaves_its_heart_rate_an_estimate(double seconds, int dayOff)
    {
        using var owner = Owner_();

        var row = await TenKmRowAfterAsync(owner, run =>
        {
            run.DurationSeconds = seconds;
            run.StartedAt += Duration.FromDays(dayOff);
        });

        var heartRate = row.GetProperty("heartRate");
        Assert.Equal("estimated", heartRate.GetProperty("kind").GetString());
        Assert.Equal(
            (int)Math.Round(190 * (93.819 - 50.250 * 2700 / 86_400) / 100, MidpointRounding.AwayFromZero),
            heartRate.GetProperty("average").GetInt32());
    }

    private async Task<JsonElement> SummaryAsync(HttpClient owner) =>
        await owner.GetFromJsonAsync<JsonElement>("/api/fitness/summary");

    [Fact]
    public async Task A_race_entered_by_hand_becomes_the_anchor_and_can_be_taken_back()
    {
        using var owner = Owner_();

        // The seed's newest test is an AFT 30 days ago; this 10K is newer.
        using var raced = await owner.PostAsJsonAsync("/api/fitness/races", new
        {
            date = Day(-5), name = "Turkey Trot 10K", distanceMeters = 10_000.0, seconds = 2700.0, altitudeMeters = 0.0,
        });
        var summary = await SummaryAsync(owner);
        var anchor = summary.GetProperty("anchor");

        Assert.Equal(HttpStatusCode.NoContent, raced.StatusCode);
        Assert.Equal("Entered", anchor.GetProperty("kind").GetString());
        Assert.Equal(Day(-5), anchor.GetProperty("on").GetString());
        Assert.False(anchor.GetProperty("floor").GetBoolean());
        Assert.Equal(aberaTech.Fitness.Domain.Vdot.FromRace(10_000, 45), anchor.GetProperty("vdot").GetDouble(), 6);
        Assert.Equal(anchor.GetProperty("vdot").GetDouble(), summary.GetProperty("settings").GetProperty("startVdot").GetDouble(), 6);

        var race = summary.GetProperty("efforts").EnumerateArray().Single(e => e.GetProperty("kind").GetString() == "Entered");
        Assert.True(race.GetProperty("isAnchor").GetBoolean());
        Assert.True(race.GetProperty("removable").GetBoolean());

        using var removed = await owner.DeleteAsync($"/api/fitness/races/{race.GetProperty("id").GetString()}");
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.NotEqual("Entered", (await SummaryAsync(owner)).GetProperty("anchor").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task A_race_with_nonsense_in_it_is_refused()
    {
        using var owner = Owner_();

        using var future = await owner.PostAsJsonAsync("/api/fitness/races", new { date = Day(3), name = "5K", distanceMeters = 5000.0, seconds = 1200.0 });
        using var tooShort = await owner.PostAsJsonAsync("/api/fitness/races", new { date = Day(-3), name = "Sprint", distanceMeters = 400.0, seconds = 60.0 });
        using var nameless = await owner.PostAsJsonAsync("/api/fitness/races", new { date = Day(-3), name = " ", distanceMeters = 5000.0, seconds = 1200.0 });
        using var anchorViaSettings = await owner.PatchAsJsonAsync("/api/fitness/settings", new { anchorDistanceMeters = 5000.0, anchorSeconds = 1200.0 });

        Assert.All(
            [future, tooShort, nameless, anchorViaSettings],
            response => Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode));
    }

    [Fact]
    public async Task Each_test_is_scored_at_the_altitude_of_where_it_was_run()
    {
        using var owner = Owner_();
        var before = (await SummaryAsync(owner)).GetProperty("efforts").EnumerateArray()
            .Single(e => e.GetProperty("date").GetString() == Day(-30));

        // Lived at 1,200 m when the AFT 30 days ago was run, at sea level from 10 days ago.
        using var high = await owner.PostAsJsonAsync("/api/fitness/places", new { since = Day(-60), place = "Mesa", altitudeMeters = 1200.0 });
        using var low = await owner.PostAsJsonAsync("/api/fitness/places", new { since = Day(-10), place = "Harbor", altitudeMeters = 10.0 });
        using var twice = await owner.PostAsJsonAsync("/api/fitness/places", new { since = Day(-10), place = "Again", altitudeMeters = 10.0 });
        var summary = await SummaryAsync(owner);
        var after = summary.GetProperty("efforts").EnumerateArray()
            .Single(e => e.GetProperty("date").GetString() == Day(-30));

        Assert.Equal(HttpStatusCode.NoContent, high.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, low.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
        Assert.Equal(1200, after.GetProperty("altitudeMeters").GetDouble());
        Assert.True(after.GetProperty("vdot").GetDouble() > before.GetProperty("vdot").GetDouble());
        // The times shown are for where the athlete is today.
        Assert.Equal(10, summary.GetProperty("settings").GetProperty("homeAltitudeMeters").GetDouble());
        var current = summary.GetProperty("places").EnumerateArray().Single(p => p.GetProperty("current").GetBoolean());
        Assert.Equal("Harbor", current.GetProperty("place").GetString());
    }

    [Fact]
    public async Task A_settings_save_changes_only_the_fields_it_names()
    {
        using var owner = Owner_();

        // Two cards, each saving its own field from its own copy of the page.
        using var hours = await owner.PatchAsJsonAsync("/api/fitness/settings", new { availableHoursPerWeek = 9 });
        using var weight = await owner.PatchAsJsonAsync("/api/fitness/settings", new { goalWeightKg = 71.7 });
        using var cleared = await owner.PatchAsJsonAsync("/api/fitness/settings", new { sustainedWeeklyHours = (double?)null });
        using var unknown = await owner.PatchAsJsonAsync("/api/fitness/settings", new { notASetting = 1 });
        using var wrongType = await owner.PatchAsJsonAsync("/api/fitness/settings", new { birthYear = "nineteen" });

        Assert.Equal(HttpStatusCode.NoContent, hours.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, weight.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, wrongType.StatusCode);

        using var scope = _app.Factory.Services.CreateScope();
        var settings = await scope.ServiceProvider.GetRequiredService<FitnessDbContext>().Settings.SingleAsync();
        Assert.Equal(9, settings.AvailableHoursPerWeek);
        Assert.Equal(71.7, settings.GoalWeightKg);
        Assert.Null(settings.SustainedWeeklyHours);
        // Untouched by any of the three.
        Assert.Equal(1992, settings.BirthYear);
        Assert.Equal(44, settings.StartVdot);
        Assert.Equal(300, settings.HomeAltitudeMeters);
    }

    [Fact]
    public async Task Height_is_saved_alone_and_served_with_the_profile()
    {
        using var owner = Owner_();

        using var saved = await owner.PatchAsJsonAsync("/api/fitness/settings", new { heightCm = 181.5 });
        using var tooShort = await owner.PatchAsJsonAsync("/api/fitness/settings", new { heightCm = 99 });
        using var tooTall = await owner.PatchAsJsonAsync("/api/fitness/settings", new { heightCm = 231 });

        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooShort.StatusCode);
        Assert.Equal("Height is 100-230 cm.", await tooShort.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.BadRequest, tooTall.StatusCode);

        var summary = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/summary", TestContext.Current.CancellationToken);
        Assert.Equal(181.5, summary.GetProperty("settings").GetProperty("heightCm").GetDouble());

        // Another card's save leaves it, and a cleared box removes it.
        using var weight = await owner.PatchAsJsonAsync("/api/fitness/settings", new { goalWeightKg = 71.7 });
        Assert.Equal(HttpStatusCode.NoContent, weight.StatusCode);
        using (var scope = _app.Factory.Services.CreateScope())
        {
            var settings = await scope.ServiceProvider.GetRequiredService<FitnessDbContext>().Settings.SingleAsync(TestContext.Current.CancellationToken);
            Assert.Equal(181.5, settings.HeightCm);
            Assert.Equal(1992, settings.BirthYear);
        }

        using var cleared = await owner.PatchAsJsonAsync("/api/fitness/settings", new { heightCm = (double?)null });
        Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        using (var scope = _app.Factory.Services.CreateScope())
        {
            var settings = await scope.ServiceProvider.GetRequiredService<FitnessDbContext>().Settings.SingleAsync(TestContext.Current.CancellationToken);
            Assert.Null(settings.HeightCm);
        }
    }

    [Fact]
    public async Task Settings_are_saved_and_never_touch_the_thresholds()
    {
        using var owner = Owner_();

        using var saved = await owner.PatchAsJsonAsync("/api/fitness/settings", new
        {
            referenceHr = 30, ltHr = (int?)null, ltSecondsPerKm = (double?)null,
            planMinutesPerWeek = 240, startVdot = 45, availableHoursPerWeek = 8
        });

        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);

        using var scope = _app.Factory.Services.CreateScope();
        var settings = await scope.ServiceProvider.GetRequiredService<FitnessDbContext>().Settings.SingleAsync();
        Assert.Equal(45, settings.StartVdot);
        Assert.Equal(8, settings.AvailableHoursPerWeek);
        // The seed's thresholds stand: a profile save cannot clear or overwrite them.
        Assert.Equal(150, settings.ReferenceHr);
        Assert.Equal(172, settings.LtHr);
    }

    [Fact]
    public async Task A_goal_is_set_replaced_and_removed_by_its_metric()
    {
        using var owner = Owner_();

        using var set = await owner.PutAsJsonAsync("/api/fitness/goals", new { metric = "two-mile", targetValue = 840, targetDate = "2027-03-01", distanceMeters = 3218.688 });
        using var moved = await owner.PutAsJsonAsync("/api/fitness/goals", new { metric = "two-mile", targetValue = 820, targetDate = "2027-04-01" });
        using var nameless = await owner.PutAsJsonAsync("/api/fitness/goals", new { metric = "", targetValue = 820, targetDate = "2027-04-01" });

        Assert.Equal(HttpStatusCode.NoContent, set.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, moved.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, nameless.StatusCode);
        Assert.Equal(1, await CountAsync(database => database.Goals.CountAsync()));

        using var removed = await owner.DeleteAsync("/api/fitness/goals/two-mile");
        using var gone = await owner.DeleteAsync("/api/fitness/goals/two-mile");

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task The_sources_report_their_standing_and_each_can_be_run_by_hand()
    {
        using var owner = Owner_();

        var status = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/ingest");
        Assert.True(status.GetProperty("hevy").GetProperty("configured").GetBoolean());
        Assert.True(status.GetProperty("intervalsIcu").GetProperty("configured").GetBoolean());

        // Both bridges answer from the stub below: an empty account, so a run
        // fetches nothing and adds nothing, and says so with a 200.
        var hevy = await owner.PostAsync("/api/fitness/ingest/hevy/sync", null);
        var icu = await owner.PostAsync("/api/fitness/ingest/intervals-icu/sync", null);

        Assert.Equal(HttpStatusCode.OK, hevy.StatusCode);
        Assert.Equal(HttpStatusCode.OK, icu.StatusCode);
        Assert.Equal(0, (await hevy.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("added").GetInt32());
        Assert.Equal(0, (await icu.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("added").GetInt32());

        var after = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/ingest");
        Assert.NotNull(after.GetProperty("hevy").GetProperty("lastRunAt").GetString());
    }

    [Fact]
    public async Task The_solver_predicts_solves_sweeps_and_plans_a_measurement()
    {
        using var owner = Owner_();
        var scenario = new { distanceMeters = 8046.72, months = 12, weeklyHours = 6, compliance = 0.85 };

        var model = await owner.GetAsync("/api/fitness/model");
        var predicted = await owner.PostAsJsonAsync("/api/fitness/solve", new { scenario });
        var solved = await owner.PostAsJsonAsync("/api/fitness/solve", new { scenario, solveFor = "weeklyHours", targetSeconds = 2000 });
        var surface = await owner.PostAsJsonAsync("/api/fitness/surface", new { scenario, across = "WeeklyHours", down = "Months", resolution = 8 });
        var measure = await owner.PostAsJsonAsync("/api/fitness/measure", scenario);

        Assert.Equal(HttpStatusCode.OK, model.StatusCode);
        Assert.Contains("parameters", await model.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, predicted.StatusCode);
        Assert.Contains("predicted", await predicted.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, solved.StatusCode);
        Assert.Contains("\"solved\":{", await solved.Content.ReadAsStringAsync());

        // 2026-12-22: a date no draw ever reaches has no middle, and the
        // response failed with a 500 trying to write NaN.
        var never = await owner.PostAsJsonAsync("/api/fitness/solve", new { scenario, solveFor = "months", targetSeconds = 1200 });
        Assert.Equal(HttpStatusCode.OK, never.StatusCode);
        var spread = (await never.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("solved");
        Assert.Equal(JsonValueKind.Null, spread.GetProperty("median").ValueKind);
        Assert.Equal(1.0, spread.GetProperty("impossible").GetDouble(), precision: 6);
        Assert.Equal(HttpStatusCode.OK, surface.StatusCode);
        Assert.Equal(8, (await surface.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("seconds").GetArrayLength());
        Assert.Equal(HttpStatusCode.OK, measure.StatusCode);
        Assert.Contains("options", await measure.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_solver_refuses_a_scenario_it_cannot_reason_about()
    {
        using var owner = Owner_();
        var scenario = new { distanceMeters = 8046.72, months = 12, weeklyHours = 6, compliance = 0.85 };

        var tooShort = await owner.PostAsJsonAsync("/api/fitness/solve", new { scenario = new { distanceMeters = 100, months = 12, weeklyHours = 6, compliance = 0.85 } });
        var noTarget = await owner.PostAsJsonAsync("/api/fitness/solve", new { scenario, solveFor = "weeklyHours" });
        var noSuchFactor = await owner.PostAsJsonAsync("/api/fitness/solve", new { scenario, solveFor = "luck", targetSeconds = 2000 });
        var sameAxis = await owner.PostAsJsonAsync("/api/fitness/surface", new { scenario, across = "Months", down = "Months" });

        Assert.Equal(HttpStatusCode.BadRequest, tooShort.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noTarget.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noSuchFactor.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, sameAxis.StatusCode);
    }

    [Fact]
    public async Task A_document_is_saved_under_a_known_key_and_read_back_verbatim()
    {
        using var owner = Owner_();

        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/api/progress/plan")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/api/progress/diary")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PutAsync("/api/progress/diary", Json("{}"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsync("/api/progress/plan", Json("[1,2]"))).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await owner.PutAsync("/api/progress/plan", Json("{\"notes\":\"first\"}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PutAsync("/api/progress/plan", Json("{\"notes\":\"second\"}"))).StatusCode);

        using var read = await owner.GetAsync("/api/progress/plan");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal("{\"notes\":\"second\"}", await read.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("javascript:alert(document.cookie)")]
    [InlineData("JavaScript:alert(1)")]
    [InlineData(" javascript:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("vbscript:msgbox(1)")]
    [InlineData("file:///etc/passwd")]
    [InlineData("/relative/path")]
    [InlineData("https://")]
    public async Task A_bookmark_that_is_not_a_web_address_is_refused_and_not_stored(string url)
    {
        using var owner = Owner_();
        var safe = LinksDocument("https://abera.tech/");
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PutAsync("/api/progress/links", Json(safe))).StatusCode);

        using var refused = await owner.PutAsync("/api/progress/links", Json(LinksDocument(url)));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var read = await owner.GetAsync("/api/progress/links");
        Assert.Equal(safe, await read.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_bookmark_whose_address_is_not_text_is_refused()
    {
        using var owner = Owner_();

        using var refused = await owner.PutAsync(
            "/api/progress/links",
            Json("{\"version\":1,\"links\":[{\"id\":\"a\",\"url\":{\"href\":\"javascript:alert(1)\"}}]}"));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task Web_addresses_are_stored()
    {
        using var owner = Owner_();
        var document = "{\"version\":1,\"links\":["
                       + "{\"id\":\"a\",\"url\":\"https://abera.tech/links?x=1#top\"},"
                       + "{\"id\":\"b\",\"url\":\"http://localhost:5173/\"}"
                       + "],\"conflicts\":[],\"folders\":[]}";

        Assert.Equal(HttpStatusCode.NoContent, (await owner.PutAsync("/api/progress/links", Json(document))).StatusCode);
    }

    private static string LinksDocument(string url) =>
        "{\"version\":1,\"links\":[{\"id\":\"a\",\"title\":\"A\",\"url\":"
        + System.Text.Json.JsonSerializer.Serialize(url)
        + ",\"group\":\"\",\"note\":\"\",\"tags\":[],\"addedAt\":\"2026-09-26\"}],\"conflicts\":[],\"folders\":[]}";

    [Fact]
    public async Task A_prediction_is_locked_scored_and_struck_from_the_ledger()
    {
        using var owner = Owner_();
        var target = DateTime.UtcNow.AddDays(60).ToString("yyyy-MM-dd");

        using var locked = await owner.PostAsJsonAsync("/api/fitness/predictions/locked", new
        {
            targetDate = target, distanceMeters = 8046.72, predictedSeconds = 2400,
            predictedFastSeconds = 2330, predictedSlowSeconds = 2470, weeklyHours = 6, compliance = 0.85
        });
        using var backwards = await owner.PostAsJsonAsync("/api/fitness/predictions/locked", new
        {
            targetDate = target, distanceMeters = 8046.72, predictedSeconds = 2400,
            predictedFastSeconds = 2470, predictedSlowSeconds = 2330, weeklyHours = 6, compliance = 0.85
        });
        using var hindsight = await owner.PostAsJsonAsync("/api/fitness/predictions/locked", new
        {
            targetDate = "2020-01-01", distanceMeters = 8046.72, predictedSeconds = 2400,
            predictedFastSeconds = 2330, predictedSlowSeconds = 2470, weeklyHours = 6, compliance = 0.85
        });

        Assert.Equal(HttpStatusCode.NoContent, locked.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, backwards.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, hindsight.StatusCode);
        Assert.Equal(3, (await owner.GetFromJsonAsync<JsonElement>("/api/fitness/predictions/locked")).GetArrayLength());

        using var scored = await owner.PostAsJsonAsync($"/api/fitness/predictions/locked/{PendingPrediction}/actual", new { actualSeconds = 2390 });
        using var noTime = await owner.PostAsJsonAsync($"/api/fitness/predictions/locked/{PendingPrediction}/actual", new { actualSeconds = 0 });
        using var unknown = await owner.PostAsJsonAsync($"/api/fitness/predictions/locked/{Guid.NewGuid()}/actual", new { actualSeconds = 2390 });

        Assert.Equal(HttpStatusCode.NoContent, scored.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noTime.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        var ledger = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/predictions/locked");
        var answered = Prediction(ledger, PendingPrediction);
        Assert.Equal("scored", answered.GetProperty("status").GetString());
        Assert.Equal(-10, answered.GetProperty("errorSeconds").GetDouble());
        Assert.True(answered.GetProperty("insideInterval").GetBoolean());

        using var struck = await owner.DeleteAsync($"/api/fitness/predictions/locked/{ScoredPrediction}");
        using var gone = await owner.DeleteAsync($"/api/fitness/predictions/locked/{ScoredPrediction}");

        Assert.Equal(HttpStatusCode.NoContent, struck.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.Equal(2, (await owner.GetFromJsonAsync<JsonElement>("/api/fitness/predictions/locked")).GetArrayLength());
    }

    // ------------------------------------------------------------ plumbing

    /// <summary>Production's shape, plus both sync bridges so their routes are mapped.</summary>
    private static void SignInRequired(IWebHostBuilder builder)
    {
        builder.UseSetting("Fitness:DevelopmentOwner", "false");
        builder.UseSetting("Fitness:AllowedEmails:0", Owner);
        builder.UseSetting("Fitness:HevyApiKey", "hevy-test-key");
        builder.UseSetting("IntervalsIcu:ApiKey", "icu-test-key");
        builder.UseSetting("Admin:GoogleClientId", "test-client");
        builder.UseSetting("Admin:GoogleClientSecret", "test-secret");
        builder.UseSetting("Admin:AllowedEmails:0", Owner);

        // Neither bridge is dialled for real: every outbound HTTP client in
        // the host answers as an account with nothing in it.
        builder.ConfigureTestServices(services => services.ConfigureHttpClientDefaults(http =>
            http.ConfigurePrimaryHttpMessageHandler(() => new EmptyAccounts())));
    }

    private sealed class EmptyAccounts : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.RequestUri?.Host == "api.hevyapp.com"
                ? "{\"page\":1,\"page_count\":1,\"workouts\":[]}"
                : "[]";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }

    [Fact]
    public async Task The_calculator_answers_a_race_with_its_equivalents_and_sources()
    {
        using var owner = Owner_();

        var answer = await owner.GetFromJsonAsync<System.Text.Json.JsonElement>(
            "/api/fitness/calculator/equivalents?distanceMeters=42195&seconds=10200");

        Assert.InRange(answer.GetProperty("vdot").GetDouble(), 57.2, 57.3);
        var half = answer.GetProperty("races").EnumerateArray()
            .Single(r => r.GetProperty("label").GetString() == "Half marathon");
        Assert.InRange(half.GetProperty("danielsSeconds").GetDouble(), 4880, 4884);
        Assert.NotEmpty(answer.GetProperty("steps").EnumerateArray());
        var sources = answer.GetProperty("sources").EnumerateArray()
            .Select(s => s.GetProperty("id").GetString()).ToArray();
        Assert.Contains("daniels-vdot", sources);
        Assert.Contains("riegel", sources);
        Assert.Contains("vickers-vertosick", sources);
        Assert.Contains("haugen-middle-distance", sources);
    }

    // The list grew by one when a race was set, which moved the page under it.
    [Fact]
    public async Task The_calculator_cites_the_same_sources_with_and_without_a_race()
    {
        using var owner = Owner_();

        async Task<string?[]> Sources(string query) =>
            (await owner.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/fitness/calculator/equivalents?{query}"))
                .GetProperty("sources").EnumerateArray()
                .Select(s => s.GetProperty("id").GetString()).ToArray();

        Assert.Equal(await Sources("distanceMeters=42195&seconds=10200"), await Sources("vdot=57"));
    }

    [Fact]
    public async Task The_calculator_answers_reps_with_targets_rest_and_cap()
    {
        using var owner = Owner_();

        var answer = await owner.GetFromJsonAsync<System.Text.Json.JsonElement>(
            "/api/fitness/calculator/intervals?vdot=57.26&repMeters=800&reps=5&weeklyMeters=64373.76");

        var options = answer.GetProperty("options").EnumerateArray().ToArray();
        var interval = options.Single(o => o.GetProperty("zone").GetString() == "I");
        Assert.True(interval.GetProperty("fits").GetBoolean());
        Assert.InRange(interval.GetProperty("fastRepSeconds").GetDouble(), 162, 168);
        Assert.Equal(6, interval.GetProperty("maxReps").GetInt32());
        Assert.False(options.Single(o => o.GetProperty("zone").GetString() == "R").GetProperty("fits").GetBoolean());
        Assert.Contains(
            "daniels-intensities",
            answer.GetProperty("sources").EnumerateArray().Select(s => s.GetProperty("id").GetString()));
    }

    [Theory]
    [InlineData("/api/fitness/calculator/equivalents")]
    [InlineData("/api/fitness/calculator/equivalents?distanceMeters=5000")]
    [InlineData("/api/fitness/calculator/equivalents?distanceMeters=5000&seconds=1")]
    [InlineData("/api/fitness/calculator/equivalents?distanceMeters=50&seconds=600")]
    [InlineData("/api/fitness/calculator/equivalents?distanceMeters=5000&seconds=300")] // VDOT far over 90
    [InlineData("/api/fitness/calculator/equivalents?distanceMeters=5000&seconds=1065&vdot=57")]
    [InlineData("/api/fitness/calculator/equivalents?vdot=5")]
    [InlineData("/api/fitness/calculator/equivalents?vdot=NaN")]
    [InlineData("/api/fitness/calculator/intervals?repMeters=400&reps=8")]
    [InlineData("/api/fitness/calculator/intervals?vdot=57&repMeters=50&reps=8")]
    [InlineData("/api/fitness/calculator/intervals?vdot=57&repMeters=400&reps=0")]
    [InlineData("/api/fitness/calculator/intervals?vdot=57&repMeters=400&reps=8&weeklyMeters=5")]
    public async Task The_calculator_refuses_numbers_outside_its_range(string path)
    {
        using var owner = Owner_();

        using var answer = await owner.GetAsync(path);

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
    }

    private HttpClient Owner_() => _app.Factory.CreateClient().SignedInAs(_app.Factory.Services, Owner);

    private HttpClient Stranger_() => _app.Factory.CreateClient().SignedInAs(_app.Factory.Services, Stranger);

    private static Task<HttpResponseMessage> Send(HttpClient client, string method, string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Parse(method), path);
        if (method is "POST" or "PUT" or "PATCH")
        {
            // Authorization runs before the body is read; an empty object is
            // enough to show that, whatever the route would have done with it.
            request.Content = Json("{}");
        }

        return client.SendAsync(request);
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static async Task<int> ActivityCountAsync(HttpClient owner) =>
        (await owner.GetFromJsonAsync<JsonElement>("/api/fitness/activities")).GetProperty("total").GetInt32();

    private static async Task<JsonElement> ActivityAsync(HttpClient owner, Guid id)
    {
        var page = await owner.GetFromJsonAsync<JsonElement>("/api/fitness/activities");
        return page.GetProperty("activities").EnumerateArray().Single(activity => activity.GetProperty("id").GetGuid() == id);
    }

    private static JsonElement Prediction(JsonElement ledger, Guid id) =>
        ledger.EnumerateArray().Single(prediction => prediction.GetProperty("id").GetString() == id.ToString());

    private async Task<int> CountAsync(Func<FitnessDbContext, Task<int>> count)
    {
        using var scope = _app.Factory.Services.CreateScope();
        return await count(scope.ServiceProvider.GetRequiredService<FitnessDbContext>());
    }
}
