using System.Net;
using System.Net.Http.Json;
using System.Text;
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
/// Several reminders on one event occurrence, each listed, sent, done,
/// skipped and delayed on its own, from the phone and the page. The JSON is
/// the phone's (AlarmCore EventNotifications.swift and AlertsClient.swift).
/// Neb asked for this on 2026-12-17: a 60 minute and a 15 minute reminder,
/// and one that says to leave the house.
/// </summary>
public sealed class AlertNotificationRouteTests : IDisposable
{
    /// <summary>08:00 New York time on Wednesday 28 October 2026.</summary>
    private static readonly Instant Eight = Instant.FromUtc(2026, 10, 28, 12, 0);

    private const string DentistKey = "dentist@google.com|20261028T140000Z";

    private const string Sixty = DentistKey + "#60";

    private const string Fifteen = DentistKey + "#15";

    private const string PlainKey = "plain@google.com|20261028T150000Z";

    /// <summary>10:00 to 11:00 New York time, reminders 60 and 15 minutes before: 13:00Z and 13:45Z.</summary>
    private static string Dentist(string summary = "Dentist #critical") => Event(
        "dentist@google.com", summary, "20261028T100000", "20261028T110000", "1 Main St",
        alarms: [Popup("-PT60M"), Popup("-PT15M"), Mail("-PT120M")]);

    /// <summary>11:00 New York time with no reminder: one at the default lead.</summary>
    private static string Plain() => Event("plain@google.com", "Plain", "20261028T110000", "20261028T113000");

    /// <summary>09:00 New York time on Thursday 29 October, a reminder one day before.</summary>
    private static string Flight() => Event(
        "flight@google.com", "Flight", "20261029T090000", "20261029T120000", alarms: [Popup("-P1D")]);

    private readonly FakeClock _clock = new(Eight);
    private readonly InMemoryAlertStore _store = new();
    private readonly InMemoryAlertDeviceStore _devices = new();
    private readonly FakeGoogleCalendar _google = new();
    private readonly RecordingHandler _pushover = new(() => RecordingHandler.Text(
        HttpStatusCode.OK, "{\"status\":1,\"request\":\"r\",\"receipt\":\"rcpt30lettersanddigits0000000a\"}", "application/json"));
    private readonly RecordingHandler _calendar;
    private readonly TestApp _app;
    private string _feed = Ics(Dentist(), Plain(), Flight());

    public AlertNotificationRouteTests()
    {
        _calendar = new RecordingHandler(() => RecordingHandler.Text(HttpStatusCode.OK, _feed, "text/calendar"));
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
        _google.Seed("dentist@google.com", summary: "Dentist", start: Instant.FromUtc(2026, 10, 28, 14, 0), minutes: 60);
        // The owner set the flight's reminder: with no place it is virtual, and would otherwise ring the defaults.
        _store.SetEventChoiceAsync("flight@google.com", new AlertEventChoiceChange(RemindersSet: true), Eight, CancellationToken.None)
            .GetAwaiter().GetResult();

        Read();
    }

    public void Dispose() => _app.Dispose();

    private CalendarAlertWorker Worker => _app.Factory.Services.GetRequiredService<CalendarAlertWorker>();

    private void Read() => Worker.ReadNowAsync(CancellationToken.None).GetAwaiter().GetResult();

    private Task TickAt(int hour, int minute)
    {
        _clock.Now = Instant.FromUtc(2026, 10, 28, hour, minute);
        return Worker.TickAsync(CancellationToken.None);
    }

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

    private IReadOnlyList<RecordingHandler.Seen> Sends =>
        [.. _pushover.Requests.Where(request => request.Url.AbsolutePath == "/1/messages.json")];

    private IEnumerable<RecordingHandler.Seen> Cancels =>
        _pushover.Requests.Where(request => request.Url.AbsolutePath.StartsWith("/1/receipts/", StringComparison.Ordinal));

    private static Task<HttpResponseMessage> Put(HttpClient client, string json) =>
        client.PutAsync("/api/alerts/events", new StringContent(json, Encoding.UTF8, "application/json"));

    private static async Task<List<JsonElement>> AlertsOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("alerts").EnumerateArray().ToList();

    private async Task<List<JsonElement>> StatusAlerts()
    {
        using var owner = Owner();
        return (await owner.GetFromJsonAsync<JsonElement>("/api/alerts/status")).GetProperty("alerts").EnumerateArray().ToList();
    }

    private static JsonElement ByKey(List<JsonElement> alerts, string key) =>
        Assert.Single(alerts, alert => alert.GetProperty("key").GetString() == key);

    /// <summary>The reminders before the start, without the phone's get ready and time to leave.</summary>
    private static List<JsonElement> NotificationsOf(JsonElement alert) =>
        AllNotificationsOf(alert).Where(note => note.GetProperty("kind").GetString() == "before").ToList();

    private static List<JsonElement> AllNotificationsOf(JsonElement alert) =>
        alert.GetProperty("notifications").EnumerateArray().ToList();

    private static JsonElement Notification(List<JsonElement> alerts, string key) =>
        Assert.Single(alerts.SelectMany(AllNotificationsOf), note => note.GetProperty("key").GetString() == key);

    private static DateTimeOffset At(int day, int hour, int minute = 0) => Instant.FromUtc(2026, 10, day, hour, minute).ToDateTimeOffset();

    // ----- What the list carries -----

    [Fact]
    public async Task Each_popup_reminder_is_a_notification_in_the_order_it_rings_and_the_alert_time_is_the_earliest()
    {
        var dentist = ByKey(await StatusAlerts(), DentistKey);

        var notes = NotificationsOf(dentist);
        Assert.Equal([Sixty, Fifteen], notes.Select(note => note.GetProperty("key").GetString()));
        Assert.Equal([60, 15], notes.Select(note => note.GetProperty("leadMinutes").GetInt32()));
        Assert.Equal([At(28, 13), At(28, 13, 45)], notes.Select(note => note.GetProperty("alertAt").GetDateTimeOffset()));
        Assert.All(notes, note =>
        {
            Assert.Equal("before", note.GetProperty("kind").GetString());
            Assert.False(note.GetProperty("acknowledged").GetBoolean());
            Assert.False(note.GetProperty("skipped").GetBoolean());
            Assert.Equal(JsonValueKind.Null, note.GetProperty("delayedTo").ValueKind);
        });
        Assert.Equal(At(28, 13), dentist.GetProperty("alertAt").GetDateTimeOffset());
        // In person, its reminders its own though the owner never set them.
        Assert.False(dentist.GetProperty("remindersSet").GetBoolean());
    }

    [Fact]
    public async Task A_reminder_a_day_before_is_1440_minutes()
    {
        var note = Assert.Single(NotificationsOf(ByKey(await StatusAlerts(), "flight@google.com|20261029T130000Z")));

        Assert.Equal("flight@google.com|20261029T130000Z#1440", note.GetProperty("key").GetString());
        Assert.Equal(At(28, 13), note.GetProperty("alertAt").GetDateTimeOffset());
    }

    // ----- Sending -----

    [Fact]
    public async Task Each_reminder_is_sent_once_at_its_own_time()
    {
        await TickAt(12, 59);
        Assert.Empty(Sends);

        await TickAt(13, 1);
        await TickAt(13, 2);
        Assert.Single(Sends);

        await TickAt(13, 46);
        await TickAt(13, 47);
        Assert.Equal(2, Sends.Count);
    }

    [Fact]
    public async Task Done_on_one_reminder_stops_that_one_and_Done_on_the_occurrence_stops_every_one()
    {
        using var phone = await PhoneAsync();

        using var done = await phone.PostAsJsonAsync("/api/alerts/ack", new { key = Sixty, via = "phone" });
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        var alerts = await AlertsOf(done);
        Assert.True(Notification(alerts, Sixty).GetProperty("acknowledged").GetBoolean());
        Assert.False(Notification(alerts, Fifteen).GetProperty("acknowledged").GetBoolean());
        await TickAt(13, 1);
        Assert.Empty(Sends);
        await TickAt(13, 46);
        Assert.Single(Sends);

        _feed = Ics(Dentist(), Plain(), Flight());
        using var all = await phone.PostAsJsonAsync("/api/alerts/ack", new { key = PlainKey, via = "phone" });
        Assert.True(Notification(await AlertsOf(all), PlainKey + "#10").GetProperty("acknowledged").GetBoolean());
        await TickAt(14, 51);
        Assert.Single(Sends);
    }

    [Fact]
    public async Task Done_on_a_sent_reminder_cancels_its_repeats()
    {
        await TickAt(13, 1);
        Assert.Single(Sends);
        using var phone = await PhoneAsync();

        using var done = await phone.PostAsJsonAsync("/api/alerts/ack", new { key = Sixty, via = "phone" });

        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.Single(Cancels);
    }

    [Fact]
    public async Task Skip_takes_one_reminder_and_unskip_brings_it_back()
    {
        using var phone = await PhoneAsync();

        using var skipped = await phone.PostAsJsonAsync("/api/alerts/skip", new { key = Fifteen });
        Assert.Equal(HttpStatusCode.OK, skipped.StatusCode);
        var alerts = await AlertsOf(skipped);
        Assert.True(Notification(alerts, Fifteen).GetProperty("skipped").GetBoolean());
        Assert.False(Notification(alerts, Sixty).GetProperty("skipped").GetBoolean());
        Assert.False(ByKey(alerts, DentistKey).GetProperty("skipped").GetBoolean());

        await TickAt(13, 1);
        await TickAt(13, 46);
        Assert.Single(Sends);

        using var back = await phone.PostAsJsonAsync("/api/alerts/unskip", new { key = Fifteen });
        Assert.False(Notification(await AlertsOf(back), Fifteen).GetProperty("skipped").GetBoolean());
    }

    [Fact]
    public async Task Skip_on_the_occurrence_skips_every_reminder()
    {
        using var phone = await PhoneAsync();

        using var skipped = await phone.PostAsJsonAsync("/api/alerts/skip", new { key = DentistKey });

        Assert.All(NotificationsOf(ByKey(await AlertsOf(skipped), DentistKey)), note => Assert.True(note.GetProperty("skipped").GetBoolean()));
        await TickAt(13, 1);
        await TickAt(13, 46);
        Assert.Empty(Sends);
    }

    [Fact]
    public async Task A_key_no_listed_occurrence_has_is_not_found()
    {
        using var phone = await PhoneAsync();

        using var skip = await phone.PostAsJsonAsync("/api/alerts/skip", new { key = DentistKey + "#45" });
        using var ack = await phone.PostAsJsonAsync("/api/alerts/ack", new { key = DentistKey + "#45", via = "phone" });
        using var delay = await phone.PostAsJsonAsync("/api/alerts/delay", new { key = DentistKey + "#45", minutes = 5 });

        Assert.Equal(HttpStatusCode.NotFound, skip.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, ack.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, delay.StatusCode);
    }

    // ----- Delay -----

    [Fact]
    public async Task Delay_before_a_reminder_moves_it_from_its_own_time_and_it_is_sent_then()
    {
        using var phone = await PhoneAsync();
        var before = await _devices.PlanVersionAsync(CancellationToken.None);

        using var delayed = await phone.PostAsJsonAsync("/api/alerts/delay", new { key = Fifteen, minutes = 10 });

        Assert.Equal(HttpStatusCode.OK, delayed.StatusCode);
        Assert.Equal(At(28, 13, 55), Notification(await AlertsOf(delayed), Fifteen).GetProperty("delayedTo").GetDateTimeOffset());
        Assert.NotEqual(before, await _devices.PlanVersionAsync(CancellationToken.None));
        await TickAt(13, 1);
        await TickAt(13, 46);
        Assert.Single(Sends);
        await TickAt(13, 56);
        Assert.Equal(2, Sends.Count);
    }

    [Fact]
    public async Task Delay_after_a_reminder_rang_sends_it_again_minutes_from_now_and_a_second_delay_adds_to_the_first()
    {
        await TickAt(13, 1);
        Assert.Single(Sends);
        using var phone = await PhoneAsync();
        _clock.Now = Instant.FromUtc(2026, 10, 28, 13, 5);

        using var first = await phone.PostAsJsonAsync("/api/alerts/delay", new { key = Sixty, minutes = 5 });
        Assert.Equal(At(28, 13, 10), Notification(await AlertsOf(first), Sixty).GetProperty("delayedTo").GetDateTimeOffset());
        using var second = await phone.PostAsJsonAsync("/api/alerts/delay", new { key = Sixty, minutes = 5 });
        Assert.Equal(At(28, 13, 15), Notification(await AlertsOf(second), Sixty).GetProperty("delayedTo").GetDateTimeOffset());

        await TickAt(13, 11);
        Assert.Single(Sends);
        await TickAt(13, 16);
        Assert.Equal(2, Sends.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10081)]
    public async Task Delay_takes_1_to_10080_minutes(int minutes)
    {
        using var phone = await PhoneAsync();

        using var response = await phone.PostAsJsonAsync("/api/alerts/delay", new { key = Sixty, minutes });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ----- Editing the reminders -----

    [Fact]
    public async Task Leads_go_to_google_as_popup_reminders_and_the_list_follows_them()
    {
        using var phone = await PhoneAsync();

        using var response = await Put(phone, $$"""
            {"key":"{{DentistKey}}","scope":"occurrence","title":"Dentist","startsAt":"2026-10-28T10:00:00-04:00","location":"1 Main St","leadMinutes":120,"leads":[30,120,5]}
            """);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var reminders = JsonDocument.Parse(_google.Writes[^1].Body!).RootElement.GetProperty("reminders");
        Assert.False(reminders.GetProperty("useDefault").GetBoolean());
        Assert.Equal(
            [("popup", 5), ("popup", 30), ("popup", 120)],
            reminders.GetProperty("overrides").EnumerateArray().Select(popup => (popup.GetProperty("method").GetString(), popup.GetProperty("minutes").GetInt32())));
        var dentist = ByKey(await AlertsOf(response), DentistKey);
        Assert.Equal([120, 30, 5], NotificationsOf(dentist).Select(note => note.GetProperty("leadMinutes").GetInt32()));
        Assert.Equal(At(28, 12), dentist.GetProperty("alertAt").GetDateTimeOffset());
    }

    public static TheoryData<string> WrongLeads() => new()
    {
        "[60,30,20,15,10,5]",
        "[15,15]",
        "[-1]",
        "[40321]",
    };

    [Theory]
    [MemberData(nameof(WrongLeads))]
    public async Task Leads_take_at_most_5_each_0_to_40320_minutes_and_each_once(string leads)
    {
        using var phone = await PhoneAsync();

        using var response = await Put(phone, $$"""
            {"key":"{{DentistKey}}","scope":"occurrence","title":"Dentist","startsAt":"2026-10-28T10:00:00-04:00","leads":{{leads}}}
            """);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("leads", out _));
        Assert.Empty(_google.Writes);
    }

    [Fact]
    public async Task Leads_on_an_invitation_are_kept_here_and_google_is_not_written()
    {
        _google.Seed("dentist@google.com", organisedHere: false, summary: "Dentist", start: Instant.FromUtc(2026, 10, 28, 14, 0), minutes: 60);
        using var phone = await PhoneAsync();

        using var response = await Put(phone, $$"""
            {"key":"{{DentistKey}}","scope":"occurrence","title":"Dentist","startsAt":"2026-10-28T10:00:00-04:00","location":"1 Main St","leads":[90,10]}
            """);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(_google.Writes);
        Assert.Equal([90, 10], NotificationsOf(ByKey(await AlertsOf(response), DentistKey)).Select(note => note.GetProperty("leadMinutes").GetInt32()));
        // The feed still says 60 and 15. The kept leads hold.
        Read();
        Assert.Equal([90, 10], NotificationsOf(ByKey(await StatusAlerts(), DentistKey)).Select(note => note.GetProperty("leadMinutes").GetInt32()));
    }

    [Fact]
    public async Task Time_to_leave_alone_is_kept_here_for_every_occurrence_and_google_is_not_written()
    {
        using var phone = await PhoneAsync();

        using var on = await Put(phone, $$"""
            {"key":"{{DentistKey}}","scope":"occurrence","title":"Dentist","startsAt":"2026-10-28T10:00:00-04:00","location":"1 Main St","leads":[15,60],"leaveBy":true}
            """);

        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.Empty(_google.Writes);
        Assert.True(ByKey(await AlertsOf(on), DentistKey).GetProperty("leaveBy").GetBoolean());

        using var off = await Put(phone, $$"""
            {"key":"{{DentistKey}}","scope":"occurrence","title":"Dentist","startsAt":"2026-10-28T10:00:00-04:00","location":"1 Main St","leaveBy":false}
            """);
        Assert.False(ByKey(await AlertsOf(off), DentistKey).GetProperty("leaveBy").GetBoolean());
        Assert.Empty(_google.Writes);
    }

    [Fact]
    public async Task Time_to_leave_with_a_new_title_is_kept_once_google_takes_the_title()
    {
        using var phone = await PhoneAsync();

        using var response = await Put(phone, $$"""
            {"key":"{{DentistKey}}","scope":"occurrence","title":"Dentist cleaning","startsAt":"2026-10-28T10:00:00-04:00","leaveBy":true}
            """);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Single(_google.Writes);
        Assert.True(ByKey(await AlertsOf(response), DentistKey).GetProperty("leaveBy").GetBoolean());
    }

    [Fact]
    public async Task A_moved_occurrence_keeps_its_reminders_and_their_skips()
    {
        using var phone = await PhoneAsync();
        using var skipped = await phone.PostAsJsonAsync("/api/alerts/skip", new { key = Fifteen });

        using var moved = await Put(phone, $$"""
            {"key":"{{DentistKey}}","scope":"occurrence","title":"Dentist","startsAt":"2026-10-28T10:30:00-04:00"}
            """);

        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        var notes = NotificationsOf(ByKey(await AlertsOf(moved), "dentist@google.com|20261028T143000Z"));
        Assert.Equal([60, 15], notes.Select(note => note.GetProperty("leadMinutes").GetInt32()));
        Assert.Equal([false, true], notes.Select(note => note.GetProperty("skipped").GetBoolean()));
    }

    // ----- Modes and default reminders (2026-12-17) -----

    private const string TeamsKey = "teams@google.com|20261028T160000Z";

    private const string ZoomKey = "zoom@google.com|20261028T170000Z";

    private const string OfficeKey = "office@google.com|20261028T180000Z";

    /// <summary>A Teams call at noon, a Zoom link in the description at 13:00 with a room, and the office at 14:00, all #critical.</summary>
    private void ReadModes()
    {
        _feed = Ics(
            Dentist(), Plain(), Flight(),
            Event("teams@google.com", "Sync #critical", "20261028T120000", "20261028T123000", "Microsoft Teams Meeting", alarms: [Popup("-PT30M")]),
            Event("zoom@google.com", "Review #critical", "20261028T130000", "20261028T133000", "Room 4",
                extra: ["DESCRIPTION:Join https://us02web.zoom.us/j/123"]),
            Event("office@google.com", "Office #critical", "20261028T140000", "20261028T150000", "1 Main St", alarms: [Popup("-PT30M")]));
        Read();
    }

    [Fact]
    public async Task A_meeting_link_in_the_location_or_the_description_is_virtual_and_a_place_is_in_person()
    {
        ReadModes();
        var alerts = await StatusAlerts();

        var teams = ByKey(alerts, TeamsKey);
        Assert.True(teams.GetProperty("meetingLink").GetBoolean());
        Assert.Equal(JsonValueKind.Null, teams.GetProperty("mode").ValueKind);
        Assert.Equal(JsonValueKind.Null, teams.GetProperty("leaveBy").ValueKind);
        Assert.False(teams.GetProperty("remindersSet").GetBoolean());
        Assert.True(ByKey(alerts, ZoomKey).GetProperty("meetingLink").GetBoolean());
        Assert.False(ByKey(alerts, OfficeKey).GetProperty("meetingLink").GetBoolean());
    }

    [Fact]
    public async Task A_virtual_event_on_the_defaults_has_reminders_10_and_2_minutes_before_in_place_of_its_own()
    {
        ReadModes();
        var alerts = await StatusAlerts();

        foreach (var (key, start) in new[] { (TeamsKey, At(28, 16)), (ZoomKey, At(28, 17)), (PlainKey, At(28, 15)) })
        {
            var alert = ByKey(alerts, key);
            var notes = AllNotificationsOf(alert);
            Assert.Equal([key + "#10", key + "#2"], notes.Select(note => note.GetProperty("key").GetString()));
            Assert.Equal([start.AddMinutes(-10), start.AddMinutes(-2)], notes.Select(note => note.GetProperty("alertAt").GetDateTimeOffset()));
            Assert.Equal(start.AddMinutes(-10), alert.GetProperty("alertAt").GetDateTimeOffset());
        }
    }

    [Fact]
    public async Task An_event_in_person_on_the_defaults_keeps_its_own_reminder_and_lists_get_ready_and_the_time_to_leave()
    {
        ReadModes();

        var all = AllNotificationsOf(ByKey(await StatusAlerts(), OfficeKey));
        var own = Assert.Single(all, note => note.GetProperty("kind").GetString() == "before");
        Assert.Equal(OfficeKey + "#30", own.GetProperty("key").GetString());
        Assert.Equal(At(28, 17, 30), own.GetProperty("alertAt").GetDateTimeOffset());
        var notes = all.Where(note => note.GetProperty("kind").GetString() != "before").ToList();

        Assert.Equal([OfficeKey + "#ready", OfficeKey + "#leave"], notes.Select(note => note.GetProperty("key").GetString()));
        Assert.Equal(["getReady", "leaveBy"], notes.Select(note => note.GetProperty("kind").GetString()));
        Assert.All(notes, note =>
        {
            Assert.Equal(JsonValueKind.Null, note.GetProperty("alertAt").ValueKind);
            Assert.Equal(JsonValueKind.Null, note.GetProperty("leadMinutes").ValueKind);
        });
    }

    [Fact]
    public async Task Pushover_sends_the_virtual_defaults_and_an_event_in_person_its_own_reminder()
    {
        ReadModes();

        await TickAt(15, 51);
        await TickAt(15, 52);
        Assert.Single(Sends);
        await TickAt(15, 59);
        Assert.Equal(2, Sends.Count);

        // The office at 14:00 New York is 18:00Z, with its own 30 minute popup: Pushover sends it once.
        await TickAt(17, 31);
        await TickAt(17, 59);
        Assert.Equal(3, Sends.Count);
    }

    [Fact]
    public async Task The_mode_and_the_time_to_leave_are_the_owners_kept_here_and_auto_clears_the_mode()
    {
        ReadModes();
        using var phone = await PhoneAsync();

        using var virtualOffice = await Put(phone, $$"""
            {"key":"{{OfficeKey}}","scope":"occurrence","title":"Office","startsAt":"2026-10-28T14:00:00-04:00","location":"1 Main St","mode":"virtual","leaveBy":false}
            """);

        Assert.Equal(HttpStatusCode.OK, virtualOffice.StatusCode);
        Assert.Empty(_google.Writes);
        var office = ByKey(await AlertsOf(virtualOffice), OfficeKey);
        Assert.Equal("virtual", office.GetProperty("mode").GetString());
        Assert.False(office.GetProperty("leaveBy").GetBoolean());
        Assert.Equal([OfficeKey + "#10", OfficeKey + "#2"], AllNotificationsOf(office).Select(note => note.GetProperty("key").GetString()));

        using var auto = await Put(phone, $$"""
            {"key":"{{OfficeKey}}","scope":"occurrence","title":"Office","startsAt":"2026-10-28T14:00:00-04:00","location":"1 Main St","mode":"auto"}
            """);
        var again = ByKey(await AlertsOf(auto), OfficeKey);
        Assert.Equal(JsonValueKind.Null, again.GetProperty("mode").ValueKind);
        Assert.False(again.GetProperty("leaveBy").GetBoolean());
        Assert.Equal([OfficeKey + "#30"], NotificationsOf(again).Select(note => note.GetProperty("key").GetString()));
    }

    [Fact]
    public async Task A_mode_that_is_not_one_is_refused()
    {
        using var phone = await PhoneAsync();

        using var response = await Put(phone, $$"""
            {"key":"{{PlainKey}}","scope":"occurrence","title":"Plain","startsAt":"2026-10-28T11:00:00-04:00","mode":"remote"}
            """);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("mode", out _));
    }

    [Fact]
    public async Task Leads_the_owner_sets_replace_the_defaults()
    {
        _google.Seed("plain@google.com", summary: "Plain", start: Instant.FromUtc(2026, 10, 28, 15, 0));
        using var phone = await PhoneAsync();

        using var response = await Put(phone, $$"""
            {"key":"{{PlainKey}}","scope":"occurrence","title":"Plain","startsAt":"2026-10-28T11:00:00-04:00","leads":[30]}
            """);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var plain = ByKey(await AlertsOf(response), PlainKey);
        Assert.True(plain.GetProperty("remindersSet").GetBoolean());
        Assert.Equal([PlainKey + "#30"], AllNotificationsOf(plain).Select(note => note.GetProperty("key").GetString()));
    }

    [Fact]
    public async Task Done_Skip_and_Delay_on_get_ready_and_the_time_to_leave_are_kept_and_listed()
    {
        ReadModes();
        using var phone = await PhoneAsync();
        _clock.Now = Instant.FromUtc(2026, 10, 28, 17, 0);

        using var done = await phone.PostAsJsonAsync("/api/alerts/ack", new { key = OfficeKey + "#ready", via = "phone" });
        using var skipped = await phone.PostAsJsonAsync("/api/alerts/skip", new { key = OfficeKey + "#leave" });
        using var delayed = await phone.PostAsJsonAsync("/api/alerts/delay", new { key = OfficeKey + "#leave", minutes = 5 });

        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        Assert.Equal(HttpStatusCode.OK, skipped.StatusCode);
        Assert.Equal(HttpStatusCode.OK, delayed.StatusCode);
        var alerts = await AlertsOf(delayed);
        Assert.True(Notification(alerts, OfficeKey + "#ready").GetProperty("acknowledged").GetBoolean());
        var leave = Notification(alerts, OfficeKey + "#leave");
        Assert.True(leave.GetProperty("skipped").GetBoolean());
        Assert.Equal(At(28, 17, 5), leave.GetProperty("delayedTo").GetDateTimeOffset());
        // The occurrence itself is not Done.
        Assert.False(ByKey(alerts, OfficeKey).GetProperty("acknowledged").GetBoolean());
    }

    [Theory]
    [InlineData("https://teams.microsoft.com/l/meetup-join/19%3a", true)]
    [InlineData("Microsoft Teams Meeting", true)]
    [InlineData("https://us02web.ZOOM.us/j/123", true)]
    [InlineData("https://meet.google.com/abc-defg-hij", true)]
    [InlineData("https://acme.webex.com/meet/neb", true)]
    [InlineData("Google Meet", true)]
    [InlineData("1 Main St, Washington, DC", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_meeting_link_is_a_teams_zoom_meet_or_webex_link_or_name(string? text, bool link) =>
        Assert.Equal(link, EventModes.IsMeetingLink(text));

    // ----- Delay until a time, and the phone's keys kept on first use -----

    [Fact]
    public async Task Delay_until_a_time_sets_that_time_for_the_phones_keys_and_the_virtual_defaults()
    {
        ReadModes();
        using var phone = await PhoneAsync();

        using var leave = await phone.PostAsJsonAsync("/api/alerts/delay", new { key = OfficeKey + "#leave", until = "2026-10-28T17:40:00Z" });
        using var ten = await phone.PostAsJsonAsync("/api/alerts/delay", new { key = TeamsKey + "#10", minutes = 5, until = "2026-10-28T15:57:00-00:00" });

        Assert.Equal(HttpStatusCode.OK, leave.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ten.StatusCode);
        var alerts = await AlertsOf(ten);
        Assert.Equal(At(28, 17, 40), Notification(alerts, OfficeKey + "#leave").GetProperty("delayedTo").GetDateTimeOffset());
        var teamsTen = Notification(alerts, TeamsKey + "#10");
        Assert.Equal("before", teamsTen.GetProperty("kind").GetString());
        Assert.Equal(At(28, 15, 57), teamsTen.GetProperty("delayedTo").GetDateTimeOffset());
    }

    [Fact]
    public async Task Done_or_Delay_on_a_phone_key_the_server_does_not_list_keeps_it_and_lists_it_from_then_on()
    {
        ReadModes();
        using var phone = await PhoneAsync();
        // A virtual event: no time to leave and no get ready by default.
        Assert.Equal([TeamsKey + "#10", TeamsKey + "#2"], AllNotificationsOf(ByKey(await StatusAlerts(), TeamsKey)).Select(note => note.GetProperty("key").GetString()));

        using var done = await phone.PostAsJsonAsync("/api/alerts/ack", new { key = TeamsKey + "#ready", via = "phone" });
        using var delayed = await phone.PostAsJsonAsync("/api/alerts/delay", new { key = TeamsKey + "#leave", until = "2026-10-28T15:30:00Z" });

        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        var alerts = await AlertsOf(delayed);
        var ready = Notification(alerts, TeamsKey + "#ready");
        Assert.Equal("getReady", ready.GetProperty("kind").GetString());
        Assert.True(ready.GetProperty("acknowledged").GetBoolean());
        var leave = Notification(alerts, TeamsKey + "#leave");
        Assert.Equal("leaveBy", leave.GetProperty("kind").GetString());
        Assert.Equal(At(28, 15, 30), leave.GetProperty("delayedTo").GetDateTimeOffset());
    }

    [Theory]
    [InlineData("tomorrow")]
    [InlineData("2026-11-05T12:00:00Z")]
    public async Task Until_is_a_date_and_time_at_most_a_week_ahead(string until)
    {
        using var phone = await PhoneAsync();

        using var response = await phone.PostAsJsonAsync("/api/alerts/delay", new { key = PlainKey + "#10", until });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("until", out _));
    }

    // ----- In person keeps its own reminders (regression of #589, 2026-12-17) -----

    [Fact]
    public async Task An_event_in_person_with_its_reminders_not_set_sends_its_own_popup_through_Pushover()
    {
        ReadModes();
        var office = ByKey(await StatusAlerts(), OfficeKey);
        Assert.False(office.GetProperty("remindersSet").GetBoolean());

        // The office at 14:00 New York is 18:00Z, with its own popup 30 minutes before.
        await TickAt(17, 29);
        var before = Sends.Count;
        await TickAt(17, 31);

        Assert.Equal(before + 1, Sends.Count);
        Assert.Equal("Office", Sends[^1].Form["title"]);
    }
}

