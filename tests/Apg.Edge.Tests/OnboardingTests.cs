using System.Net;
using System.Net.Http.Json;
using Apg.Edge.Db;
using static Apg.Edge.Tests.ApiTests;

namespace Apg.Edge.Tests;

/// <summary>OB-11: đo thời gian từng màn cài đặt, sửa đề xuất, cần giúp.</summary>
public sealed class OnboardingTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static OnboardingEvent E(int minutes, string step, string kind) => new(T0.AddMinutes(minutes), step, kind);

    [Fact]
    public void Compute_sums_time_per_step_caps_idle_and_counts_edits()
    {
        var r = OnboardingStore.Compute(
        [
            E(0, "welcome", "enter"), E(1, "welcome", "leave"),
            E(1, "cameras", "enter"), E(3, "cameras", "role_confirmed"), E(4, "cameras", "role_changed"),
            E(5, "zones", "enter"), // vào màn khác mà không có "leave": đóng màn trước
            E(45, "zones", "leave"), // bỏ quên 40 phút: chỉ tính 30
            E(46, "finish", "enter"), E(47, "finish", "help"), E(50, "finish", "start_shadow"),
        ]);
        Assert.Equal([60, 240, 1800, 240], r.Steps.Select(s => s.Seconds));
        Assert.Equal(1, r.SuggestionsConfirmed);
        Assert.Equal(1, r.SuggestionsChanged);
        Assert.Equal(1, r.HelpRequests);
        Assert.Equal(50, r.TotalMinutes);
        Assert.False(r.MetTarget);
        Assert.Null(OnboardingStore.Compute([]).TotalMinutes);
    }

    [Fact]
    public async Task Events_are_validated_and_shadow_start_is_recorded_once()
    {
        using var f = new EdgeFactory();
        var owner = await f.OwnerAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync("/api/v1/setup/events", new { step = "welcome", kind = "enter" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync("/api/v1/setup/events", new { step = "x", kind = "enter" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsJsonAsync("/api/v1/setup/events", new { step = "finish", kind = "help" })).StatusCode);
        (await owner.PatchAsJsonAsync("/api/v1/site", new { alert_mode = "shadow" })).EnsureSuccessStatusCode();
        (await owner.PatchAsJsonAsync("/api/v1/site", new { alert_mode = "shadow" })).EnsureSuccessStatusCode();

        var r = await ReadJson(await owner.GetAsync("/api/v1/setup/report"));
        Assert.Equal(1, r["help_requests"]!.GetValue<int>());
        Assert.NotNull(r["shadow_started_at"]);
        Assert.True(r["met_target"]!.GetValue<bool>()); // vài giây trong test
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.CreateClient().GetAsync("/api/v1/setup/report")).StatusCode);
    }
}
