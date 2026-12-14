using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using aberaTech.Server.Playbook;
using aberaTech.Server.Tests.Admin;
using aberaTech.Server.Tests.Security;
using aberaTech.Server.Tests.Support;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace aberaTech.Server.Tests.Playbook;

/// <summary>
/// The Evoke plan API from three chairs, against the sample plan in
/// <see cref="FakeNotion"/>, in production's shape: 749 workouts and 99
/// notes, paged 100 at a time as Notion pages them.
/// A visitor is told to sign in, a stranger is refused, and the owner reads
/// the plan's page, workouts and notes by column and downloads its files.
/// No file is served from outside the plan page and its notes database.
/// </summary>
public sealed class TrainingPlanRouteTests : IDisposable
{
    private const string Token = "notion-token-for-tests";

    private readonly FakeNotion _notion = FakeNotion.Sample();
    private readonly TestApp _app;

    public TrainingPlanRouteTests() => _app = App(Settings(), _notion);

    private static Dictionary<string, string?> Settings(string? token = Token, string? plan = FakeNotion.SamplePlan)
    {
        var settings = ProbeSurfaceLimitsTests.Configured(DatabaseMigrationsTests.Unreachable);
        settings["Notion:Token"] = token;
        settings["Notion:PlaybookPageId"] = FakeNotion.SampleRoot;
        settings["Notion:TrainingPlanPageId"] = plan;
        return settings;
    }

    private static TestApp App(Dictionary<string, string?> settings, FakeNotion notion) =>
        new(settings, services =>
        {
            services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
            services.AddHttpClient(NotionClient.ApiClient).ConfigurePrimaryHttpMessageHandler(() => notion);
            services.AddHttpClient(NotionClient.FilesClient).ConfigurePrimaryHttpMessageHandler(() => notion);
        }, "Production");

    private HttpClient Owner() => _app.CreateClient().SignedInAs(_app.Factory.Services, AdminRouteTests.Owner);

    private async Task<JsonElement> PlanAsync(HttpClient owner)
    {
        var body = await owner.GetFromJsonAsync<JsonElement>("/api/training-plan");
        Assert.True(body.GetProperty("configured").GetBoolean());
        return body.GetProperty("plan");
    }

    public static IEnumerable<object[]> Routes =>
    [
        ["GET", "/api/training-plan"],
        ["GET", $"/api/training-plan/files/{FakeNotion.SamplePlan}"],
        ["GET", $"/api/training-plan/files/{FakeNotion.SamplePlan}:0"],
        ["GET", $"/api/training-plan/pages/{FakeNotion.SamplePlanGuide}"]
    ];

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task A_visitor_with_no_session_is_told_to_sign_in(string method, string path)
    {
        using var visitor = _app.CreateClient();

        using var response = await AdminRouteTests.Send(visitor, method, path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(_notion.Requests);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task A_google_account_that_is_not_the_owner_is_refused(string method, string path)
    {
        using var stranger = _app.CreateClient().SignedInAs(_app.Factory.Services, AdminRouteTests.Stranger);

        using var response = await AdminRouteTests.Send(stranger, method, path);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_notion.Requests);
    }

    [Fact]
    public async Task The_owner_reads_the_page_its_files_and_every_row_by_column()
    {
        using var owner = Owner();

        var plan = await PlanAsync(owner);

        Assert.Equal(FakeNotion.SamplePlan, plan.GetProperty("id").GetString());
        Assert.Equal(FakeNotion.SamplePlanTitle, plan.GetProperty("title").GetString());
        var sections = plan.GetProperty("sections").EnumerateArray().ToList();
        Assert.Equal(6, sections.Count);
        Assert.Equal("About the plan", sections[0].GetProperty("heading").GetString());
        Assert.Equal(4, sections[0].GetProperty("paragraphs").GetArrayLength());
        // The bullets that mention the linked pages read as text, the mention's title first.
        Assert.StartsWith(FakeNotion.SamplePlanGuideTitle, sections[1].GetProperty("paragraphs")[0].GetString());
        // A file inside a toggle is named by the toggle, so two files with one name stay apart.
        var files = plan.GetProperty("files").EnumerateArray().Select(f => f.GetProperty("name").GetString()).ToList();
        Assert.Equal(10, files.Count);
        Assert.Equal("Block 1 introduction", files[3]);
        Assert.Equal("Block 3 introduction", files[5]);
        Assert.Equal(FakeNotion.SamplePlanArchive, files[^1]);

        // 749 workouts across eight pages of results, in date and day order.
        var workouts = plan.GetProperty("workouts").EnumerateArray().ToList();
        Assert.Equal(749, workouts.Count);
        Assert.Equal(["Dynamic warmup", "Aerobic base run"], workouts.Take(2).Select(w => w.GetProperty("title").GetString()));
        var run = workouts[1];
        Assert.Equal("2026-11-02", run.GetProperty("place").GetProperty("date").GetString());
        Assert.Equal(1, run.GetProperty("place").GetProperty("week").GetInt32());
        Assert.Equal(1, run.GetProperty("place").GetProperty("planDay").GetInt32());
        Assert.Equal("Mon", run.GetProperty("place").GetProperty("weekday").GetString());
        // Week 1 sits outside any block, as production's does.
        Assert.False(run.GetProperty("place").TryGetProperty("block", out _));
        Assert.False(run.GetProperty("place").TryGetProperty("weekLabel", out _));
        Assert.Equal("Run", run.GetProperty("sport").GetString());
        Assert.Equal(45, run.GetProperty("minutes").GetDouble());
        Assert.Equal(33, run.GetProperty("tss").GetDouble());
        Assert.Contains("https://example.com/maf", run.GetProperty("description").GetString());
        Assert.Equal("Nose breathe the whole run.", run.GetProperty("comments").GetString());
        Assert.False(run.GetProperty("changed").GetBoolean());
        Assert.StartsWith("https://www.notion.so/", run.GetProperty("url").GetString());

        var test = workouts.Single(w => w.GetProperty("title").GetString() == "Heart rate drift test");
        Assert.Equal("Block 1", test.GetProperty("place").GetProperty("block").GetString());
        Assert.Equal("Block 1 Week 2 Notes", test.GetProperty("place").GetProperty("weekLabel").GetString());
        Assert.Equal("Warm up: 15:00 at 1-3 RPE\nActive: 1:00:00 at 3-4 RPE", test.GetProperty("structure").GetString());
        // A column a row leaves empty is absent, never zero.
        var rest = workouts.First(w => w.GetProperty("sport").GetString() == "Day Off");
        Assert.False(rest.TryGetProperty("minutes", out _));
        Assert.Equal("2027-08-15", workouts[^1].GetProperty("place").GetProperty("date").GetString());

        var notes = plan.GetProperty("notes").EnumerateArray().ToList();
        Assert.Equal(99, notes.Count);
        Assert.Equal(FakeNotion.SampleNote, notes[0].GetProperty("title").GetString());
        var file = notes[0].GetProperty("files").EnumerateArray().Single();
        Assert.Equal(FakeNotion.SampleNoteFile, file.GetProperty("name").GetString());
        Assert.Equal($"{notes[0].GetProperty("id").GetString()}:0", file.GetProperty("id").GetString());
        // A note with no Block column set reads without one.
        Assert.False(notes[0].GetProperty("place").TryGetProperty("block", out _));
        Assert.Equal(11, notes.Sum(n => n.TryGetProperty("files", out var attached) ? attached.GetArrayLength() : 0));
    }

    [Fact]
    public async Task The_plan_is_read_from_its_columns_without_opening_a_single_row()
    {
        using var owner = Owner();

        var plan = await PlanAsync(owner);

        var rows = plan.GetProperty("workouts").EnumerateArray().Concat(plan.GetProperty("notes").EnumerateArray())
            .Select(row => row.GetProperty("id").GetString()!).ToList();
        var requests = _notion.Requests.Select(seen => seen.Request).ToList();
        Assert.DoesNotContain(requests, request => rows.Any(row => request.Contains(row, StringComparison.Ordinal)));
        // The page, its blocks (one list of 39), each of the nine toggles'
        // blocks, two databases, and the queries (eight pages of workouts,
        // one of notes).
        Assert.Equal(1 + 1 + 9 + 2 + 8 + 1, requests.Count);

        // A second read within the cache window asks Notion nothing.
        await PlanAsync(owner);
        Assert.Equal(requests.Count, _notion.Requests.Count);
    }

    [Fact]
    public async Task The_plan_file_and_a_note_attachment_download_with_their_names()
    {
        using var owner = Owner();
        var plan = await PlanAsync(owner);
        var files = plan.GetProperty("files");
        var planFile = files[files.GetArrayLength() - 1].GetProperty("id").GetString();
        var noteFile = plan.GetProperty("notes")[0].GetProperty("files")[0].GetProperty("id").GetString();

        using (var archive = await owner.GetAsync($"/api/training-plan/files/{planFile}"))
        {
            Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
            Assert.Equal("application/zip", archive.Content.Headers.ContentType?.MediaType);
            Assert.Equal(FakeNotion.SamplePlanArchive, archive.Content.Headers.ContentDisposition?.FileName);
            Assert.Equal(1_088_969, (await archive.Content.ReadAsByteArrayAsync()).Length);
        }

        using (var attachment = await owner.GetAsync($"/api/training-plan/files/{Uri.EscapeDataString(noteFile!)}"))
        {
            Assert.Equal(HttpStatusCode.OK, attachment.StatusCode);
            Assert.Equal("application/pdf", attachment.Content.Headers.ContentType?.MediaType);
            Assert.Equal("attachment", attachment.Content.Headers.ContentDisposition?.DispositionType);
            Assert.Equal(FakeNotion.SampleNoteFile, attachment.Content.Headers.ContentDisposition?.FileName);
            Assert.StartsWith("%PDF-1.4", await attachment.Content.ReadAsStringAsync());
        }

        // Block 1's and Block 3's toggles hold two files of one name and download apart.
        using var block1 = await owner.GetAsync($"/api/training-plan/files/{files[3].GetProperty("id").GetString()}");
        using var block3 = await owner.GetAsync($"/api/training-plan/files/{files[5].GetProperty("id").GetString()}");
        Assert.Equal(block1.Content.Headers.ContentDisposition?.FileName, block3.Content.Headers.ContentDisposition?.FileName);
        Assert.NotEqual(await block1.Content.ReadAsByteArrayAsync(), await block3.Content.ReadAsByteArrayAsync());
        // A PDF block with no name takes the name its address holds.
        using var unnamed = await owner.GetAsync($"/api/training-plan/files/{files[7].GetProperty("id").GetString()}");
        Assert.Equal(HttpStatusCode.OK, unnamed.StatusCode);
        Assert.EndsWith(".pdf", unnamed.Content.Headers.ContentDisposition?.FileName);

        // Each address was asked fresh, and the signed address never got the token.
        var noteRow = noteFile!.Split(':')[0];
        Assert.Contains(_notion.Requests, seen => seen.Request == $"GET /v1/blocks/{planFile}");
        Assert.Contains(_notion.Requests, seen => seen.Request == $"GET /v1/pages/{noteRow}");
        Assert.All(_notion.Requests.Where(seen => seen.Request.StartsWith("GET /secure/", StringComparison.Ordinal)),
            seen => Assert.Null(seen.Authorization));
    }

    [Fact]
    public async Task A_file_outside_the_plan_is_not_found_and_never_fetched()
    {
        using var owner = Owner();
        var plan = await PlanAsync(owner);
        var workout = plan.GetProperty("workouts")[0].GetProperty("id").GetString();
        // A file block on another page the token reaches.
        var elsewhere = _notion.Page("Somewhere else");
        var outsideBlock = _notion.File(elsewhere, "file", "other.txt", "text/plain", "not yours"u8.ToArray());
        // A row of another database, with a file in a column named Attachments.
        var (database, source) = _notion.Database(elsewhere, TrainingPlanReader.NotesTitle);
        var outsideRow = _notion.Row(database, source, "Not the plan's", new JsonObject
        {
            ["Attachments"] = FakeNotion.Column.Files(_notion.FileEntry("other.pdf", "application/pdf", "%PDF"u8.ToArray()))
        });
        var paragraph = _notion.Text(FakeNotion.SamplePlan, "paragraph", FakeNotion.Run("Just text"));
        // A file in a toggle on another page.
        var otherToggle = _notion.Block(elsewhere, "heading_4", new JsonObject { ["rich_text"] = new JsonArray(FakeNotion.Run("Elsewhere")), ["is_toggleable"] = true });
        var toggledOutside = _notion.File(otherToggle, "pdf", "toggled.pdf", "application/pdf", "%PDF"u8.ToArray());
        var note = plan.GetProperty("notes")[0].GetProperty("id").GetString();

        foreach (var id in new[] { outsideBlock, toggledOutside, $"{outsideRow}:0", $"{workout}:0", $"{note}:1", $"{note}:-1", paragraph, "not-an-id", $"{note}:0:0" })
        {
            using var response = await owner.GetAsync($"/api/training-plan/files/{Uri.EscapeDataString(id)}");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        Assert.DoesNotContain(_notion.Requests, seen => seen.Request.StartsWith("GET /secure/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_plan_lists_the_pages_it_mentions_and_its_subpages_and_opens_each()
    {
        using var owner = Owner();

        var plan = await PlanAsync(owner);

        var pages = plan.GetProperty("pages").EnumerateArray().ToList();
        // The subpage is mentioned too, and listed once.
        Assert.Equal([FakeNotion.SamplePlanGuideTitle, FakeNotion.SamplePlanAnalysis], pages.Select(p => p.GetProperty("title").GetString()));
        Assert.Equal(FakeNotion.SamplePlanGuide, pages[0].GetProperty("id").GetString());

        var guide = await owner.GetFromJsonAsync<JsonElement>($"/api/training-plan/pages/{FakeNotion.SamplePlanGuide.Replace("-", "")}");
        Assert.Equal(FakeNotion.SamplePlanGuideTitle, guide.GetProperty("title").GetString());
        var kinds = guide.GetProperty("blocks").EnumerateArray().Select(b => b.GetProperty("type").GetString()).ToList();
        Assert.Equal(2, kinds.Count(kind => kind == "callout"));
        Assert.Equal(2, kinds.Count(kind => kind == "table"));

        var analysis = await owner.GetFromJsonAsync<JsonElement>($"/api/training-plan/pages/{pages[1].GetProperty("id").GetString()}");
        Assert.Equal(FakeNotion.SamplePlanAnalysis, analysis.GetProperty("title").GetString());
        Assert.Equal("Progression", analysis.GetProperty("blocks")[0].GetProperty("text")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task A_page_the_plan_does_not_link_is_not_found_and_never_read()
    {
        using var owner = Owner();
        var elsewhere = _notion.Page("Somewhere else");
        _notion.Text(elsewhere, "paragraph", FakeNotion.Run("Not the plan's."));

        foreach (var id in new[] { elsewhere, FakeNotion.SampleRoot, FakeNotion.SamplePlan, "not-an-id" })
        {
            using var response = await owner.GetAsync($"/api/training-plan/pages/{id}");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        Assert.DoesNotContain(_notion.Requests, seen => seen.Request.Contains($"/v1/blocks/{elsewhere}/children", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_external_link_in_attachments_is_never_fetched()
    {
        using var owner = Owner();
        var plan = await PlanAsync(owner);
        var note = plan.GetProperty("notes")[1].GetProperty("id").GetString()!;
        _notion.SetProperty(note, "Attachments", new JsonObject
        {
            ["type"] = "files",
            ["files"] = new JsonArray(new JsonObject
            {
                ["name"] = "link.pdf",
                ["type"] = "external",
                ["external"] = new JsonObject { ["url"] = "https://attacker.example/link.pdf" }
            })
        });

        using var response = await owner.GetAsync($"/api/training-plan/files/{note}:0");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain(_notion.Requests, seen => seen.Request.Contains("attacker", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, FakeNotion.SamplePlan)]
    [InlineData(Token, null)]
    [InlineData(Token, "not-a-page-id")]
    public async Task Without_a_token_and_a_plan_page_every_route_says_not_connected(string? token, string? plan)
    {
        var notion = new FakeNotion();
        using var app = App(Settings(token, plan), notion);
        using var owner = app.CreateClient().SignedInAs(app.Factory.Services, AdminRouteTests.Owner);

        foreach (var path in new[] { "/api/training-plan", $"/api/training-plan/files/{FakeNotion.SamplePlan}" })
        {
            var body = await owner.GetFromJsonAsync<JsonElement>(path);
            Assert.False(body.GetProperty("configured").GetBoolean());
            Assert.Contains("Notion__TrainingPlanPageId", body.GetProperty("message").GetString());
        }

        Assert.Empty(notion.Requests);
    }

    [Fact]
    public async Task Notion_refusing_is_a_502_naming_only_the_status()
    {
        var notion = new FakeNotion();
        using var app = App(Settings(plan: "0000dead-0000-0000-0000-000000000000"), notion);
        using var owner = app.CreateClient().SignedInAs(app.Factory.Services, AdminRouteTests.Owner);

        using var response = await owner.GetAsync("/api/training-plan");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("Notion answered 404", await response.Content.ReadAsStringAsync());
    }

    public static IEnumerable<object[]> Seeds => Enumerable.Range(1, 40).Select(seed => new object[] { seed });

    private static readonly string[] Columns = ["Name", "Date", "Week", "Plan day", "Weekday", "Block", "Week label", "Sport",
        "Order on day", "Duration (min)", "Distance (km)", "TSS", "IF", "Description", "Pre-activity comments", "Structure",
        "Changed", "Attachments"];

    private static readonly string[] Keys = ["type", "title", "rich_text", "number", "select", "date", "start", "name",
        "checkbox", "files", "file", "external", "url", "plain_text", "text", "content"];

    /// <summary>
    /// Notion's answer is input, and the owner can retype any column. Rows
    /// whose every column holds a value of any shape read as 200, and every
    /// file id they yield answers 200, 404 or 502, never a 500.
    /// </summary>
    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task Rows_with_malformed_columns_never_answer_500(int seed)
    {
        var random = new Random(seed);
        var notion = FakeNotion.Sample();
        using var first = Owner();
        var plan = await PlanAsync(first);
        var rows = plan.GetProperty("workouts").EnumerateArray().Concat(plan.GetProperty("notes").EnumerateArray())
            .Select(row => row.GetProperty("id").GetString()!).ToList();
        foreach (var row in rows)
        {
            foreach (var column in Columns)
            {
                if (random.Next(2) == 0) notion.SetProperty(row, column, (JsonObject)RandomValue(random, 0, forceObject: true)!);
            }
        }

        using var app = App(Settings(), notion);
        using var owner = app.CreateClient().SignedInAs(app.Factory.Services, AdminRouteTests.Owner);

        using var read = await owner.GetAsync("/api/training-plan");
        Assert.True(read.StatusCode == HttpStatusCode.OK, $"seed {seed}: {(int)read.StatusCode}");
        // Thirty rows a seed: 848 rows each time would ask 1,700 files.
        foreach (var id in rows.OrderBy(_ => random.Next()).Take(30).SelectMany(row => new[] { $"{row}:0", $"{row}:1" }))
        {
            using var response = await owner.GetAsync($"/api/training-plan/files/{id}");
            Assert.True(
                response.StatusCode is HttpStatusCode.OK or HttpStatusCode.NotFound or HttpStatusCode.BadGateway,
                $"seed {seed}: {(int)response.StatusCode} for {id}");
        }
    }

    private static JsonNode? RandomValue(Random random, int depth, bool forceObject = false)
    {
        if (!forceObject && (depth > 2 || random.Next(4) == 0))
        {
            return random.Next(6) switch
            {
                0 => null,
                1 => JsonValue.Create(random.Next(2) == 0),
                2 => JsonValue.Create(random.NextDouble() * 1e9 - 5e8),
                3 => JsonValue.Create("https://" + FakeNotion.FileHost + "/x?" + random.Next()),
                4 => JsonValue.Create("2026-11-0" + random.Next(10)),
                _ => JsonValue.Create(new string('x', random.Next(0, 40)))
            };
        }

        if (!forceObject && random.Next(3) == 0)
        {
            var array = new JsonArray();
            for (var i = random.Next(0, 4); i > 0; i--) array.Add(RandomValue(random, depth + 1));
            return array;
        }

        var obj = new JsonObject();
        for (var i = random.Next(0, 6); i > 0; i--) obj[Keys[random.Next(Keys.Length)]] = RandomValue(random, depth + 1);
        return obj;
    }

    public void Dispose() => _app.Dispose();
}
