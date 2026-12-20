using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using aberaTech.Scheduling.Alerts;
using aberaTech.Scheduling.Asks;
using aberaTech.Server.Asks;
using aberaTech.Server.Tests.Admin;
using aberaTech.Server.Tests.Alerts;
using aberaTech.Server.Tests.Support;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Asks;

/// <summary>
/// The Needs Neb queue from both chairs. A session posts an ask with the
/// token and the owner's phone gets one alert. The same ask posted again
/// raises no second alert. The owner reads only open asks: cleared and
/// expired ones never show. Without the token, nothing.
/// </summary>
public sealed class AskRouteTests : IDisposable
{
    private const string Token = "needs-neb-token-for-tests";
    private const string BoxToken = "box-token-for-tests";
    private static readonly Instant Four = Instant.FromUtc(2026, 12, 19, 21, 0);
    private const string Receipt = "rcpt0123456789abcdefghijklmnop";

    private readonly FakeClock _clock = new(Four);
    private readonly InMemoryNebAskStore _store = new();
    private readonly RecordingHandler _pushover = new(() => RecordingHandler.Text(
        HttpStatusCode.OK, "{\"status\":1,\"request\":\"r\",\"receipt\":\"" + Receipt + "\"}", "application/json"));
    private readonly TestApp _app;

    public AskRouteTests()
    {
        var settings = AlertsRouteTests.Settings();
        settings["Asks:Token"] = Token;
        settings["DevBox:HeartbeatToken"] = BoxToken;
        _app = new TestApp(settings, services =>
        {
            services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
            services.RemoveAll<IHostedService>();
            services.AddSingleton<IClock>(_clock);
            services.AddSingleton<INebAskStore>(_store);
            services.AddSingleton(new AlertsOptions
            {
                CalendarIcsUrl = AlertsRouteTests.FeedUrl,
                PushoverAppToken = AlertsRouteTests.AppToken,
                PushoverUserKey = AlertsRouteTests.UserKey,
                PushoverRetrySeconds = 0
            });
            services.AddHttpClient<PushoverClient>().ConfigurePrimaryHttpMessageHandler(() => _pushover);
        });
    }

    public void Dispose() => _app.Dispose();

    private HttpClient Session(string? token = Token)
    {
        var client = _app.CreateClient();
        if (token is not null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static object Ask(string action = "Approve full-screen control on the MacBook", string? link = null, int? minutes = null,
        string sessionId = "local_1") => new
    {
        session = "iPhone test: body composition trend row",
        sessionId,
        machine = "MacBook",
        action,
        link,
        minutes
    };

    private IReadOnlyList<RecordingHandler.Seen> Messages =>
        [.. _pushover.Requests.Where(seen => seen.Url.AbsoluteUri == PushoverClient.Endpoint)];

    [Fact]
    public async Task A_new_ask_alerts_the_phone_once_at_a_priority_his_focus_obeys()
    {
        using var session = Session();

        using var first = await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask(minutes: 20));
        using var again = await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask(minutes: 20));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var a = await first.Content.ReadFromJsonAsync<JsonElement>();
        var b = await again.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(a.GetProperty("id").GetGuid(), b.GetProperty("id").GetGuid());
        Assert.True(a.GetProperty("alerted").GetBoolean());
        Assert.False(b.GetProperty("created").GetBoolean());

        var message = Assert.Single(Messages);
        Assert.Equal("Approve full-screen control on the MacBook", message.Form["title"]);
        Assert.Equal("MacBook · iPhone test: body composition trend row", message.Form["message"]);
        Assert.Equal("0", message.Form["priority"]);
        Assert.False(message.Form.ContainsKey("retry"));
        Assert.False(message.Form.ContainsKey("expire"));
        Assert.Equal("1200", message.Form["ttl"]);
        Assert.Equal(AskNotifier.Page, message.Form["url"]);
    }

    private IReadOnlyList<RecordingHandler.Seen> Cancels =>
        [.. _pushover.Requests.Where(seen => seen.Url.AbsoluteUri == PushoverClient.CancelEndpoint(Receipt))];

    [Fact]
    public async Task A_session_clearing_its_ask_needs_no_cancel_since_nothing_repeats()
    {
        using var session = Session();
        var posted = await (await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask())).Content.ReadFromJsonAsync<JsonElement>();

        using var clear = await session.DeleteAsync($"{AskEndpoints.SessionPath}/{posted.GetProperty("id").GetGuid()}");
        using var again = await session.DeleteAsync($"{AskEndpoints.SessionPath}/{posted.GetProperty("id").GetGuid()}");

        Assert.Equal(HttpStatusCode.NoContent, clear.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        Assert.Empty(Cancels);
    }

    [Fact]
    public async Task The_owner_marking_an_ask_done_needs_no_cancel()
    {
        using var session = Session();
        using var owner = _app.CreateClient().SignedInAs(_app.Factory.Services, AdminRouteTests.Owner);
        var posted = await (await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask())).Content.ReadFromJsonAsync<JsonElement>();

        using var done = await owner.DeleteAsync($"/api/asks/{posted.GetProperty("id").GetGuid()}");

        Assert.Equal(HttpStatusCode.NoContent, done.StatusCode);
        Assert.Empty(Cancels);
    }

    [Fact]
    public async Task The_owner_answering_in_the_session_clears_its_asks()
    {
        using var session = Session();
        await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask("One"));
        await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask("Two"));

        using var clear = await session.DeleteAsync($"{AskEndpoints.SessionPath}?sessionId=local_1");

        Assert.Equal(2, (await clear.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("cleared").GetInt32());
        Assert.Empty(Cancels);
    }

    [Fact]
    public async Task A_different_action_from_the_same_session_is_a_second_ask()
    {
        using var session = Session();

        await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask("Approve full-screen control on the MacBook"));
        await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask("Unlock your iPhone and lock it again"));

        Assert.Equal(2, Messages.Count);
        Assert.Equal(2, (await _store.OpenAsync(Four, CancellationToken.None)).Count);
    }

    [Fact]
    public async Task The_owner_sees_only_open_asks()
    {
        using var session = Session();
        using var owner = _app.CreateClient().SignedInAs(_app.Factory.Services, AdminRouteTests.Owner);

        var cleared = await (await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask("Cleared by the session", sessionId: "s1")))
            .Content.ReadFromJsonAsync<JsonElement>();
        await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask("Expires in a minute", minutes: 1, sessionId: "s2"));
        await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask("Still open", minutes: 30, sessionId: "s3"));
        using var clear = await session.DeleteAsync($"{AskEndpoints.SessionPath}/{cleared.GetProperty("id").GetGuid()}");
        Assert.Equal(HttpStatusCode.NoContent, clear.StatusCode);
        _clock.Now = Four + Duration.FromMinutes(2);

        var open = await owner.GetFromJsonAsync<JsonElement>("/api/asks");

        var ask = Assert.Single(open.GetProperty("asks").EnumerateArray());
        Assert.Equal("Still open", ask.GetProperty("action").GetString());
        Assert.Equal("MacBook", ask.GetProperty("machine").GetString());
        Assert.Equal(Four.ToDateTimeOffset(), ask.GetProperty("createdAt").GetDateTimeOffset());
        Assert.Equal((Four + Duration.FromMinutes(30)).ToDateTimeOffset(), ask.GetProperty("expiresAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task The_owner_marks_an_ask_done()
    {
        using var session = Session();
        using var owner = _app.CreateClient().SignedInAs(_app.Factory.Services, AdminRouteTests.Owner);
        var posted = await (await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask())).Content.ReadFromJsonAsync<JsonElement>();
        var id = posted.GetProperty("id").GetGuid();

        using var done = await owner.DeleteAsync($"/api/asks/{id}");
        using var twice = await owner.DeleteAsync($"/api/asks/{id}");

        Assert.Equal(HttpStatusCode.NoContent, done.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, twice.StatusCode);
        Assert.Empty(await _store.OpenAsync(Four, CancellationToken.None));
    }

    [Fact]
    public async Task A_session_clears_all_its_asks_in_one_call()
    {
        using var session = Session();
        await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask("One", sessionId: "mine"));
        await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask("Two", sessionId: "mine"));
        await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask("Other session", sessionId: "theirs"));

        var body = await (await session.DeleteAsync($"{AskEndpoints.SessionPath}?sessionId=mine")).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(2, body.GetProperty("cleared").GetInt32());
        var left = Assert.Single(await _store.OpenAsync(Four, CancellationToken.None));
        Assert.Equal("Other session", left.Action);
    }

    [Fact]
    public async Task The_dev_box_posts_with_its_heartbeat_token()
    {
        using var box = Session(BoxToken);

        using var response = await box.PostAsJsonAsync(AskEndpoints.SessionPath, Ask());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Single(Messages);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task Without_the_token_a_session_route_refuses(string? token)
    {
        using var session = Session(token);

        using var post = await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask());
        using var list = await session.GetAsync(AskEndpoints.SessionPath);
        using var clear = await session.DeleteAsync($"{AskEndpoints.SessionPath}?sessionId=local_1");

        Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, clear.StatusCode);
        Assert.Empty(Messages);
    }

    [Fact]
    public async Task The_owner_routes_refuse_a_visitor_and_a_stranger()
    {
        using var visitor = _app.CreateClient();
        using var stranger = _app.CreateClient().SignedInAs(_app.Factory.Services, AdminRouteTests.Stranger);

        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync("/api/asks")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.GetAsync("/api/asks")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await stranger.DeleteAsync($"/api/asks/{Guid.NewGuid()}")).StatusCode);
    }

    [Theory]
    [InlineData("https://evil.example/phish")]
    [InlineData("http://claude.ai/code/session_1")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://user@claude.ai/code")]
    public async Task A_link_off_the_allowed_hosts_is_refused(string link)
    {
        using var session = Session();

        using var response = await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask(link: link));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(Messages);
    }

    [Theory]
    [InlineData("https://claude.ai/code/session_01LpEkvDJFnmUQ7PA8b8TyZa")]
    [InlineData("claude://claude.ai/epitaxy/local_f764e7ec-c993-463d-8fe2-d85e7a26927f")]
    [InlineData("https://github.com/neb-abera/aberaTech/pull/600")]
    public async Task A_session_link_is_kept(string link)
    {
        using var session = Session();

        using var response = await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask(link: link));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(link, Assert.Single(await _store.OpenAsync(Four, CancellationToken.None)).Link);
    }

    [Theory]
    [InlineData("", 30)]
    [InlineData("Approve", 0)]
    [InlineData("Approve", 181)]
    public async Task An_ask_with_no_action_or_a_life_out_of_range_is_refused(string action, int minutes)
    {
        using var session = Session();

        using var response = await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask(action, minutes: minutes));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<Guid> PostAsk(HttpClient session, int minutes = 20) =>
        (await (await session.PostAsJsonAsync(AskEndpoints.SessionPath, Ask(minutes: minutes))).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetGuid();

    private async Task<JsonElement> OwnerList(HttpClient owner) =>
        (await owner.GetFromJsonAsync<JsonElement>("/api/asks")).GetProperty("asks");

    [Fact]
    public async Task Seen_keeps_the_ask_listed_for_a_day_and_sends_nothing_more()
    {
        using var session = Session();
        using var owner = _app.CreateClient().SignedInAs(_app.Factory.Services, AdminRouteTests.Owner);
        var id = await PostAsk(session);

        using var seen = await owner.PostAsync($"/api/asks/{id}/seen", null);
        _clock.Now += Duration.FromHours(5);

        Assert.Equal(HttpStatusCode.NoContent, seen.StatusCode);
        var ask = Assert.Single((await OwnerList(owner)).EnumerateArray());
        Assert.Equal("seen", ask.GetProperty("state").GetString());
        Assert.Single(Messages);
        _clock.Now += Duration.FromHours(20);
        Assert.Empty((await OwnerList(owner)).EnumerateArray());
    }

    [Fact]
    public async Task Delay_alerts_once_more_at_the_time_he_picked()
    {
        using var session = Session();
        using var owner = _app.CreateClient().SignedInAs(_app.Factory.Services, AdminRouteTests.Owner);
        var worker = _app.Factory.Services.GetRequiredService<AskDelayWorker>();
        var id = await PostAsk(session);
        var until = (Four + Duration.FromHours(2)).ToDateTimeOffset();

        using var delay = await owner.PostAsJsonAsync($"/api/asks/{id}/delay", new { until });
        Assert.Equal(HttpStatusCode.NoContent, delay.StatusCode);
        Assert.Equal("delayed", Assert.Single((await OwnerList(owner)).EnumerateArray()).GetProperty("state").GetString());

        _clock.Now += Duration.FromMinutes(119);
        Assert.Equal(0, await worker.RunOnceAsync(CancellationToken.None));
        _clock.Now += Duration.FromMinutes(1);
        Assert.Equal(1, await worker.RunOnceAsync(CancellationToken.None));
        Assert.Equal(0, await worker.RunOnceAsync(CancellationToken.None));

        Assert.Equal(2, Messages.Count);
        Assert.Equal("Delayed: Approve full-screen control on the MacBook", Messages[1].Form["title"]);
        Assert.Equal("0", Messages[1].Form["priority"]);
        _clock.Now += Duration.FromHours(2);
        Assert.Single((await OwnerList(owner)).EnumerateArray());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(60 * 25)]
    public async Task Delay_must_be_in_the_next_day(int minutes)
    {
        using var session = Session();
        using var owner = _app.CreateClient().SignedInAs(_app.Factory.Services, AdminRouteTests.Owner);
        var id = await PostAsk(session);

        using var delay = await owner.PostAsJsonAsync($"/api/asks/{id}/delay", new { until = (Four + Duration.FromMinutes(minutes)).ToDateTimeOffset() });

        Assert.Equal(HttpStatusCode.BadRequest, delay.StatusCode);
    }

    [Fact]
    public async Task Skip_closes_the_ask_in_one_tap_and_a_reason_added_after_reaches_the_session()
    {
        using var session = Session();
        using var owner = _app.CreateClient().SignedInAs(_app.Factory.Services, AdminRouteTests.Owner);
        var id = await PostAsk(session);

        using var skip = await owner.PostAsJsonAsync($"/api/asks/{id}/skip", new { reason = (string?)null });
        using var again = await owner.PostAsJsonAsync($"/api/asks/{id}/skip", new { reason = (string?)null });
        using var reason = await owner.PostAsJsonAsync($"/api/asks/{id}/skip", new { reason = "Not tonight, use the simulator" });

        Assert.Equal(HttpStatusCode.NoContent, skip.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, reason.StatusCode);
        Assert.Empty((await OwnerList(owner)).EnumerateArray());
        var read = await session.GetFromJsonAsync<JsonElement>(AskEndpoints.SessionPath);
        var closed = Assert.Single(read.GetProperty("closed").EnumerateArray());
        Assert.Equal("skipped", closed.GetProperty("outcome").GetString());
        Assert.Equal("Not tonight, use the simulator", closed.GetProperty("reason").GetString());
        Assert.Equal("local_1", closed.GetProperty("sessionId").GetString());
    }

    [Fact]
    public async Task Skip_reason_is_capped_and_owner_actions_need_his_sign_in()
    {
        using var session = Session();
        using var owner = _app.CreateClient().SignedInAs(_app.Factory.Services, AdminRouteTests.Owner);
        using var stranger = _app.CreateClient();
        var id = await PostAsk(session);

        using var tooLong = await owner.PostAsJsonAsync($"/api/asks/{id}/skip", new { reason = new string('x', NebAsk.MaxSkipReason + 1) });
        using var seen = await stranger.PostAsync($"/api/asks/{id}/seen", null);
        using var bySession = await session.PostAsync($"/api/asks/{id}/seen", null);

        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, seen.StatusCode);
        Assert.NotEqual(HttpStatusCode.NoContent, bySession.StatusCode);
    }

    [Fact]
    public async Task A_looping_session_cannot_flood_the_phone()
    {
        using var session = Session();
        var notifier = _app.Factory.Services.GetRequiredService<AskNotifier>();

        for (var i = 0; i < AskNotifier.MaxPerHour + 5; i++)
        {
            var (ask, _) = await _store.OpenAsync(
                new NewNebAsk("s", $"loop{i}", "dev box", $"Ask {i}", null, Duration.FromMinutes(5)), Four, CancellationToken.None);
            await notifier.SendAsync(ask, CancellationToken.None);
        }

        Assert.Equal(AskNotifier.MaxPerHour, Messages.Count);
    }
}

/// <summary>The store's rules in memory. DatabaseNebAskStoreTests holds Postgres to the same rules.</summary>
internal sealed class InMemoryNebAskStore : INebAskStore
{
    private readonly Lock _lock = new();
    private readonly List<NebAskRecord> _rows = [];

    public Task<IReadOnlyList<NebAsk>> OpenAsync(Instant now, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            IReadOnlyList<NebAsk> open = [.. _rows.Where(row => Open(row, now)).OrderBy(row => row.CreatedAt).Select(Map)];
            return Task.FromResult(open);
        }
    }

    public Task<(NebAsk Ask, bool Created)> OpenAsync(NewNebAsk ask, Instant now, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var same = _rows.FirstOrDefault(row => Open(row, now) && row.Action == ask.Action
                && (ask.SessionId != null ? row.SessionId == ask.SessionId : row.Session == ask.Session));
            if (same is not null) return Task.FromResult((Map(same), false));
            var record = new NebAskRecord
            {
                Id = Guid.NewGuid(), Session = ask.Session, SessionId = ask.SessionId, Machine = ask.Machine,
                Action = ask.Action, Link = ask.Link, CreatedAt = now, ExpiresAt = now + ask.Life
            };
            _rows.Add(record);
            return Task.FromResult((Map(record), true));
        }
    }

    public Task SetReceiptAsync(Guid id, string receipt, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            foreach (var row in _rows.Where(r => r.Id == id)) row.Receipt = receipt;
            return Task.CompletedTask;
        }
    }

    public Task<(bool Cleared, string? Receipt)> ClearAsync(Guid id, string by, Instant now, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var row = _rows.FirstOrDefault(r => r.Id == id && Open(r, now));
            if (row is null) return Task.FromResult<(bool, string?)>((false, null));
            row.ClearedAt = now;
            row.ClearedBy = by;
            return Task.FromResult<(bool, string?)>((true, row.Receipt));
        }
    }

    public Task<IReadOnlyList<string?>> ClearSessionAsync(string sessionId, string by, Instant now, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var rows = _rows.Where(r => r.SessionId == sessionId && Open(r, now)).ToList();
            foreach (var row in rows)
            {
                row.ClearedAt = now;
                row.ClearedBy = by;
            }

            IReadOnlyList<string?> receipts = [.. rows.Select(row => row.Receipt)];
            return Task.FromResult(receipts);
        }
    }

    public Task<bool> SeeAsync(Guid id, Instant now, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var row = _rows.FirstOrDefault(r => r.Id == id && Open(r, now));
            if (row is null) return Task.FromResult(false);
            row.SeenAt = now;
            row.DelayedUntil = null;
            row.DelayAlertedAt = null;
            if (row.ExpiresAt < now + NebAsk.SeenLife) row.ExpiresAt = now + NebAsk.SeenLife;
            return Task.FromResult(true);
        }
    }

    public Task<bool> DelayAsync(Guid id, Instant until, Instant now, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var row = _rows.FirstOrDefault(r => r.Id == id && Open(r, now));
            if (row is null) return Task.FromResult(false);
            row.DelayedUntil = until;
            row.DelayAlertedAt = null;
            row.SeenAt = null;
            if (row.ExpiresAt < until + NebAsk.AfterDelay) row.ExpiresAt = until + NebAsk.AfterDelay;
            return Task.FromResult(true);
        }
    }

    public Task<(bool Cleared, string? Receipt)> SkipAsync(Guid id, string? reason, Instant now, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var row = _rows.FirstOrDefault(r => r.Id == id && Open(r, now));
            if (row is null)
            {
                var skipped = reason is null ? null : _rows.FirstOrDefault(r => r.Id == id && r.ClearedBy == "skipped");
                if (skipped is not null) skipped.SkipReason = reason;
                return Task.FromResult<(bool, string?)>((skipped is not null, null));
            }

            row.ClearedAt = now;
            row.ClearedBy = "skipped";
            row.SkipReason = reason;
            return Task.FromResult<(bool, string?)>((true, row.Receipt));
        }
    }

    public Task<IReadOnlyList<NebAsk>> DueAsync(Instant now, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            IReadOnlyList<NebAsk> due = [.. _rows
                .Where(r => Open(r, now) && r.DelayedUntil is { } at && at <= now && r.DelayAlertedAt is null)
                .OrderBy(r => r.DelayedUntil).Select(Map)];
            return Task.FromResult(due);
        }
    }

    public Task<bool> MarkDelayAlertedAsync(Guid id, Instant now, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var row = _rows.FirstOrDefault(r => r.Id == id && r.DelayAlertedAt is null);
            if (row is null) return Task.FromResult(false);
            row.DelayAlertedAt = now;
            return Task.FromResult(true);
        }
    }

    public Task<IReadOnlyList<ClosedNebAsk>> ClosedByOwnerAsync(Instant since, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            IReadOnlyList<ClosedNebAsk> closed = [.. _rows
                .Where(r => r.ClearedAt is { } at && at >= since && r.ClearedBy is "owner" or "skipped")
                .OrderByDescending(r => r.ClearedAt)
                .Select(r => new ClosedNebAsk(r.Id, r.SessionId, r.Action, r.ClearedBy == "skipped" ? "skipped" : "done", r.SkipReason, r.ClearedAt!.Value))];
            return Task.FromResult(closed);
        }
    }

    private static bool Open(NebAskRecord row, Instant now) => row.ClearedAt is null && row.ExpiresAt > now;

    private static NebAsk Map(NebAskRecord row) =>
        new(row.Id, row.Session, row.SessionId, row.Machine, row.Action, row.Link, row.CreatedAt, row.ExpiresAt, row.SeenAt, row.DelayedUntil);
}
