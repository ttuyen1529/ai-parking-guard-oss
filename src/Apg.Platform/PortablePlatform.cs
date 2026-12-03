using System.Security.Cryptography;

namespace Apg.Platform;

/// <summary>
/// Bảo vệ bí mật bằng AES-GCM với khóa 256 bit lưu ở <c>config/secret.key</c> (quyền 600 trên Linux).
/// Trên Windows khóa gốc được bọc bằng DPAPI phạm vi máy; trên Linux nằm ở file quyền 600.
/// Định dạng: nonce(12) | tag(16) | ciphertext.
/// </summary>
public sealed class PortablePlatform : IPlatform
{
    private readonly byte[] _key;

    public PortablePlatform(string configDir)
    {
        Directory.CreateDirectory(configDir);
        _key = OperatingSystem.IsWindows() ? LoadWindowsKey(configDir) : LoadFileKey(configDir);
        if (_key.Length != 32)
        {
            throw new InvalidDataException("Khóa gốc phải dài 32 byte");
        }
    }

    public string Name => OperatingSystem.IsWindows() ? "windows-dpapi" : "linux";

    /// <summary>Linux/dev: khóa thô trong <c>config/secret.key</c>, quyền 600.</summary>
    private static byte[] LoadFileKey(string configDir)
    {
        var path = Path.Combine(configDir, "secret.key");
        if (!File.Exists(path))
        {
            using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            {
                fs.Write(RandomNumberGenerator.GetBytes(32));
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }

        return File.ReadAllBytes(path);
    }

    /// <summary>
    /// Windows: khóa gốc được bọc bằng DPAPI phạm vi máy (<c>config/secret.key.dpapi</c>), nên chép thư mục dữ liệu sang
    /// máy khác không giải mã được mật khẩu đầu ghi và ảnh. Có <c>secret.key</c> thô cũ (bản dev) thì chuyển sang và xóa.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static byte[] LoadWindowsKey(string configDir)
    {
        var path = Path.Combine(configDir, "secret.key.dpapi");
        var legacy = Path.Combine(configDir, "secret.key");
        if (File.Exists(path))
        {
            return ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.LocalMachine);
        }

        var key = File.Exists(legacy) ? File.ReadAllBytes(legacy) : RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(path, ProtectedData.Protect(key, Entropy, DataProtectionScope.LocalMachine));
        if (File.Exists(legacy))
        {
            File.Delete(legacy);
        }

        return key;
    }

    private static readonly byte[] Entropy = System.Text.Encoding.ASCII.GetBytes("apg/root-key/v1");

    /// <summary>Khóa dẫn xuất cho mục đích khác (ký URL media, mã hóa media), không lộ khóa gốc.</summary>
    public byte[] DeriveKey(string purpose) => HKDF.DeriveKey(HashAlgorithmName.SHA256, _key, 32, info: System.Text.Encoding.UTF8.GetBytes(purpose));

    public byte[] ProtectSecret(ReadOnlySpan<byte> plaintext) => Seal(_key, plaintext);

    public byte[] UnprotectSecret(ReadOnlySpan<byte> protectedData) => Open(_key, protectedData);

    public static byte[] Seal(byte[] key, ReadOnlySpan<byte> plaintext)
    {
        var output = new byte[12 + 16 + plaintext.Length];
        var nonce = output.AsSpan(0, 12);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plaintext, output.AsSpan(28), output.AsSpan(12, 16));
        return output;
    }

    public static byte[] Open(byte[] key, ReadOnlySpan<byte> data)
    {
        if (data.Length < 28)
        {
            throw new CryptographicException("dữ liệu mã hóa quá ngắn");
        }

        var plain = new byte[data.Length - 28];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(data[..12], data[28..], data.Slice(12, 16), plain);
        return plain;
    }
}
