namespace Apg.Core.Client;

/// <summary>
/// Sinh âm thanh WAV (PCM 16 bit mono 22,05 kHz) cho tray, không cần file âm thanh kèm bộ cài.
/// Mỗi loại âm khác hẳn nhau để người ở quầy phân biệt bằng tai (docs/ui-ux 7.5).
/// </summary>
public static class Tones
{
    private const int Rate = 22050;

    public static byte[] Wav(TraySound sound) => sound switch
    {
        // "Ting" nhẹ một nốt.
        TraySound.Notice => Build([(1320, 0.18, 0.35)]),
        // Chuông cảnh báo: hai nốt xen kẽ lặp 3 lần.
        TraySound.Alert => Build([.. Enumerable.Repeat<(double, double, double)[]>([(988, 0.16, 0.8), (740, 0.16, 0.8)], 3).SelectMany(x => x)]),
        // Lỗi hệ thống: ba tiếng trầm ngắn.
        TraySound.SystemError => Build([(330, 0.12, 0.6), (0, 0.08, 0), (330, 0.12, 0.6), (0, 0.08, 0), (330, 0.12, 0.6)]),
        // Dịch vụ chết: quét tần số đi xuống, dài, khác hẳn chuông.
        TraySound.ServiceDown => Sweep(880, 220, 1.6, 0.9),
        _ => Build([(440, 0.2, 0.5)]),
    };

    internal static byte[] Build(IReadOnlyList<(double Hz, double Seconds, double Volume)> notes)
    {
        var samples = new List<short>();
        foreach (var (hz, sec, vol) in notes)
        {
            var n = (int)(sec * Rate);
            for (var i = 0; i < n; i++)
            {
                // Bao hình ngắn ở đầu/cuối nốt để không bị "tách".
                var env = Math.Min(1, Math.Min(i, n - i) / (0.01 * Rate));
                samples.Add((short)(Math.Sin(2 * Math.PI * hz * i / Rate) * vol * env * short.MaxValue * 0.7));
            }
        }

        return Encode(samples);
    }

    internal static byte[] Sweep(double fromHz, double toHz, double seconds, double vol)
    {
        var n = (int)(seconds * Rate);
        var samples = new List<short>(n);
        double phase = 0;
        for (var i = 0; i < n; i++)
        {
            var hz = fromHz + ((toHz - fromHz) * i / n);
            phase += 2 * Math.PI * hz / Rate;
            var env = Math.Min(1, Math.Min(i, n - i) / (0.02 * Rate));
            samples.Add((short)(Math.Sign(Math.Sin(phase)) * vol * env * short.MaxValue * 0.35));
        }

        return Encode(samples);
    }

    private static byte[] Encode(List<short> samples)
    {
        var dataLen = samples.Count * 2;
        using var ms = new MemoryStream(44 + dataLen);
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8);
        w.Write(36 + dataLen);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(16);
        w.Write((short)1);       // PCM
        w.Write((short)1);       // mono
        w.Write(Rate);
        w.Write(Rate * 2);       // byte/giây
        w.Write((short)2);       // block align
        w.Write((short)16);      // bit/mẫu
        w.Write("data"u8);
        w.Write(dataLen);
        foreach (var s in samples)
        {
            w.Write(s);
        }

        w.Flush();
        return ms.ToArray();
    }
}
