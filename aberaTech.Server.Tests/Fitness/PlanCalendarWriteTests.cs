using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using aberaTech.Fitness.Data;
using aberaTech.Fitness.IntervalsIcu;
using aberaTech.Fitness.Plan;
using aberaTech.Fitness.Sync;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;
using NodaTime.Text;
using Xunit;

namespace aberaTech.Server.Tests.Fitness;

/// <summary>
/// The text the server writes to the intervals.icu calendar. It comes from
/// the function the week list and the pace table print from, so the calendar,
/// read back, is the plan as the site prints it. Every run and every value
/// here is invented.
/// </summary>
public sealed partial class PlanCalendarWriteTests
{
    private const string Header = "Treadmill km/h is at incline 1 (1 pct grade). Paces and rep times are for road or track.";
    private const string Jog = "- Jog 200 in 90 s, incline 1, 8.0 km/h 200mtr press lap intensity=recovery";
    private const string Tempo = "- Tempo, incline 1, 10.0 km/h 10m 6:00/km Pace";
    private const string Today = "2026-06-15";

    /// <summary>
    /// A calendar written at an older VDOT. The test clock reads 15 June
    /// 2026: run 1 is before it, and runs 2 to 4 are on or after it. Run 4
    /// has a step renamed by hand. Entry 5 is a note.
    /// </summary>
    private static readonly string Stale = $$"""
        [
          {"id":1,"start_date_local":"2026-06-14T07:00:00","type":"Run","category":"WORKOUT","name":"Q1 L 50 min (7.5 km)",
           "description":"- Long, easy, incline 1, 8.0-9.0 km/h 50m 6:40-7:30/km Pace"},
          {"id":2,"start_date_local":"2026-06-15T07:00:00","type":"Run","category":"WORKOUT","name":"E day 38 min (5.9 km)",
           "description":"{{Header}}\n\n- Easy, incline 1, 8.0-9.0 km/h 30m 6:40-7:30/km Pace\n\nStrides 6x\n- Stride, light and quick 20s intensity=interval\n- Walk or jog to full recovery 60s intensity=recovery"},
          {"id":3,"start_date_local":"2026-06-17T07:00:00","type":"Run","category":"WORKOUT","name":"Q2 R 47 min (7.1 km)",
           "description":"- Easy, incline 1, 8.0-9.0 km/h 20m 6:40-7:30/km Pace\n\nReps 6x\n- Run 200 in 60 s, incline 1, 12.0 km/h 200mtr 4:55-5:05/km Pace press lap intensity=interval\n{{Jog}}\n\n- Moderate, incline 1, 8.5-8.6 km/h 10m 6:59-7:04/km Pace"},
          {"id":4,"start_date_local":"2026-06-18T07:00:00","type":"Run","category":"WORKOUT","name":"E day 30 min (5 km)",
           "description":"{{Tempo}}\n- Easy, incline 1, 8.0-9.0 km/h 20m 6:40-7:30/km Pace"},
          {"id":5,"start_date_local":"2026-06-19T00:00:00","type":null,"category":"NOTE","name":"E day: no run needed",
           "description":"- Easy, incline 1, 8.0-9.0 km/h 20m 6:40-7:30/km Pace"}
        ]
        """;

    private static List<IcuEvent> Events(string calendar = "") =>
        JsonSerializer.Deserialize<List<IcuEvent>>(calendar.Length > 0 ? calendar : Stale)!;

    private static List<IcuEvent> Written(IReadOnlyList<IcuEvent> events, IReadOnlyList<CalendarEdit> edits) =>
        [.. events.Select(e => edits.SingleOrDefault(edit => edit.Id == e.Id) is { } edit
            ? e with { Name = edit.Name, Description = edit.Description }
            : e)];

    [Theory]
    [InlineData(50, 1)]
    [InlineData(41.5, 2)]
    public void The_calendar_read_back_is_the_plan_as_the_site_prints_it(double vdot, double incline)
    {
        var events = Events();
        var edits = CalendarText.Edits(events, vdot, incline, Today);
        var written = Written(events, edits);

        var before = PlanSpeeds.At(PlannedRuns.Read(events), vdot, incline, Today);
        var after = PlanSpeeds.At(PlannedRuns.Read(written), vdot, incline, Today);

        Assert.Equal(3, before.Behind.Runs);
        Assert.Equal(0, after.Behind.Runs);
        Assert.Equal(JsonSerializer.Serialize(before.Runs), JsonSerializer.Serialize(after.Runs));

        // A second pass has nothing to write.
        Assert.Empty(CalendarText.Edits(written, vdot, incline, Today));
    }

    [Fact]
    public void A_run_before_today_and_an_entry_that_is_no_run_are_never_written()
    {
        var edits = CalendarText.Edits(Events(), 50, 1, Today);

        Assert.Equal([2L, 3L, 4L], edits.Select(edit => edit.Id));
    }

    /// <summary>Run 2, dated today, with a recording of it paired on the calendar.</summary>
    private static string RanToday(string activity) =>
        Stale.Replace("{\"id\":2,", $"{{\"id\":2,\"paired_activity_id\":{activity},", StringComparison.Ordinal);

    [Theory]
    [InlineData("\"i7\"")]
    [InlineData("7")]
    public void A_run_with_a_recording_paired_to_it_is_never_written(string activity)
    {
        var events = Events(RanToday(activity));

        Assert.Equal([3L, 4L], CalendarText.Edits(events, 50, 1, Today).Select(edit => edit.Id));

        // The site prints that run from the calendar's text and does not count it behind.
        var plan = PlanSpeeds.At(PlannedRuns.Read(events), 50, 1, Today);
        var easy = plan.Runs.Single(run => run.Date == Today).Sets[0].Steps[0];
        Assert.Equal(8.0, easy.KmhLow);
        Assert.Equal(9.0, easy.KmhHigh);
        Assert.Equal(2, plan.Behind.Runs);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    public void A_run_with_no_recording_named_is_written(string activity)
    {
        Assert.Equal([2L, 3L, 4L], CalendarText.Edits(Events(RanToday(activity)), 50, 1, Today).Select(edit => edit.Id));
    }

    [Fact]
    public void Only_the_numbers_of_a_lettered_step_change()
    {
        var events = Events();
        var edit = CalendarText.Edits(events, 50, 1, Today).Single(e => e.Id == 3);
        var was = events.Single(e => e.Id == 3).Description!.Split('\n');
        var now = edit.Description.Split('\n');

        Assert.Equal(was.Length, now.Length);
        Assert.Matches(@"^- Easy, incline 1, \d{1,2}\.\d-\d{1,2}\.\d km/h 20m \d:\d\d-\d:\d\d/km Pace$", now[0]);
        Assert.Equal("", now[1]);
        Assert.Equal("Reps 6x", now[2]);
        Assert.Matches(@"^- Run 200 in \d\d s, incline 1, \d{1,2}\.\d km/h 200mtr \d:\d\d-\d:\d\d/km Pace press lap intensity=interval$", now[3]);
        Assert.Equal(Jog, now[4]);
        Assert.Equal("", now[5]);
        Assert.Matches(@"^- Moderate, incline 1, \d{1,2}\.\d-\d{1,2}\.\d km/h 10m \d:\d\d-\d:\d\d/km Pace$", now[6]);
        Assert.NotEqual(was[0], now[0]);
        Assert.NotEqual(was[3], now[3]);
        Assert.NotEqual(was[6], now[6]);
    }

    /// <summary>The site prints each band faster end first, in the speed and in the pace.</summary>
    [Fact]
    public void A_written_band_reads_faster_end_first_and_reads_back_the_same()
    {
        var edit = CalendarText.Edits(Events(), 50, 1, Today).Single(e => e.Id == 3);
        foreach (var name in new[] { "Easy", "Moderate" })
        {
            var line = edit.Description.Split('\n').Single(l => l.StartsWith($"- {name},", StringComparison.Ordinal));
            var speeds = System.Text.RegularExpressions.Regex.Match(line, @"(\d+\.\d)-(\d+\.\d) km/h");
            Assert.True(
                double.Parse(speeds.Groups[1].Value, CultureInfo.InvariantCulture)
                    > double.Parse(speeds.Groups[2].Value, CultureInfo.InvariantCulture),
                line);
        }

        var written = Events().Select(e => e.Id == 3 ? e with { Name = edit.Name, Description = edit.Description } : e);
        Assert.DoesNotContain(CalendarText.Edits(written, 50, 1, Today), e => e.Id == 3);
    }

    /// <summary>A past run keeps the order it was written in, so both orders are read.</summary>
    [Fact]
    public void A_speed_band_reads_the_same_in_either_order()
    {
        static PlannedStep Easy(string speeds) => PlannedRuns.Pairs(
        [
            Events().First() with { Description = $"- Easy, incline 1, {speeds} km/h 20m 6:40-7:30/km Pace" },
        ]).Single().Run.Sets.Single().Steps.Single();

        var step = Easy("9.0-8.0");
        Assert.Equal((8.0, 9.0), (step.KmhLow, step.KmhHigh));
        Assert.Equal(Easy("8.0-9.0"), step);
    }

    [Fact]
    public void A_stride_a_walk_and_a_step_renamed_by_hand_keep_their_lines()
    {
        var edits = CalendarText.Edits(Events(), 50, 1, Today);

        var strides = edits.Single(e => e.Id == 2).Description.Split('\n');
        Assert.Equal(
            ["Strides 6x", "- Stride, light and quick 20s intensity=interval", "- Walk or jog to full recovery 60s intensity=recovery"],
            strides[^3..]);

        // The Easy step after the renamed one is still written.
        var renamed = edits.Single(e => e.Id == 4).Description.Split('\n');
        Assert.Equal(Tempo, renamed[0]);
        Assert.DoesNotContain("8.0-9.0", renamed[1]);
    }

    [Fact]
    public void The_header_and_each_lettered_step_follow_a_new_incline()
    {
        var edit = CalendarText.Edits(Events(), 50, 2, Today).Single(e => e.Id == 2);
        var lines = edit.Description.Split('\n');

        Assert.Equal("Treadmill km/h is at incline 2 (2 pct grade). Paces and rep times are for road or track.", lines[0]);
        Assert.StartsWith("- Easy, incline 2, ", lines[2]);

        // A recovery jog is a fixed speed on the calendar. Its line stays.
        Assert.Contains(Jog, CalendarText.Edits(Events(), 50, 2, Today).Single(e => e.Id == 3).Description);
    }

    [Fact]
    public void The_name_states_the_distance_the_plan_prints()
    {
        var events = Events();
        var printed = PlanSpeeds.At(PlannedRuns.Read(events), 50, 1, Today).Runs.Single(run => run.Date == Today);
        var edit = CalendarText.Edits(events, 50, 1, Today).Single(e => e.Id == 2);

        Assert.Equal(
            string.Create(CultureInfo.InvariantCulture, $"E day 38 min ({printed.Kilometers:0.#} km)"),
            edit.Name);
    }

    [Fact]
    public void Every_step_of_the_made_up_calendar_reads_back_as_written()
    {
        var today = new LocalDate(2026, 6, 15);
        var events = FakeIntervalsIcu.Events(today);
        var edits = CalendarText.Edits(events, 50, 1, Today);

        Assert.Equal(FakeIntervalsIcu.DaysAhead + 1, edits.Count);
        Assert.Empty(CalendarText.Edits(Written(events, edits), 50, 1, Today));
    }

    [Fact]
    public void The_calendar_is_written_in_production_and_nowhere_else_unless_told()
    {
        var key = new IntervalsIcuOptions { ApiKey = "icu-key" };
        Assert.True(key.WritesCalendar(production: true, development: false));

        // A development copy that holds the real key reads the calendar and never writes it.
        Assert.False(key.WritesCalendar(production: false, development: true));
        Assert.False(new IntervalsIcuOptions().WritesCalendar(production: true, development: false));
        Assert.False(new IntervalsIcuOptions { Fake = true }.WritesCalendar(production: false, development: true));

        Assert.True(new IntervalsIcuOptions { ApiKey = "icu-key", WriteCalendar = true }.WritesCalendar(production: false, development: true));
        Assert.True(new IntervalsIcuOptions { Fake = true, WriteCalendar = true }.WritesCalendar(production: false, development: true));
        Assert.False(new IntervalsIcuOptions { ApiKey = "icu-key", WriteCalendar = false }.WritesCalendar(production: true, development: false));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(23, false)]
    [InlineData(24, true)]
    public void A_pass_is_due_once_a_day(int hoursSince, bool due)
    {
        var now = FitnessApp.Now;
        Instant? last = hoursSince == 0 ? null : now - Duration.FromHours(hoursSince);

        Assert.Equal(due, SyncSchedule.IsDue(SyncSchedule.PlanWriteSource, last, last, now));
    }

    [Fact]
    public async Task The_worker_writes_each_run_from_today_on_that_differs_and_no_other()
    {
        var icu = new Calendar(Stale);
        using var app = await AppAsync(icu);
        using var client = app.Factory.CreateClient();

        await TickAsync(app);

        Assert.Equal(
            ["/api/v1/athlete/0/events/2", "/api/v1/athlete/0/events/3", "/api/v1/athlete/0/events/4"],
            icu.Writes.Select(write => write.Path));

        // The body holds the two fields the write changes, and nothing else.
        using var body = JsonDocument.Parse(icu.Writes[0].Body);
        Assert.Equal(["description", "name"], body.RootElement.EnumerateObject().Select(p => p.Name).Order());

        // The Easy line holds the pace table's numbers for E.
        using var summary = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/summary"));
        var easy = summary.RootElement.GetProperty("trainingPaces").EnumerateArray().Single(p => p.GetProperty("zone").GetString() == "E");
        var speeds = string.Create(
            CultureInfo.InvariantCulture,
            $", {easy.GetProperty("kmhHigh").GetDouble():0.0}-{easy.GetProperty("kmhLow").GetDouble():0.0} km/h 30m ");
        Assert.Contains(speeds, body.RootElement.GetProperty("description").GetString());

        // The plan now reads a calendar that is not behind.
        using var plan = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/plan"));
        Assert.Equal(0, plan.RootElement.GetProperty("behind").GetProperty("runs").GetInt32());
        Assert.True(plan.RootElement.GetProperty("writes").GetBoolean());
        Assert.Equal(JsonValueKind.Null, plan.RootElement.GetProperty("writeFailed").ValueKind);

        var state = await StateAsync(app);
        Assert.Equal(FitnessApp.Now, state.LastSuccessAt);
        Assert.Equal("3 runs written", state.LastOutcome);
    }

    [Fact]
    public async Task The_worker_leaves_a_run_recorded_today_as_it_was_run()
    {
        var icu = new Calendar(RanToday("\"i7\""));
        using var app = await AppAsync(icu);
        using var client = app.Factory.CreateClient();

        await TickAsync(app);

        Assert.Equal(
            ["/api/v1/athlete/0/events/3", "/api/v1/athlete/0/events/4"],
            icu.Writes.Select(write => write.Path));

        // The page prints the run as the calendar has it, and no run is behind.
        using var plan = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/plan"));
        var ran = plan.RootElement.GetProperty("runs").EnumerateArray().Single(run => run.GetProperty("date").GetString() == Today);
        var easy = ran.GetProperty("sets")[0].GetProperty("steps")[0];
        Assert.Equal(8.0, easy.GetProperty("kmhLow").GetDouble());
        Assert.Equal(9.0, easy.GetProperty("kmhHigh").GetDouble());
        Assert.Equal(0, plan.RootElement.GetProperty("behind").GetProperty("runs").GetInt32());
        Assert.False(ran.TryGetProperty("recorded", out _));
    }

    [Fact]
    public async Task A_tick_with_nothing_new_asks_the_calendar_nothing()
    {
        var icu = new Calendar(Stale);
        using var app = await AppAsync(icu);

        await TickAsync(app);
        var asked = icu.EventReads;
        await TickAsync(app);

        Assert.Equal(3, icu.Writes.Count);
        Assert.Equal(asked, icu.EventReads);
    }

    [Fact]
    public async Task A_new_VDOT_is_written_at_the_next_tick()
    {
        var icu = new Calendar(Stale);
        using var app = await AppAsync(icu);

        using var client = app.Factory.CreateClient();

        await TickAsync(app);
        using var raced = await client.PostAsJsonAsync("/api/fitness/races", new
        {
            date = LocalDatePattern.Iso.Format(FitnessApp.Now.InUtc().Date.PlusDays(-2)),
            name = "Made-up 10K", distanceMeters = 10_000.0, seconds = 2400.0, altitudeMeters = 0.0,
        });
        Assert.Equal(HttpStatusCode.NoContent, raced.StatusCode);
        await TickAsync(app);

        Assert.Equal(6, icu.Writes.Count);
        Assert.NotEqual(icu.Writes[0].Body, icu.Writes[3].Body);
    }

    [Fact]
    public async Task A_development_copy_that_holds_the_key_never_writes()
    {
        var icu = new Calendar(Stale);
        using var app = await AppAsync(icu, write: null);
        using var client = app.Factory.CreateClient();

        await TickAsync(app);

        Assert.Empty(icu.Writes);
        using var plan = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/plan"));
        Assert.Equal(3, plan.RootElement.GetProperty("behind").GetProperty("runs").GetInt32());
        Assert.False(plan.RootElement.GetProperty("writes").GetBoolean());
    }

    [Fact]
    public async Task A_refused_write_is_recorded_shown_and_not_hammered()
    {
        var icu = new Calendar(Stale) { Refuse = HttpStatusCode.TooManyRequests };
        using var app = await AppAsync(icu);
        using var client = app.Factory.CreateClient();

        await TickAsync(app);
        await TickAsync(app);

        // The pass stops at the first refusal, and the next tick waits for the retry time.
        Assert.Single(icu.Writes);
        var state = await StateAsync(app);
        Assert.Null(state.LastSuccessAt);
        Assert.Equal("intervals.icu did not answer; will try again.", state.LastOutcome);

        using var plan = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/plan"));
        Assert.Equal(state.LastOutcome, plan.RootElement.GetProperty("writeFailed").GetString());
    }

    [Fact]
    public async Task A_profile_with_no_measured_VDOT_is_never_written()
    {
        var icu = new Calendar(Stale);
        using var app = App(icu, write: true);
        using var client = app.Factory.CreateClient();

        await TickAsync(app);

        Assert.Empty(icu.Writes);

        // The page promises a write only where one will come.
        using var plan = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/plan"));
        Assert.False(plan.RootElement.GetProperty("writes").GetBoolean());
    }

    [Theory]
    // The test clock reads midday UTC on 15 June 2026. On Kiritimati, 14 hours ahead, it is 16 June.
    [InlineData("Pacific/Kiritimati", 3L)]
    [InlineData("Etc/UTC", 2L)]
    // A calendar that names no zone, or one this server does not know, is read in the fallback zone.
    [InlineData(null, 2L)]
    [InlineData("Not/AZone", 2L)]
    public async Task Today_is_the_day_in_the_zone_the_calendar_names(string? zone, long first)
    {
        var icu = new Calendar(Stale) { Zone = zone };
        using var app = await AppAsync(icu);

        await TickAsync(app);

        Assert.Equal(first, icu.Writes.Select(write => long.Parse(EventId().Match(write.Path).Groups[1].ValueSpan, CultureInfo.InvariantCulture)).Min());
        Assert.Equal(1, icu.ZoneReads);
    }

    [Fact]
    public async Task The_made_up_calendar_takes_the_write_and_serves_it()
    {
        var made = new FakeIntervalsIcu(() => new LocalDate(2026, 6, 15));
        using var app = new FitnessApp(builder =>
        {
            builder.UseSetting("IntervalsIcu:Fake", "true");
            builder.UseSetting("IntervalsIcu:WriteCalendar", "true");
            builder.ConfigureTestServices(services =>
                services.AddHttpClient<IntervalsIcuClient>().ConfigurePrimaryHttpMessageHandler(() => made));
        });
        await app.SeedAsync(FitnessSeed.AthleteAsync);
        using var client = app.Factory.CreateClient();

        using var before = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/plan?today=2026-06-15"));
        Assert.Equal(FakeIntervalsIcu.DaysAhead + 1, before.RootElement.GetProperty("behind").GetProperty("runs").GetInt32());

        await TickAsync(app);

        using var after = JsonDocument.Parse(await client.GetStringAsync("/api/fitness/plan?today=2026-06-15"));
        Assert.Equal(0, after.RootElement.GetProperty("behind").GetProperty("runs").GetInt32());
    }

    private static FitnessApp App(Calendar icu, bool? write) => new(builder =>
    {
        builder.UseSetting("IntervalsIcu:ApiKey", "icu-key");
        if (write is { } on) builder.UseSetting("IntervalsIcu:WriteCalendar", on ? "true" : "false");
        builder.ConfigureTestServices(services =>
            services.AddHttpClient<IntervalsIcuClient>().ConfigurePrimaryHttpMessageHandler(() => icu));
    });

    private static async Task<FitnessApp> AppAsync(Calendar icu, bool? write = true)
    {
        var app = App(icu, write);
        await app.SeedAsync(FitnessSeed.AthleteAsync);
        return app;
    }

    private static async Task TickAsync(FitnessApp app)
    {
        var services = app.Factory.Services;
        var worker = new FitnessSyncWorker(
            services.GetRequiredService<IServiceScopeFactory>(), services.GetRequiredService<IClock>(), NullLogger<FitnessSyncWorker>.Instance);
        await worker.TickAsync(CancellationToken.None);
    }

    private static async Task<SyncState> StateAsync(FitnessApp app)
    {
        using var scope = app.Factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<FitnessDbContext>();
        return await database.SyncStates.AsNoTracking().SingleAsync(s => s.Source == SyncSchedule.PlanWriteSource);
    }

    /// <summary>A calendar that keeps what is written to it, and every write it was sent.</summary>
    private sealed partial class Calendar(string calendar) : HttpMessageHandler
    {
        private readonly ConcurrentDictionary<long, IcuEvent> _events = new(Events(calendar).ToDictionary(e => e.Id));
        private int _eventReads;
        private int _zoneReads;

        public List<(string Path, string Body)> Writes { get; } = [];

        public int EventReads => Volatile.Read(ref _eventReads);

        public int ZoneReads => Volatile.Read(ref _zoneReads);

        /// <summary>The athlete's time zone as the calendar names it, or null when it names none.</summary>
        public string? Zone { get; init; } = "Etc/UTC";

        /// <summary>The status every write gets, when the calendar refuses.</summary>
        public HttpStatusCode? Refuse { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get)
            {
                if (path.EndsWith("/athlete/0", StringComparison.Ordinal))
                {
                    Interlocked.Increment(ref _zoneReads);
                    return Json(JsonSerializer.Serialize(new { timezone = Zone }));
                }

                if (!path.EndsWith("/events", StringComparison.Ordinal)) return Json("[]");
                Interlocked.Increment(ref _eventReads);
                return Json(JsonSerializer.Serialize(_events.Values.OrderBy(e => e.Id)));
            }

            Assert.Equal(HttpMethod.Put, request.Method);
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            lock (Writes) Writes.Add((path, body));
            if (Refuse is { } status) return new HttpResponseMessage(status);

            var id = long.Parse(EventId().Match(path).Groups[1].ValueSpan, CultureInfo.InvariantCulture);
            using var sent = JsonDocument.Parse(body);
            _events[id] = _events[id] with
            {
                Name = sent.RootElement.GetProperty("name").GetString(),
                Description = sent.RootElement.GetProperty("description").GetString(),
            };
            return Json("{}");
        }

        private static HttpResponseMessage Json(string body) =>
            new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    }

    [GeneratedRegex(@"/events/([0-9]+)$")]
    private static partial Regex EventId();
}
