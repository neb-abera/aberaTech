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
using Microsoft.Extensions.Logging;
using NodaTime;
using Xunit;
using static aberaTech.Server.Tests.Alerts.Feeds;

namespace aberaTech.Server.Tests.Alerts;

/// <summary>
/// Exceptions of a routine alarm from every entry point: the create and the
/// update from the phone and the page, the status's rings, Done, Skip and
/// Delay on an exception day, the check-offs and the history after the
/// alarm's time changes. Neb asked for exceptions on 2026-12-15.
/// </summary>
public sealed class AlertRoutineExceptionRouteTests : IDisposable
{
    /// <summary>Wednesday 28 October 2026, 12:00 UTC.</summary>
    private static readonly Instant Noon = Instant.FromUtc(2026, 10, 28, 12, 0);

    private const string Receipt = "rcptexcept000000000000000001";

    private static readonly Guid Meds = Guid.Parse("5a1e0000-0000-4000-8000-000000000001");
    private static readonly Guid Beauty = Guid.Parse("5a1e0000-0000-4000-8000-000000000002");

    /// <summary>The smallest bytes that pass the sniff: FF D8 FF and a little more.</summary>
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0xFF, 0xD9];

    private readonly FakeClock _clock = new(Noon);
    private readonly InMemoryAlertStore _store = new();
    private readonly InMemoryAlertDeviceStore _devices = new();
    private readonly FakeGoogleCalendar _google = new();
    private readonly CapturedLogs _logs = new();

    private readonly RecordingHandler _pushover = new(() => RecordingHandler.Text(
        HttpStatusCode.OK, $"{{\"status\":1,\"request\":\"r\",\"receipt\":\"{Receipt}\"}}", "application/json"));

    private readonly RecordingHandler _calendar = new(() => RecordingHandler.Text(
        HttpStatusCode.OK,
        Ics(Event("standup@google.com", "Standup #critical", "20261028T090000", "20261028T093000", "Room 1", alarms: [Popup("-PT15M")])),
        "text/calendar"));

    private readonly TestApp _app;

    public AlertRoutineExceptionRouteTests()
    {
        _app = App(kestrel: false);
        Worker.TickAsync(CancellationToken.None).GetAwaiter().GetResult();
    }

    private TestApp App(bool kestrel)
    {
        var settings = AlertsRouteTests.Settings();
        settings["Alerts:TimeZone"] = "UTC";
        settings["RateLimits:AlertsActionsPerMinute"] = "1000";
        return new TestApp(
            settings,
            services =>
            {
                services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
                services.RemoveAll<IHostedService>();
                services.AddSingleton<IClock>(_clock);
                services.AddSingleton<IAlertStore>(_store);
                services.AddSingleton<IAlertDeviceStore>(_devices);
                services.AddSingleton<ILoggerProvider>(_logs);
                services.AddSingleton(new AlertsOptions
                {
                    TimeZone = "UTC",
                    CalendarIcsUrl = AlertsRouteTests.FeedUrl,
                    PushoverAppToken = AlertsRouteTests.AppToken,
                    PushoverUserKey = AlertsRouteTests.UserKey,
                    PushoverRetrySeconds = 0
                });
                services.AddHttpClient<CalendarFeed>().ConfigurePrimaryHttpMessageHandler(() => _calendar);
                services.AddHttpClient<PushoverClient>().ConfigurePrimaryHttpMessageHandler(() => _pushover);
                services.AddSingleton<IAlertCalendarGrant>(_google);
                services.AddHttpClient<GoogleAlertEvents>().ConfigurePrimaryHttpMessageHandler(_google.Handler);
            },
            kestrel: kestrel);
    }

    public void Dispose() => _app.Dispose();

    private CalendarAlertWorker Worker => _app.Factory.Services.GetRequiredService<CalendarAlertWorker>();

    private HttpClient Owner() => _app.CreateClient().SignedInAs(_app.Factory.Services, AdminRouteTests.Owner);

    private async Task<HttpClient> PhoneAsync(string zone = "UTC")
    {
        using var owner = Owner();
        using var response = await owner.PostAsJsonAsync("/api/alerts/devices", new { name = "Neb's iPhone" });
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        var phone = _app.CreateClient();
        phone.DefaultRequestHeaders.Authorization = new("Bearer", token);
        phone.DefaultRequestHeaders.Add(AlertDeviceZones.Header, zone);
        return phone;
    }

    private static Task<HttpResponseMessage> Send(HttpClient client, string method, string path, string? body)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return client.SendAsync(request);
    }

    private static readonly string TwoSteps =
        $"[{{\"id\":\"{Meds}\",\"label\":\"Take medication\",\"offsetMinutes\":5}},{{\"id\":\"{Beauty}\",\"label\":\"Beauty care routine\",\"offsetMinutes\":5}}]";

    private static string Body(int hour = 12, int minute = 0, string days = "[1,2,3,4,5,6,7]", string? steps = null, string label = "Wake up")
    {
        var tail = steps is null ? "" : $",\"steps\":{steps}";
        return $"{{\"label\":\"{label}\",\"hour\":{hour},\"minute\":{minute},\"days\":{days},\"enabled\":true,\"snoozeMinutes\":9{tail}}}";
    }

    /// <summary>A routine at 12:00 UTC with the two steps, saved an hour before the clock's time.</summary>
    private async Task<Guid> CreateAsync(HttpClient client, string days = "[1,2,3,4,5,6,7]", string? steps = null, int hour = 12)
    {
        var saved = _clock.Now;
        var before = (await _store.RoutinesAsync(CancellationToken.None)).Select(routine => routine.Id).ToHashSet();
        _clock.Now = saved - Duration.FromHours(1);
        using var response = await Send(client, "POST", "/api/alerts/routines", Body(hour: hour, days: days, steps: steps ?? TwoSteps));
        _clock.Now = saved;
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("routines").EnumerateArray()
            .Select(routine => routine.GetProperty("id").GetGuid())
            .Single(id => !before.Contains(id));
    }

    private static string CompletionPath(Guid routine, Guid step, string cycle) =>
        $"/api/alerts/routines/{routine}/steps/{step}/cycles/{cycle}/completion";

    private static async Task<JsonElement> StateOf(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<JsonElement[]> RingsIn(HttpClient client) =>
        [.. (await client.GetFromJsonAsync<JsonElement>("/api/alerts/status")).GetProperty("routineRings").EnumerateArray()];

    private IReadOnlyList<RecordingHandler.Seen> Messages =>
        [.. _pushover.Requests.Where(seen => seen.Url.AbsolutePath == "/1/messages.json")];

    private IReadOnlyList<RecordingHandler.Seen> Cancels =>
        [.. _pushover.Requests.Where(seen => seen.Url.AbsolutePath.EndsWith("/cancel.json", StringComparison.Ordinal))];

    private static string Key(Guid routine, string cycle, Guid? step = null) =>
        step is { } id ? $"routine:{routine:D}:{cycle}:step:{id:D}" : $"routine:{routine:D}:{cycle}";

    private static string WithExceptions(string exceptions, int hour = 12, int minute = 0) =>
        Body(hour: hour, minute: minute, steps: TwoSteps)[..^1] + $",\"exceptions\":{exceptions}}}";

    /// <summary>Thursday 29 October 2026 at 09:30, the day after the clock's.</summary>
    private const string Tomorrow = "[{\"from\":\"2026-10-29\",\"to\":\"2026-10-29\",\"hour\":9,\"minute\":30}]";

    private async Task<HttpResponseMessage> SaveAsync(HttpClient client, Guid id, string body) =>
        await Send(client, "PUT", $"/api/alerts/routines/{id}", body);

    [Fact]
    public async Task The_phone_saves_an_exception_and_the_routine_lists_it_with_exactly_the_contract_fields()
    {
        using var phone = await PhoneAsync();
        var id = await CreateAsync(phone);

        using var response = await SaveAsync(phone, id, WithExceptions(Tomorrow));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var exception = (await StateOf(response)).GetProperty("routines")[0].GetProperty("exceptions").EnumerateArray().Single();
        Assert.Equal(
            ["id", "from", "to", "hour", "minute", "off", "days", "stepId", "offsetMinutes", "untilTime", "span"],
            exception.EnumerateObject().Select(field => field.Name));
        Assert.Equal("2026-10-29", exception.GetProperty("from").GetString());
        Assert.Equal("2026-10-29", exception.GetProperty("to").GetString());
        Assert.Equal(9, exception.GetProperty("hour").GetInt32());
        Assert.Equal(30, exception.GetProperty("minute").GetInt32());
        Assert.False(exception.GetProperty("off").GetBoolean());
        Assert.NotEqual(Guid.Empty, exception.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task The_status_rings_the_exception_day_at_its_time_under_the_key_of_the_normal_time()
    {
        using var phone = await PhoneAsync();
        var id = await CreateAsync(phone);
        using var _ = await SaveAsync(phone, id, WithExceptions(Tomorrow));

        var rings = await RingsIn(phone);

        var own = rings.Single(ring => ring.GetProperty("key").GetString() == Key(id, "2026-10-29T12:00"));
        Assert.Equal(Instant.FromUtc(2026, 10, 29, 9, 30), Instant.FromDateTimeOffset(own.GetProperty("alertAt").GetDateTimeOffset()));
        var meds = rings.Single(ring => ring.GetProperty("key").GetString() == Key(id, "2026-10-29T12:00", Meds));
        Assert.Equal(Instant.FromUtc(2026, 10, 29, 9, 35), Instant.FromDateTimeOffset(meds.GetProperty("alertAt").GetDateTimeOffset()));
    }

    [Fact]
    public async Task Off_takes_the_day_out_of_the_status()
    {
        using var phone = await PhoneAsync();
        var id = await CreateAsync(phone);
        using var _ = await SaveAsync(phone, id, WithExceptions("[{\"from\":\"2026-10-29\",\"to\":\"2026-10-29\",\"off\":true}]"));

        Assert.DoesNotContain(await RingsIn(phone), ring => ring.GetProperty("key").GetString()!.Contains("2026-10-29", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_update_from_a_build_that_sends_no_exceptions_keeps_them_and_an_empty_list_removes_them()
    {
        using var phone = await PhoneAsync();
        var id = await CreateAsync(phone);
        using var saved = await SaveAsync(phone, id, WithExceptions(Tomorrow));

        using var kept = await SaveAsync(Owner(), id, Body(steps: TwoSteps, label: "Wake up now"));
        Assert.Equal(1, (await StateOf(kept)).GetProperty("routines")[0].GetProperty("exceptions").GetArrayLength());

        using var removed = await SaveAsync(phone, id, WithExceptions("[]"));
        Assert.Equal(0, (await StateOf(removed)).GetProperty("routines")[0].GetProperty("exceptions").GetArrayLength());
    }

    [Fact]
    public async Task A_wrong_range_is_a_problem_naming_its_field_and_stores_nothing()
    {
        using var phone = await PhoneAsync();
        var id = await CreateAsync(phone);

        using var response = await SaveAsync(phone, id, WithExceptions("[{\"from\":\"2026-10-30\",\"to\":\"2026-10-29\",\"hour\":9,\"minute\":0}]"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await StateOf(response)).GetProperty("errors").TryGetProperty("exceptions[0].to", out _));
        Assert.Empty(Assert.Single(await _store.RoutinesAsync(CancellationToken.None)).Exceptions);
    }

    [Fact]
    public async Task Done_Skip_and_Delay_on_an_exception_day_take_the_normal_stamp_and_act_on_the_exception_time()
    {
        using var phone = await PhoneAsync();
        var id = await CreateAsync(phone);
        using var _ = await SaveAsync(phone, id, WithExceptions(Tomorrow));
        const string cycle = "2026-10-29T12:00";

        using var delayed = await Send(phone, "PUT", $"/api/alerts/routines/{id}/cycles/{cycle}/delay", "{\"minutes\":15}");
        Assert.Equal(HttpStatusCode.OK, delayed.StatusCode);
        var own = (await RingsIn(phone)).Single(ring => ring.GetProperty("key").GetString() == Key(id, cycle));
        Assert.Equal(Instant.FromUtc(2026, 10, 29, 9, 45), Instant.FromDateTimeOffset(own.GetProperty("alertAt").GetDateTimeOffset()));

        using var skipped = await Send(phone, "PUT", $"/api/alerts/routines/{id}/cycles/{cycle}/outcome", "{\"status\":\"skipped\"}");
        Assert.Equal(HttpStatusCode.OK, skipped.StatusCode);
        Assert.DoesNotContain(await RingsIn(phone), ring => ring.GetProperty("key").GetString()!.Contains(cycle, StringComparison.Ordinal));

        using var wrong = await Send(phone, "PUT", $"/api/alerts/routines/{id}/cycles/2026-10-29T09:30/outcome", "{\"status\":\"done\"}");
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
    }

    [Fact]
    public async Task After_the_time_changes_a_check_off_of_the_old_time_is_listed_under_the_new_stamp_and_can_be_cleared()
    {
        using var phone = await PhoneAsync();
        var id = await CreateAsync(phone);
        _clock.Now = Instant.FromUtc(2026, 10, 28, 12, 3);
        using var done = await Send(phone, "PUT", CompletionPath(id, Meds, "2026-10-28T12:00"), "{}");
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);

        using var moved = await SaveAsync(phone, id, Body(hour: 11, minute: 45, steps: TwoSteps));
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);

        var status = await phone.GetFromJsonAsync<JsonElement>("/api/alerts/status");
        var completion = status.GetProperty("routineCompletions").EnumerateArray().Single();
        Assert.Equal("2026-10-28T11:45", completion.GetProperty("cycle").GetString());
        var history = await phone.GetFromJsonAsync<JsonElement>("/api/alerts/history");
        var today = history.GetProperty("cycles").EnumerateArray().Where(cycle => cycle.GetProperty("cycle").GetString()!.StartsWith("2026-10-28", StringComparison.Ordinal)).ToList();
        Assert.Equal("2026-10-28T11:45", Assert.Single(today).GetProperty("cycle").GetString());

        using var cleared = await Send(phone, "DELETE", CompletionPath(id, Meds, "2026-10-28T11:45"), null);
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.Empty(await _store.CompletionsAsync(Instant.MinValue, CancellationToken.None));
    }

    // ----- A change to one step, until a time, and its span (2026-12-17) -----

    [Fact]
    public async Task The_phone_saves_a_step_change_and_reads_back_every_field_and_the_step_alone_moves()
    {
        using var phone = await PhoneAsync();
        var id = await CreateAsync(phone);
        var change = $"[{{\"from\":\"2026-10-29\",\"to\":\"2026-10-29\",\"stepId\":\"{Meds}\",\"offsetMinutes\":20,"
                     + "\"untilTime\":\"13:00\",\"span\":{\"count\":1,\"unit\":\"rings\"},\"off\":false}]";

        using var response = await SaveAsync(phone, id, WithExceptions(change));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var exception = (await StateOf(response)).GetProperty("routines")[0].GetProperty("exceptions").EnumerateArray().Single();
        Assert.Equal(Meds, exception.GetProperty("stepId").GetGuid());
        Assert.Equal(20, exception.GetProperty("offsetMinutes").GetInt32());
        Assert.Equal("13:00", exception.GetProperty("untilTime").GetString());
        Assert.Equal(1, exception.GetProperty("span").GetProperty("count").GetInt32());
        Assert.Equal("rings", exception.GetProperty("span").GetProperty("unit").GetString());
        Assert.Equal(JsonValueKind.Null, exception.GetProperty("hour").ValueKind);
        Assert.False(exception.GetProperty("off").GetBoolean());

        // The status lists the next 24 hours: from 06:00 on the changed day.
        _clock.Now = Instant.FromUtc(2026, 10, 29, 6, 0);
        var rings = await RingsIn(phone);
        Assert.Equal(
            Instant.FromUtc(2026, 10, 29, 12, 0),
            Instant.FromDateTimeOffset(rings.Single(ring => ring.GetProperty("key").GetString() == Key(id, "2026-10-29T12:00")).GetProperty("alertAt").GetDateTimeOffset()));
        Assert.Equal(
            Instant.FromUtc(2026, 10, 29, 12, 20),
            Instant.FromDateTimeOffset(rings.Single(ring => ring.GetProperty("key").GetString() == Key(id, "2026-10-29T12:00", Meds)).GetProperty("alertAt").GetDateTimeOffset()));
        Assert.Equal(
            Instant.FromUtc(2026, 10, 29, 12, 25),
            Instant.FromDateTimeOffset(rings.Single(ring => ring.GetProperty("key").GetString() == Key(id, "2026-10-29T12:00", Beauty)).GetProperty("alertAt").GetDateTimeOffset()));
    }

    [Fact]
    public async Task A_step_change_for_a_step_the_alarm_lacks_is_refused()
    {
        using var phone = await PhoneAsync();
        var id = await CreateAsync(phone);

        using var response = await SaveAsync(
            phone, id, WithExceptions($"[{{\"from\":\"2026-10-29\",\"to\":\"2026-10-29\",\"stepId\":\"{Guid.NewGuid()}\"}}]"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("exceptions[0].stepId", out _));
    }
}
