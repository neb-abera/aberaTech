using System.Net;
using System.Text.Json.Nodes;
using aberaTech.Server.Playbook;
using aberaTech.Server.Tests.Admin;
using aberaTech.Server.Tests.Security;
using aberaTech.Server.Tests.Support;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;
using Xunit;

namespace aberaTech.Server.Tests.Playbook;

/// <summary>
/// Where a playbook download may be fetched from: the hosts Notion signs
/// file addresses on, named exactly, and nowhere a redirect points.
/// </summary>
public sealed class PlaybookFileHostTests
{
    [Theory]
    [InlineData("https://prod-files-secure.s3.us-west-2.amazonaws.com/workspace/id/packing-list.pdf?X-Amz-Signature=x")]
    [InlineData("https://s3.us-west-2.amazonaws.com/secure.notion-static.com/id/packing-list.pdf?X-Amz-Signature=x")]
    [InlineData("https://file.notion.so/f/f/workspace/id/packing-list.pdf?table=block")]
    public void A_host_notion_signs_files_on_is_allowed(string address)
    {
        Assert.True(PlaybookReader.IsFileHost(new Uri(address)));
    }

    [Theory]
    // Anybody can make a bucket or a machine under amazonaws.com.
    [InlineData("https://attacker.s3.amazonaws.com/x")]
    [InlineData("https://attacker.s3.us-west-2.amazonaws.com/x")]
    [InlineData("https://prod-files-secure.s3.us-east-1.amazonaws.com/x")]
    [InlineData("https://ec2-203-0-113-7.us-west-2.compute.amazonaws.com/x")]
    // The shared S3 host serves every bucket by path. Only Notion's is allowed.
    [InlineData("https://s3.us-west-2.amazonaws.com/attacker-bucket/x")]
    [InlineData("https://s3.us-west-2.amazonaws.com/secure.notion-static.com.attacker/x")]
    [InlineData("https://s3.us-west-2.amazonaws.com/secure.notion-static.com/../attacker-bucket/x")]
    // A name that only contains an allowed one.
    [InlineData("https://prod-files-secure.s3.us-west-2.amazonaws.com.attacker.example/x")]
    [InlineData("https://file.notion.so.attacker.example/x")]
    [InlineData("https://prod-files-secure.s3.us-west-2.amazonaws.com@attacker.example/x")]
    // The right host by another door.
    [InlineData("http://prod-files-secure.s3.us-west-2.amazonaws.com/x")]
    [InlineData("https://prod-files-secure.s3.us-west-2.amazonaws.com:8443/x")]
    public void A_look_alike_host_is_refused(string address)
    {
        Assert.False(PlaybookReader.IsFileHost(new Uri(address)));
    }

    [Fact]
    public async Task A_file_block_that_names_a_look_alike_host_is_not_found_and_never_fetched()
    {
        var notion = FakeNotion.Sample();
        var block = notion.Block(FakeNotion.SampleRoot, "file", new JsonObject
        {
            ["caption"] = new JsonArray(),
            ["type"] = "file",
            ["name"] = "metadata.txt",
            ["file"] = new JsonObject
            {
                ["url"] = "https://attacker.s3.us-west-2.amazonaws.com/metadata.txt?X-Amz-Signature=fake",
                ["expiry_time"] = "2099-01-01T00:00:00.000Z"
            }
        });
        var files = new Files(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("stolen") });
        using var app = App(notion, files);
        using var owner = Owner(app);

        using var response = await owner.GetAsync($"/api/playbook/files/{block}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(files.Asked);
    }

    [Fact]
    public async Task A_redirect_from_the_file_host_is_an_error_and_is_not_followed()
    {
        var notion = FakeNotion.Sample();
        var block = notion.File(FakeNotion.SampleRoot, "file", "notes.txt", "text/plain", "notes"u8.ToArray());
        var files = new Files(_ =>
        {
            var redirect = new HttpResponseMessage(HttpStatusCode.Found);
            redirect.Headers.Location = new Uri("https://attacker.example/metadata");
            return redirect;
        });
        using var app = App(notion, files);
        using var owner = Owner(app);

        using var response = await owner.GetAsync($"/api/playbook/files/{block}");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal(FakeNotion.FileHost, Assert.Single(files.Asked).Host);
    }

    [Fact]
    public async Task A_download_that_ended_on_another_host_is_not_served()
    {
        // What a handler that follows redirects hands back: a 200 whose
        // request is the last hop.
        var notion = FakeNotion.Sample();
        var block = notion.File(FakeNotion.SampleRoot, "file", "notes.txt", "text/plain", "notes"u8.ToArray());
        var files = new Files(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://attacker.example/metadata"),
            Content = new StringContent("stolen")
        });
        using var app = App(notion, files);
        using var owner = Owner(app);

        using var response = await owner.GetAsync($"/api/playbook/files/{block}");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.DoesNotContain("stolen", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public void The_download_client_follows_no_redirect()
    {
        // The handler the server registers, with no test handler in its
        // place. A redirect is followed inside the handler, where no
        // allowlist sees the next hop.
        using var app = new TestApp(Settings(), services =>
            services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider()));
        var services = app.Factory.Services;
        var options = services.GetRequiredService<IOptionsMonitor<HttpClientFactoryOptions>>().Get(NotionClient.FilesClient);
        var builder = services.GetRequiredService<HttpMessageHandlerBuilder>();
        builder.Name = NotionClient.FilesClient;
        foreach (var configure in options.HttpMessageHandlerBuilderActions) configure(builder);

        var handler = Assert.IsType<SocketsHttpHandler>(builder.PrimaryHandler);
        Assert.False(handler.AllowAutoRedirect);
    }

    private static Dictionary<string, string?> Settings()
    {
        var settings = ProbeSurfaceLimitsTests.Configured(DatabaseMigrationsTests.Unreachable);
        settings["Notion:Token"] = "notion-token-for-tests";
        settings["Notion:PlaybookPageId"] = FakeNotion.SampleRoot;
        return settings;
    }

    private static TestApp App(FakeNotion notion, Files files) =>
        new(Settings(), services =>
        {
            services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
            services.AddHttpClient(NotionClient.ApiClient).ConfigurePrimaryHttpMessageHandler(() => notion);
            services.AddHttpClient(NotionClient.FilesClient).ConfigurePrimaryHttpMessageHandler(() => files);
        });

    private static HttpClient Owner(TestApp app) => app.CreateClient().SignedInAs(app.Factory.Services, AdminRouteTests.Owner);

    /// <summary>The file hosts, answered by the test. It keeps every address it was asked for.</summary>
    private sealed class Files(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<Uri> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!);
            return Task.FromResult(answer(request));
        }
    }
}
