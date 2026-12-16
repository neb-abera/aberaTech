using System.Globalization;
using System.Text.Json;
using NodaTime;

namespace aberaTech.Fitness.Withings;

/// <summary>
/// The Withings account the scale uploads to. Optional: without a client id and
/// secret the connection is never mapped and the Data tab says so.
/// </summary>
/// <remarks>
/// A Public API app on the Withings developer dashboard
/// (https://developer.withings.com/dashboard/), with the callback
/// <c>https://abera.tech/api/fitness/withings/callback</c>. The secret is a
/// container app secret, never appsettings.
/// </remarks>
public sealed class WithingsOptions
{
    public const string Section = "Withings";

    public string ClientId { get; set; } = string.Empty;

    public string ClientSecret { get; set; } = string.Empty;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
}

/// <summary>What a code exchange or a refresh hands back.</summary>
/// <param name="AccessToken">Good for 3 hours.</param>
/// <param name="RefreshToken">Rotated on every refresh. The one before stops working 8 hours later, so the newest is kept.</param>
/// <param name="ExpiresInSeconds">The access token's lifetime.</param>
/// <param name="UserId">The Withings user the grant is for.</param>
public sealed record WithingsTokens(string AccessToken, string RefreshToken, int ExpiresInSeconds, string UserId);

/// <summary>One measurement group: the readings a single step on the scale produced.</summary>
/// <param name="Taken">When the step on the scale happened.</param>
/// <param name="Measures">Each reading by Withings measure type, already scaled to its unit.</param>
public sealed record WithingsGroup(Instant Taken, IReadOnlyDictionary<int, double> Measures);

/// <summary>A page of groups, and what to ask for next.</summary>
public sealed record WithingsPage(IReadOnlyList<WithingsGroup> Groups, string? TimeZone, long? UpdateTime, bool More, int Offset);

/// <summary>Why a call failed, in words the Data tab can show.</summary>
public sealed class WithingsException(string message, int? status = null) : Exception(message)
{
    /// <summary>The Withings status code, when Withings answered with one.</summary>
    public int? Status { get; } = status;
}

/// <summary>
/// The Withings Public API, as far as reading weigh-ins goes: the
/// authorization-code round trip, refresh, and Measure - Getmeas. Raw HTTP, as
/// the OneDrive and Hevy calls are.
/// </summary>
/// <remarks>
/// Withings answers HTTP 200 for most failures and puts the outcome in a
/// <c>status</c> field, 0 for success ("Response status", Withings API
/// reference). The scale uploads over Wi-Fi to Withings, so this reads the
/// weigh-in with no phone in the path. Apple Health would need a Withings+
/// subscription for the Withings app to write body fat there (checked on
/// 2026-12-15).
/// </remarks>
public sealed class WithingsClient(HttpClient http, WithingsOptions options)
{
    public const string AuthorizeUrl = "https://account.withings.com/oauth2_user/authorize2";
    public const string TokenUrl = "https://wbsapi.withings.net/v2/oauth2";
    public const string MeasureUrl = "https://wbsapi.withings.net/measure";
    public const string Scope = "user.metrics";

    /// <summary>Withings measure types this app stores.</summary>
    public const int Weight = 1, FatFreeMass = 5, FatRatio = 6, FatMass = 8;

    /// <summary>The types asked for in one getmeas call.</summary>
    public static readonly string MeasureTypes = string.Join(",", new[] { Weight, FatFreeMass, FatRatio, FatMass });

    /// <summary>Where to send the browser to grant access.</summary>
    public static string AuthorizeRedirect(string clientId, string redirectUri, string state)
    {
        var query = new Dictionary<string, string>
        {
            ["response_type"] = "code",
            ["client_id"] = clientId,
            ["scope"] = Scope,
            ["redirect_uri"] = redirectUri,
            ["state"] = state
        };

        return AuthorizeUrl + "?" + string.Join("&", query.Select(kv =>
            $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
    }

    public Task<WithingsTokens> ExchangeCodeAsync(string code, string redirectUri, CancellationToken cancellationToken) =>
        TokenAsync(new Dictionary<string, string>
        {
            ["action"] = "requesttoken",
            ["grant_type"] = "authorization_code",
            ["client_id"] = options.ClientId,
            ["client_secret"] = options.ClientSecret,
            ["code"] = code,
            ["redirect_uri"] = redirectUri
        }, cancellationToken);

    public Task<WithingsTokens> RefreshAsync(string refreshToken, CancellationToken cancellationToken) =>
        TokenAsync(new Dictionary<string, string>
        {
            ["action"] = "requesttoken",
            ["grant_type"] = "refresh_token",
            ["client_id"] = options.ClientId,
            ["client_secret"] = options.ClientSecret,
            ["refresh_token"] = refreshToken
        }, cancellationToken);

    /// <summary>
    /// Every real measurement (category 1) changed since <paramref name="lastUpdate"/>,
    /// walked page by page while Withings says there is more.
    /// </summary>
    public async Task<(IReadOnlyList<WithingsGroup> Groups, string? TimeZone, long? UpdateTime)> MeasuresSinceAsync(
        string accessToken, long lastUpdate, CancellationToken cancellationToken)
    {
        var groups = new List<WithingsGroup>();
        string? zone = null;
        long? updateTime = null;
        var offset = 0;

        // A cap well past any one account's history, so a server that keeps
        // saying "more" cannot hold the sync for ever.
        for (var page = 0; page < 50; page++)
        {
            var form = new Dictionary<string, string>
            {
                ["action"] = "getmeas",
                ["meastypes"] = MeasureTypes,
                ["category"] = "1",
                ["lastupdate"] = lastUpdate.ToString(CultureInfo.InvariantCulture)
            };
            if (offset > 0) form["offset"] = offset.ToString(CultureInfo.InvariantCulture);

            using var request = new HttpRequestMessage(HttpMethod.Post, MeasureUrl) { Content = new FormUrlEncodedContent(form) };
            request.Headers.Authorization = new("Bearer", accessToken);
            using var response = await http.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode) throw new WithingsException($"Withings answered {(int)response.StatusCode}.");

            var parsed = ParseMeasures(body);
            groups.AddRange(parsed.Groups);
            zone ??= parsed.TimeZone;
            updateTime ??= parsed.UpdateTime;
            if (!parsed.More) break;
            offset = parsed.Offset;
        }

        return (groups, zone, updateTime);
    }

    /// <summary>One getmeas answer, read. Public for the tests, which feed it Withings' own example.</summary>
    public static WithingsPage ParseMeasures(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var status = Status(root);
        if (status != 0) throw new WithingsException(Describe(status), status);

        var body = root.GetProperty("body");
        var groups = new List<WithingsGroup>();
        if (body.TryGetProperty("measuregrps", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var group in list.EnumerateArray())
            {
                // Category 2 is a goal the user typed, never a measurement.
                if (group.TryGetProperty("category", out var category) && category.TryGetInt32(out var c) && c != 1) continue;
                if (!group.TryGetProperty("date", out var date) || !date.TryGetInt64(out var seconds)) continue;

                var measures = new Dictionary<int, double>();
                foreach (var measure in group.GetProperty("measures").EnumerateArray())
                {
                    var type = measure.GetProperty("type").GetInt32();
                    var value = measure.GetProperty("value").GetInt64();
                    var unit = measure.GetProperty("unit").GetInt32();
                    measures[type] = value * Math.Pow(10, unit);
                }

                groups.Add(new WithingsGroup(Instant.FromUnixTimeSeconds(seconds), measures));
            }
        }

        var zone = body.TryGetProperty("timezone", out var tz) && tz.ValueKind == JsonValueKind.String ? tz.GetString() : null;
        long? update = body.TryGetProperty("updatetime", out var u) && u.TryGetInt64(out var t) ? t : null;
        var more = body.TryGetProperty("more", out var m) && (m.ValueKind == JsonValueKind.True || (m.TryGetInt32(out var mi) && mi != 0));
        var offset = body.TryGetProperty("offset", out var o) && o.TryGetInt32(out var oi) ? oi : 0;
        return new WithingsPage(groups, zone, update, more, offset);
    }

    /// <summary>One token answer, read.</summary>
    public static WithingsTokens ParseTokens(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var status = Status(root);
        if (status != 0) throw new WithingsException(Describe(status), status);

        var body = root.GetProperty("body");
        var access = body.TryGetProperty("access_token", out var a) ? a.GetString() : null;
        var refresh = body.TryGetProperty("refresh_token", out var r) ? r.GetString() : null;
        if (string.IsNullOrEmpty(access) || string.IsNullOrEmpty(refresh)) throw new WithingsException("Withings answered without a token.");

        var expires = body.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 10800;
        var user = body.TryGetProperty("userid", out var id)
            ? id.ValueKind == JsonValueKind.Number ? id.GetRawText() : id.GetString() ?? ""
            : "";
        return new WithingsTokens(access, refresh, expires, user);
    }

    private async Task<WithingsTokens> TokenAsync(Dictionary<string, string> form, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenUrl) { Content = new FormUrlEncodedContent(form) };
        using var response = await http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode) throw new WithingsException($"Withings sign-in answered {(int)response.StatusCode}.");
        return ParseTokens(body);
    }

    private static int Status(JsonElement root) =>
        root.TryGetProperty("status", out var s) && s.TryGetInt32(out var value) ? value : -1;

    /// <summary>
    /// The statuses that need the owner say so. 100 to 102, 200, 401 and 214
    /// are authentication failures, 343 is a missing or invalid token, and 601
    /// is the rate limit ("Response status", Withings API reference).
    /// </summary>
    internal static string Describe(int status) => status switch
    {
        100 or 101 or 102 or 200 or 214 or 401 or 342 or 343 => "Withings refused the stored sign-in. Connect Withings again.",
        601 => "Withings is limiting requests. The next run tries again.",
        _ => $"Withings answered status {status}."
    };
}
