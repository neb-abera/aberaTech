using System.Globalization;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.IntervalsIcu;
using aberaTech.Fitness.Sync;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace aberaTech.Fitness.Api;

/// <summary>Where each automatic source stands.</summary>
public sealed record SourceStatusDto(bool Configured, bool Connected, string? LastRunAt, string? LastSyncedAt, string? LastOutcome);

public sealed record IngestStatusDto(SourceStatusDto Hevy, SourceStatusDto IntervalsIcu, SourceStatusDto AppleHealth, SourceStatusDto Withings, SourceStatusDto? LoseIt = null);

/// <summary>The automatic sources: their status and a manual run of each.</summary>
public static class IngestEndpoints
{
    public static RouteGroupBuilder MapIngestEndpoints(this RouteGroupBuilder api, IntervalsIcuOptions intervalsIcu, bool hevyConfigured, bool withingsConfigured = false)
    {
        api.MapGet("/ingest", async (FitnessDbContext database, CancellationToken cancellationToken) =>
            Results.Ok(await StatusAsync(database, intervalsIcu.IsConfigured, hevyConfigured, cancellationToken, withingsConfigured)));

        if (withingsConfigured)
        {
            api.MapPost("/ingest/withings/sync", async (WithingsSync sync, CancellationToken cancellationToken) =>
            {
                var outcome = await sync.RunAsync(cancellationToken);
                return outcome.Error is null
                    ? Results.Ok(new { fetched = outcome.Fetched, added = outcome.Saved })
                    : Results.Text(outcome.Error, "text/plain", statusCode: StatusCodes.Status502BadGateway);
            });
        }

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
        FitnessDbContext database, bool intervalsIcuConfigured, bool hevyConfigured, CancellationToken cancellationToken, bool withingsConfigured = false)
    {
        var states = await database.SyncStates.AsNoTracking().ToDictionaryAsync(s => s.Source, cancellationToken);
        var hevy = states.GetValueOrDefault(SyncSchedule.HevySource);
        var icu = states.GetValueOrDefault(SyncSchedule.IntervalsIcuSource);
        // The phone pushes: it is connected once it has reported at all.
        var health = states.GetValueOrDefault(HealthWeights.SyncSource);
        var withings = states.GetValueOrDefault(SyncSchedule.WithingsSource);
        var withingsConnected = withingsConfigured && await database.WithingsConnections.AnyAsync(cancellationToken);
        // The dev box reads Lose It's plan: connected once a read has worked.
        var loseIt = states.GetValueOrDefault(Sync.LoseItPlanImport.SyncSource);

        return new IngestStatusDto(
            new SourceStatusDto(hevyConfigured, hevyConfigured, Iso(hevy?.LastRunAt), Iso(hevy?.LastSuccessAt), hevy?.LastOutcome),
            new SourceStatusDto(intervalsIcuConfigured, intervalsIcuConfigured, Iso(icu?.LastRunAt), Iso(icu?.LastSuccessAt), icu?.LastOutcome),
            new SourceStatusDto(true, health is not null, Iso(health?.LastRunAt), Iso(health?.LastRunAt), health?.LastOutcome),
            new SourceStatusDto(withingsConfigured, withingsConnected, Iso(withings?.LastRunAt), Iso(withings?.LastSuccessAt), withings?.LastOutcome),
            new SourceStatusDto(true, loseIt?.LastSuccessAt is not null, Iso(loseIt?.LastRunAt), Iso(loseIt?.LastSuccessAt), loseIt?.LastOutcome));
    }

    private static string? Iso(Instant? instant) => instant?.ToString("uuuu-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
