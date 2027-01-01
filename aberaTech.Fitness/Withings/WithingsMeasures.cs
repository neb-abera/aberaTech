using System.Text.Json;
using NodaTime;

namespace aberaTech.Fitness.Withings;

/// <summary>One measurement group: the readings a single step on the scale produced.</summary>
/// <param name="Taken">When the step on the scale happened.</param>
/// <param name="Measures">Each reading by Withings measure type, already scaled to its unit.</param>
public sealed record WithingsGroup(Instant Taken, IReadOnlyDictionary<int, double> Measures);

/// <summary>One getmeas answer, read.</summary>
public sealed record WithingsPage(IReadOnlyList<WithingsGroup> Groups, string? TimeZone);

/// <summary>Why an answer could not be read, in words the Data tab can show.</summary>
public sealed class WithingsException(string message, int? status = null) : Exception(message)
{
    /// <summary>The Withings status code, when Withings answered with one.</summary>
    public int? Status { get; } = status;
}

/// <summary>
/// Withings' getmeas answer, as the dev box reads it from Withings' own web
/// app with the box's signed-in session.
/// </summary>
/// <remarks>
/// Withings' Public API and its Apple Health sync both need a Withings+
/// subscription, $99.50 a year, for an account made on or after 13 Oct 2026
/// (developer.withings.com "API plans", and API Terms section 5.2). Neb's
/// account was made on 16 Dec 2026. Withings says every owner keeps direct
/// access to their own data, and app.withings.com reads it with the same
/// getmeas call and answer shape the Public API documents. The box sends
/// that answer here (README, "The Withings scale").
/// </remarks>
public static class WithingsMeasures
{
    /// <summary>Withings measure types this app stores.</summary>
    public const int Weight = 1, FatFreeMass = 5, FatRatio = 6, FatMass = 8;

    /// <summary>
    /// The attributions of a value someone typed instead of the scale measuring
    /// it: 2 typed by the user, 4 typed when the account was made ("Measure -
    /// Getmeas", attrib). An account begins with a weight typed at sign-up.
    /// </summary>
    public static readonly IReadOnlySet<int> TypedAttributions = new HashSet<int> { 2, 4 };

    /// <summary>Reads one getmeas answer: real scale measurements only.</summary>
    public static WithingsPage Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new WithingsException("Withings' answer was not JSON.");
        }

        using (document)
        {
            var root = document.RootElement;
            var status = root.TryGetProperty("status", out var s) && s.TryGetInt32(out var value) ? value : -1;
            if (status != 0) throw new WithingsException(Describe(status), status);

            var body = root.GetProperty("body");
            var groups = new List<WithingsGroup>();
            if (body.TryGetProperty("measuregrps", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var group in list.EnumerateArray())
                {
                    // Category 2 is a goal the user typed, never a measurement.
                    if (group.TryGetProperty("category", out var category) && category.TryGetInt32(out var c) && c != 1) continue;
                    if (group.TryGetProperty("attrib", out var attrib) && attrib.TryGetInt32(out var a) && TypedAttributions.Contains(a)) continue;
                    if (!group.TryGetProperty("date", out var date) || !date.TryGetInt64(out var seconds)) continue;

                    var measures = new Dictionary<int, double>();
                    foreach (var measure in group.GetProperty("measures").EnumerateArray())
                    {
                        var type = measure.GetProperty("type").GetInt32();
                        // The web app's answer repeats some types per body
                        // segment. The stored types appear once a group.
                        if (measures.ContainsKey(type)) continue;
                        measures[type] = measure.GetProperty("value").GetInt64() * Math.Pow(10, measure.GetProperty("unit").GetInt32());
                    }

                    groups.Add(new WithingsGroup(Instant.FromUnixTimeSeconds(seconds), measures));
                }
            }

            var zone = body.TryGetProperty("timezone", out var tz) && tz.ValueKind == JsonValueKind.String ? tz.GetString() : null;
            return new WithingsPage(groups, zone);
        }
    }

    /// <summary>
    /// The statuses that mean the session is gone say so. 100 to 102, 200,
    /// 214, 401, 342 and 343 are authentication failures, and 601 is the rate
    /// limit ("Response status", Withings API reference).
    /// </summary>
    internal static string Describe(int status) => status switch
    {
        100 or 101 or 102 or 200 or 214 or 401 or 342 or 343 => "Withings refused the box's session. Sign in to app.withings.com in the box's Chrome.",
        601 => "Withings is limiting requests. The next read tries again.",
        _ => $"Withings answered status {status}."
    };
}
