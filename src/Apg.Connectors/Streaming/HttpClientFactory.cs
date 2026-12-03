using System.Net;

namespace Apg.Connectors.Streaming;

/// <summary>Tạo <see cref="HttpClient"/> cho một đầu ghi: Digest auth, không timeout tổng cho luồng dài hạn.</summary>
public static class NvrHttpClient
{
    public static HttpClient Create(Uri baseAddress, string? user, string? password, TimeSpan? connectTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = connectTimeout ?? TimeSpan.FromSeconds(5),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            AllowAutoRedirect = false,
        };

        if (user is not null)
        {
            // Chỉ Digest: không gửi mật khẩu dạng Basic qua HTTP thường.
            handler.Credentials = new CredentialCache { { baseAddress, "Digest", new NetworkCredential(user, password) } };
            handler.PreAuthenticate = true;
        }

        return new HttpClient(handler, disposeHandler: true)
        {
            BaseAddress = baseAddress,
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }
}
