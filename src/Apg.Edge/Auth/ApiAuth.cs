using System.Net;
using System.Text.Json;
using Apg.Edge.Api;
using Apg.Edge.Db;
using Apg.Edge.Json;

namespace Apg.Edge.Auth;

/// <summary>Xác thực Bearer token (06 mục 6.2), vai trò, và chống bấm trùng bằng Idempotency-Key (06 mục 6.1).</summary>
public static class ApiAuth
{
    private const string CallerKey = "apg.caller";

    public static AuthStore.Caller? Caller(this HttpContext ctx) =>
        ctx?.Items.TryGetValue(CallerKey, out var c) == true ? c as AuthStore.Caller : null;

    /// <summary>Đọc token từ header Authorization, hoặc <c>?token=</c> cho WebSocket (trình duyệt không gửi header).</summary>
    public static async Task Middleware(HttpContext ctx, Func<Task> next)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(next);
        string? token = null;
        var header = ctx.Request.Headers.Authorization.ToString();
        if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            token = header["Bearer ".Length..].Trim();
        }
        else if (ctx.Request.Path.StartsWithSegments("/api/v1/stream", StringComparison.Ordinal))
        {
            token = ctx.Request.Query["token"];
        }

        if (!string.IsNullOrEmpty(token) && ctx.RequestServices.GetRequiredService<AuthStore>().Authenticate(token) is { } caller)
        {
            ctx.Items[CallerKey] = caller;
        }

        await next().ConfigureAwait(false);
    }

    /// <summary>Chỉ cho các vai trò liệt kê; không có token hợp lệ thì 401 (web sẽ ghép lại), sai vai trò thì 403.</summary>
    public static TBuilder Roles<TBuilder>(this TBuilder b, params Role[] roles)
        where TBuilder : IEndpointConventionBuilder =>
        b.AddEndpointFilter(async (ctx, next) =>
        {
            var caller = ctx.HttpContext.Caller();
            if (caller is null)
            {
                return Error(StatusCodes.Status401Unauthorized, "unauthorized", "Thiết bị chưa ghép hoặc đã bị thu hồi.");
            }

            if (roles.Length > 0 && !roles.Contains(caller.Role))
            {
                return Error(StatusCodes.Status403Forbidden, "forbidden", "Vai trò này không được làm thao tác này.");
            }

            return await next(ctx).ConfigureAwait(false);
        });

    /// <summary>
    /// Với POST/PUT/PATCH/DELETE có header Idempotency-Key: lần đầu chạy và lưu (status, body) 24 giờ,
    /// lần sau cùng khóa trả đúng kết quả đã lưu mà không chạy lại.
    /// </summary>
    public static TBuilder Idempotent<TBuilder>(this TBuilder b)
        where TBuilder : IEndpointConventionBuilder =>
        b.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            var key = http.Request.Headers["Idempotency-Key"].ToString();
            var clientId = http.Caller()?.ClientId ?? "anon:" + (http.Connection.RemoteIpAddress?.ToString() ?? "local");
            if (string.IsNullOrEmpty(key) || HttpMethods.IsGet(http.Request.Method))
            {
                return await next(ctx).ConfigureAwait(false);
            }

            var store = http.RequestServices.GetRequiredService<AuthStore>();
            if (store.GetIdempotent(clientId, key) is { } saved)
            {
                return saved.Body is null
                    ? Results.StatusCode(saved.Status)
                    : Results.Content(saved.Body, "application/json", statusCode: saved.Status);
            }

            var result = await next(ctx).ConfigureAwait(false);
            if (result is IStatusCodeHttpResult { StatusCode: { } status } && status is >= 200 and < 300)
            {
                var body = result is IValueHttpResult { Value: { } v } ? JsonSerializer.Serialize(v, ApiJson.Options) : null;
                store.SaveIdempotent(clientId, key, status, body);
            }

            return result;
        });

    /// <summary>
    /// Ghi audit_log khi thao tác thành công (2xx). <paramref name="targetParam"/> là tên tham số route làm đối tượng
    /// (ví dụ "id"); <paramref name="details"/> lấy chi tiết từ body nếu cần.
    /// </summary>
    public static TBuilder Audit<TBuilder>(this TBuilder b, string action, string? targetParam = "id")
        where TBuilder : IEndpointConventionBuilder =>
        b.AddEndpointFilter(async (ctx, next) =>
        {
            var result = await next(ctx).ConfigureAwait(false);
            var status = result is IStatusCodeHttpResult { StatusCode: { } sc } ? sc : 200;
            if (status is >= 200 and < 300)
            {
                var http = ctx.HttpContext;
                var caller = http.Caller();
                var actor = caller is null ? "local" : $"{caller.Name} ({caller.Role.ToString().ToLowerInvariant()}, {caller.ClientId})";
                var target = targetParam is not null && http.Request.RouteValues.TryGetValue(targetParam, out var v) ? v?.ToString() : null;
                var body = ctx.Arguments.FirstOrDefault(a => a is not null && string.Equals(a.GetType().Namespace, typeof(ErrorBody).Namespace, StringComparison.Ordinal) && a.GetType().Name.EndsWith("Patch", StringComparison.Ordinal)
                    || a is MinutesBody || a is EraseRequest || a is ResolveBody || a is CommissioningFinish);
                var details = body is null ? null : System.Text.Json.JsonSerializer.Serialize(body, body.GetType(), ApiJson.Options);
                http.RequestServices.GetRequiredService<AuditStore>().Log(actor, action, target, details);
            }

            return result;
        });

    public static IResult Error(int status, string code, string message, IReadOnlyDictionary<string, object?>? details = null) =>
        Results.Json(new ErrorBody(new ErrorDetail(code, message, details)), ApiJson.Options, statusCode: status);

    public static bool IsLocal(HttpContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var ip = ctx.Connection.RemoteIpAddress;
        return ip is null || IPAddress.IsLoopback(ip); // null: TestServer trong cùng tiến trình
    }
}
