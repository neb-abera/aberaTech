using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace aberaTech.Server.Tests.Api;

/// <summary>
/// The middleware pipeline, exercised end to end against a fixture wwwroot.
/// </summary>
/// <remarks>
/// This exists because of a real failure the unit tests could not see. With
/// WebApplication's implicit routing at the front of the pipeline, the SPA
/// fallback endpoint matched every extensionless request before the static
/// file middleware ran — which then stands down when an endpoint has already
/// matched — so the rewrite to prerendered pages and the default-files
/// behavior were both dead code, and every page served the empty shell. The
/// pipeline order is only testable as a pipeline, so these boot the real one.
/// </remarks>
public sealed class StaticPipelineTests : IDisposable
{
    private readonly string _webRoot;
    private readonly WebApplicationFactory<Program> _factory;

    public StaticPipelineTests()
    {
        _webRoot = Directory.CreateTempSubdirectory("wwwroot-fixture").FullName;
        Directory.CreateDirectory(Path.Combine(_webRoot, "transition"));
        Directory.CreateDirectory(Path.Combine(_webRoot, "assets"));
        Directory.CreateDirectory(Path.Combine(_webRoot, "links"));
        File.WriteAllText(
            Path.Combine(_webRoot, "index.html"),
            "<html><script>bootstrap()</script>prerendered home</html>");
        File.WriteAllText(Path.Combine(_webRoot, "spa.html"), "<html>empty shell</html>");
        File.WriteAllText(
            Path.Combine(_webRoot, "transition", "index.html"),
            "<html><head><style data-emotion=\"css abc\">.css-abc{color:red}</style></head>prerendered guide</html>");
        File.WriteAllText(
            Path.Combine(_webRoot, "links", "index.html"),
            "<html><script>bootstrap()</script><script>fetchLinks()</script>prerendered links</html>");
        File.WriteAllText(Path.Combine(_webRoot, "assets", "index-abc123.js"), "console.log('app')");
        // What tools/precompress.mjs leaves beside a script. The bytes are
        // labels rather than real Brotli and gzip, so a test can tell the
        // file the server sent from a body it compressed itself.
        File.WriteAllText(Path.Combine(_webRoot, "assets", "index-abc123.js.br"), "the brotli copy");
        File.WriteAllText(Path.Combine(_webRoot, "assets", "index-abc123.js.gz"), "the gzip copy");
        File.WriteAllText(Path.Combine(_webRoot, "assets", "late-def456.js"), string.Concat(Enumerable.Repeat("console.log('late');", 200)));

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseWebRoot(_webRoot);
                // No database: the app is designed to boot without one, and
                // these tests are about the static pipeline alone.
                builder.UseSetting("ConnectionStrings:Scheduling", "");
                builder.UseSetting("ConnectionStrings:Fitness", "");
            });
    }

    public void Dispose()
    {
        _factory.Dispose();
        Directory.Delete(_webRoot, recursive: true);
    }

    [Fact]
    public async Task The_root_serves_the_prerendered_home_page()
    {
        var response = await _factory.CreateClient().GetAsync("/");

        Assert.Contains("prerendered home", await response.Content.ReadAsStringAsync());
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task A_prerendered_route_serves_its_own_page()
    {
        var response = await _factory.CreateClient().GetAsync("/transition");

        Assert.Contains("prerendered guide", await response.Content.ReadAsStringAsync());
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task A_route_that_is_not_prerendered_falls_back_to_the_empty_shell()
    {
        var response = await _factory.CreateClient().GetAsync("/schedule");

        Assert.Contains("empty shell", await response.Content.ReadAsStringAsync());
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task An_unknown_path_is_a_404_when_the_build_says_what_the_pages_are()
    {
        // The manifest the client build writes from site/routes.ts. With it, a
        // path the app cannot render answers 404 — to a reader and to a
        // crawler — instead of 200 and a blank shell.
        File.WriteAllText(
            Path.Combine(_webRoot, "app-routes.json"),
            """["/", "/guides", "/schedule"]""");

        using var factory = _factory.WithWebHostBuilder(builder => builder.UseWebRoot(_webRoot));
        using var client = factory.CreateClient();

        var known = await client.GetAsync("/schedule");
        var gone = await client.GetAsync("/marketing");

        Assert.Equal(HttpStatusCode.OK, known.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);

        // Still the shell, so the app renders its own not-found page rather
        // than the browser's.
        Assert.Contains("empty shell", await gone.Content.ReadAsStringAsync());
        Assert.Equal("no-cache", gone.Headers.CacheControl?.ToString());

        File.Delete(Path.Combine(_webRoot, "app-routes.json"));
    }

    [Fact]
    public async Task Healthz_answers_for_itself_rather_than_through_the_fallback()
    {
        // It never existed: /healthz was answered by the SPA fallback with 200
        // and the HTML shell, so the boot gate that waits on it passed whatever
        // the app was doing.
        var response = await _factory.CreateClient().GetAsync("/healthz");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ok", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_deployment_without_the_manifest_serves_the_shell_as_before()
    {
        // An older build, or a host with a bare webroot: no manifest means
        // "answer as before", never "nothing is a real page".
        var response = await _factory.CreateClient().GetAsync("/anything-at-all");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("empty shell", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_csp_allows_the_inline_script_the_pages_were_baked_with()
    {
        // sha256 of "bootstrap()", the inline script in the fixture's
        // index.html. The startup scan of the shipped HTML is what puts it in
        // the header; a page with a different script would be blocked.
        var response = await _factory.CreateClient().GetAsync("/");

        var csp = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        var scriptSrc = Assert.Single(
            csp.Split("; "),
            directive => directive.StartsWith("script-src "));
        Assert.Contains("'sha256-", scriptSrc);
    }

    [Fact]
    public async Task The_csp_allows_the_style_elements_the_pages_were_baked_with_and_no_others()
    {
        // The guide's style element, found by the startup scan of the
        // guide's own file, and the empty element emotion creates at run
        // time and fills through the CSSOM. Nothing inline beyond those two.
        var response = await _factory.CreateClient().GetAsync("/transition");

        var csp = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        var directives = csp.Split("; ");
        var styleSrc = Assert.Single(directives, directive => directive.StartsWith("style-src "));
        Assert.Contains("'self'", styleSrc);
        Assert.DoesNotContain("'unsafe-inline'", styleSrc);
        Assert.Contains($"'sha256-{Sha256Of(".css-abc{color:red}")}'", styleSrc);
        Assert.Contains($"'sha256-{Sha256Of("")}'", styleSrc);
        Assert.Contains("style-src-attr 'unsafe-inline'", directives);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/transition")]
    [InlineData("/links")]
    [InlineData("/schedule")]
    [InlineData("/spa.html")]
    [InlineData("/definitely-not-a-page")]
    [InlineData("/sms-terms")]
    [InlineData("/sms-privacy")]
    public async Task Each_page_is_sent_the_hashes_of_its_own_inline_blocks_and_no_others(string path)
    {
        // The union of every page's hashes made the home page's header 1,999
        // bytes on 2026-09-28, and pushed its first response past one round
        // trip. Each page needs its own blocks. A missing one is a page that
        // renders unstyled or never runs its bootstrap.
        var response = await _factory.CreateClient().GetAsync(path);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        var csp = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        Assert.Equal(
            CspInlineScripts.HashesIn(html).Order(StringComparer.Ordinal),
            HashesIn(csp, "script-src"));
        Assert.Equal(
            CspInlineStyles.HashesIn(html).Append(CspInlineStyles.EmptyElement).Distinct().Order(StringComparer.Ordinal),
            HashesIn(csp, "style-src"));
    }

    [Fact]
    public async Task A_response_that_is_not_a_page_carries_no_page_hashes()
    {
        var response = await _factory.CreateClient().GetAsync("/assets/index-abc123.js");

        var csp = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        Assert.Empty(HashesIn(csp, "script-src"));
        Assert.Equal([CspInlineStyles.EmptyElement], HashesIn(csp, "style-src"));
    }

    private static IEnumerable<string> HashesIn(string csp, string directive) =>
        Assert.Single(csp.Split("; "), d => d.StartsWith(directive + " "))
            .Split(' ')
            .Where(source => source.StartsWith("'sha256-"))
            .Order(StringComparer.Ordinal);

    private static string Sha256Of(string content) =>
        Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(content)));

    [Fact]
    public async Task The_csp_asks_for_upgrades_over_https_and_not_over_plain_http()
    {
        // upgrade-insecure-requests makes the browser fetch every subresource
        // over https. Right for every visitor, who arrives over https; wrong
        // for the production image on the compose network, where the browser
        // suite runs over plain http and the upgraded bundle URL answers
        // nothing. So it hangs off the scheme, exactly as HSTS does.
        using var plain = _factory.CreateClient();
        using var secure = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });

        var overHttp = Assert.Single((await plain.GetAsync("/")).Headers.GetValues("Content-Security-Policy"));
        var overHttps = Assert.Single((await secure.GetAsync("/")).Headers.GetValues("Content-Security-Policy"));

        Assert.DoesNotContain("upgrade-insecure-requests", overHttp);
        Assert.EndsWith("frame-ancestors 'self'", overHttp);
        Assert.EndsWith("frame-ancestors 'self'; upgrade-insecure-requests", overHttps);
    }

    [Fact]
    public async Task The_csp_allows_the_rum_beacon_cloudflare_injects()
    {
        // Real-user metrics are opted into deliberately: Cloudflare injects
        // its beacon into every HTML response, and without these two hosts
        // the policy blocks it — a console error on every page load, and no
        // data. The beacon loads from static.cloudflareinsights.com and
        // reports to cloudflareinsights.com.
        var response = await _factory.CreateClient().GetAsync("/");

        var csp = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("https://static.cloudflareinsights.com", csp);
        Assert.Contains("connect-src 'self' https://cloudflareinsights.com", csp);
    }

    [Fact]
    public async Task The_csp_allows_the_guide_image_hosts_and_no_tracking_redirect()
    {
        // The transition guide draws five partner images from these hosts,
        // and its head preconnects to the same list (pagePreconnects in
        // site/meta.ts). The DITY calculator banner used to load through a
        // CJ Affiliate redirect on lduhtrp.net. The page links the image on
        // yceml.net directly, so the redirect host is gone from the policy.
        var response = await _factory.CreateClient().GetAsync("/");

        var csp = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        var imgSrc = Assert.Single(
            csp.Split("; "),
            directive => directive.StartsWith("img-src "));
        Assert.Equal(
            "img-src 'self' data: https://www.va.gov https://www.yceml.net "
            + "https://www.hiringourheroes.org https://nvf.org https://assets.recruitmilitary.com",
            imgSrc);
        Assert.DoesNotContain("lduhtrp.net", csp);
    }

    [Fact]
    public async Task A_head_request_for_a_prerendered_route_is_served_without_a_redirect()
    {
        // Link checkers and crawlers probe with HEAD; a 301 hop to the
        // trailing-slash form is what the default-files middleware does when
        // the rewrite skips the request.
        using var request = new HttpRequestMessage(HttpMethod.Head, "/transition");
        var response = await _factory.CreateClient().SendAsync(request);

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Responses_leave_the_origin_compressed()
    {
        // Cloudflare compresses edge-to-browser regardless; this pins the
        // origin-to-edge leg, which used to ship uncompressed on cache MISS.
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.AcceptEncoding.ParseAdd("gzip");

        var response = await client.SendAsync(request);

        Assert.Contains("gzip", response.Content.Headers.ContentEncoding);
    }

    [Theory]
    [InlineData("br", "br", "the brotli copy")]
    [InlineData("gzip", "gzip", "the gzip copy")]
    [InlineData("gzip, deflate, br, zstd", "br", "the brotli copy")]
    [InlineData("br, gzip", "br", "the brotli copy")]
    [InlineData("br;q=0, gzip", "gzip", "the gzip copy")]
    [InlineData("gzip;q=1.0, br;q=0.5", "gzip", "the gzip copy")]
    public async Task A_hashed_asset_is_sent_from_its_precompressed_copy(
        string acceptEncoding, string encoding, string body)
    {
        // On 2026-12-02 the origin compressed every script as it sent it, at
        // the fastest level, and Cloudflare passed that Brotli through: the
        // entry script reached a browser as 114,980 bytes where gzip was
        // 91,366. The build now leaves a .br and a .gz beside each script,
        // and the server sends the file.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/assets/index-abc123.js");
        request.Headers.TryAddWithoutValidation("Accept-Encoding", acceptEncoding);

        var response = await _factory.CreateClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(body, await response.Content.ReadAsStringAsync());
        Assert.Equal([encoding], response.Content.Headers.ContentEncoding);
        Assert.Equal(body.Length, response.Content.Headers.ContentLength);
        Assert.Equal("text/javascript", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("public, max-age=31536000, immutable", response.Headers.CacheControl?.ToString());
        Assert.Equal(["Accept-Encoding"], response.Headers.Vary);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("identity")]
    [InlineData("br;q=0")]
    public async Task A_client_that_takes_no_encoding_gets_the_script_itself(string? acceptEncoding)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/assets/index-abc123.js");
        if (acceptEncoding is not null) request.Headers.TryAddWithoutValidation("Accept-Encoding", acceptEncoding);

        var response = await _factory.CreateClient().SendAsync(request);

        Assert.Equal("console.log('app')", await response.Content.ReadAsStringAsync());
        Assert.Empty(response.Content.Headers.ContentEncoding);
        // A cache between here and a browser still has to keep this answer
        // apart from the compressed ones.
        Assert.Equal(["Accept-Encoding"], response.Headers.Vary);
        Assert.Equal("public, max-age=31536000, immutable", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task An_encoding_with_no_copy_is_compressed_as_it_is_sent()
    {
        // Zstandard has no copy: Cloudflare asks for Brotli or gzip, and a
        // browser that takes Zstandard takes Brotli too.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/assets/index-abc123.js");
        request.Headers.TryAddWithoutValidation("Accept-Encoding", "zstd");

        var response = await _factory.CreateClient().SendAsync(request);

        Assert.Equal(["zstd"], response.Content.Headers.ContentEncoding);
        Assert.NotEqual("the brotli copy", await response.Content.ReadAsStringAsync());
        Assert.Equal(["Accept-Encoding"], response.Headers.Vary);
    }

    [Fact]
    public async Task A_script_with_no_copy_is_still_sent_compressed()
    {
        // A file that reached wwwroot some other way than the client build.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/assets/late-def456.js");
        request.Headers.TryAddWithoutValidation("Accept-Encoding", "gzip, deflate, br, zstd");

        var response = await _factory.CreateClient().SendAsync(request);
        var sent = await response.Content.ReadAsByteArrayAsync();

        Assert.Equal(["br"], response.Content.Headers.ContentEncoding);
        using var decoded = new MemoryStream();
        await using (var brotli = new System.IO.Compression.BrotliStream(
            new MemoryStream(sent), System.IO.Compression.CompressionMode.Decompress))
        {
            await brotli.CopyToAsync(decoded);
        }
        Assert.Equal(File.ReadAllBytes(Path.Combine(_webRoot, "assets", "late-def456.js")), decoded.ToArray());
        Assert.Equal("public, max-age=31536000, immutable", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task A_copy_asked_for_by_its_own_name_says_how_it_is_encoded()
    {
        var response = await _factory.CreateClient().GetAsync("/assets/index-abc123.js.br");

        Assert.Equal("the brotli copy", await response.Content.ReadAsStringAsync());
        Assert.Equal(["br"], response.Content.Headers.ContentEncoding);
        Assert.Equal("text/javascript", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task A_page_is_compressed_with_brotli_for_a_browser_that_takes_it()
    {
        // A browser offers Zstandard as well. Brotli at the level set in
        // PageCompression is the smaller of the two for a page.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/transition");
        request.Headers.TryAddWithoutValidation("Accept-Encoding", "gzip, deflate, br, zstd");

        var response = await _factory.CreateClient().SendAsync(request);

        Assert.Equal(["br"], response.Content.Headers.ContentEncoding);
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
        Assert.Contains("Accept-Encoding", response.Headers.Vary);
    }

    [Fact]
    public async Task A_hashed_asset_is_served_immutable()
    {
        var response = await _factory.CreateClient().GetAsync("/assets/index-abc123.js");

        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal(
            "public, max-age=31536000, immutable",
            response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task A_file_nobody_shipped_is_a_bare_404()
    {
        // Not the shell with a 404, and never a sign-in: on 2026-09-21 the
        // live site answered 401 to /robots.txt because a dotted path matched
        // no endpoint and met the fallback authorization policy instead.
        var response = await _factory.CreateClient().GetAsync("/robots-nobody-shipped.txt");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/api")]
    [InlineData("/api/nope")]
    [InlineData("/api/fitness/no-such-route")]
    public async Task An_api_path_nobody_mapped_is_an_empty_404_that_is_never_stored(string path)
    {
        // On 2026-12-02 the live site answered /api/nope with the shell and
        // Cache-Control: no-cache. The fallback wrote the shell's header
        // over the no-store that NoStoreResponses had set.
        var response = await _factory.CreateClient().GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("", await response.Content.ReadAsStringAsync());
        Assert.Null(response.Content.Headers.ContentType);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task A_page_whose_name_only_starts_with_api_still_gets_the_shell()
    {
        var response = await _factory.CreateClient().GetAsync("/apiary");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("empty shell", await response.Content.ReadAsStringAsync());
        Assert.Equal("no-cache", response.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("/healthz")]
    [InlineData("/readyz")]
    public async Task A_probe_is_never_stored(string path)
    {
        // /healthz once came back from the edge cache with an age of 83,725
        // seconds. A probe that can be answered from a cache is not a probe.
        var response = await _factory.CreateClient().GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Security_txt_says_where_to_report()
    {
        var response = await _factory.CreateClient().GetAsync(SecurityTxt.Path);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith("text/plain", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("Contact: " + SecurityTxt.Contact, body);
        Assert.Contains("Contact: " + SecurityTxt.Advisories, body);
        Assert.Equal("public, max-age=86400", response.Headers.CacheControl?.ToString());
    }
}
