using System.Net;
using System.Text.Json;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// GET /api/fitness/summary, from the outside: what it answers for a known
/// athlete, and how many times it goes to the database to find out.
/// </summary>
public sealed class SummaryEndpointTests : IDisposable
{
    private readonly FitnessApp _app = new();

    // The digest is written from the same log as the summary, so it was
    // restructured with it and is pinned with it.
    [Theory]
    [InlineData("/api/fitness/summary", "summary.json")]
    [InlineData("/api/fitness/digest", "digest.json")]
    public async Task The_payload_for_a_known_athlete_is_the_recorded_one(string path, string golden)
    {
        await _app.SeedAsync(FitnessSeed.AthleteAsync);
        using var client = _app.Factory.CreateClient();

        var body = await client.GetStringAsync(path);

        // ABERA_WRITE_GOLDEN=<directory> records instead of comparing, for the
        // deliberate change. The recordings were made before the queries were
        // restructured, which is what makes them a statement about them.
        if (Environment.GetEnvironmentVariable("ABERA_WRITE_GOLDEN") is { Length: > 0 } directory)
        {
            using var parsed = JsonDocument.Parse(body);
            File.WriteAllText(
                Path.Combine(directory, golden),
                JsonSerializer.Serialize(parsed.RootElement, new JsonSerializerOptions { WriteIndented = true }) + "\n");
            return;
        }

        using var expected = JsonDocument.Parse(Golden(golden));
        using var actual = JsonDocument.Parse(body);

        Assert.Empty(JsonDifference.Between(expected.RootElement, actual.RootElement));
    }

    [Fact]
    public async Task The_recorded_payload_exercises_every_section()
    {
        // A recording of empty arrays would pass the comparison above and
        // prove nothing about the queries behind them.
        using var golden = JsonDocument.Parse(Golden("summary.json"));
        var root = golden.RootElement;

        foreach (var section in new[] { "aerobicTrend", "weeklyVolume", "strengthTrend", "highlights", "fieldTests" })
        {
            Assert.True(root.GetProperty(section).GetArrayLength() > 0, section);
        }

        Assert.Equal(156, root.GetProperty("activityCount").GetInt32());
        Assert.True(root.GetProperty("durability").GetProperty("days").GetArrayLength() > 0);

        var readiness = root.GetProperty("readiness");
        Assert.False(readiness.TryGetProperty("gates", out _));
        Assert.True(readiness.GetProperty("ruck").GetProperty("marches").GetArrayLength() > 0);
        Assert.True(readiness.GetProperty("calisthenics").GetProperty("latest").GetArrayLength() > 0);
        Assert.True(readiness.GetProperty("body").GetProperty("points").GetArrayLength() > 0);
        Assert.Equal(2, readiness.GetProperty("aftResults").GetArrayLength());
    }

    [Fact]
    public void The_comparison_notices_a_changed_number()
    {
        using var expected = JsonDocument.Parse("""{"a":[1.0,{"b":2.5}],"c":"x"}""");
        using var drifted = JsonDocument.Parse("""{"a":[1.0,{"b":2.5001}],"c":"x"}""");
        using var rounding = JsonDocument.Parse("""{"a":[1.0,{"b":2.5000000000001}],"c":"x"}""");
        using var missing = JsonDocument.Parse("""{"a":[1.0,{}],"c":"x"}""");

        Assert.Equal(["$.a[1].b: 2.5 became 2.5001"], JsonDifference.Between(expected.RootElement, drifted.RootElement));
        Assert.Empty(JsonDifference.Between(expected.RootElement, rounding.RootElement));
        Assert.Single(JsonDifference.Between(expected.RootElement, missing.RootElement));
    }

    [Fact]
    public async Task A_quiet_source_reaches_the_digest()
    {
        await _app.SeedAsync(FitnessSeed.AthleteAsync);
        await _app.SeedAsync(database =>
        {
            database.SyncStates.Add(new aberaTech.Fitness.Data.SyncState
            {
                Source = aberaTech.Fitness.Sync.SyncSchedule.HevySource,
                LastRunAt = FitnessApp.Now,
                LastSuccessAt = FitnessApp.Now - NodaTime.Duration.FromDays(3),
                LastOutcome = "Hevy refused the API key; replace it."
            });
            return database.SaveChangesAsync();
        });
        using var client = _app.Factory.CreateClient();

        var body = await client.GetStringAsync("/api/fitness/digest");

        Assert.Contains("Hevy has not synced since 2026-06-12", body);
        Assert.Contains("refused the API key", body);
    }

    /// <summary>
    /// With the scale unread since 7 June, an old last weigh-in is the read's
    /// fault as far as the site can tell, so it asks for the read alone.
    /// </summary>
    [Theory]
    [InlineData(false, "No weigh-in for", "has not been read")]
    [InlineData(true, "has not been read", "No weigh-in for")]
    public async Task An_unread_scale_takes_the_place_of_a_missing_weigh_in(bool unread, string said, string unsaid)
    {
        await _app.SeedAsync(FitnessSeed.AthleteAsync);
        await _app.SeedAsync(async database =>
        {
            var settings = database.Settings.Single();
            settings.WeightPlanStartedOn = new NodaTime.LocalDate(2026, 4, 1);
            settings.WeightPlanKgPerWeek = 0.5;
            settings.GoalWeightKg = 70;
            database.BodyMetrics.RemoveRange(database.BodyMetrics.Where(m => m.Date > new NodaTime.LocalDate(2026, 6, 2)));
            database.SyncStates.Add(new aberaTech.Fitness.Data.SyncState
            {
                Source = aberaTech.Fitness.Sync.WithingsScaleImport.SyncSource,
                LastRunAt = FitnessApp.Now,
                LastSuccessAt = unread ? FitnessApp.Now - NodaTime.Duration.FromDays(8) : FitnessApp.Now,
                LastOutcome = "The box could not read Withings: the read did not run"
            });
            await database.SaveChangesAsync();
        });
        using var client = _app.Factory.CreateClient();

        var body = await client.GetStringAsync("/api/fitness/digest");

        Assert.Contains(said, body);
        Assert.DoesNotContain(unsaid, body);
    }

    /// <summary>
    /// Bottom line up front. The takeaways used to be the last block of the
    /// digest, under a table of goals, so the reader met them last.
    /// </summary>
    [Fact]
    public async Task The_digest_opens_with_the_bottom_line_and_leaves_the_goals_out()
    {
        await _app.SeedAsync(FitnessSeed.AthleteAsync);
        using var client = _app.Factory.CreateClient();

        using var digest = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/digest"));
        var lines = digest.RootElement.GetProperty("lines").EnumerateArray().Select(l => l.GetString()).ToArray();

        Assert.Equal("BOTTOM LINE", lines[2]);
        Assert.True(Array.IndexOf(lines, "ACT ON") < Array.IndexOf(lines, "NUMBERS"));
        Assert.DoesNotContain(lines, l => l!.StartsWith("GOALS", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l!.Contains("plan 160", StringComparison.Ordinal));
    }

    /// <summary>
    /// Daniels' Mod pace sits in the list the Training tab and the Calculators
    /// tab both read, after Easy. Neb, 2026-12-31.
    /// </summary>
    [Fact]
    public async Task The_summary_lists_the_moderate_pace_after_easy()
    {
        await _app.SeedAsync(FitnessSeed.AthleteAsync);
        using var client = _app.Factory.CreateClient();

        using var summary = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/summary"));
        var paces = summary.RootElement.GetProperty("trainingPaces").EnumerateArray().ToArray();

        Assert.Equal(
            ["E", "Mod", "M", "T", "I", "R"],
            paces.Select(p => p.GetProperty("zone").GetString()).ToArray());

        double Fast(JsonElement pace) => pace.GetProperty("fastSecPerKm").GetDouble();
        double Slow(JsonElement pace) => pace.GetProperty("slowSecPerKm").GetDouble();
        var (easy, moderate) = (paces[0], paces[1]);

        // 20 to 30 s a mile is 12.4 to 18.6 s a km, under the middle of Easy.
        // Each end is rounded to a second, so each may sit 1 s off.
        var middle = (Fast(easy) + Slow(easy)) / 2;
        Assert.InRange(Fast(moderate), middle - 18.64 - 1, middle - 18.64 + 1);
        Assert.InRange(Slow(moderate), middle - 12.43 - 1, middle - 12.43 + 1);
        Assert.Equal("Moderate", moderate.GetProperty("name").GetString());
    }

    /// <summary>The page and the copied text are one report: same findings, same order.</summary>
    [Fact]
    public async Task The_summary_carries_the_digest_it_is_read_with()
    {
        await _app.SeedAsync(FitnessSeed.AthleteAsync);
        using var client = _app.Factory.CreateClient();

        using var summary = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/summary"));
        using var digest = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/digest"));

        var carried = summary.RootElement.GetProperty("digest");
        Assert.Empty(JsonDifference.Between(digest.RootElement, carried));

        var positives = summary.RootElement.GetProperty("highlights").EnumerateArray()
            .Select(h => h.GetProperty("positive").GetBoolean()).ToArray();
        Assert.Equal(positives.OrderBy(p => p), positives);
    }

    /// <summary>
    /// The nudge to lock a prediction read only the older ledger, so it kept
    /// asking after a whole forecast had been filed.
    /// </summary>
    [Fact]
    public async Task A_filed_forecast_that_is_not_due_yet_silences_the_empty_ledger()
    {
        await _app.SeedAsync(FitnessSeed.AthleteAsync);
        await _app.SeedAsync(async database =>
        {
            database.Predictions.RemoveRange(database.Predictions);
            await database.SaveChangesAsync();
        });
        using (var before = _app.Factory.CreateClient())
        {
            Assert.Contains("ledger-empty", await before.GetStringAsync("/api/fitness/summary"));
        }

        using var filed = new FitnessApp();
        await filed.SeedAsync(FitnessSeed.AthleteAsync);
        await filed.SeedAsync(async database =>
        {
            database.Predictions.RemoveRange(database.Predictions);
            database.Filings.Add(new aberaTech.Fitness.Data.PredictionFiling
            {
                Id = Guid.NewGuid(),
                FiledAt = FitnessApp.Now,
                FiledOn = new NodaTime.LocalDate(2026, 6, 15),
                Json = """{"version":1,"dueOn":"2028-12-31","rows":[]}"""
            });
            await database.SaveChangesAsync();
        });
        using var after = filed.Factory.CreateClient();
        Assert.DoesNotContain("ledger-empty", await after.GetStringAsync("/api/fitness/summary"));
    }

    [Fact]
    public async Task One_summary_costs_a_fixed_handful_of_commands_however_long_the_log()
    {
        await _app.SeedAsync(FitnessSeed.AthleteAsync);
        using var client = _app.Factory.CreateClient();

        _app.Commands.Reset();
        var response = await client.GetAsync("/api/fitness/summary");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Settings, the weigh-ins, the activities with their laps, the
        // strength sets, the AFT results, the FBI results and the ledger:
        // one each. Since 2026-11-13 the anchor reads the races, the place
        // log and the AFT results again, three more. It was eighteen, most of
        // them re-reading the same activities. The sync states are one more,
        // for a source that stopped syncing. The DXA scans that set the
        // scale's body fat offset are one more (since 2026-12-16). The newest
        // filed forecast is one more (since 2026-12-29), and so are Lose It's
        // daily totals and the measured resting rates.
        Assert.Equal(15, _app.Commands.Count);
    }

    [Theory]
    // The digest is part of the summary, so it reads the same fifteen.
    [InlineData("/api/fitness/digest", 15)]
    public async Task The_pages_written_from_the_same_log_read_it_once_too(string path, int commands)
    {
        await _app.SeedAsync(FitnessSeed.AthleteAsync);
        using var client = _app.Factory.CreateClient();

        _app.Commands.Reset();
        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(commands, _app.Commands.Count);
    }

    private static string Golden(string name)
    {
        var resource = typeof(SummaryEndpointTests).Assembly.GetManifestResourceNames()
            .Single(candidate => candidate.EndsWith($"Golden.{name}", StringComparison.Ordinal));
        using var stream = typeof(SummaryEndpointTests).Assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public void Dispose() => _app.Dispose();
}

/// <summary>
/// Two JSON documents, compared value by value. Numbers are equal within a
/// relative 1e-9: the payload is floating-point arithmetic, and the last bit
/// of an exponential is allowed to differ between an ARM laptop and an x64
/// runner without that being a change in behavior.
/// </summary>
internal static class JsonDifference
{
    public static IReadOnlyList<string> Between(JsonElement expected, JsonElement actual)
    {
        var differences = new List<string>();
        Compare("$", expected, actual, differences);
        return differences;
    }

    private static void Compare(string path, JsonElement expected, JsonElement actual, List<string> differences)
    {
        if (expected.ValueKind != actual.ValueKind)
        {
            differences.Add($"{path}: {expected.ValueKind} became {actual.ValueKind}");
            return;
        }

        switch (expected.ValueKind)
        {
            case JsonValueKind.Object:
                var names = expected.EnumerateObject().Select(p => p.Name)
                    .Union(actual.EnumerateObject().Select(p => p.Name));
                foreach (var name in names)
                {
                    var had = expected.TryGetProperty(name, out var before);
                    var has = actual.TryGetProperty(name, out var after);
                    if (had && has) Compare($"{path}.{name}", before, after, differences);
                    else differences.Add($"{path}.{name}: {(had ? "removed" : "added")}");
                }

                break;

            case JsonValueKind.Array:
                if (expected.GetArrayLength() != actual.GetArrayLength())
                {
                    differences.Add($"{path}: {expected.GetArrayLength()} items became {actual.GetArrayLength()}");
                    return;
                }

                for (var i = 0; i < expected.GetArrayLength(); i++)
                {
                    Compare($"{path}[{i}]", expected[i], actual[i], differences);
                }

                break;

            case JsonValueKind.Number:
                var (a, b) = (expected.GetDouble(), actual.GetDouble());
                if (Math.Abs(a - b) > 1e-9 * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b))))
                {
                    differences.Add($"{path}: {expected.GetRawText()} became {actual.GetRawText()}");
                }

                break;

            case JsonValueKind.String:
                if (expected.GetString() != actual.GetString())
                {
                    differences.Add($"{path}: \"{expected.GetString()}\" became \"{actual.GetString()}\"");
                }

                break;
        }
    }
}
