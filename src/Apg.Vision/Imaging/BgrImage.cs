namespace Apg.Vision.Imaging;

/// <summary>Ảnh 8 bit 3 kênh xếp liền (HWC), mặc định BGR như OpenCV và như FFmpeg <c>-pix_fmt bgr24</c>.</summary>
public sealed class BgrImage
{
    public BgrImage(int width, int height, byte[]? data = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        Width = width;
        Height = height;
        Data = data ?? new byte[width * height * 3];
        if (Data.Length < width * height * 3)
        {
            throw new ArgumentException("Bộ đệm nhỏ hơn W×H×3.", nameof(data));
        }
    }

    public int Width { get; }

    public int Height { get; }

    public byte[] Data { get; }

    public int Stride => Width * 3;

    public BgrImage Crop(int x1, int y1, int x2, int y2)
    {
        x1 = Math.Clamp(x1, 0, Width - 1);
        y1 = Math.Clamp(y1, 0, Height - 1);
        x2 = Math.Clamp(x2, x1 + 1, Width);
        y2 = Math.Clamp(y2, y1 + 1, Height);
        var c = new BgrImage(x2 - x1, y2 - y1);
        for (var y = 0; y < c.Height; y++)
        {
            Buffer.BlockCopy(Data, ((y1 + y) * Stride) + (x1 * 3), c.Data, y * c.Stride, c.Stride);
        }

        return c;
    }
}
