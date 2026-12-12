using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace aberaTech.Server;

/// <summary>
/// Sends a file under /assets from the Brotli or gzip copy the client build
/// left beside it.
/// </summary>
/// <remarks>
/// A file under /assets never changes behind its name, so the build
/// compresses it once at the highest level each format has
/// (aberatech.client/tools/precompress.mjs): index-abc.js, index-abc.js.br,
/// and index-abc.js.gz. A request for the script whose Accept-Encoding takes
/// one of the copies is rewritten to it before the static file middleware
/// looks, and that middleware sends it like any other file: length known,
/// ETag of its own, no time spent compressing.
///
/// Found on 2026-12-02: the response compression middleware compressed
/// every script as it was sent, at CompressionLevel.Fastest, its default.
/// Cloudflare compresses gzip itself and passes an origin's Brotli through,
/// so a browser got the entry script as 114,980 bytes of Brotli where gzip
/// was 91,366. The copy of that script at quality 11 is 79,036.
///
/// MapStaticAssets compresses at publish too, and is not used here. It
/// serves only what the .NET build finds in wwwroot, and this client is
/// built in its own image stage and copied in after publish. It also has no
/// hook for the per-file headers this pipeline sets (StaticAssetCaching,
/// ContentSecurityPolicy).
///
/// An encoding with no copy, and a file with no copies, fall through to the
/// response compression middleware as before.
/// </remarks>
public static class PrecompressedAssets
{
    private static readonly PathString Assets = "/assets";

    /// <summary>The copies the build writes: file extension and Content-Encoding.</summary>
    private static readonly (string Extension, string Encoding)[] Copies = [(".br", "br"), (".gz", "gzip")];

    /// <summary>
    /// The encoding to send from a copy: Brotli when the client takes it and
    /// does not rank gzip above it, then gzip, then neither.
    /// </summary>
    public static string? Choose(StringValues acceptEncoding)
    {
        if (!StringWithQualityHeaderValue.TryParseList(acceptEncoding, out var offered))
        {
            return null;
        }

        double brotli = 0, gzip = 0;
        foreach (var offer in offered)
        {
            var quality = offer.Quality ?? 1;
            if (offer.Value.Equals("br", StringComparison.OrdinalIgnoreCase)) brotli = quality;
            else if (offer.Value.Equals("gzip", StringComparison.OrdinalIgnoreCase)) gzip = quality;
        }

        if (brotli > 0 && brotli >= gzip) return "br";
        return gzip > 0 ? "gzip" : null;
    }

    /// <summary>The Content-Encoding of a file that is one of the copies, by its name.</summary>
    public static string? EncodingOf(string fileName)
    {
        foreach (var (extension, encoding) in Copies)
        {
            if (fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) return encoding;
        }

        return null;
    }

    /// <summary>
    /// Before the static file middleware: point a request for a file under
    /// /assets at the copy its Accept-Encoding takes.
    /// </summary>
    public static IApplicationBuilder UsePrecompressedAssets(this IApplicationBuilder app, IFileProvider webRoot) =>
        app.Use((context, next) =>
        {
            var request = context.Request;
            if ((HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
                && request.Path.StartsWithSegments(Assets)
                && request.Path.Value is { } path
                && EncodingOf(path) is null)
            {
                var copies = Copies.Where(copy => webRoot.GetFileInfo(path + copy.Extension).Exists).ToArray();
                if (copies.Length > 0)
                {
                    // One address, several bodies. The response compression
                    // middleware adds this only when it compresses.
                    context.Response.Headers.Vary = HeaderNames.AcceptEncoding;

                    var chosen = Choose(request.Headers.AcceptEncoding);
                    var copy = copies.FirstOrDefault(candidate => candidate.Encoding == chosen);
                    if (copy.Extension is not null)
                    {
                        request.Path = path + copy.Extension;
                    }
                }
            }

            return next();
        });

    /// <summary>
    /// From the static file middleware's OnPrepareResponse: a copy says how
    /// it is encoded, which also tells the response compression middleware
    /// to leave it alone.
    /// </summary>
    public static void Describe(HttpContext context, string fileName)
    {
        if (context.Request.Path.StartsWithSegments(Assets) && EncodingOf(fileName) is { } encoding)
        {
            context.Response.Headers.ContentEncoding = encoding;
            context.Response.Headers.Vary = HeaderNames.AcceptEncoding;
        }
    }

    /// <summary>
    /// The content type of a copy is the content type of its file:
    /// index-abc.js.br is a script. Everything else is as the framework maps it.
    /// </summary>
    public sealed class ContentTypes : IContentTypeProvider
    {
        private readonly FileExtensionContentTypeProvider _files = new();

        public bool TryGetContentType(string subpath, out string contentType)
        {
            if (subpath.StartsWith("/assets/", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var (extension, _) in Copies)
                {
                    if (subpath.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    {
                        return _files.TryGetContentType(subpath[..^extension.Length], out contentType!);
                    }
                }
            }

            return _files.TryGetContentType(subpath, out contentType!);
        }
    }
}
