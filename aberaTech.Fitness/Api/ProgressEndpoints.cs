using System.Text;
using System.Text.Json;
using aberaTech.Fitness.Data;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace aberaTech.Fitness.Api;

/// <summary>
/// The owner's saved documents: what the study plans, the course planner,
/// the bookmark list, the plan page and the network page keep between visits.
/// </summary>
/// <remarks>
/// One document per key, the key from a short allowlist, the body an opaque
/// JSON object. The route group these are mapped into carries the owner
/// policy, so an anonymous visitor gets a 401 before any of this runs: they
/// can neither read the owner's progress nor write anything into the
/// database. The size cap is the other half of that: even the owner cannot
/// grow a row past a quarter of a megabyte.
/// </remarks>
public static class ProgressEndpoints
{
    /// <summary>The documents that exist. Anything else is a 404, not a new row.</summary>
    public static readonly IReadOnlyList<string> Keys = ["rf-training", "signal-processing", "quantum-cryptography", "planner", "links", "plan", "network", "training", "math-degree"];

    public const int MaxBytes = 256 * 1024;

    public static bool IsKnownKey(string? key) =>
        key is not null && Keys.Contains(key, StringComparer.Ordinal);

    /// <summary>
    /// A document must be a JSON object, not an array, a string or garbage: the
    /// pages read back objects, and a row holding anything else would be a
    /// page that cannot load.
    /// </summary>
    public static bool IsJsonObject(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>The document whose entries the page renders as links.</summary>
    public const string LinksKey = "links";

    /// <summary>
    /// Every bookmark in a links document is an http or https address with a
    /// host. The page puts each one in an <c>href</c>, and a
    /// <c>javascript:</c> or <c>data:</c> address there runs when it is
    /// clicked. The page refuses them as they are typed. This is the check a
    /// request that did not come from the page meets.
    /// </summary>
    public static bool HasOnlyWebLinks(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("links", out var links)) return true;
        if (links.ValueKind != JsonValueKind.Array) return false;

        foreach (var link in links.EnumerateArray())
        {
            if (link.ValueKind != JsonValueKind.Object) return false;
            if (!link.TryGetProperty("url", out var url)) continue;
            if (url.ValueKind != JsonValueKind.String || !IsWebAddress(url.GetString()!)) return false;
        }

        return true;
    }

    /// <summary>
    /// An absolute http or https address with a host, spelled from its first
    /// character. A browser strips leading spaces and control characters
    /// before it reads the scheme, so a prefix check on the raw text is what
    /// keeps " javascript:" out.
    /// </summary>
    public static bool IsWebAddress(string url) =>
        (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
         || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        && !url.Any(char.IsControl)
        && Uri.TryCreate(url, UriKind.Absolute, out var parsed)
        && (parsed.Scheme == Uri.UriSchemeHttps || parsed.Scheme == Uri.UriSchemeHttp)
        && !string.IsNullOrEmpty(parsed.Host);

    public static IEndpointRouteBuilder MapProgressEndpoints(this IEndpointRouteBuilder progress)
    {
        progress.MapGet("/{key}", async (string key, FitnessDbContext database, CancellationToken cancellationToken) =>
        {
            if (!IsKnownKey(key)) return Results.NotFound();

            var row = await database.Documents.AsNoTracking()
                .SingleOrDefaultAsync(document => document.Key == key, cancellationToken);
            return row is null
                ? Results.NotFound()
                : Results.Content(row.Json, "application/json", Encoding.UTF8);
        });

        progress.MapPut("/{key}", async (
            string key,
            HttpRequest request,
            FitnessDbContext database,
            IClock clock,
            CancellationToken cancellationToken) =>
        {
            if (!IsKnownKey(key)) return Results.NotFound();
            if (request.ContentLength is > MaxBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

            // Read at most the cap plus one byte: a body that lies about its
            // length, or sends none, still cannot exceed it.
            using var reader = new StreamReader(request.Body, Encoding.UTF8);
            var buffer = new char[MaxBytes + 1];
            var read = await reader.ReadBlockAsync(buffer, cancellationToken);
            if (read > MaxBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

            var json = new string(buffer, 0, read);
            if (!IsJsonObject(json)) return Results.BadRequest("A document is a JSON object.");
            if (key == LinksKey && !HasOnlyWebLinks(json)) return Results.BadRequest("A link is an http or https address.");

            var row = await database.Documents.FindAsync([key], cancellationToken);
            if (row is null)
            {
                database.Documents.Add(new OwnerDocument { Key = key, Json = json, UpdatedAt = clock.GetCurrentInstant() });
            }
            else
            {
                row.Json = json;
                row.UpdatedAt = clock.GetCurrentInstant();
            }

            await database.SaveChangesAsync(cancellationToken);
            return Results.NoContent();
        });

        return progress;
    }
}
