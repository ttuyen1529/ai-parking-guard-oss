using Apg.Vision.Imaging;

namespace Apg.Vision.Video;

/// <summary>
/// Chuyển động rẻ (docs/tech/02 mục 2.7): ảnh xám 160×90, trừ nền trung bình trượt, tỉ lệ điểm ảnh đổi nhiều hơn ngưỡng.
/// Chạy trên mọi khung đã giải mã, kể cả lúc nhàn; chi phí vài chục micro giây mỗi khung.
/// </summary>
public sealed class MotionDetector
{
    public const int W = 160;
    public const int H = 90;

    private readonly float[] _bg = new float[W * H];
    private bool _init;

    /// <summary>Mức xám lệch nền tối thiểu để tính một điểm là "đổi".</summary>
    public int PixelThreshold { get; init; } = 25;

    /// <summary>Tỉ lệ điểm đổi (0..1) để coi là có chuyển động. 0,4% ≈ 58 điểm của 160×90, cỡ một người ở xa.</summary>
    public double AreaThreshold { get; init; } = 0.004;

    /// <summary>Tốc độ cập nhật nền (trung bình trượt); nhỏ thì nhớ nền lâu hơn.</summary>
    public float Alpha { get; init; } = 0.05f;

    /// <summary>Tỉ lệ điểm đổi của khung gần nhất.</summary>
    public double LastChanged { get; private set; }

    /// <summary>Cập nhật với một khung; trả true nếu có chuyển động.</summary>
    public bool Update(BgrImage frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var changed = 0;
        for (var y = 0; y < H; y++)
        {
            var sy = (int)((y + 0.5) * frame.Height / H);
            for (var x = 0; x < W; x++)
            {
                var sx = (int)((x + 0.5) * frame.Width / W);
                var o = (sy * frame.Width + sx) * 3;
                var g = (frame.Data[o] * 29 + frame.Data[o + 1] * 150 + frame.Data[o + 2] * 77) >> 8; // BGR → xám
                var i = y * W + x;
                if (!_init)
                {
                    _bg[i] = g;
                    continue;
                }

                if (Math.Abs(g - _bg[i]) > PixelThreshold)
                {
                    changed++;
                }

                _bg[i] += Alpha * (g - _bg[i]);
            }
        }

        if (!_init)
        {
            _init = true;
            LastChanged = 0;
            return false;
        }

        LastChanged = changed / (double)(W * H);
        return LastChanged >= AreaThreshold;
    }
}

/// <summary>
/// Chế độ nhàn / hoạt động (docs/tech/02 mục 2.7): chỉ chạy detector khi có chuyển động, sự kiện đầu ghi (<see cref="Wake"/>)
/// hoặc lượt lấy mẫu định kỳ (mỗi 60 s chạy 3 s để làm mới trạng thái ô, ByteTrack cần vài khung liền để xác nhận track).
/// Hoạt động kéo dài 45 s sau lần chuyển động cuối. Hàm thuần theo thời điểm (giây từ lúc bắt đầu).
/// </summary>
public sealed class ActivityGate
{
    private double _activeUntil = double.NegativeInfinity;
    private double _nextSample;

    public double HoldSeconds { get; init; } = 45;

    public double SampleEverySeconds { get; init; } = 60;

    public double SampleBurstSeconds { get; init; } = 3;

    /// <summary>Tắt chế độ nhàn (luôn chạy detector), dùng cho <c>run</c> và test.</summary>
    public bool AlwaysActive { get; init; }

    public long ActiveFrames { get; private set; }

    public long IdleFrames { get; private set; }

    public bool IsActive(double t) => AlwaysActive || t < _activeUntil;

    /// <summary>Sự kiện đầu ghi trên camera này: hoạt động ít nhất <paramref name="seconds"/>.</summary>
    public void Wake(double t, double? seconds = null) => _activeUntil = Math.Max(_activeUntil, t + (seconds ?? HoldSeconds));

    /// <summary>Gọi mỗi khung. Trả true nếu khung này phải qua detector.</summary>
    public bool ShouldInfer(double t, bool motion)
    {
        if (motion)
        {
            Wake(t);
        }

        if (t >= _nextSample)
        {
            _nextSample = t + SampleEverySeconds;
            _activeUntil = Math.Max(_activeUntil, t + SampleBurstSeconds);
        }

        var active = IsActive(t);
        if (active)
        {
            ActiveFrames++;
        }
        else
        {
            IdleFrames++;
        }

        return active;
    }
}
