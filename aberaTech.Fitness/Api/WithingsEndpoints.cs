using System.Globalization;
using System.Security.Cryptography;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.Domain;
using aberaTech.Fitness.Sync;
using aberaTech.Fitness.Withings;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;

namespace aberaTech.Fitness.Api;

/// <summary>One DXA scan to log: the day and its body fat.</summary>
public sealed record DxaScanLog(string Date, double BodyFatPercent);

/// <summary>A logged DXA scan.</summary>
public sealed record DxaScanDto(Guid Id, string Date, double BodyFatPercent);

/// <summary>The offset in use, with its arithmetic, or null when no scan pairs with a scale weigh-in yet.</summary>
public sealed record BodyFatOffsetDto(string ScanDate, double DxaPercent, string ScaleDate, double ScalePercent, double Points);

public sealed record BodyFatCalibrationDto(IReadOnlyList<DxaScanDto> Scans, BodyFatOffsetDto? Offset);

/// <summary>The Withings grant, and the DXA scans that set the scale's body fat offset.</summary>
public static class WithingsEndpoints
{
    /// <summary>The purpose string for the OAuth state.</summary>
    internal const string StatePurpose = "aberaTech.Fitness.WithingsOAuthState";

    /// <summary>A consent round trip older than this is somebody replaying a link.</summary>
    internal static readonly Duration StateLifetime = Duration.FromMinutes(10);

    internal const string CallbackPath = "/api/fitness/withings/callback";

    public static RouteGroupBuilder MapWithingsEndpoints(this RouteGroupBuilder api, WithingsOptions withings)
    {
        api.MapGet("/body-fat-calibration", async (FitnessDbContext database, CancellationToken cancellationToken) =>
            Results.Ok(await CalibrationAsync(database, cancellationToken)));

        api.MapPost("/dxa-scans", async (DxaScanLog log, FitnessDbContext database, PosteriorCache cache, IClock clock, CancellationToken cancellationToken) =>
        {
            if (string.IsNullOrWhiteSpace(log.Date) || LocalDatePattern.Iso.Parse(log.Date.Trim()) is not { Success: true } parsed)
            {
                return Fail("The scan date is yyyy-mm-dd.");
            }

            var date = parsed.Value;
            if (date > clock.GetCurrentInstant().InUtc().Date.PlusDays(1)) return Fail("The scan date cannot be in the future.");
            if (double.IsNaN(log.BodyFatPercent) || log.BodyFatPercent is < 2 or > 60) return Fail("Body fat is 2 to 60 percent.");
            if (await database.DxaScans.AnyAsync(s => s.Date == date, cancellationToken))
            {
                return Fail("A scan is already logged for that day. Remove it first to replace it.");
            }

            var scan = new DxaScan { Id = Guid.NewGuid(), Date = date, BodyFatPercent = Math.Round(log.BodyFatPercent, 2), RecordedAt = clock.GetCurrentInstant() };
            database.DxaScans.Add(scan);
            await database.SaveChangesAsync(cancellationToken);
            cache.Invalidate();
            return Results.Ok(new { scan.Id });
        });

        api.MapDelete("/dxa-scans/{id:guid}", async (Guid id, FitnessDbContext database, PosteriorCache cache, CancellationToken cancellationToken) =>
        {
            var removed = await database.DxaScans.Where(s => s.Id == id).ExecuteDeleteAsync(cancellationToken);
            if (removed == 0) return Results.NotFound();
            cache.Invalidate();
            return Results.NoContent();
        });

        if (!withings.IsConfigured) return api;

        // The grant: owner-only like every route here, so a stranger can
        // neither start a connection nor finish one with their own code.
        api.MapGet("/withings/connect", (HttpContext context, IDataProtectionProvider protection, IClock clock) =>
        {
            var minted = clock.GetCurrentInstant().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
            var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            var state = protection.CreateProtector(StatePurpose).Protect($"{minted}|{nonce}");
            return Results.Redirect(WithingsClient.AuthorizeRedirect(withings.ClientId, CallbackUri(context), state));
        });

        api.MapGet("/withings/callback", async (
            HttpContext context,
            string? code,
            string? state,
            string? error,
            WithingsClient client,
            FitnessDbContext database,
            IDataProtectionProvider protection,
            IClock clock,
            CancellationToken cancellationToken) =>
        {
            if (error is not null || string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(state))
            {
                return Results.Redirect("/fitness?withings=refused");
            }

            try
            {
                var parts = protection.CreateProtector(StatePurpose).Unprotect(state).Split('|', 2);
                var minted = Instant.FromUnixTimeSeconds(long.Parse(parts[0], CultureInfo.InvariantCulture));
                if (clock.GetCurrentInstant() - minted > StateLifetime) return Results.Redirect("/fitness?withings=expired");
            }
            catch (Exception e) when (e is CryptographicException or FormatException or IndexOutOfRangeException or OverflowException)
            {
                return Results.Redirect("/fitness?withings=refused");
            }

            WithingsTokens tokens;
            try
            {
                // Withings' code lapses 30 seconds after it is issued, so the
                // exchange happens here, before anything else.
                tokens = await client.ExchangeCodeAsync(code, CallbackUri(context), cancellationToken);
            }
            catch (WithingsException)
            {
                return Results.Redirect("/fitness?withings=failed");
            }

            var connection = await database.WithingsConnections.SingleOrDefaultAsync(c => c.Id == 1, cancellationToken);
            if (connection is null)
            {
                connection = new WithingsConnection { Id = 1, ProtectedRefreshToken = "", WithingsUserId = "" };
                database.WithingsConnections.Add(connection);
            }

            connection.ProtectedRefreshToken = protection.CreateProtector(WithingsSync.ProtectorPurpose).Protect(tokens.RefreshToken);
            connection.WithingsUserId = tokens.UserId;
            connection.ConnectedAt = clock.GetCurrentInstant();
            connection.LastUpdate = null;
            await database.SaveChangesAsync(cancellationToken);
            return Results.Redirect("/fitness?withings=connected");
        })
        // Withings' redirect back is a cross-site navigation, and the owner
        // cookie is SameSite=Strict, so the browser leaves it off, as with
        // OneDrive. The state carries the proof instead: only the owner-only
        // connect route mints it, Data Protection seals it, and it expires.
        .AllowAnonymous();

        api.MapPost("/withings/disconnect", async (FitnessDbContext database, CancellationToken cancellationToken) =>
        {
            await database.WithingsConnections.Where(c => c.Id == 1).ExecuteDeleteAsync(cancellationToken);
            return Results.NoContent();
        });

        return api;
    }

    internal static async Task<BodyFatCalibrationDto> CalibrationAsync(FitnessDbContext database, CancellationToken cancellationToken)
    {
        var scans = await database.DxaScans.AsNoTracking().OrderByDescending(s => s.Date).ToListAsync(cancellationToken);
        var metrics = await ScaleReadingsNearAsync(database, scans, cancellationToken);
        var offset = BodyFatCalibration.Offset(scans, metrics);
        return new BodyFatCalibrationDto(
            scans.Select(s => new DxaScanDto(s.Id, Iso(s.Date), s.BodyFatPercent)).ToList(),
            offset is null ? null : new BodyFatOffsetDto(Iso(offset.ScanDate), offset.DxaPercent, Iso(offset.ScaleDate), offset.ScalePercent, offset.Points));
    }

    /// <summary>The scale weigh-ins close enough to a scan to pair with it.</summary>
    internal static async Task<IReadOnlyList<BodyMetric>> ScaleReadingsNearAsync(
        FitnessDbContext database, IReadOnlyList<DxaScan> scans, CancellationToken cancellationToken)
    {
        if (scans.Count == 0) return [];
        var from = scans.Min(s => s.Date).PlusDays(-BodyFatCalibration.PairingDays);
        var to = scans.Max(s => s.Date).PlusDays(BodyFatCalibration.PairingDays);
        return await database.BodyMetrics.AsNoTracking()
            .Where(m => m.Date >= from && m.Date <= to && m.BodyFatPercent != null && m.BodyFatSource != null)
            .ToListAsync(cancellationToken);
    }

    /// <summary>The callback, on whatever host this request arrived at; registered on the app as-is.</summary>
    internal static string CallbackUri(HttpContext context) =>
        $"{context.Request.Scheme}://{context.Request.Host}{CallbackPath}";

    private static string Iso(LocalDate date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static IResult Fail(string message) => Results.Text(message, "text/plain", statusCode: StatusCodes.Status400BadRequest);
}
