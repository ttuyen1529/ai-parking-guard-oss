using System.IO.Pipelines;
using System.Text;
using Apg.Connectors.Multipart;

namespace Apg.Connectors.Tests.Multipart;

public sealed class MultipartStreamReaderTests
{
    [Theory]
    [InlineData("multipart/mixed; boundary=boundary", "boundary")]
    [InlineData("multipart/x-mixed-replace; boundary=myboundary", "myboundary")]
    [InlineData("multipart/mixed; boundary=\"MIME_boundary\"", "MIME_boundary")]
    [InlineData("multipart/mixed;boundary=--hik", "hik")]
    [InlineData("multipart/mixed", null)]
    [InlineData(null, null)]
    public void BoundaryFromContentType_HandlesVendorVariants(string? contentType, string? expected) =>
        Assert.Equal(expected, MultipartStreamReader.BoundaryFromContentType(contentType));

    [Fact]
    public async Task ContentLengthParts_AreReadExactly_IncludingBinaryContainingFakeDelimiter()
    {
        var parts = await ReadAll(Fixture.Bytes("hikvision/synthetic-alertstream.txt"), "boundary");

        Assert.Equal(8, parts.Count);
        var jpeg = parts[6];
        Assert.Equal("image/jpeg", jpeg.ContentType);
        Assert.Equal(0xFF, jpeg.Body.Span[0]);
        Assert.Equal(0xD9, jpeg.Body.Span[^1]);
        Assert.Equal("application/json", parts[7].ContentType);
    }

    [Fact]
    public async Task PartsWithoutContentLength_SplitOnNextDelimiter_AndStopAtClosingDelimiter()
    {
        var parts = await ReadAll(Fixture.Bytes("dahua/synthetic-attach-no-length.txt"), "myboundary");

        Assert.Equal(8, parts.Count);
        Assert.Equal("Heartbeat", Encoding.ASCII.GetString(parts[0].Body.Span));
        Assert.StartsWith("Code=CrossLineDetection;action=Start", Encoding.ASCII.GetString(parts[1].Body.Span), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(64)]
    public async Task ByteByByteDelivery_ProducesSameParts(int chunk)
    {
        var data = Fixture.Bytes("dahua/synthetic-attach.txt");
        var whole = await ReadAll(data, "myboundary");
        var chunked = await ReadAll(data, "myboundary", chunk);

        Assert.Equal(whole.Count, chunked.Count);
        for (var i = 0; i < whole.Count; i++)
        {
            Assert.True(whole[i].Body.Span.SequenceEqual(chunked[i].Body.Span));
        }
    }

    [Fact]
    public async Task GarbageBeforeFirstDelimiter_IsSkipped()
    {
        var data = Encoding.ASCII.GetBytes("HTTP preamble junk\r\n--b\r\nContent-Length: 2\r\n\r\nok\r\n--b--\r\n");
        var part = Assert.Single(await ReadAll(data, "b"));
        Assert.Equal("ok", Encoding.ASCII.GetString(part.Body.Span));
    }

    [Fact]
    public async Task OversizedHeader_Throws()
    {
        var data = Encoding.ASCII.GetBytes("--b\r\nX: " + new string('a', MultipartStreamReader.MaxHeaderBytes + 10));
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadAll(data, "b"));
    }

    private static async Task<List<MultipartPart>> ReadAll(byte[] data, string boundary, int chunk = 0)
    {
        var pipe = new Pipe();
        var writer = Task.Run(async () =>
        {
            var size = chunk <= 0 ? data.Length : chunk;
            for (var i = 0; i < data.Length; i += size)
            {
                await pipe.Writer.WriteAsync(data.AsMemory(i, Math.Min(size, data.Length - i)));
            }

            await pipe.Writer.CompleteAsync();
        });

        var parts = new List<MultipartPart>();
        await foreach (var p in MultipartStreamReader.ReadPartsAsync(pipe.Reader, boundary))
        {
            parts.Add(p);
        }

        await writer;
        return parts;
    }
}
