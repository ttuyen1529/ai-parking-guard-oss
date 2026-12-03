using System.Security.Cryptography;

namespace Apg.Core;

/// <summary>ID dạng ULID có tiền tố (docs/tech/06 mục 6.1), ví dụ <c>alt_01JD3Q...</c>. Sắp xếp được theo thời gian tạo.</summary>
public static class Ids
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static string New(string prefix, TimeProvider? time = null)
    {
        var ms = (time ?? TimeProvider.System).GetUtcNow().ToUnixTimeMilliseconds();
        Span<byte> rnd = stackalloc byte[10];
        RandomNumberGenerator.Fill(rnd);

        Span<char> c = stackalloc char[26];
        for (var i = 9; i >= 0; i--)
        {
            c[i] = Alphabet[(int)(ms & 31)];
            ms >>= 5;
        }

        // 80 bit ngẫu nhiên → 16 ký tự base32.
        ulong hi = ((ulong)rnd[0] << 32) | ((ulong)rnd[1] << 24) | ((ulong)rnd[2] << 16) | ((ulong)rnd[3] << 8) | rnd[4];
        ulong lo = ((ulong)rnd[5] << 32) | ((ulong)rnd[6] << 24) | ((ulong)rnd[7] << 16) | ((ulong)rnd[8] << 8) | rnd[9];
        for (var i = 17; i >= 10; i--)
        {
            c[i] = Alphabet[(int)(hi & 31)];
            hi >>= 5;
        }

        for (var i = 25; i >= 18; i--)
        {
            c[i] = Alphabet[(int)(lo & 31)];
            lo >>= 5;
        }

        return prefix + "_" + new string(c);
    }
}
