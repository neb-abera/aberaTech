using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using aberaTech.Scheduling.Alerts;
using aberaTech.Server.Tests.Admin;
using aberaTech.Server.Tests.Support;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NodaTime;
using Xunit;
using static aberaTech.Server.Tests.Alerts.Feeds;

namespace aberaTech.Server.Tests.Alerts;

/// <summary>
/// Undo of an event deletion from the phone: the event comes back on
/// Google Calendar, out of its trash or as the occurrence it canceled, with
/// its reminders and its type. Neb asked on 2026-12-21 for one tap with Undo
/// on every delete (abera-alarms #131). Google is <see cref="FakeGoogleCalendar"/>.
/// </summary>
public sealed class AlertEventRestoreRouteTests : IDisposable
{
    /// <summary>08:00 New York time on Wednesday 28 October 2026.</summary>
    private static readonly Instant Eight = Instant.FromUtc(2026, 10, 28, 12, 0);

    private const string StandupKey = "standup@google.com|20261028T130000Z";

    private const string DailyToday = "daily@google.com|20261028T140000Z";

    private const string DailyTomorrow = "daily@google.com|20261029T140000Z";

    private static string Standup() => Event(
        "standup@google.com", "Standup", "20261028T090000", "20261028T093000", "Room 1", alarms: [Popup("-PT15M")]);

    private static string Daily() => Event(
        "daily@google.com", "Daily", "20261028T100000", "20261028T103000", "Room 2",
        extra: ["RRULE:FREQ=DAILY;COUNT=7"], alarms: [Popup("-PT10M")]);

    private readonly FakeClock _clock = new(Eight);
    private readonly InMemoryAlertStore _store = new();
    private readonly InMemoryAlertDeviceStore _devices = new();
    private readonly FakeGoogleCalendar _google = new();
    private readonly RecordingHandler _pushover = new(() => RecordingHandler.Text(
        HttpStatusCode.OK, "{\"status\":1,\"request\":\"r\",\"receipt\":\"rcpt30lettersanddigits0000000a\"}", "application/json"));
    private readonly RecordingHandler _calendar;
    private readonly TestApp _app;

    public AlertEventRestoreRouteTests()
    {
        _calendar = new RecordingHandler(() => RecordingHandler.Text(HttpStatusCode.OK, Ics(Standup(), Daily()), "text/calendar"));
        _app = new TestApp(AlertsRouteTests.Settings(), services =>
        {
            services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
            services.RemoveAll<IHostedService>();
            services.AddSingleton<IClock>(_clock);
            services.AddSingleton<IAlertStore>(_store);
            services.AddSingleton<IAlertDeviceStore>(_devices);
            services.AddSingleton(new AlertsOptions
            {
                CalendarIcsUrl = AlertsRouteTests.FeedUrl,
                PushoverAppToken = AlertsRouteTests.AppToken,
                PushoverUserKey = AlertsRouteTests.UserKey,
                PushoverRetrySeconds = 0
            });
            services.AddHttpClient<CalendarFeed>().ConfigurePrimaryHttpMessageHandler(() => _calendar);
            services.AddHttpClient<PushoverClient>().ConfigurePrimaryHttpMessageHandler(() => _pushover);
            services.AddSingleton<IAlertCalendarGrant>(_google);
            services.AddHttpClient<GoogleAlertEvents>().ConfigurePrimaryHttpMessageHandler(_google.Handler);
        });
        _google.Seed("standup@google.com", "Dial-in: room 1", summary: "Standup");
        _google.Seed("daily@google.com", recurring: true, start: Instant.FromUtc(2026, 10, 28, 14, 0), summary: "Daily");
        _app.Factory.Services.GetRequiredService<CalendarAlertWorker>().ReadNowAsync(CancellationToken.None).GetAwaiter().GetResult();
    }

    public void Dispose() => _app.Dispose();

    private HttpClient Owner() => _app.CreateClient().SignedInAs(_app.Factory.Services, AdminRouteTests.Owner);

    private async Task<HttpClient> PhoneAsync()
    {
        using var owner = Owner();
        using var paired = await owner.PostAsJsonAsync("/api/alerts/devices", new { name = "Phone" });
        var token = (await paired.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        var phone = _app.CreateClient();
        phone.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return phone;
    }

    private static Task<HttpResponseMessage> Delete(HttpClient client, string key, string scope) =>
        client.PostAsJsonAsync("/api/alerts/events/delete", new { key, scope });

    private static Task<HttpResponseMessage> Restore(HttpClient client, string key, string scope) =>
        client.PostAsJsonAsync("/api/alerts/events/restore", new { key, scope });

    private static async Task<List<JsonElement>> AlertsOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("alerts").EnumerateArray().ToList();

    private static JsonElement ByKey(List<JsonElement> alerts, string key) =>
        Assert.Single(alerts, alert => alert.GetProperty("key").GetString() == key);

    [Fact]
    public async Task Undo_of_one_deleted_occurrence_brings_that_instance_back()
    {
        using var phone = await PhoneAsync();
        using var deleted = await Delete(phone, DailyTomorrow, "occurrence");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);

        using var restored = await Restore(phone, DailyTomorrow, "occurrence");

        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        ByKey(await AlertsOf(restored), DailyTomorrow);
        Assert.Empty(_google.Cancelled("daily@google.com"));
        var write = _google.Writes[^1];
        Assert.Equal("restore-instance", write.Kind);
        Assert.EndsWith("_20261029T140000Z", write.Target);
        Assert.Empty(await _store.EventChangesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Undo_of_a_deleted_event_takes_it_out_of_googles_trash()
    {
        using var phone = await PhoneAsync();
        using var deleted = await Delete(phone, StandupKey, "occurrence");
        Assert.Null(_google.Master("standup@google.com"));

        using var restored = await Restore(phone, StandupKey, "occurrence");

        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        ByKey(await AlertsOf(restored), StandupKey);
        Assert.NotNull(_google.Master("standup@google.com"));
        Assert.Equal("restore-master", _google.Writes[^1].Kind);
    }

    [Fact]
    public async Task Undo_of_a_deleted_series_brings_every_occurrence_back()
    {
        using var phone = await PhoneAsync();
        using var deleted = await Delete(phone, DailyTomorrow, "series");
        Assert.DoesNotContain(await AlertsOf(deleted), alert => alert.GetProperty("key").GetString() == DailyToday);

        using var restored = await Restore(phone, DailyTomorrow, "series");

        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        var alerts = await AlertsOf(restored);
        ByKey(alerts, DailyToday);
        ByKey(alerts, DailyTomorrow);
        Assert.NotNull(_google.Master("daily@google.com"));
    }

    /// <summary>The reminders and the type stay with the event: a restore brings it back as it rang before.</summary>
    [Fact]
    public async Task An_event_comes_back_with_its_type_and_its_reminder()
    {
        using var owner = Owner();
        using var alarm = await owner.PutAsJsonAsync("/api/alerts/event-type", new { key = StandupKey, type = "alarm" });
        Assert.Equal(HttpStatusCode.OK, alarm.StatusCode);
        var before = ByKey(await AlertsOf(alarm), StandupKey);
        using var deleted = await Delete(owner, StandupKey, "occurrence");

        using var restored = await Restore(owner, StandupKey, "occurrence");

        var after = ByKey(await AlertsOf(restored), StandupKey);
        Assert.Equal(before.GetProperty("type").GetString(), after.GetProperty("type").GetString());
        Assert.Equal(before.GetProperty("alertAt").GetDateTimeOffset(), after.GetProperty("alertAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Undo_with_no_deletion_to_undo_is_not_found_and_writes_nothing()
    {
        using var phone = await PhoneAsync();

        using var restored = await Restore(phone, StandupKey, "occurrence");

        Assert.Equal(HttpStatusCode.NotFound, restored.StatusCode);
        Assert.Empty(_google.Writes);
    }

    [Fact]
    public async Task Undo_more_than_a_day_after_the_delete_is_not_found()
    {
        using var phone = await PhoneAsync();
        using var deleted = await Delete(phone, DailyTomorrow, "occurrence");
        _clock.Now += Duration.FromHours(25);

        using var restored = await Restore(phone, DailyTomorrow, "occurrence");

        Assert.Equal(HttpStatusCode.NotFound, restored.StatusCode);
        Assert.Single(_google.Cancelled("daily@google.com"));
    }

    [Fact]
    public async Task Undo_that_google_refuses_keeps_the_deletion()
    {
        using var phone = await PhoneAsync();
        using var deleted = await Delete(phone, StandupKey, "occurrence");
        _google.RefusingWrites = (HttpStatusCode.Forbidden, "forbidden");

        using var restored = await Restore(phone, StandupKey, "occurrence");

        Assert.NotEqual(HttpStatusCode.OK, restored.StatusCode);
        Assert.Single(await _store.EventChangesAsync(CancellationToken.None));
        Assert.Null(_google.Master("standup@google.com"));
    }

    /// <summary>
    /// An event made on the phone is planned from its stored row until the
    /// feed lists it, and a delete forgets that row. Undo before the feed
    /// lists it plans it again, with its alarm type.
    /// </summary>
    [Fact]
    public async Task Undo_of_an_event_made_on_the_phone_that_the_feed_has_not_listed_plans_it_again()
    {
        using var phone = await PhoneAsync();
        using var created = await phone.PostAsJsonAsync(
            "/api/alerts/events",
            new { title = "Dentist", startsAt = "2026-10-28T15:00:00Z", durationMinutes = 30, type = "alarm" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var key = $"{Assert.Single(_google.Inserted)}|20261028T150000Z";
        var made = ByKey(await AlertsOf(created), key);
        using var deleted = await Delete(phone, key, "occurrence");
        Assert.DoesNotContain(await AlertsOf(deleted), alert => alert.GetProperty("key").GetString() == key);

        using var restored = await Restore(phone, key, "occurrence");

        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        var back = ByKey(await AlertsOf(restored), key);
        Assert.Equal("Dentist", back.GetProperty("title").GetString());
        Assert.Equal("alarm", back.GetProperty("type").GetString());
        Assert.Equal(made.GetProperty("alertAt").GetDateTimeOffset(), back.GetProperty("alertAt").GetDateTimeOffset());
    }
}
