using System.Globalization;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.IntervalsIcu;
using aberaTech.Fitness.Sync;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace aberaTech.Fitness.Api;

/// <summary>Where each automatic source stands.</summary>
public sealed record SourceStatusDto(bool Configured, bool Connected, string? LastRunAt, string? LastSyncedAt, string? LastOutcome);

public sealed record IngestStatusDto(SourceStatusDto Hevy, SourceStatusDto IntervalsIcu, SourceStatusDto AppleHealth, SourceStatusDto Withings, SourceStatusDto? LoseIt = null, SourceStatusDto? AppleHealthFood = null);

/// <summary>The automatic sources: their status and a manual run of each.</summary>
public static class IngestEndpoints
{
    public static RouteGroupBuilder MapIngestEndpoints(this RouteGroupBuilder api, IntervalsIcuOptions intervalsIcu, bool hevyConfigured)
    {
        api.MapGet("/ingest", async (FitnessDbContext database, CancellationToken cancellationToken) =>
            Results.Ok(await StatusAsync(database, intervalsIcu.IsConfigured, hevyConfigured, cancellationToken)));


        if (hevyConfigured)
        {
            api.MapPost("/ingest/hevy/sync", async (HevySync sync, CancellationToken cancellationToken) =>
            {
                var outcome = await sync.RunAsync(cancellationToken);
                return outcome.Error is null
                    ? Results.Ok(new { fetched = outcome.Fetched, added = outcome.Added })
                    : Results.Text(outcome.Error, "text/plain", statusCode: StatusCodes.Status502BadGateway);
            });
        }

        if (intervalsIcu.IsConfigured)
        {
            api.MapPost("/ingest/intervals-icu/sync", async (IntervalsIcuSync sync, CancellationToken cancellationToken) =>
            {
                var outcome = await sync.RunAsync(cancellationToken);
                return outcome.Error is null
                    ? Results.Ok(new { fetched = outcome.Fetched, added = outcome.Added })
                    : Results.Text(outcome.Error, "text/plain", statusCode: StatusCodes.Status502BadGateway);
            });
        }

        return api;
    }

    internal static async Task<IngestStatusDto> StatusAsync(
        FitnessDbContext database, bool intervalsIcuConfigured, bool hevyConfigured, CancellationToken cancellationToken)
    {
        var states = await database.SyncStates.AsNoTracking().ToDictionaryAsync(s => s.Source, cancellationToken);
        var hevy = states.GetValueOrDefault(SyncSchedule.HevySource);
        var icu = states.GetValueOrDefault(SyncSchedule.IntervalsIcuSource);
        // The phone pushes: it is connected once it has reported at all.
        var health = states.GetValueOrDefault(HealthWeights.SyncSource);
        var food = states.GetValueOrDefault(HealthCalories.SyncSource);
        // The dev box reads the Withings scale and Lose It's plan: each is connected once a read has worked.
        var withings = states.GetValueOrDefault(Sync.WithingsScaleImport.SyncSource);
        var loseIt = states.GetValueOrDefault(Sync.LoseItPlanImport.SyncSource);

        return new IngestStatusDto(
            new SourceStatusDto(hevyConfigured, hevyConfigured, Iso(hevy?.LastRunAt), Iso(hevy?.LastSuccessAt), hevy?.LastOutcome),
            new SourceStatusDto(intervalsIcuConfigured, intervalsIcuConfigured, Iso(icu?.LastRunAt), Iso(icu?.LastSuccessAt), icu?.LastOutcome),
            new SourceStatusDto(true, health is not null, Iso(health?.LastRunAt), Iso(health?.LastRunAt), health?.LastOutcome),
            new SourceStatusDto(true, withings?.LastSuccessAt is not null, Iso(withings?.LastRunAt), Iso(withings?.LastSuccessAt), withings?.LastOutcome),
            new SourceStatusDto(true, loseIt?.LastSuccessAt is not null, Iso(loseIt?.LastRunAt), Iso(loseIt?.LastSuccessAt), loseIt?.LastOutcome),
            new SourceStatusDto(true, food is not null, Iso(food?.LastRunAt), Iso(food?.LastRunAt), food?.LastOutcome));
    }

    private static string? Iso(Instant? instant) => instant?.ToString("uuuu-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
