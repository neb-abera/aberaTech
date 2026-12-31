using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using aberaTech.Scheduling.Alerts;
using aberaTech.Scheduling.Calendar;
using aberaTech.Scheduling.Data;
using aberaTech.Scheduling.Domain;
using aberaTech.Scheduling.Outbox;
using aberaTech.Scheduling.Sms;
using aberaTech.Server.Tests.Admin;
using aberaTech.Server.Tests.Alerts;
using aberaTech.Server.Tests.Support;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Scheduling;

/// <summary>
/// Each path of /schedule from the visitor's request to the text and the
/// invite the providers receive. Twilio and Google are fakes at the HTTP
/// layer, so the code that talks to them is the code production runs. The
/// clock is the test's, and each background worker runs one pass when told.
/// </summary>
public sealed class SchedulePipelineTests : IDisposable
{
    private const string HostPhone = "+12024561111";
    private const string Ada = "+12025550101";
    private const string Ben = "+12025550102";
    private const string Cam = "+12025550103";
    private const string Dee = "+12025550104";
    private const string AuthToken = "test-auth-token";
    private const string Callback = "https://abera.example.test/api/scheduling/sms-status";

    /// <summary>Tuesday 12 January 2027, 9:00 AM in Washington.</summary>
    private static readonly Instant Morning = Instant.FromUtc(2027, 1, 12, 14, 0);

    private readonly TestDatabase? _database;
    private readonly TestApp? _app;
    private readonly FakeProviders _providers = new();
    private readonly CapturedLogs _logs = new();
    private readonly FakeClock _clock = new(Morning);
    private readonly HashSet<string> _receipted = [];
    private int _peers;

    public SchedulePipelineTests()
    {
        if (TestPostgres.AdminConnectionString is null && !TestPostgres.Required) return;

        _database = new TestDatabase("pipeline");
        _app = new TestApp(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Scheduling"] = _database.ConnectionString,
                ["ClientAddress:ForwardedHops"] = "0",
                ["Scheduling:HostPhoneE164"] = HostPhone,
                ["Admin:GoogleClientId"] = "test-client",
                ["Admin:GoogleClientSecret"] = "test-secret",
                ["Admin:AllowedEmails:0"] = AdminRouteTests.Owner,
                ["GoogleCalendar:CacheSeconds"] = "0",
                ["GoogleCalendar:TimeoutSeconds"] = "1",
                ["Twilio:AccountSid"] = "AC00000000000000000000000000000000",
                ["Twilio:AuthToken"] = AuthToken,
                ["Twilio:FromNumber"] = "+12025550199",
                ["Twilio:StatusCallbackUrl"] = Callback
            },
            services =>
            {
                services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
                services.AddSingleton<IClock>(_clock);
                services.AddSingleton<ILoggerProvider>(_logs);
                services.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(_providers.Handler));

                // The workers' loops stay off, so a pass happens when the
                // test calls for one and never in between.
                foreach (var worker in services.Where(service =>
                             service.ServiceType == typeof(IHostedService)
                             && service.ImplementationType is { } type
                             && (type == typeof(OutboxDispatcher) || type == typeof(BookingCalendarSync) || type == typeof(QueueClock))).ToList())
                {
                    services.Remove(worker);
                }

                services.AddSingleton<OutboxDispatcher>();
                services.AddSingleton<BookingCalendarSync>();
                services.AddSingleton<QueueClock>();
            });

        SeedAsync().GetAwaiter().GetResult();
    }

    // ------------------------------------------------------------- booking

    [PostgresFact]
    public async Task A_booking_tells_the_visitor_in_their_zone_and_the_host_in_his()
    {
        // 4:00 PM on Tuesday in Washington is 6:00 AM on Wednesday in Tokyo.
        await BookAsync("2027-01-12T21:00:00Z", Ada, "Asia/Tokyo");
        await PassAsync();

        Assert.Equal(
            ["aberaTech: Booked with Neb Abera for Wed 13 Jan, 6:00 AM JST. Reply STOP to opt out."],
            _providers.TextsTo(Ada));
        Assert.Equal(["New booking: Tue 12 Jan, 4:00 PM EST."], _providers.TextsTo(HostPhone));
        Assert.All(_providers.Texts, text => Assert.Equal(Callback, text.StatusCallback));
    }

    [PostgresFact]
    public async Task A_slot_is_filed_under_the_visitors_day_when_it_differs_from_the_hosts()
    {
        using var visitor = Visitor();
        var tokyo = await StateAsync(visitor, "Asia/Tokyo", "2027-01-13");
        var washington = await StateAsync(visitor, "America/New_York", "2027-01-12");

        Assert.Equal("2027-01-13", tokyo.GetProperty("selectedDate").GetString());
        Assert.Contains("2027-01-12T21:00:00Z", Starts(tokyo));
        Assert.Contains("2027-01-12T21:00:00Z", Starts(washington));
    }

    [PostgresFact]
    public async Task The_host_is_texted_in_the_paired_phones_zone()
    {
        await PairPhoneAsync("Europe/Berlin");
        await BookAsync("2027-01-12T21:00:00Z", Ada, "America/Chicago");
        await PassAsync();

        Assert.Equal(["New booking: Tue 12 Jan, 10:00 PM CET."], _providers.TextsTo(HostPhone));
        Assert.Contains("3:00 PM CST", Assert.Single(_providers.TextsTo(Ada)));
    }

    [PostgresFact]
    public async Task The_invite_carries_the_exact_time_and_google_emails_the_visitor()
    {
        var id = await BookAsync("2027-01-12T21:00:00Z", null, "Asia/Tokyo", "ada@example.com");
        await PassAsync();

        var call = Assert.Single(_providers.EventCalls);
        Assert.Equal("POST", call.Method);
        Assert.Equal(id.ToString("N"), call.EventId);
        Assert.Equal("?sendUpdates=all", call.Query);

        var body = JsonDocument.Parse(call.Body!).RootElement;
        Assert.Equal("Neb Abera and Visitor", body.GetProperty("summary").GetString());
        Assert.Equal("2027-01-12T21:00:00Z", body.GetProperty("start").GetProperty("dateTime").GetString());
        Assert.Equal("2027-01-12T21:15:00Z", body.GetProperty("end").GetProperty("dateTime").GetString());
        Assert.Equal("ada@example.com", body.GetProperty("attendees")[0].GetProperty("email").GetString());

        // No box ticked, so no text to the visitor.
        Assert.Equal([HostPhone], _providers.Texts.Select(text => text.To));
    }

    [PostgresFact]
    public async Task Both_reminders_go_out_at_their_moment_and_once()
    {
        // Friday 15 January, 10:00 AM in Washington.
        await BookAsync("2027-01-15T15:00:00Z", Ada, "America/New_York");
        await PassAsync();
        await DeliverAsync();

        await PassAtAsync(Instant.FromUtc(2027, 1, 14, 14, 59));
        Assert.Single(_providers.TextsTo(Ada));

        await PassAtAsync(Instant.FromUtc(2027, 1, 14, 15, 0));
        await DeliverAsync();
        await PassAtAsync(Instant.FromUtc(2027, 1, 15, 14, 0));
        await DeliverAsync();
        await PassAtAsync(Instant.FromUtc(2027, 1, 15, 18, 0));

        Assert.Equal(
            [
                "aberaTech: Booked with Neb Abera for Fri 15 Jan, 10:00 AM EST. Reply STOP to opt out.",
                "aberaTech: Tomorrow: you're with Neb Abera at 10:00 AM EST.",
                "aberaTech: Reminder: you're with Neb Abera at 10:00 AM EST."
            ],
            _providers.TextsTo(Ada));
    }

    [PostgresFact]
    public async Task A_declined_invite_cancels_tells_both_and_ends_the_reminders()
    {
        var id = await BookAsync("2027-01-15T15:00:00Z", Ada, "America/New_York");
        await PassAsync();
        await DeliverAsync();

        _providers.Decline(id);
        await SyncAsync();
        await PassAsync();
        await DeliverAsync();
        _clock.Now += Duration.FromSeconds(31);
        await PassAsync();

        Assert.Equal("aberaTech: Your Fri 15 Jan, 10:00 AM EST with Neb Abera has been canceled.", _providers.TextsTo(Ada)[^1]);
        Assert.Equal("Canceled: Fri 15 Jan, 10:00 AM EST.", _providers.TextsTo(HostPhone)[^1]);
        var withdrawal = Assert.Single(_providers.EventCalls, call => call.Method == "DELETE");
        Assert.Equal((id.ToString("N"), "?sendUpdates=all"), (withdrawal.EventId, withdrawal.Query));

        await PassAtAsync(Instant.FromUtc(2027, 1, 15, 14, 30));
        Assert.Equal(2, _providers.TextsTo(Ada).Count);

        using var visitor = Visitor();
        Assert.Contains("2027-01-15T15:00:00Z", Starts(await StateAsync(visitor, "America/New_York", "2027-01-15")));
    }

    [PostgresFact]
    public async Task A_moved_event_moves_the_booking_the_texts_and_the_reminders()
    {
        var id = await BookAsync("2027-01-15T15:00:00Z", Ada, "America/New_York");
        await PassAsync();
        await DeliverAsync();

        _providers.Move(id, "2027-01-19T14:00:00-05:00", "2027-01-19T14:15:00-05:00");
        await SyncAsync();
        await PassAsync();
        await DeliverAsync();

        Assert.Equal("aberaTech: Your time with Neb Abera moved to Tue 19 Jan, 2:00 PM EST.", _providers.TextsTo(Ada)[^1]);
        Assert.Equal("Moved: Tue 19 Jan, 2:00 PM EST.", _providers.TextsTo(HostPhone)[^1]);

        // Nothing at the old reminder time, then both for the new one.
        await PassAtAsync(Instant.FromUtc(2027, 1, 15, 14, 0));
        Assert.Equal(2, _providers.TextsTo(Ada).Count);
        await PassAtAsync(Instant.FromUtc(2027, 1, 18, 19, 0));
        await DeliverAsync();
        await PassAtAsync(Instant.FromUtc(2027, 1, 19, 18, 0));
        Assert.Equal(
            ["aberaTech: Tomorrow: you're with Neb Abera at 2:00 PM EST.", "aberaTech: Reminder: you're with Neb Abera at 2:00 PM EST."],
            _providers.TextsTo(Ada).Skip(2));
    }

    [PostgresFact]
    public async Task A_confirmation_with_no_receipt_is_not_sent_again_after_the_booking_is_canceled()
    {
        var id = await BookAsync("2027-01-15T15:00:00Z", Ada, "America/New_York");
        await PassAsync();

        using var visitor = Visitor();
        Assert.Equal(HttpStatusCode.NoContent, (await visitor.DeleteAsync($"/api/scheduling/book/{id}")).StatusCode);
        await PassAsync();
        await RunForAsync(Duration.FromMinutes(40));

        // "Booked" after "canceled" sends somebody to a meeting that is off.
        Assert.Single(_providers.TextsTo(Ada), body => body.Contains("Booked with", StringComparison.Ordinal));
        Assert.Single(_providers.TextsTo(HostPhone), body => body.StartsWith("New booking", StringComparison.Ordinal));
        Assert.Contains("canceled", _providers.TextsTo(Ada)[^1]);
    }

    [PostgresFact]
    public async Task A_text_that_waited_out_an_outage_never_names_a_time_the_booking_has_left()
    {
        var id = await BookAsync("2027-01-15T15:00:00Z", Ada, "America/New_York");
        _providers.TwilioDown = true;
        await PassAsync();

        _providers.Move(id, "2027-01-19T14:00:00-05:00", "2027-01-19T14:15:00-05:00");
        await SyncAsync();
        await PassAsync();
        _clock.Now += Duration.FromMinutes(1);
        _providers.Move(id, "2027-01-20T14:00:00-05:00", "2027-01-20T14:15:00-05:00");
        await SyncAsync();

        _providers.TwilioDown = false;
        await RunForAsync(Duration.FromMinutes(4), deliver: true);

        var bodies = _providers.TextsTo(Ada).Concat(_providers.TextsTo(HostPhone)).ToList();
        Assert.NotEmpty(bodies);
        Assert.All(bodies, body => Assert.Contains("Wed 20 Jan", body));

        // The first text still carries the way out.
        Assert.Contains("Reply STOP", _providers.TextsTo(Ada)[0]);
    }

    [PostgresFact]
    public async Task Two_visitors_on_one_time_get_one_booking_and_one_plain_refusal()
    {
        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(async index =>
        {
            using var visitor = Visitor();
            using var response = await PostBookingAsync(visitor, "2027-01-12T21:00:00Z", null, "Etc/UTC", $"v{index}@example.com");
            return (response.StatusCode, Body: await response.Content.ReadAsStringAsync());
        }));

        Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.OK);
        Assert.All(
            answers.Where(answer => answer.StatusCode != HttpStatusCode.OK),
            answer =>
            {
                Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
                Assert.Matches("no longer available|just taken", answer.Body);
            });
    }

    [PostgresTheory]
    [InlineData("not-an-address", "(202) 555-0101", "email")]
    [InlineData("ada@example", "(202) 555-0101", "email")]
    [InlineData("", "(202) 555-0101", "email")]
    [InlineData("ada@example.com", "555-0101", "US mobile number")]
    [InlineData("ada@example.com", "+44 20 7946 0958", "US mobile number")]
    [InlineData("ada@example.com", "", "US mobile number")]
    public async Task A_bad_email_or_phone_is_refused_in_words_and_books_nothing(string email, string phone, string says)
    {
        using var visitor = Visitor();
        using var response = await PostBookingAsync(visitor, "2027-01-12T21:00:00Z", phone, "Etc/UTC", email, consent: true);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(says, await response.Content.ReadAsStringAsync());
        await PassAsync();
        Assert.Empty(_providers.Texts);
        Assert.Empty(_providers.EventCalls);
    }

    [PostgresFact]
    public async Task The_sixth_write_in_a_minute_from_one_address_is_refused_and_another_address_is_not()
    {
        using var visitor = Visitor();
        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 6; attempt++)
        {
            using var response = await PostBookingAsync(visitor, "2027-01-12T21:00:00Z", null, "Etc/UTC", "nope");
            statuses.Add(response.StatusCode);
        }

        Assert.Equal([.. Enumerable.Repeat(HttpStatusCode.BadRequest, 5), HttpStatusCode.TooManyRequests], statuses);

        using var other = Visitor();
        using var fine = await PostBookingAsync(other, "2027-01-12T21:00:00Z", null, "Etc/UTC", "ada@example.com");
        Assert.Equal(HttpStatusCode.OK, fine.StatusCode);
    }

    [PostgresFact]
    public async Task A_room_behind_one_address_joins_inside_a_minute_and_keeps_reading_its_place()
    {
        using var host = Host();
        await OpenQueueAsync(host);

        // Thirty phones on one Wi-Fi network. Each opens the page, joins, and
        // reads the schedule and its place again after joining and on four polls.
        await Task.WhenAll(Enumerable.Range(1, 30).Select(async person =>
        {
            using var phone = Browser($"phone-{person}");
            using (var opened = await phone.GetAsync("/api/scheduling/state")) Assert.Equal(HttpStatusCode.OK, opened.StatusCode);

            using var joined = await phone.PostAsJsonAsync(
                "/api/scheduling/queue",
                new { name = $"Person {person}", phone = $"+120255502{person:D2}", zoneId = "Etc/UTC", smsConsent = person % 2 == 0 });
            Assert.True(joined.IsSuccessStatusCode, $"Person {person} got {(int)joined.StatusCode} on joining.");
            var id = (await joined.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

            for (var poll = 0; poll < 5; poll++)
            {
                using var state = await phone.GetAsync("/api/scheduling/state");
                using var place = await phone.GetAsync($"/api/scheduling/queue/{id}");
                Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (state.StatusCode, place.StatusCode));
            }
        }));
    }

    [PostgresFact]
    public async Task One_browser_writes_five_times_a_minute_and_the_one_beside_it_still_can()
    {
        using var stuck = Browser("stuck");
        Assert.Equal(5, await WritesBeforeRefusalAsync(_ => stuck));

        using var beside = Browser("beside");
        using var fine = await PostBookingAsync(beside, "2027-01-12T21:00:00Z", null, "Etc/UTC", "ada@example.com");
        Assert.Equal(HttpStatusCode.OK, fine.StatusCode);
    }

    [PostgresFact]
    public async Task One_number_is_written_five_times_a_minute_whatever_browser_sends_it()
    {
        Assert.Equal(5, await WritesBeforeRefusalAsync(attempt => Browser($"number-{attempt}"), phone: Ada));

        using var other = Browser("other");
        using var fine = await PostBookingAsync(other, "2027-01-12T21:00:00Z", Ben, "Etc/UTC", "ben@example.com", consent: true);
        Assert.Equal(HttpStatusCode.OK, fine.StatusCode);
    }

    [PostgresFact]
    public async Task An_address_has_a_ceiling_whatever_browsers_it_names()
    {
        for (var write = 1; write <= 61; write++)
        {
            using var browser = Browser($"made-up-{write}");
            using var left = await browser.DeleteAsync($"/api/scheduling/queue/{Guid.NewGuid()}");
            Assert.True(
                write > 60 == (left.StatusCode == HttpStatusCode.TooManyRequests), $"Write {write} got {(int)left.StatusCode}.");
        }
    }

    [PostgresFact]
    public async Task An_address_books_ten_times_a_minute_and_a_room_there_can_still_join()
    {
        using var visitor = Browser("reader");
        var free = Starts(await StateAsync(visitor, "Etc/UTC", "2027-01-14")).Take(11).ToList();
        Assert.Equal(11, free.Count);

        for (var booking = 0; booking < 10; booking++)
        {
            using var browser = Browser($"books-{booking}");
            using var booked = await PostBookingAsync(
                browser, free[booking], $"+120255503{booking:D2}", "Etc/UTC", $"visitor{booking}@example.com", consent: true);
            Assert.Equal(HttpStatusCode.OK, booked.StatusCode);
        }

        var before = (await MessagesAsync()).Count;
        using var eleventh = Browser("books-10");
        using var refused = await PostBookingAsync(
            eleventh, free[10], "+12025550310", "Etc/UTC", "visitor10@example.com", consent: true);
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal(before, (await MessagesAsync()).Count);
        await using (Scope(out var database))
        {
            Assert.Equal(10, await database.Appointments.CountAsync());
        }

        using var host = Host();
        await OpenQueueAsync(host);
        for (var person = 0; person < 30; person++)
        {
            using var phone = Browser($"joins-{person}");
            using var joined = await phone.PostAsJsonAsync(
                "/api/scheduling/queue", new { name = $"Person {person}", zoneId = "Etc/UTC", smsConsent = false });
            Assert.True(joined.IsSuccessStatusCode, $"Person {person} got {(int)joined.StatusCode} on joining.");
        }
    }

    // -------------------------------------------------------------- texts

    [PostgresFact]
    public async Task A_number_that_replied_stop_is_not_texted_again_and_the_page_is_told()
    {
        _providers.TwilioRefuses = to => to == Ada ? (HttpStatusCode.BadRequest, 21610) : null;
        await BookAsync("2027-01-12T21:00:00Z", Ada, "Etc/UTC");
        await RunForAsync(Duration.FromMinutes(40), deliver: true);
        Assert.Contains("replied STOP", (await MessagesAsync()).Single(message => message.Kind == NotificationKind.Booked).LastError);

        // The next booking keeps the time and drops the number.
        _providers.TwilioRefuses = _ => null;
        using var visitor = Visitor();
        using var response = await PostBookingAsync(visitor, "2027-01-13T15:00:00Z", Ada, "Etc/UTC", "ada@example.com", consent: true);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("texted").GetBoolean());

        await PassAsync();
        Assert.Empty(_providers.TextsTo(Ada));
    }

    [PostgresFact]
    public async Task A_twilio_outage_delays_a_text_and_does_not_lose_it()
    {
        _providers.TwilioDown = true;
        await BookAsync("2027-01-12T21:00:00Z", Ada, "Etc/UTC");
        await PassAsync();
        Assert.Empty(_providers.Texts);

        _providers.TwilioDown = false;
        _clock.Now += Duration.FromSeconds(30);
        await PassAsync();

        Assert.Single(_providers.TextsTo(Ada));
        Assert.Single(_providers.TextsTo(HostPhone));
    }

    [PostgresFact]
    public async Task A_text_with_no_receipt_is_tried_five_times_then_shown_to_the_host_as_not_delivered()
    {
        await BookAsync("2027-01-15T15:00:00Z", Ada, "Etc/UTC");
        await RunForAsync(Duration.FromHours(1));

        Assert.Equal(DeliveryPolicy.MaxAttempts, _providers.TextsTo(Ada).Count);

        using var host = Host();
        var messages = await host.GetFromJsonAsync<JsonElement>("/api/scheduling/admin/messages");
        var booked = messages.GetProperty("recent").EnumerateArray().Single(row => row.GetProperty("kind").GetString() == "Booked");
        Assert.Equal("DeadLettered", booked.GetProperty("state").GetString());
        Assert.Contains("No delivery receipt", booked.GetProperty("lastError").GetString());
    }

    [PostgresTheory]
    [InlineData(30006, false)]
    [InlineData(21610, true)]
    public async Task A_receipt_that_says_never_ends_the_retries(int code, bool optedOut)
    {
        await BookAsync("2027-01-15T15:00:00Z", Ada, "Etc/UTC");
        await PassAsync();
        var sent = Assert.Single(_providers.Texts, text => text.To == Ada);
        Assert.Equal(HttpStatusCode.OK, await ReceiptAsync(sent.Sid, "undelivered", code));
        await RunForAsync(Duration.FromMinutes(40));

        Assert.Single(_providers.TextsTo(Ada));
        await using var scope = Scope(out var database);
        Assert.Equal(optedOut, await database.SmsOptOuts.AnyAsync(optOut => optOut.PhoneE164 == Ada));
    }

    [PostgresFact]
    public async Task A_receipt_with_a_forged_signature_settles_nothing()
    {
        await BookAsync("2027-01-15T15:00:00Z", Ada, "Etc/UTC");
        await PassAsync();
        var sent = Assert.Single(_providers.Texts, text => text.To == Ada);

        Assert.Equal(HttpStatusCode.Forbidden, await ReceiptAsync(sent.Sid, "delivered", signWith: "wrong"));
        Assert.Equal(DeliveryState.Sent, (await MessagesAsync()).Single(message => message.Kind == NotificationKind.Booked).State);
    }

    // ------------------------------------------------------------- google

    [PostgresFact]
    public async Task Time_busy_on_the_hosts_calendar_is_not_offered()
    {
        _providers.Busy.Add(("2027-01-12T16:00:00-05:00", "2027-01-12T16:30:00-05:00"));
        using var visitor = Visitor();

        var offered = Starts(await StateAsync(visitor, "Etc/UTC", "2027-01-12"));
        Assert.DoesNotContain("2027-01-12T21:00:00Z", offered);
        Assert.DoesNotContain("2027-01-12T21:15:00Z", offered);
        Assert.Contains("2027-01-12T21:30:00Z", offered);

        using var refused = await PostBookingAsync(visitor, "2027-01-12T21:00:00Z", null, "Etc/UTC", "ada@example.com");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
    }

    [PostgresFact]
    public async Task With_free_busy_down_the_page_answers_from_its_own_bookings_and_the_log_says_so()
    {
        await BookAsync("2027-01-12T21:00:00Z", null, "Etc/UTC");
        _providers.FreeBusyDown = true;

        using var visitor = Visitor();
        var offered = Starts(await StateAsync(visitor, "Etc/UTC", "2027-01-12"));

        Assert.DoesNotContain("2027-01-12T21:00:00Z", offered);
        Assert.Contains("2027-01-12T21:15:00Z", offered);
        Assert.Contains(_logs.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("free/busy", StringComparison.Ordinal));
    }

    [PostgresFact]
    public async Task A_google_that_hangs_does_not_hold_visitors_in_a_line()
    {
        _providers.GoogleHangs = true;

        // Ten pages open at once. The timeout is one second here and five in
        // production, where ten visitors in a line would wait fifty. A line
        // here takes ten seconds or more on any machine, so nine is the limit
        // that a slow machine does not trip.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
        {
            using var visitor = Visitor();
            Assert.Equal("slots", (await StateAsync(visitor, "Etc/UTC")).GetProperty("mode").GetString());
        }));

        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 9);
    }

    [PostgresFact]
    public async Task The_host_sees_that_google_refused_the_connection_and_that_a_new_one_works()
    {
        // From the first request: nobody has opened the booking page.
        _providers.TokenRevoked = true;
        using var host = Host();
        Assert.Equal("refused", await CalendarProblemAsync(host));

        _providers.TokenRevoked = false;
        await using (var scope = Scope(out var database))
        {
            (await database.HostCalendarCredentials.SingleAsync()).ConnectedAt = _clock.Now += Duration.FromSeconds(5);
            await database.SaveChangesAsync();
        }

        Assert.Null(await CalendarProblemAsync(host));
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_host_sees_that_google_cannot_be_read_until_it_can(bool hangs)
    {
        (_providers.GoogleHangs, _providers.FreeBusyDown) = (hangs, !hangs);
        using var host = Host();
        Assert.Equal("unreadable", await CalendarProblemAsync(host));

        // The page asks every 10 s. A failing Google is asked every 30.
        var asked = _providers.FreeBusyCalls;
        _clock.Now += Duration.FromSeconds(10);
        Assert.Equal("unreadable", await CalendarProblemAsync(host));
        Assert.Equal(asked, _providers.FreeBusyCalls);

        (_providers.GoogleHangs, _providers.FreeBusyDown) = (false, false);
        _clock.Now += Duration.FromSeconds(30);
        Assert.Null(await CalendarProblemAsync(host));
    }

    [PostgresFact]
    public async Task The_hosts_check_leaves_the_busy_time_already_known()
    {
        _providers.Busy.Add(("2027-01-14T16:00:00-05:00", "2027-01-14T16:30:00-05:00"));
        using var visitor = Visitor();
        await StateAsync(visitor, "Etc/UTC");

        using var host = Host();
        _clock.Now += Duration.FromMinutes(5);
        Assert.Null(await CalendarProblemAsync(host));
        _providers.FreeBusyDown = true;
        _clock.Now += Duration.FromMinutes(5);
        Assert.Equal("unreadable", await CalendarProblemAsync(host));

        Assert.DoesNotContain("2027-01-14T21:00:00Z", Starts(await StateAsync(visitor, "Etc/UTC", "2027-01-14")));
    }

    [PostgresFact]
    public async Task With_the_google_grant_revoked_the_booking_stands_and_the_host_is_told_the_invite_failed()
    {
        _providers.TokenRevoked = true;
        await BookAsync("2027-01-15T15:00:00Z", Ada, "America/New_York");
        await RunForAsync(Duration.FromHours(5), deliver: true, step: Duration.FromMinutes(5));

        Assert.Empty(_providers.EventCalls);
        Assert.Contains(
            "Calendar invite failed for the Fri 15 Jan, 10:00 AM EST booking. See abera.tech/schedule/admin.",
            _providers.TextsTo(HostPhone));
        Assert.Contains(_logs.Entries, entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("refused", StringComparison.Ordinal));
        var invite = (await MessagesAsync()).Single(message => message.Kind == NotificationKind.CalendarInvite);
        Assert.Contains("Reconnect the calendar", invite.LastError);
    }

    // -------------------------------------------------------------- queue

    [PostgresFact]
    public async Task The_queue_from_open_to_close_texts_each_person_what_is_theirs()
    {
        using var host = Host();
        await OpenQueueAsync(host);
        var ada = await JoinAsync("Ada", Ada, "America/New_York");
        var ben = await JoinAsync("Ben", Ben, "America/Los_Angeles");
        await JoinAsync("Cam", Cam, "America/New_York");
        var dee = await JoinAsync("Dee", Dee, "America/New_York");
        await JoinAsync("Eve", null, "America/New_York");
        await PassAsync();
        await DeliverAsync();

        Assert.Equal("aberaTech: You're in the queue for Neb Abera, around 6:15 AM PST. Reply STOP to opt out.", Assert.Single(_providers.TextsTo(Ben)));

        // Called: Ada and nobody else.
        Assert.Equal(HttpStatusCode.NoContent, (await host.PostAsync($"/api/scheduling/admin/queue/{ada}/start", null)).StatusCode);
        await PassAsync();
        await DeliverAsync();
        Assert.Equal([Ada], _providers.Texts.Where(text => text.Body.Contains("You're up now", StringComparison.Ordinal)).Select(text => text.To));

        // Ben leaves. Cam moves up 15 minutes and is told.
        using var visitor = Visitor();
        Assert.Equal(HttpStatusCode.NoContent, (await visitor.DeleteAsync($"/api/scheduling/queue/{ben}")).StatusCode);
        await PassAsync();
        await DeliverAsync();
        Assert.Equal("aberaTech: Your estimated start with Neb Abera moved to 9:15 AM EST.", _providers.TextsTo(Cam)[^1]);

        // Closed: Cam and Dee are waiting with texts. Ada is being seen, Ben
        // left, and Eve asked for none.
        Assert.Equal(HttpStatusCode.NoContent, (await host.PostAsync("/api/scheduling/admin/session/close", null)).StatusCode);
        await PassAsync();
        const string closed = "aberaTech: Neb Abera closed the queue before reaching you. Book a time at abera.tech/schedule.";
        Assert.Equal([Cam, Dee], _providers.Texts.Where(text => text.Body == closed).Select(text => text.To).Order());

        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync($"/api/scheduling/queue/{dee}")).StatusCode);
        Assert.Equal("slots", (await StateAsync(visitor, "Etc/UTC")).GetProperty("mode").GetString());
    }

    [PostgresFact]
    public async Task A_full_queue_says_so_and_takes_no_name()
    {
        using var host = Host();
        await OpenQueueAsync(host, hours: 1, minutes: 30);
        await JoinAsync("Ada", null, "Etc/UTC");
        await JoinAsync("Ben", null, "Etc/UTC");

        using var visitor = Visitor();
        var queue = (await StateAsync(visitor, "Etc/UTC")).GetProperty("queue");
        Assert.False(queue.GetProperty("acceptingJoins").GetBoolean());

        using var refused = await visitor.PostAsJsonAsync("/api/scheduling/queue", new { name = "Cam", zoneId = "Etc/UTC" });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("The queue is full for today", JsonDocument.Parse(await refused.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetString());
        Assert.Equal(2, (await StateAsync(visitor, "Etc/UTC")).GetProperty("queue").GetProperty("waiting").GetInt32());
    }

    [PostgresFact]
    public async Task People_who_press_join_together_all_get_a_place()
    {
        using var host = Host();
        await OpenQueueAsync(host);

        // The link goes to everybody at once, so this is the ordinary case.
        var answers = await Task.WhenAll(Enumerable.Range(0, 12).Select(async index =>
        {
            using var visitor = Visitor();
            using var response = await visitor.PostAsJsonAsync(
                "/api/scheduling/queue", new { name = $"Visitor {index}", phone = $"20255501{10 + index}", zoneId = "Etc/UTC", smsConsent = true });
            return response.StatusCode;
        }));

        Assert.Equal(Enumerable.Repeat(HttpStatusCode.OK, 12), answers);
        await using var scope = Scope(out var database);
        Assert.Equal(Enumerable.Range(1, 12), await database.QueueEntries.Select(entry => entry.Position).OrderBy(position => position).ToListAsync());
    }

    [PostgresFact]
    public async Task A_place_counts_only_the_people_still_ahead()
    {
        using var host = Host();
        await OpenQueueAsync(host);
        var ada = await JoinAsync("Ada", null, "Etc/UTC");
        var ben = await JoinAsync("Ben", null, "Etc/UTC");
        await host.PostAsync($"/api/scheduling/admin/queue/{ada}/start", null);
        await host.PostAsync($"/api/scheduling/admin/queue/{ada}/done", null);

        using var visitor = Visitor();
        var place = await visitor.GetFromJsonAsync<JsonElement>($"/api/scheduling/queue/{ben}");

        // The page shows both, side by side: "Position 1" and "You are next."
        Assert.Equal(0, place.GetProperty("ahead").GetInt32());
        Assert.Equal(1, place.GetProperty("position").GetInt32());
    }

    [PostgresFact]
    public async Task Up_soon_goes_out_when_the_time_nears_although_nothing_else_happens()
    {
        // The host is in a meeting until 11:00, so Ada is seen at 11:00.
        _providers.Busy.Add(("2027-01-12T09:00:00-05:00", "2027-01-12T11:00:00-05:00"));
        using var host = Host();
        await OpenQueueAsync(host);
        await JoinAsync("Ada", Ada, "America/New_York");
        await PassAsync();
        await DeliverAsync();
        Assert.Equal(["aberaTech: You're in the queue for Neb Abera, around 11:00 AM EST. Reply STOP to opt out."], _providers.TextsTo(Ada));

        await PassAtAsync(Morning + Duration.FromMinutes(100));
        Assert.Single(_providers.TextsTo(Ada));
        await DeliverAsync();

        await PassAtAsync(Morning + Duration.FromMinutes(111));
        Assert.Equal("aberaTech: You're up soon with Neb Abera, around 11:00 AM EST. Please make your way over.", _providers.TextsTo(Ada)[^1]);
    }

    [PostgresFact]
    public async Task A_queue_that_reaches_its_closing_time_tells_the_people_still_waiting()
    {
        using var host = Host();
        await OpenQueueAsync(host, hours: 1);
        await JoinAsync("Ada", Ada, "America/New_York");
        await PassAsync();
        await DeliverAsync();

        await PassAtAsync(Morning + Duration.FromMinutes(61));

        Assert.Contains("closed the queue before reaching you", _providers.TextsTo(Ada)[^1]);

        // And the next queue opens without closing yesterday's first.
        using var opened = await host.PostAsJsonAsync("/api/scheduling/admin/session", new { name = "Next day", hoursOpen = 8 });
        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
    }

    [PostgresFact]
    public async Task A_text_held_up_by_an_outage_is_dropped_once_the_person_has_left()
    {
        using var host = Host();
        await OpenQueueAsync(host);
        _providers.TwilioDown = true;
        var ada = await JoinAsync("Ada", Ada, "Etc/UTC");
        await PassAsync();

        using var visitor = Visitor();
        await visitor.DeleteAsync($"/api/scheduling/queue/{ada}");
        _providers.TwilioDown = false;
        await RunForAsync(Duration.FromMinutes(10));

        Assert.Empty(_providers.TextsTo(Ada));
    }

    [PostgresFact]
    public async Task You_are_up_with_no_receipt_is_not_repeated_after_the_person_is_done()
    {
        using var host = Host();
        await OpenQueueAsync(host);
        var ada = await JoinAsync("Ada", Ada, "Etc/UTC");
        await PassAsync();
        await DeliverAsync();
        await host.PostAsync($"/api/scheduling/admin/queue/{ada}/start", null);
        await PassAsync();
        _clock.Now += Duration.FromMinutes(4);
        await host.PostAsync($"/api/scheduling/admin/queue/{ada}/done", null);
        await RunForAsync(Duration.FromMinutes(20));

        Assert.Single(_providers.TextsTo(Ada), body => body.Contains("You're up now", StringComparison.Ordinal));
    }

    [PostgresFact]
    public async Task A_length_changed_back_and_forth_is_taken_each_time()
    {
        using var host = Host();
        await OpenQueueAsync(host);
        var ada = await JoinAsync("Ada", null, "Etc/UTC");
        await JoinAsync("Ben", Ben, "Etc/UTC");
        await host.PostAsync($"/api/scheduling/admin/queue/{ada}/start", null);

        foreach (var minutes in new[] { 30, 15, 30, 15 })
        {
            _clock.Now += Duration.FromSeconds(1);
            using var changed = await host.PostAsJsonAsync($"/api/scheduling/admin/queue/{ada}/duration", new { minutes });
            Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        }
    }

    [PostgresFact]
    public async Task Starting_somebody_who_has_left_is_refused_and_texts_nobody()
    {
        using var host = Host();
        await OpenQueueAsync(host);
        var ada = await JoinAsync("Ada", Ada, "Etc/UTC");
        await PassAsync();
        await DeliverAsync();
        using var visitor = Visitor();
        await visitor.DeleteAsync($"/api/scheduling/queue/{ada}");

        using var started = await host.PostAsync($"/api/scheduling/admin/queue/{ada}/start", null);

        Assert.Equal(HttpStatusCode.Conflict, started.StatusCode);
        await PassAsync();
        Assert.DoesNotContain(_providers.TextsTo(Ada), body => body.Contains("You're up now", StringComparison.Ordinal));
    }

    [PostgresFact]
    public async Task With_free_busy_down_the_last_answer_google_gave_still_hides_busy_time()
    {
        _providers.Busy.Add(("2027-01-12T16:00:00-05:00", "2027-01-12T16:30:00-05:00"));
        using var visitor = Visitor();
        await StateAsync(visitor, "Etc/UTC", "2027-01-12");

        _providers.FreeBusyDown = true;
        _clock.Now += Duration.FromMinutes(5);

        Assert.DoesNotContain("2027-01-12T21:00:00Z", Starts(await StateAsync(visitor, "Etc/UTC", "2027-01-12")));
    }

    // ----------------------------------------------------------- plumbing

    private async Task SeedAsync()
    {
        await using var scope = Scope(out var database);
        foreach (var day in new[] { IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday })
        {
            database.AvailabilityRules.Add(new AvailabilityRuleRecord
            {
                Id = Guid.NewGuid(),
                Day = day,
                StartsAt = new LocalTime(9, 0),
                EndsAt = new LocalTime(17, 0),
                ZoneId = "America/New_York",
                Active = true
            });
        }

        database.HostCalendarCredentials.Add(new HostCalendarCredential
        {
            Id = Guid.NewGuid(),
            ProtectedRefreshToken = scope.ServiceProvider.GetRequiredService<GoogleAccessTokens>().Protect("fake-refresh"),
            CalendarId = "primary",
            GrantedScopes = $"openid email {CalendarAdminEndpoints.ReadOnlyScope} {CalendarAdminEndpoints.EventsScope}",
            ConnectedEmail = AdminRouteTests.Owner,
            ConnectedAt = Morning
        });
        await database.SaveChangesAsync();
    }

    private async Task PairPhoneAsync(string zone)
    {
        await using var scope = Scope(out var database);
        database.AlertDevices.Add(new AlertDeviceRecord
        {
            Id = Guid.NewGuid(), Name = "iPhone", TokenHash = [1], CreatedAt = Morning, LastSeenAt = Morning, TimeZone = zone
        });
        await database.SaveChangesAsync();
    }

    /// <summary>A visitor at an address of their own, as the rate limits see them.</summary>
    private HttpClient Visitor()
    {
        var client = _app!.CreateClient();
        client.DefaultRequestHeaders.Add(RemoteAddressStartupFilter.Header, $"203.0.113.{Interlocked.Increment(ref _peers)}");
        return client;
    }

    /// <summary>One browser of many behind one address.</summary>
    private HttpClient Browser(string id)
    {
        var client = _app!.CreateClient();
        client.DefaultRequestHeaders.Add(RemoteAddressStartupFilter.Header, "198.51.100.7");
        client.DefaultRequestHeaders.Add("X-Schedule-Browser", id);
        return client;
    }

    /// <summary>How many writes are answered before the first 429. Each names a time that is not offered, so none books.</summary>
    private static async Task<int> WritesBeforeRefusalAsync(Func<int, HttpClient> browser, string? phone = null)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            using var response = await PostBookingAsync(
                browser(attempt), "2027-01-12T03:00:00Z", phone, "Etc/UTC", "ada@example.com", consent: phone is not null);
            if (response.StatusCode == HttpStatusCode.TooManyRequests) return attempt;
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        }

        return 100;
    }

    private static async Task<string?> CalendarProblemAsync(HttpClient host)
    {
        var status = await host.GetFromJsonAsync<JsonElement>("/api/scheduling/admin/calendar");
        Assert.True(status.GetProperty("connected").GetBoolean());
        return status.TryGetProperty("problem", out var problem) ? problem.GetString() : null;
    }

    private HttpClient Host() => _app!.CreateClient().SignedInAs(_app.Factory.Services, AdminRouteTests.Owner);

    private async Task<Guid> BookAsync(string startsAt, string? phone, string zone, string email = "visitor@example.com")
    {
        using var visitor = Visitor();
        using var response = await PostBookingAsync(visitor, startsAt, phone, zone, email, consent: phone is not null);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> PostBookingAsync(
        HttpClient visitor, string startsAt, string? phone, string zone, string email, bool consent = false) =>
        visitor.PostAsJsonAsync("/api/scheduling/book", new { startsAt, name = "Visitor", phone, zoneId = zone, smsConsent = consent, email });

    private static async Task OpenQueueAsync(HttpClient host, int hours = 8, int minutes = 15)
    {
        using var opened = await host.PostAsJsonAsync(
            "/api/scheduling/admin/session", new { name = "Office hours", hoursOpen = hours, defaultMinutes = minutes });
        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
    }

    private async Task<Guid> JoinAsync(string name, string? phone, string zone)
    {
        using var visitor = Visitor();
        using var response = await visitor.PostAsJsonAsync(
            "/api/scheduling/queue", new { name, phone, zoneId = zone, smsConsent = phone is not null });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> StateAsync(HttpClient visitor, string zone, string? date = null) =>
        await visitor.GetFromJsonAsync<JsonElement>(
            $"/api/scheduling/state?zone={Uri.EscapeDataString(zone)}{(date is null ? string.Empty : $"&date={date}")}");

    private static List<string> Starts(JsonElement state) =>
        [.. state.GetProperty("slots").EnumerateArray().Select(slot => slot.GetProperty("startsAt").GetString()!)];

    /// <summary>One pass of the workers that run on a timer in production.</summary>
    private async Task PassAsync()
    {
        await _app!.Factory.Services.GetRequiredService<QueueClock>().TickAsync(CancellationToken.None);
        await _app.Factory.Services.GetRequiredService<OutboxDispatcher>().TickAsync(CancellationToken.None);
    }

    private Task PassAtAsync(Instant now)
    {
        _clock.Now = now;
        return PassAsync();
    }

    private Task SyncAsync() =>
        _app!.Factory.Services.GetRequiredService<BookingCalendarSync>().SyncOnceAsync(CancellationToken.None);

    private async Task RunForAsync(Duration length, bool deliver = false, Duration? step = null)
    {
        var until = _clock.Now + length;
        while (_clock.Now < until)
        {
            await PassAsync();
            if (deliver) await DeliverAsync();
            _clock.Now += step ?? Duration.FromSeconds(30);
        }
    }

    /// <summary>Twilio's receipt for each text not yet receipted.</summary>
    private async Task DeliverAsync()
    {
        foreach (var text in _providers.Texts.Where(text => _receipted.Add(text.Sid)))
        {
            Assert.Equal(HttpStatusCode.OK, await ReceiptAsync(text.Sid, "delivered"));
        }
    }

    private async Task<HttpStatusCode> ReceiptAsync(string sid, string status, int? code = null, string signWith = AuthToken)
    {
        var fields = new Dictionary<string, string> { ["MessageSid"] = sid, ["MessageStatus"] = status };
        if (code is { } number) fields["ErrorCode"] = number.ToString(System.Globalization.CultureInfo.InvariantCulture);

        using var twilio = _app!.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, SmsReceiptEndpoint.Path) { Content = new FormUrlEncodedContent(fields) };
        request.Headers.Add("X-Twilio-Signature", TwilioSignature.Compute(signWith, Callback, fields));
        using var response = await twilio.SendAsync(request);
        return response.StatusCode;
    }

    private async Task<List<OutboxMessage>> MessagesAsync()
    {
        await using var scope = Scope(out var database);
        return await database.Outbox.AsNoTracking().ToListAsync();
    }

    private AsyncServiceScope Scope(out SchedulingDbContext database)
    {
        var scope = _app!.Factory.Services.CreateAsyncScope();
        database = scope.ServiceProvider.GetRequiredService<SchedulingDbContext>();
        return scope;
    }

    public void Dispose()
    {
        _app?.Dispose();
        _database?.Dispose();
        _logs.Dispose();
    }
}
