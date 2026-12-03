using Apg.Edge.Auth;
using Apg.Edge.Db;
using Apg.Edge.Json;
using static Apg.Edge.Auth.ApiAuth;

namespace Apg.Edge.Api;

public sealed record OnboardingEventIn(string Step, string Kind, string? Detail);

/// <summary>OB-11: web ghi lúc vào/ra từng màn cài đặt và lúc bấm "Cần giúp"; chủ quán và người lắp xem báo cáo.</summary>
public static class OnboardingEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapPost("/setup/events", (OnboardingStore store, OnboardingEventIn body) =>
        {
            if (!OnboardingStore.Steps.Contains(body.Step, StringComparer.Ordinal) || !OnboardingStore.ClientKinds.Contains(body.Kind, StringComparer.Ordinal))
            {
                return Error(400, "event_invalid", $"step phải là {string.Join("/", OnboardingStore.Steps)}; kind phải là {string.Join("/", OnboardingStore.ClientKinds)}.");
            }

            store.Record(body.Step, body.Kind, body.Detail is { Length: > 64 } d ? d[..64] : body.Detail);
            return Results.NoContent();
        })
            .Roles(Role.Owner, Role.Installer);

        api.MapGet("/setup/report", (OnboardingStore store) => Results.Json(store.Report(), ApiJson.Options))
            .Produces<OnboardingReportDto>().Roles(Role.Owner, Role.Installer);
    }
}
