using System.Text;
using System.Text.Json;

namespace aberaTech.Scheduling.Alerts;

/// <summary>Reads the calendar from its secret iCal address.</summary>
/// <remarks>
/// The address is a credential: anyone holding it reads the calendar. It is
/// never logged and never put in an exception message. The client is
/// registered with its loggers removed, and Program.cs filters it out of
/// the request traces.
/// </remarks>
public sealed class CalendarFeed(HttpClient http, AlertsOptions options)
{
    /// <summary>A calendar with years of history is a few megabytes. Past this it is not a calendar.</summary>
    public const int MaxBytes = 20 * 1024 * 1024;

    public async Task<string> FetchAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, options.CalendarIcsUrl);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new CalendarFeedException($"HTTP {(int)response.StatusCode}");
        }

        if (response.Content.Headers.ContentLength > MaxBytes)
        {
            throw new CalendarFeedException("The feed is larger than 20 MB.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MaxBytes)
            {
                throw new CalendarFeedException("The feed is larger than 20 MB.");
            }

            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}

/// <summary>What Pushover said. The error is safe to show and log: a status or an exception type.</summary>
/// <param name="Receipt">For an emergency message: Pushover's receipt, which cancels its repeats. Null otherwise.</param>
public sealed record PushoverResult(bool Ok, string? Error, string? Receipt = null)
{
    public string Outcome => Ok ? "sent" : $"failed: {Error}";
}

/// <summary>
/// How one message is sent: the priority, and for priority 2 how often it
/// sounds again and when it gives up. A null field is left out of the request.
/// </summary>
/// <param name="Callback">For priority 2: where Pushover posts the acknowledgment (<see cref="PushoverCallback"/>).</param>
/// <param name="TtlSeconds">Pushover deletes the message from the phone after this many seconds (pushover.net/api#ttl). Ignored at priority 2.</param>
public sealed record PushoverDelivery(int Priority, int? RetrySeconds, int? ExpireSeconds, string? Sound, string? Callback = null, string? Url = null, int? TtlSeconds = null);

/// <summary>
/// One Pushover message, sent the way <see cref="AlertSettings"/> says. At
/// emergency priority it sounds again every retry until the owner
/// acknowledges it in the Pushover app, for at most 50 sounds or the expiry,
/// whichever comes first.
/// </summary>
/// <remarks>
/// A send that failed before Pushover took it (a 5xx, or no connection) is
/// tried once more after <see cref="AlertsOptions.PushoverRetrySeconds"/>.
/// A timeout is not: the first request may have been delivered, and one
/// alert means one.
/// </remarks>
/// <summary>
/// The devices Pushover delivers to, and whether the account holds a license.
/// A device with no license is on Pushover's 30-day trial, and Pushover stops
/// delivering to it when the trial ends.
/// </summary>
public sealed record PushoverAccount(IReadOnlyList<string> Devices, bool Licensed);

public sealed class PushoverClient(HttpClient http, AlertsOptions options)
{
    public const string Endpoint = "https://api.pushover.net/1/messages.json";

    /// <summary>
    /// Pushover's emergency priority, which every alarm goes at. It bypasses
    /// Pushover's quiet hours and repeats until acknowledged. With the app's Critical Alerts setting on, an iPhone
    /// plays it through the silent switch and Focus too. See
    /// pushover.net/api#priority.
    /// </summary>
    public const int EmergencyPriority = 2;

    /// <summary>Pushover's floor for the seconds between emergency sounds.</summary>
    public const int MinRetrySeconds = 30;

    /// <summary>Pushover's ceiling for an emergency message's expiry: 3 hours.</summary>
    public const int MaxExpireSeconds = 10800;

    /// <summary>Pushover stops an emergency message after this many sounds, whatever the expiry says.</summary>
    public const int MaxEmergencySounds = 50;

    /// <summary>The names of Pushover's built-in sounds (<see cref="PushoverSounds.BuiltIn"/>).</summary>
    public static readonly IReadOnlyList<string> Sounds = [.. PushoverSounds.BuiltIn.Select(sound => sound.Name)];

    /// <summary>pushover.net/api#sounds: the built-ins and the sounds uploaded to the account that owns the app token.</summary>
    public const string SoundsEndpoint = "https://api.pushover.net/1/sounds.json";

    /// <summary>The answer is a few kilobytes. Past this it is not a sound list.</summary>
    public const int MaxSoundsBytes = 64 * 1024;

    /// <summary>At most this many sounds are taken from the answer.</summary>
    public const int MaxSounds = 200;

    /// <summary>The longest sound name taken from the answer.</summary>
    public const int MaxSoundName = 64;

    /// <summary>A description longer than this is cut.</summary>
    public const int MaxSoundDescription = 100;

    /// <summary>A request for the sound list. Its URL carries the app token, so it is kept out of request traces.</summary>
    public static bool IsSoundsRequest(Uri? url) =>
        url is { IsAbsoluteUri: true }
        && string.Equals(url.GetLeftPart(UriPartial.Path), SoundsEndpoint, StringComparison.OrdinalIgnoreCase);

    /// <summary>Letters, digits, underscore and dash, at most <see cref="MaxSoundName"/>.</summary>
    public static bool IsSoundName(string? value) =>
        value is { Length: > 0 and <= MaxSoundName } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    public const int MaxTitle = 250;

    public const int MaxMessage = 1024;

    /// <summary>Pushover's receipts are 30 letters and digits. Anything else in the answer is not stored or used.</summary>
    public const int MaxReceiptLength = 64;

    /// <summary>Stops an emergency message's repeats: pushover.net/api/receipts#cancel.</summary>
    public static string CancelEndpoint(string receipt) => $"https://api.pushover.net/1/receipts/{receipt}/cancel.json";

    /// <summary>One receipt's state: pushover.net/api/receipts#poll. The URL carries the app token.</summary>
    public static string ReceiptEndpoint(string receipt) => $"https://api.pushover.net/1/receipts/{receipt}.json";

    /// <summary>
    /// A request to Pushover's receipts API. Polling one takes the app token
    /// in its query string, so these are kept out of request traces.
    /// </summary>
    public static bool IsReceiptsRequest(Uri? url) =>
        url is { IsAbsoluteUri: true }
        && string.Equals(url.Host, "api.pushover.net", StringComparison.OrdinalIgnoreCase)
        && url.AbsolutePath.StartsWith("/1/receipts/", StringComparison.Ordinal);

    /// <summary>
    /// Asks Pushover whether the message with this receipt was acknowledged.
    /// True or false as Pushover answers. Null when Pushover could not be
    /// asked or answered with anything but a receipt.
    /// </summary>
    public async Task<bool?> IsAcknowledgedAsync(string receipt, CancellationToken cancellationToken)
    {
        if (!IsReceipt(receipt)) return null;

        try
        {
            var url = $"{ReceiptEndpoint(receipt)}?token={Uri.EscapeDataString(options.PushoverAppToken ?? "")}";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode) return null;

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (body.Length > 4096) return null;
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind != JsonValueKind.Object
                || !json.RootElement.TryGetProperty("status", out var status)
                || status.ValueKind != JsonValueKind.Number
                || status.GetInt32() != 1
                || !json.RootElement.TryGetProperty("acknowledged", out var acknowledged)
                || acknowledged.ValueKind != JsonValueKind.Number)
            {
                return null;
            }

            return acknowledged.GetInt32() == 1;
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (FormatException)
        {
            return null;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>Letters and digits, at most <see cref="MaxReceiptLength"/>, so it is safe in a URL path.</summary>
    public static bool IsReceipt(string? value) =>
        value is { Length: > 0 and <= MaxReceiptLength } && value.All(char.IsAsciiLetterOrDigit);

    public const string ValidateEndpoint = "https://api.pushover.net/1/users/validate.json";

    /// <summary>
    /// The names of the devices that receive messages for the user key.
    /// Empty when Pushover says the user has no active device, which is what
    /// it says once the app's trial ends without a license or the phone signs
    /// out. Null when Pushover cannot be reached or answers otherwise. The
    /// form carries the keys in the body, never the URL.
    /// </summary>
    public async Task<PushoverAccount?> DevicesAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["token"] = options.PushoverAppToken ?? "",
                ["user"] = options.PushoverUserKey ?? ""
            });
            using var response = await http.PostAsync(ValidateEndpoint, content, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (body.Length > 16_384) return null;
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array
                && errors.EnumerateArray().Any(error => error.ValueKind == JsonValueKind.String
                                                        && error.GetString()!.Contains("no active devices", StringComparison.OrdinalIgnoreCase)))
            {
                return new PushoverAccount([], false);
            }

            if (!response.IsSuccessStatusCode
                || !root.TryGetProperty("devices", out var devices)
                || devices.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var licensed = root.TryGetProperty("licenses", out var licenses)
                           && licenses.ValueKind == JsonValueKind.Array
                           && licenses.GetArrayLength() > 0;
            return new PushoverAccount(
                [.. devices.EnumerateArray().Where(device => device.ValueKind == JsonValueKind.String).Select(device => device.GetString()!).Take(20)],
                licensed);
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>
    /// The account's sound list as name and description, in Pushover's
    /// order. Null when Pushover cannot be reached or answers with anything
    /// but a sound list. A name that is not a plain sound name is dropped.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>?> SoundsAsync(CancellationToken cancellationToken)
    {
        try
        {
            var url = $"{SoundsEndpoint}?token={Uri.EscapeDataString(options.PushoverAppToken ?? "")}";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxSoundsBytes) return null;

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var buffer = new byte[MaxSoundsBytes + 1];
            var length = 0;
            int read;
            while (length < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(length), cancellationToken)) > 0)
            {
                length += read;
            }

            if (length > MaxSoundsBytes) return null;

            using var json = JsonDocument.Parse(buffer.AsMemory(0, length));
            if (json.RootElement.ValueKind != JsonValueKind.Object
                || !json.RootElement.TryGetProperty("sounds", out var sounds)
                || sounds.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var list = new Dictionary<string, string>();
            foreach (var sound in sounds.EnumerateObject())
            {
                if (list.Count == MaxSounds) break;
                if (!IsSoundName(sound.Name) || sound.Value.ValueKind != JsonValueKind.String) continue;
                var description = sound.Value.GetString()!.Trim();
                list[sound.Name] = description.Length == 0
                    ? sound.Name
                    : description.Length <= MaxSoundDescription ? description : description[..MaxSoundDescription];
            }

            return list.Count == 0 ? null : list;
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    public async Task<PushoverResult> SendAsync(
        string title, string message, PushoverDelivery delivery, CancellationToken cancellationToken)
    {
        static string Number(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var fields = new Dictionary<string, string>
        {
            ["token"] = options.PushoverAppToken ?? "",
            ["user"] = options.PushoverUserKey ?? "",
            ["title"] = AlertText.Title(title),
            ["message"] = message.Length <= MaxMessage ? message : message[..MaxMessage],
            ["priority"] = Number(delivery.Priority)
        };
        if (delivery.RetrySeconds is { } retry) fields["retry"] = Number(retry);
        if (delivery.ExpireSeconds is { } expire) fields["expire"] = Number(expire);
        if (delivery.Sound is { } sound) fields["sound"] = sound;
        if (delivery.Priority == EmergencyPriority && delivery.Callback is { } callback) fields["callback"] = callback;
        if (delivery.Url is { } url) fields["url"] = url;
        if (delivery.TtlSeconds is { } ttl && delivery.Priority != EmergencyPriority) fields["ttl"] = Number(ttl);

        for (var attempt = 1; ; attempt++)
        {
            var last = attempt == 2;
            try
            {
                using var content = new FormUrlEncodedContent(fields);
                using var response = await http.PostAsync(Endpoint, content, cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    return new PushoverResult(
                        true,
                        null,
                        delivery.Priority == EmergencyPriority ? await ReceiptAsync(response, cancellationToken) : null);
                }

                var failure = $"HTTP {(int)response.StatusCode}";
                if (last || (int)response.StatusCode < 500) return new PushoverResult(false, failure);
            }
            catch (HttpRequestException exception) when (!last && exception.HttpRequestError
                                                             is HttpRequestError.ConnectionError
                                                             or HttpRequestError.NameResolutionError)
            {
                // Never reached Pushover: nothing was delivered. Try once more.
            }
            catch (HttpRequestException exception)
            {
                return new PushoverResult(false, exception.HttpRequestError == HttpRequestError.Unknown
                    ? nameof(HttpRequestException)
                    : exception.HttpRequestError.ToString());
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new PushoverResult(false, "Timeout");
            }

            await Task.Delay(TimeSpan.FromSeconds(Math.Max(0, options.PushoverRetrySeconds)), cancellationToken);
        }
    }

    /// <summary>
    /// Cancels the repeats of the emergency message with this receipt. Once:
    /// a failure is reported to the caller, which logs it. The message then
    /// repeats until acknowledged in Pushover or until it expires.
    /// </summary>
    public async Task<PushoverResult> CancelAsync(string receipt, CancellationToken cancellationToken)
    {
        if (!IsReceipt(receipt)) return new PushoverResult(false, "Not a receipt");

        try
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["token"] = options.PushoverAppToken ?? ""
            });
            using var response = await http.PostAsync(CancelEndpoint(receipt), content, cancellationToken);
            return response.IsSuccessStatusCode
                ? new PushoverResult(true, null)
                : new PushoverResult(false, $"HTTP {(int)response.StatusCode}");
        }
        catch (HttpRequestException exception)
        {
            return new PushoverResult(false, exception.HttpRequestError == HttpRequestError.Unknown
                ? nameof(HttpRequestException)
                : exception.HttpRequestError.ToString());
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new PushoverResult(false, "Timeout");
        }
    }

    /// <summary>The receipt in Pushover's answer, or null when there is none or it is not one.</summary>
    private static async Task<string?> ReceiptAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (body.Length > 4096) return null;
            using var json = System.Text.Json.JsonDocument.Parse(body);
            return json.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                   && json.RootElement.TryGetProperty("receipt", out var receipt)
                   && receipt.ValueKind == System.Text.Json.JsonValueKind.String
                   && IsReceipt(receipt.GetString())
                ? receipt.GetString()
                : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
