using Apg.Vision.Imaging;

namespace Apg.Vision.Video;

/// <summary>
/// Ánh sáng ngày hay hồng ngoại (docs/tech/08 mục 8.4: chỉ số tách theo day/ir). Camera ở chế độ IR cho ảnh xám, nên độ bão hòa
/// màu trung bình gần 0. Đo trên lưới 64×36, làm mượt trung bình trượt và có trễ (hysteresis) để không nhảy qua lại lúc chạng vạng.
/// </summary>
public sealed class LightingDetector
{
    private double? _chroma;

    /// <summary>Độ lệch kênh trung bình (|B−G| + |G−R|)/2 dưới mức này thì sang IR, trên <see cref="DayAbove"/> thì về ngày.</summary>
    public double IrBelow { get; init; } = 2.0;

    public double DayAbove { get; init; } = 4.0;

    /// <summary>Hệ số làm mượt mỗi khung (≈ 10 s ở 6 fps).</summary>
    public double Alpha { get; init; } = 0.02;

    /// <summary>"day" hoặc "ir"; null khi chưa có khung nào.</summary>
    public string? Current { get; private set; }

    public double Chroma => _chroma ?? 0;

    public string Update(BgrImage frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        double sum = 0;
        const int W = 64, H = 36;
        for (var y = 0; y < H; y++)
        {
            var sy = (int)((y + 0.5) * frame.Height / H);
            for (var x = 0; x < W; x++)
            {
                var o = ((sy * frame.Width) + (int)((x + 0.5) * frame.Width / W)) * 3;
                int b = frame.Data[o], g = frame.Data[o + 1], r = frame.Data[o + 2];
                sum += (Math.Abs(b - g) + Math.Abs(g - r)) / 2.0;
            }
        }

        var c = sum / (W * H);
        _chroma = _chroma is { } prev ? prev + (Alpha * (c - prev)) : c;
        Current = Current switch
        {
            null => _chroma < (IrBelow + DayAbove) / 2 ? "ir" : "day",
            "day" when _chroma < IrBelow => "ir",
            "ir" when _chroma > DayAbove => "day",
            _ => Current,
        };
        return Current;
    }
}
