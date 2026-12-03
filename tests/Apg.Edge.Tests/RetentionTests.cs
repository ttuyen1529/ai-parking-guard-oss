using System.Net.Http.Json;
using Apg.Core.Geometry;
using Apg.Core.Parking;
using Apg.Edge.Db;
using Apg.Edge.Engine;
using Apg.Edge.Media;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using static Apg.Edge.Tests.ApiTests;

namespace Apg.Edge.Tests;

/// <summary>TUY-127: media hết hạn bị xóa đúng hạn (cả file mã hóa trên đĩa), media của sự cố xác nhận được ghim 30 ngày, clip không lấy mẫu bị xóa sớm.</summary>
public sealed class RetentionTests
{
    private static string FileOf(EdgeFactory f, string mediaId)
    {
        using var c = f.Services.GetRequiredService<Database>().Open();
        var rel = c.ExecuteScalar<string>("SELECT path FROM media WHERE id = @mediaId", new { mediaId })!;
        return Path.Combine(f.Services.GetRequiredService<EdgeOptions>().MediaDir, rel);
    }

    private static void Age(EdgeFactory f, string mediaId, TimeSpan by)
    {
        using var c = f.Services.GetRequiredService<Database>().Open();
        c.Execute("UPDATE media SET expires_at = @t WHERE id = @mediaId", new { mediaId, t = Database.Iso(DateTimeOffset.UtcNow - by) });
    }

    private static long Count(EdgeFactory f, string sql)
    {
        using var c = f.Services.GetRequiredService<Database>().Open();
        return c.ExecuteScalar<long>(sql);
    }

    [Fact]
    public async Task Expired_media_is_deleted_from_db_and_disk_but_pinned_media_survives()
    {
        using var f = new EdgeFactory();
        await f.OwnerAsync();
        var media = f.Services.GetRequiredService<MediaService>();
        var old = media.Save("snapshot", "alert", "alt_old", new byte[] { 1, 2, 3 }, "image/jpeg");
        var pinned = media.Save("clip", "departure", "dep_keep", new byte[] { 4, 5, 6 }, "video/mp4");
        var fresh = media.Save("snapshot", "alert", "alt_new", new byte[] { 7, 8, 9 }, "image/jpeg");
        Assert.True(File.Exists(FileOf(f, old)));
        Assert.Equal(1, media.Pin("departure", "dep_keep"));
        Age(f, old, TimeSpan.FromMinutes(1));
        Age(f, pinned, TimeSpan.FromMinutes(1));
        var oldFile = FileOf(f, old);

        Assert.Equal(1, media.Cleanup());
        Assert.False(File.Exists(oldFile));
        Assert.Equal(0, Count(f, $"SELECT COUNT(*) FROM media WHERE id = '{old}'"));
        Assert.Equal(1, Count(f, $"SELECT COUNT(*) FROM media WHERE id = '{pinned}'"));
        Assert.Equal(1, Count(f, $"SELECT COUNT(*) FROM media WHERE id = '{fresh}'"));

        // Hết hạn ghim (quá 30 ngày) thì cũng xóa.
        using (var c = f.Services.GetRequiredService<Database>().Open())
        {
            c.Execute("UPDATE media SET pinned_until = @t WHERE id = @pinned", new { pinned, t = Database.Iso(DateTimeOffset.UtcNow.AddSeconds(-1)) });
        }

        Assert.Equal(1, media.Cleanup());
    }

    [Fact]
    public async Task Resolving_as_theft_pins_departure_clip_and_alert_media_for_30_days()
    {
        using var f = new EdgeFactory();
        var owner = await f.OwnerAsync();
        var engine = f.Services.GetRequiredService<GuardEngine>();
        var media = f.Services.GetRequiredService<MediaService>();
        var t0 = DateTimeOffset.UtcNow.AddMinutes(-2);
        var score = new DepartureScore(0.8, DepartureDecision.Alert, [new ScoreItem("R1", "R1.taker_mismatch", 0.35, new Dictionary<string, object?>())]);
        var ticket = new Ticket("tkt_r1", 5, "cam_r", null, TicketState.Flagged, true, t0.AddMinutes(-20), new Pt(1, 1), Score: score);
        await engine.OnVisionAsync(new VisionOut("departure", t0, "cam_r", Ticket: ticket, DepartureId: "dep_r1",
            Departure: new Departure("v1", "exit", t0.AddSeconds(-3), t0, 3), Score: score,
            Features: new DepartureFeatures(0.1, true, false, null, 3, null, true, 20, false)));
        var clip = media.Save("clip", "departure", "dep_r1", new byte[] { 1 }, "video/mp4");
        var alertId = (await ReadJson(await owner.GetAsync("/api/v1/alerts?shadow=true")))["items"]![0]!["id"]!.GetValue<string>();

        await ReadJson(await owner.PostAsJsonAsync($"/api/v1/alerts/{alertId}/resolve", new { resolution = "theft", note = "xác nhận qua clip" }));

        using var c = f.Services.GetRequiredService<Database>().Open();
        var until = DateTimeOffset.Parse(c.ExecuteScalar<string>("SELECT pinned_until FROM media WHERE id = @clip", new { clip })!, System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange((until - DateTimeOffset.UtcNow).TotalDays, 29.9, 30.1);
        Age(f, clip, TimeSpan.FromHours(1));
        Assert.Equal(0, media.Cleanup()); // còn ghim
    }

    [Fact]
    public async Task Clips_of_unsampled_silent_departures_are_deleted_when_the_day_is_sampled()
    {
        using var f = new EdgeFactory();
        var owner = await f.OwnerAsync();
        var media = f.Services.GetRequiredService<MediaService>();
        var at = new DateTimeOffset(2026, 11, 20, 3, 0, 0, TimeSpan.Zero); // 10:00 giờ VN ngày 20/11
        using (var c = f.Services.GetRequiredService<Database>().Open())
        {
            for (var i = 0; i < 30; i++)
            {
                var t = at.AddMinutes(i * 5);
                c.Execute("INSERT INTO ticket (id, camera_id, display_no, state, owner_status, opened_at, closed_at, close_reason) VALUES (@id, 'cam_1', @n, 'closed', 'known', @o, @t, 'left_normal')",
                    new { id = $"tkt_{i}", n = i + 1, o = Database.Iso(t.AddMinutes(-30)), t = Database.Iso(t) });
                c.Execute("INSERT INTO departure (id, ticket_id, t_first_out, t_crossed, features, score, score_breakdown, decision, shadow) VALUES (@id, @tid, @t, @t, '{}', 0, '[]', 'silent', 1)",
                    new { id = $"dep_{i}", tid = $"tkt_{i}", t = Database.Iso(t) });
            }
        }

        for (var i = 0; i < 30; i++)
        {
            media.Save("clip", "departure", $"dep_{i}", new byte[] { (byte)i }, "video/mp4");
        }

        var r = await ReadJson(await owner.PostAsJsonAsync("/api/v1/review/sample-day", new { day = "2026-11-20" }));
        Assert.Equal(10, r["random_unalerted"]!.GetValue<int>());
        Assert.Equal(20, r["clips_discarded"]!.GetValue<int>());
        Assert.Null(r["unsampled_silent"]);
        Assert.Equal(10, Count(f, "SELECT COUNT(*) FROM media WHERE kind = 'clip'"));
        Assert.Equal(10, Count(f, "SELECT COUNT(*) FROM media m JOIN review_sample s ON s.departure_id = m.owner_id"));
    }
}
