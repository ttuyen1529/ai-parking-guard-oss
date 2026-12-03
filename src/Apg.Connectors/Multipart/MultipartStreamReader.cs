using System.Buffers;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using System.Text;

namespace Apg.Connectors.Multipart;

/// <summary>
/// Đọc luồng <c>multipart/mixed</c> hoặc <c>multipart/x-mixed-replace</c> dài hạn (Hikvision alertStream,
/// Dahua eventManager attach) trên <see cref="PipeReader"/>.
/// <para>
/// Có <c>Content-Length</c> thì đọc đúng N byte và trả phần ngay. Không có thì phải chờ tới dấu phân cách kế tiếp,
/// nghĩa là phần chỉ được trả khi phần sau tới (với Dahua là heartbeat kế tiếp, tối đa khoảng 5 s).
/// </para>
/// </summary>
public static class MultipartStreamReader
{
    /// <summary>Giới hạn phần header của một phần, chống luồng rác làm phình bộ nhớ.</summary>
    public const int MaxHeaderBytes = 16 * 1024;

    /// <summary>Giới hạn thân một phần (Hikvision có thể kèm ảnh JPEG trong alertStream).</summary>
    public const int MaxBodyBytes = 8 * 1024 * 1024;

    /// <summary>Lấy giá trị <c>boundary</c> từ header Content-Type, bỏ ngoặc kép và tiền tố "--" thừa của vài firmware.</summary>
    public static string? BoundaryFromContentType(string? contentType)
    {
        if (string.IsNullOrEmpty(contentType))
        {
            return null;
        }

        foreach (var raw in contentType.Split(';'))
        {
            var p = raw.Trim();
            if (!p.StartsWith("boundary=", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var b = p["boundary=".Length..].Trim().Trim('"');
            while (b.StartsWith("--", StringComparison.Ordinal))
            {
                b = b[2..];
            }

            return b.Length == 0 ? null : b;
        }

        return null;
    }

    public static async IAsyncEnumerable<MultipartPart> ReadPartsAsync(
        PipeReader reader,
        string boundary,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentException.ThrowIfNullOrEmpty(boundary);
        var delimiter = Encoding.ASCII.GetBytes("--" + boundary);

        while (true)
        {
            var result = await reader.ReadAsync(ct).ConfigureAwait(false);
            var buffer = result.Buffer;
            var status = ParseStatus.NeedMore;

            while (true)
            {
                status = TryParsePart(ref buffer, delimiter, out var part);
                if (status != ParseStatus.Part)
                {
                    break;
                }

                yield return part!;
            }

            reader.AdvanceTo(buffer.Start, buffer.End);

            if (status == ParseStatus.End || result.IsCompleted || result.IsCanceled)
            {
                yield break;
            }
        }
    }

    internal enum ParseStatus
    {
        NeedMore,
        Part,
        End,
    }

    /// <summary>
    /// Thử tách một phần từ đầu <paramref name="buffer"/>. Khi trả <see cref="ParseStatus.Part"/>,
    /// <paramref name="buffer"/> được cắt bỏ phần đã đọc. Khi cần thêm dữ liệu, rác trước dấu phân cách đầu tiên
    /// vẫn được bỏ để bộ đệm không phình.
    /// </summary>
    internal static ParseStatus TryParsePart(ref ReadOnlySequence<byte> buffer, ReadOnlySpan<byte> delimiter, out MultipartPart? part)
    {
        part = null;
        var r = new SequenceReader<byte>(buffer);

        // 1. Tìm dấu phân cách "--boundary".
        if (!r.TryReadTo(out ReadOnlySequence<byte> _, delimiter, advancePastDelimiter: false))
        {
            // Giữ lại đủ byte cuối để không cắt đôi một dấu phân cách đang tới dở.
            var keep = Math.Min(buffer.Length, delimiter.Length - 1L);
            buffer = buffer.Slice(buffer.Length - keep);
            return ParseStatus.NeedMore;
        }

        var atDelimiter = r.Position;
        r.Advance(delimiter.Length);

        // 2. "--boundary--" là kết thúc luồng.
        ReadOnlySpan<byte> closing = "--"u8;
        if (r.IsNext(closing, advancePast: false))
        {
            buffer = buffer.Slice(r.Position);
            return ParseStatus.End;
        }

        // Bỏ phần còn lại của dòng dấu phân cách (khoảng trắng, CR) tới LF.
        if (!r.TryAdvanceTo((byte)'\n'))
        {
            buffer = buffer.Slice(atDelimiter);
            return ParseStatus.NeedMore;
        }

        // 3. Header tới dòng trống.
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var headerStart = r.Consumed;
        while (true)
        {
            if (!r.TryReadTo(out ReadOnlySequence<byte> line, (byte)'\n'))
            {
                if (r.Consumed - headerStart + r.Remaining > MaxHeaderBytes)
                {
                    throw new InvalidDataException("Header của phần multipart quá dài.");
                }

                buffer = buffer.Slice(atDelimiter);
                return ParseStatus.NeedMore;
            }

            var text = Encoding.ASCII.GetString(line).TrimEnd('\r');
            if (text.Length == 0)
            {
                break;
            }

            var colon = text.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0)
            {
                headers[text[..colon].Trim()] = text[(colon + 1)..].Trim();
            }

            if (r.Consumed - headerStart > MaxHeaderBytes)
            {
                throw new InvalidDataException("Header của phần multipart quá dài.");
            }
        }

        // 4. Thân phần.
        ReadOnlySequence<byte> body;
        if (headers.TryGetValue("Content-Length", out var lenText) &&
            long.TryParse(lenText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var len))
        {
            if (len > MaxBodyBytes)
            {
                throw new InvalidDataException($"Thân phần multipart {len} byte vượt giới hạn.");
            }

            if (r.Remaining < len)
            {
                buffer = buffer.Slice(atDelimiter);
                return ParseStatus.NeedMore;
            }

            body = r.UnreadSequence.Slice(0, len);
            r.Advance(len);
        }
        else
        {
            // Không có Content-Length: thân kéo tới "\n--boundary" kế tiếp.
            Span<byte> next = stackalloc byte[delimiter.Length + 1];
            next[0] = (byte)'\n';
            delimiter.CopyTo(next[1..]);
            if (!r.TryReadTo(out body, next, advancePastDelimiter: false))
            {
                if (r.Remaining > MaxBodyBytes)
                {
                    throw new InvalidDataException("Thân phần multipart vượt giới hạn.");
                }

                buffer = buffer.Slice(atDelimiter);
                return ParseStatus.NeedMore;
            }

            if (body.Length > 0 && body.Slice(body.Length - 1).FirstSpan[0] == (byte)'\r')
            {
                body = body.Slice(0, body.Length - 1);
            }
        }

        part = new MultipartPart(headers, body.ToArray());
        buffer = buffer.Slice(r.Position);
        return ParseStatus.Part;
    }
}
