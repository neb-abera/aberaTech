using System.Net.Http.Json;
using System.Text.Json;
using aberaTech.Server.Playbook;
using Xunit;

namespace aberaTech.Server.Tests.Playbook;

/// <summary>
/// The sample `make up` and `make e2e` read keeps the shape of production's
/// five Notion pages, as measured on 2026-12-14 with the read-only preview
/// key: counts, block kinds, nesting, columns, and file sizes. A fixture
/// smaller than production hid what 41 weeks do to the Evoke plan.
/// </summary>
public sealed class FakeNotionSampleTests
{
    private readonly FakeNotion _notion = FakeNotion.Sample();
    private readonly HttpClient _client;

    public FakeNotionSampleTests() =>
        _client = new HttpClient(_notion) { BaseAddress = new Uri("https://api.notion.com/") }
        .WithHeader("Authorization", "Bearer sample");

    private async Task<List<JsonElement>> ChildrenAsync(string id)
    {
        var all = new List<JsonElement>();
        string? cursor = null;
        do
        {
            var page = await _client.GetFromJsonAsync<JsonElement>($"v1/blocks/{id}/children?page_size=100" + (cursor is null ? "" : $"&start_cursor={cursor}"));
            all.AddRange(page.GetProperty("results").EnumerateArray());
            cursor = page.GetProperty("has_more").GetBoolean() ? page.GetProperty("next_cursor").GetString() : null;
        } while (cursor is not null);

        return all;
    }

    private async Task<List<JsonElement>> RowsAsync(JsonElement databaseBlock)
    {
        var database = await _client.GetFromJsonAsync<JsonElement>($"v1/databases/{databaseBlock.GetProperty("id").GetString()}");
        var source = database.GetProperty("data_sources")[0].GetProperty("id").GetString();
        var all = new List<JsonElement>();
        string? cursor = null;
        do
        {
            using var response = await _client.PostAsJsonAsync($"v1/data_sources/{source}/query", cursor is null ? new { } : (object)new { start_cursor = cursor });
            var page = await response.Content.ReadFromJsonAsync<JsonElement>();
            all.AddRange(page.GetProperty("results").EnumerateArray());
            cursor = page.GetProperty("has_more").GetBoolean() ? page.GetProperty("next_cursor").GetString() : null;
        } while (cursor is not null);

        return all;
    }

    private static Dictionary<string, int> Kinds(IEnumerable<JsonElement> blocks) =>
        blocks.GroupBy(block => block.GetProperty("type").GetString()!).ToDictionary(group => group.Key, group => group.Count());

    private static string Title(JsonElement row, string column = "Name") =>
        string.Concat(row.GetProperty("properties").GetProperty(column).GetProperty("title").EnumerateArray().Select(run => run.GetProperty("plain_text").GetString()));

    private static JsonElement Value(JsonElement row, string column)
    {
        var property = row.GetProperty("properties").GetProperty(column);
        return property.GetProperty(property.GetProperty("type").GetString()!);
    }

    [Fact]
    public async Task The_playbook_has_production_s_sections_files_and_long_subpage()
    {
        var root = await ChildrenAsync(FakeNotion.SampleRoot);

        Assert.Equal(new Dictionary<string, int>
        {
            ["heading_2"] = 6, ["numbered_list_item"] = 14, ["bulleted_list_item"] = 26, ["file"] = 5, ["child_page"] = 1
        }, Kinds(root));
        var subpage = await ChildrenAsync(root.Single(block => block.GetProperty("type").GetString() == "child_page").GetProperty("id").GetString()!);
        Assert.Equal(new Dictionary<string, int>
        {
            ["table_of_contents"] = 1, ["heading_2"] = 4, ["heading_3"] = 13, ["paragraph"] = 3, ["bulleted_list_item"] = 52
        }, Kinds(subpage));
        var nested = 0;
        foreach (var bullet in subpage.Where(block => block.GetProperty("has_children").GetBoolean())) nested += (await ChildrenAsync(bullet.GetProperty("id").GetString()!)).Count;
        Assert.Equal(15, nested);
    }

    [Fact]
    public async Task The_lessons_page_has_production_s_headings_paragraphs_and_lists()
    {
        var page = await ChildrenAsync(FakeNotion.SampleLessons);

        Assert.Equal(new Dictionary<string, int>
        {
            ["heading_1"] = 1, ["heading_2"] = 4, ["paragraph"] = 25, ["numbered_list_item"] = 28, ["bulleted_list_item"] = 31
        }, Kinds(page));
    }

    [Fact]
    public async Task The_marksmanship_plan_has_ten_tables_and_a_log_of_five_sessions_in_eighteen_columns()
    {
        var page = await ChildrenAsync(FakeNotion.SampleMarksmanship);

        Assert.Equal(new Dictionary<string, int>
        {
            ["heading_2"] = 13, ["heading_3"] = 4, ["paragraph"] = 26, ["bulleted_list_item"] = 29, ["numbered_list_item"] = 15,
            ["table"] = 10, ["child_database"] = 1
        }, Kinds(page));
        var rows = await RowsAsync(page.Single(block => block.GetProperty("type").GetString() == "child_database"));
        Assert.Equal(5, rows.Count);
        Assert.All(rows, row => Assert.Equal(18, row.GetProperty("properties").EnumerateObject().Count()));
        Assert.Single(rows, row => Value(row, "Date").ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task The_career_plan_has_three_half_megabyte_slides_and_five_documents()
    {
        var page = await ChildrenAsync(FakeNotion.SampleCareerPlan);

        Assert.Equal(new Dictionary<string, int>
        {
            ["heading_2"] = 7, ["image"] = 3, ["file"] = 5, ["paragraph"] = 7, ["bulleted_list_item"] = 15, ["table"] = 2
        }, Kinds(page));
        var slide = page.First(block => block.GetProperty("type").GetString() == "image").GetProperty("image").GetProperty("file").GetProperty("url").GetString();
        var png = await _client.GetByteArrayAsync(slide);
        Assert.Equal(582_292, png.Length);
        // A 2000 by 1500 image, as production's slides are.
        Assert.Equal(2000, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
        Assert.Equal(1500, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
    }
}

internal static class HttpClientHeaders
{
    public static HttpClient WithHeader(this HttpClient client, string name, string value)
    {
        client.DefaultRequestHeaders.Add(name, value);
        return client;
    }
}
