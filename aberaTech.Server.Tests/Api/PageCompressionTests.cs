using System.IO.Compression;
using System.Text;
using Xunit;

namespace aberaTech.Server.Tests.Api;

/// <summary>
/// The level a page and an API answer are compressed at as they are sent.
/// </summary>
public sealed class PageCompressionTests
{
    // Text with repeats at several distances, as a page has.
    private static readonly byte[] Page = Encoding.UTF8.GetBytes(string.Concat(
        Enumerable.Range(0, 4000).Select(i => $"<li class=\"row-{i % 37}\">item {i * 7919 % 1009}</li>")));

    private static byte[] Compress(Func<Stream, Stream> open)
    {
        using var output = new MemoryStream();
        using (var stream = open(output))
        {
            stream.Write(Page);
        }

        return output.ToArray();
    }

    private static byte[] AtQuality(int quality) =>
        Compress(output => new BrotliStream(output, new BrotliCompressionOptions { Quality = quality }, leaveOpen: true));

    [Fact]
    public void A_page_is_compressed_at_the_quality_the_page_budgets_measure()
    {
        // scripts/check-page-budgets.mjs weighs each page with Brotli at
        // quality 5. A level changed here and not there is a budget that
        // measures bytes the site does not send.
        Assert.Equal(5, PageCompression.BrotliQuality);

        var sent = Compress(new PageBrotliProvider().CreateStream);

        Assert.Equal(AtQuality(5), sent);
    }

    [Fact]
    public void The_quality_is_not_the_frameworks_fastest()
    {
        // The framework's default for Brotli is CompressionLevel.Fastest. On
        // 2026-12-02 that sent the home page as 20,986 bytes where quality 5
        // is 12,523.
        var fastest = Compress(output => new BrotliStream(output, CompressionLevel.Fastest, leaveOpen: true));

        var sent = Compress(new PageBrotliProvider().CreateStream);

        Assert.True(sent.Length < fastest.Length, $"{sent.Length} bytes against {fastest.Length} at the fastest level");
    }

    [Fact]
    public void What_was_compressed_reads_back()
    {
        var sent = Compress(new PageBrotliProvider().CreateStream);

        using var decoded = new MemoryStream();
        using (var brotli = new BrotliStream(new MemoryStream(sent), CompressionMode.Decompress))
        {
            brotli.CopyTo(decoded);
        }

        Assert.Equal(Page, decoded.ToArray());
    }

    [Fact]
    public void The_provider_names_brotli_and_can_flush()
    {
        var provider = new PageBrotliProvider();

        Assert.Equal("br", provider.EncodingName);
        Assert.True(provider.SupportsFlush);
    }
}
