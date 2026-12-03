using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Apg.Edge.Db;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using static Apg.Edge.Tests.ApiTests;

namespace Apg.Edge.Tests;

/// <summary>TUY-126: lấy mẫu một ngày, gán nhãn, giờ dàn dựng và báo cáo chỉ số shadow mode qua API.</summary>
public sealed class ShadowReviewTests
{
    // Ngày quán 20/11/2026 bắt đầu 04:00 giờ VN = 19/11 21:00 UTC. Lượt rời đặt lúc 10:00 VN trở đi.
    private static readonly DateTimeOffset Base = new(2026, 11, 20, 3, 0, 0, TimeSpan.Zero);

    private static void Seed(Database db)
    {
        using var c = db.Open();
        var n = 0;
        void Dep(string decision, DateTimeOffset at, string lighting = "day")
        {
            n++;
            var tid = $"tkt_{n:000}";
            c.Execute("INSERT INTO ticket (id, camera_id, display_no, state, owner_status, opened_at, closed_at, close_reason) VALUES (@tid, 'cam_1', @n, 'closed', 'known', @o, @t, 'left_normal')",
                new { tid, n, o = Database.Iso(at.AddMinutes(-30)), t = Database.Iso(at) });
            c.Execute(
                "INSERT INTO departure (id, ticket_id, t_first_out, t_crossed, features, score, score_breakdown, decision, shadow, lighting, latency_ms) VALUES (@id, @tid, @f, @t, '{}', 0.5, '[]', @decision, 1, @lighting, 2500)",
                new { id = $"dep_{n:000}", tid, f = Database.Iso(at.AddSeconds(-3)), t = Database.Iso(at), decision, lighting });
        }

        for (var i = 0; i < 30; i++)
        {
            Dep("silent", Base.AddMinutes(i * 10));
        }

        Dep("notice", Base.AddMinutes(1));
        Dep("notice", Base.AddMinutes(2));
        Dep("notice", Base.AddMinutes(3), "ir");
        Dep("alert", Base.AddMinutes(4));
        Dep("silent", Base.AddHours(8)); // trong giờ dàn dựng → staged dù silent

        // Vé lost không có lượt rời, và một lượt rời của ngày khác (không được lấy).
        foreach (var id in new[] { "tkt_lost1", "tkt_lost2" })
        {
            c.Execute("INSERT INTO ticket (id, camera_id, display_no, state, owner_status, opened_at, close_reason, closed_at) VALUES (@id, 'cam_1', 900, 'closed', 'unknown', @o, 'lost_timeout', @t)",
                new { id, o = Database.Iso(Base), t = Database.Iso(Base.AddHours(1)) });
        }

        Dep("alert", Base.AddDays(2));
    }

    [Fact]
    public async Task SampleDay_Label_Metrics()
    {
        using var f = new EdgeFactory();
        var owner = await f.OwnerAsync();
        Seed(f.Services.GetRequiredService<Database>());

        var staged = await owner.PostAsJsonAsync("/api/v1/review/staged", new { from = Base.AddHours(8).AddMinutes(-5), to = Base.AddHours(8).AddMinutes(5), note = "dàn dựng 1" });
        Assert.Equal(HttpStatusCode.Created, staged.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync("/api/v1/review/staged", new { from = Base, to = Base })).StatusCode);

        var r = await ReadJson(await owner.PostAsJsonAsync("/api/v1/review/sample-day", new { day = "2026-11-20" }));
        Assert.Equal(35, r["departures"]!.GetValue<int>());
        Assert.Equal(4, r["alerted"]!.GetValue<int>());
        Assert.Equal(1, r["staged"]!.GetValue<int>());
        Assert.Equal(30, r["silent_total"]!.GetValue<int>());
        Assert.Equal(10, r["random_unalerted"]!.GetValue<int>()); // max(10, 10% × 30)
        Assert.Equal(2, r["lost_ticket"]!.GetValue<int>());

        // Chạy lại không lấy thêm.
        var again = await ReadJson(await owner.PostAsJsonAsync("/api/v1/review/sample-day", new { day = "2026-11-20" }));
        Assert.Equal(0, again["alerted"]!.GetValue<int>() + again["random_unalerted"]!.GetValue<int>() + again["lost_ticket"]!.GetValue<int>() + again["staged"]!.GetValue<int>());
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync("/api/v1/review/sample-day", new { day = "20/11" })).StatusCode);

        var queue = (await ReadJson(await owner.GetAsync("/api/v1/review/queue")))["items"]!.AsArray();
        Assert.Equal(17, queue.Count);
        Assert.Equal("staged", queue[0]!["reason"]!.GetValue<string>());
        var random = queue.First(q => q!["reason"]!.GetValue<string>() == "random_unalerted")!;
        Assert.Equal(3.0, random["weight"]!.GetValue<double>());
        Assert.Equal("day", random["lighting"]!.GetValue<string>());

        // Mẫu vé lost chỉ nhận departed / not_departure / unclear; mẫu lượt rời không nhận departed.
        var lost = queue.Where(q => q!["reason"]!.GetValue<string>() == "lost_ticket").Select(q => q!["id"]!.GetValue<string>()).ToList();
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync($"/api/v1/review/samples/{lost[0]}", new { label = "legit" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PutAsJsonAsync($"/api/v1/review/samples/{random["id"]}", new { label = "departed" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PutAsJsonAsync("/api/v1/review/samples/rvw_x", new { label = "legit" })).StatusCode);

        foreach (var q in queue)
        {
            var label = q!["reason"]!.GetValue<string>() switch
            {
                "lost_ticket" => "departed",
                "staged" => "theft_staged",
                _ => "legit",
            };
            var res = await ReadJson(await owner.PutAsJsonAsync($"/api/v1/review/samples/{q["id"]}", new { label, notes = "đã xem clip" }));
            Assert.Equal(label, res["label"]!.GetValue<string>());
            Assert.False(string.IsNullOrEmpty(res["reviewer"]!.GetValue<string>()));
        }

        Assert.Empty((await ReadJson(await owner.GetAsync("/api/v1/review/queue")))["items"]!.AsArray());
        Assert.Equal(17, (await ReadJson(await owner.GetAsync("/api/v1/review/queue?status=all")))["items"]!.AsArray().Count);

        var report = await ReadJson(await owner.GetAsync("/api/v1/metrics/shadow?from=2026-11-19T00:00:00Z&to=2026-11-21T00:00:00Z"));
        var site = report["sites"]![0]!;
        Assert.Equal("Quán thử", site["site"]!.GetValue<string>());
        Assert.Equal(17, site["labeled"]!.GetValue<int>());
        Assert.Equal(34, site["legit_estimated"]!.GetValue<double>()); // 4 báo + 10 mẫu silent × 3
        Assert.Equal(1, site["false_alerts"]!.GetValue<int>()); // một lượt "alert" mà chủ lấy xe
        var day = site["by_lighting"]!.AsArray().First(l => l!["lighting"]!.GetValue<string>() == "day")!;
        Assert.Equal(2, day["missed"]!.GetValue<int>());
        Assert.Equal(0.0, day["staged_recall_notice"]!.GetValue<double>()); // kịch bản dàn dựng bị chấm silent: recall 0
        var gate = site["gate"]!.AsArray();
        Assert.Equal("insufficient", gate.First(g => g!["key"]!.GetValue<string>() == "false_alerts_per_100_legit")!["status"]!.GetValue<string>());
        Assert.Equal("insufficient", report["overall"]!.GetValue<string>());
    }

    [Fact]
    public async Task Review_IsForOwnerAndInstallerOnly()
    {
        using var f = new EdgeFactory();
        var owner = await f.OwnerAsync();
        var code = await ReadJson(await owner.PostAsJsonAsync("/api/v1/auth/pairing-codes", new { role = "staff", kind = "counter" }));
        var pair = await ReadJson(await f.CreateClient().PostAsJsonAsync("/api/v1/auth/pair",
            new { code = code["code"]!.GetValue<string>(), device_name = "Máy quầy", kind = "counter" }));
        var staff = f.CreateClient();
        staff.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", pair["token"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/v1/review/queue")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync("/api/v1/metrics/shadow")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.GetAsync("/api/v1/metrics/shadow")).StatusCode);
    }

    [Fact]
    public void ShopDay_ChangesAt4amVietnamTime()
    {
        var vn = Apg.Core.Schedule.ShopSchedule.VietnamTime;
        Assert.Equal(new DateOnly(2026, 11, 19), ReviewStore.ShopDay(new DateTimeOffset(2026, 11, 20, 3, 59, 0, TimeSpan.FromHours(7)), vn));
        Assert.Equal(new DateOnly(2026, 11, 20), ReviewStore.ShopDay(new DateTimeOffset(2026, 11, 20, 4, 0, 0, TimeSpan.FromHours(7)), vn));
        var (from, to) = ReviewStore.DayWindow(new DateOnly(2026, 11, 20), vn);
        Assert.Equal(new DateTimeOffset(2026, 11, 19, 21, 0, 0, TimeSpan.Zero), from.ToUniversalTime());
        Assert.Equal(TimeSpan.FromDays(1), to - from);
    }
}
