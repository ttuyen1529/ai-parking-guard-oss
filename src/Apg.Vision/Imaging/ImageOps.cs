namespace Apg.Vision.Imaging;

/// <summary>Kết quả letterbox: tỉ lệ thu nhỏ và kích thước phần ảnh thật (góc trên trái).</summary>
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
public readonly record struct LetterboxInfo(double Ratio, int NewW, int NewH);

/// <summary>
/// Tiền xử lý theo hợp đồng research/apgr/common.py, viết lại không cần OpenCV.
/// <see cref="Resize"/> chép đúng <c>cv::resize(INTER_LINEAR)</c> cho 8 bit: hệ số điểm cố định 11 bit, ngang rồi dọc,
/// và nhánh SIMD của bước dọc (<c>VResizeLinearVec_32s8u</c>), nên khớp cv2 tới ±1 mức xám.
/// Không xử lý trường hợp đặc biệt thu nhỏ đúng 2× của OpenCV (nó đổi sang INTER_AREA).
/// </summary>
public static class ImageOps
{
    public const int YoloxSize = 416;
    public const byte YoloxPad = 114;
    public const int OsnetW = 128;
    public const int OsnetH = 256;

    private const int CoefBits = 11;
    private const int CoefScale = 1 << CoefBits;

    private static readonly float[] ImagenetMean = [0.485f, 0.456f, 0.406f];
    private static readonly float[] ImagenetStd = [0.229f, 0.224f, 0.225f];

    public static BgrImage Resize(BgrImage src, int dw, int dh)
    {
        ArgumentNullException.ThrowIfNull(src);
        var dst = new BgrImage(dw, dh);
        Resize(src, dst);
        return dst;
    }

    public static void Resize(BgrImage src, BgrImage dst)
    {
        ArgumentNullException.ThrowIfNull(src);
        ArgumentNullException.ThrowIfNull(dst);
        int sw = src.Width, sh = src.Height, dw = dst.Width, dh = dst.Height;
        var scaleX = 1.0 / ((double)dw / sw);
        var scaleY = 1.0 / ((double)dh / sh);

        var xofs = new int[dw];
        var a0 = new short[dw];
        var a1 = new short[dw];
        var xmax = dw;
        for (var dx = 0; dx < dw; dx++)
        {
            var fx = (float)(((dx + 0.5) * scaleX) - 0.5);
            var sx = (int)Math.Floor(fx);
            fx -= sx;
            if (sx < 0)
            {
                fx = 0;
                sx = 0;
            }

            if (sx + 1 >= sw)
            {
                xmax = Math.Min(xmax, dx);
                if (sx >= sw - 1)
                {
                    fx = 0;
                    sx = sw - 1;
                }
            }

            xofs[dx] = sx * 3;
            a0[dx] = SatShort((1f - fx) * CoefScale);
            a1[dx] = SatShort(fx * CoefScale);
        }

        var rowCache = new Dictionary<int, int[]>();
        int[] HRow(int sy)
        {
            if (rowCache.TryGetValue(sy, out var r))
            {
                return r;
            }

            r = new int[dw * 3];
            var s = src.Data;
            var off = sy * src.Stride;
            for (var dx = 0; dx < dw; dx++)
            {
                var o = off + xofs[dx];
                for (var c = 0; c < 3; c++)
                {
                    r[(dx * 3) + c] = dx < xmax ? (s[o + c] * a0[dx]) + (s[o + c + 3] * a1[dx]) : s[o + c] * CoefScale;
                }
            }

            if (rowCache.Count > 4)
            {
                rowCache.Clear();
            }

            rowCache[sy] = r;
            return r;
        }

        var d = dst.Data;
        for (var dy = 0; dy < dh; dy++)
        {
            var fy = (float)(((dy + 0.5) * scaleY) - 0.5);
            var sy = (int)Math.Floor(fy);
            fy -= sy;
            if (sy < 0)
            {
                fy = 0;
                sy = 0;
            }

            if (sy >= sh - 1)
            {
                fy = 0;
                sy = sh - 1;
            }

            int b0 = SatShort((1f - fy) * CoefScale), b1 = SatShort(fy * CoefScale);
            var r0 = HRow(sy);
            var r1 = HRow(Math.Min(sy + 1, sh - 1));
            var o = dy * dst.Stride;
            for (var i = 0; i < r0.Length; i++)
            {
                // Như v_mul_hi trên int16 rồi v_rshr_pack_u<2>.
                var v = (((short)(r0[i] >> 4) * b0) >> 16) + (((short)(r1[i] >> 4) * b1) >> 16);
                d[o + i] = (byte)Math.Clamp((v + 2) >> 2, 0, 255);
            }
        }
    }

    /// <summary>Letterbox YOLOX: giữ tỉ lệ, ảnh ở góc TRÊN-TRÁI, phần còn lại tô 114.</summary>
    public static LetterboxInfo Letterbox(BgrImage src, BgrImage dst416)
    {
        ArgumentNullException.ThrowIfNull(src);
        ArgumentNullException.ThrowIfNull(dst416);
        var size = dst416.Width;
        var r = Math.Min((double)size / src.Height, (double)size / src.Width);
        int nw = (int)(src.Width * r), nh = (int)(src.Height * r);
        var resized = Resize(src, nw, nh);
        Array.Fill(dst416.Data, YoloxPad);
        for (var y = 0; y < nh; y++)
        {
            Buffer.BlockCopy(resized.Data, y * resized.Stride, dst416.Data, y * dst416.Stride, resized.Stride);
        }

        return new LetterboxInfo(r, nw, nh);
    }

    /// <summary>uint8 HWC BGR → float32 NCHW BGR 0..255 (không mean/std).</summary>
    public static void ToChwBgr(BgrImage img, Span<float> dst)
    {
        ArgumentNullException.ThrowIfNull(img);
        var plane = img.Width * img.Height;
        var s = img.Data;
        for (var i = 0; i < plane; i++)
        {
            dst[i] = s[i * 3];
            dst[plane + i] = s[(i * 3) + 1];
            dst[(2 * plane) + i] = s[(i * 3) + 2];
        }
    }

    /// <summary>Crop BGR đã resize 128×256 → float32 NCHW RGB, /255 rồi chuẩn hóa ImageNet.</summary>
    public static void ToOsnetTensor(BgrImage resized, Span<float> dst)
    {
        ArgumentNullException.ThrowIfNull(resized);
        var plane = resized.Width * resized.Height;
        var s = resized.Data;
        for (var i = 0; i < plane; i++)
        {
            for (var c = 0; c < 3; c++)
            {
                var v = s[(i * 3) + (2 - c)] / 255f; // kênh RGB c lấy từ BGR 2-c
                dst[(c * plane) + i] = (v - ImagenetMean[c]) / ImagenetStd[c];
            }
        }
    }

    private static short SatShort(float v) => (short)Math.Clamp((int)MathF.Round(v, MidpointRounding.ToEven), short.MinValue, short.MaxValue);
}
