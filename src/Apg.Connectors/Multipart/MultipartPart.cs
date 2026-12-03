namespace Apg.Connectors.Multipart;

/// <summary>Một phần của luồng multipart dài hạn. Tên header không phân biệt hoa thường.</summary>
public sealed class MultipartPart
{
    public MultipartPart(IReadOnlyDictionary<string, string> headers, ReadOnlyMemory<byte> body)
    {
        Headers = headers;
        Body = body;
    }

    public IReadOnlyDictionary<string, string> Headers { get; }

    public ReadOnlyMemory<byte> Body { get; }

    public string? ContentType => Headers.TryGetValue("Content-Type", out var v) ? v : null;
}
