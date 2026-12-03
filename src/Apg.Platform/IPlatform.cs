namespace Apg.Platform;

/// <summary>
/// Phần phụ thuộc hệ điều hành: bảo vệ bí mật (DPAPI trên Windows), Job Object, power plan, âm thanh.
/// Cài Windows và Linux (TUY-136) nằm sau interface này để phần còn lại chạy được trên cả hai.
/// </summary>
public interface IPlatform
{
    string Name { get; }

    byte[] ProtectSecret(ReadOnlySpan<byte> plaintext);

    byte[] UnprotectSecret(ReadOnlySpan<byte> protectedData);
}
