using System.IO.Compression;
using Microsoft.AspNetCore.ResponseCompression;

namespace aberaTech.Server;

/// <summary>
/// How a response is compressed as it is sent: the pages and the API
/// answers. A file under /assets is sent from a copy the build compressed
/// (PrecompressedAssets) and never reaches this.
/// </summary>
/// <remarks>
/// Cloudflare compresses edge-to-browser regardless, but a cache MISS
/// travels origin-to-edge as sent, and an origin's Brotli is passed through
/// to the browser as it is. EnableForHttps is safe here because no secret
/// appears in a compressible response beside text an attacker chooses
/// (BREACH needs both in one body).
///
/// The framework's Brotli provider takes a CompressionLevel and defaults to
/// Fastest. Quality 5 is not one of the four levels that enum names, so the
/// provider here sets it. Measured on the home page, 96,306 bytes, on
/// 2026-12-02 (node:zlib, the same library, mean of 200 runs on the dev box):
///
///   quality 1    16,194 bytes   0.34 ms
///   quality 4    13,663 bytes   0.47 ms
///   quality 5    12,523 bytes   0.74 ms
///   quality 6    12,338 bytes   0.77 ms
///   quality 11   10,992 bytes   66.63 ms
///
/// From 4 to 5 is 1,140 bytes for 0.27 ms. From 5 to 6 is 185 bytes. The
/// framework's Fastest sent the same page as 20,986 bytes.
///
/// Brotli comes first, so a browser that offers Zstandard as well gets
/// Brotli: Zstandard at the framework's default sent 14,815 bytes.
/// scripts/check-page-budgets.mjs weighs each page at the same quality.
/// </remarks>
public static class PageCompression
{
    public const int BrotliQuality = 5;

    public static IServiceCollection AddPageCompression(this IServiceCollection services) =>
        services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<PageBrotliProvider>();
            options.Providers.Add<ZstandardCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
        });
}

/// <summary>Brotli at <see cref="PageCompression.BrotliQuality"/>.</summary>
public sealed class PageBrotliProvider : ICompressionProvider
{
    public string EncodingName => "br";

    public bool SupportsFlush => true;

    public Stream CreateStream(Stream outputStream) =>
        new BrotliStream(
            outputStream,
            new BrotliCompressionOptions { Quality = PageCompression.BrotliQuality },
            leaveOpen: true);
}
