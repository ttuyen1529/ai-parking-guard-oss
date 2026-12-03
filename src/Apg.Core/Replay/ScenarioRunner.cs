using System.Globalization;
using System.Text;
using System.Text.Json;
using Apg.Core.Alerts;
using Apg.Core.Events;
using Apg.Core.Geometry;
using Apg.Core.Parking;

namespace Apg.Core.Replay;

/// <summary>Kết quả chạy một kịch bản.</summary>
public sealed record ReplayResult(
    IReadOnlyList<string> Timeline,
    int Departures,
    IReadOnlyDictionary<string, int> Decisions,
    int AlertsRaised,
    int TicketsOpened,
    int TicketsLost,
    int DoorExits,
    IReadOnlyList<string> Failures);

/// <summary>
/// Chạy lại một kịch bản .jsonl qua <see cref="ParkingPipeline"/> + <see cref="AlertManager"/> với đồng hồ giả
/// (docs/tech/04 mục 4.8: engine luật là hàm thuần, chạy lại được). Mỗi dòng là một đối tượng JSON có "type":
/// <list type="bullet">
/// <item><c>layout</c> (dòng đầu): camera_id, slots[{id, polygon}], exits[{id, a, b, out}], door_lines, door_rules[{camera_id, rule_id, out}], fps</item>
/// <item><c>appear</c> {at, track, kind, pos}, <c>move</c> {at, track, to, seconds}, <c>disappear</c> {at, track}: dựng thế giới các track,
/// runner tự nội suy vị trí và phát khung theo fps</item>
/// <item><c>hint</c> {at, track, owner_sim, staff, ridden_within_s, walked_m}: đầu ra giả của ReID/nhân viên</item>
/// <item><c>nvr</c> {at, camera, kind, rule, dir, target}: sự kiện đầu ghi (đếm cửa)</item>
/// <item><c>armed</c> / <c>staff_mode</c> / <c>door_healthy</c> {at, value}</item>
/// <item><c>expect</c> {decisions:{alert:1,...}, departures, tickets_lost, door_exits}: kiểm tự động</item>
/// </list>
/// "at" là số giây tính từ đầu kịch bản; toạ độ là mét trên mặt đất.
/// </summary>
public static class ScenarioRunner
{
    private static readonly DateTimeOffset Origin = new(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(7));

    public static ReplayResult Run(IEnumerable<string> lines, DepartureScorer? scorer = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var docs = lines.Where(l => !string.IsNullOrWhiteSpace(l) && !l.TrimStart().StartsWith("//", StringComparison.Ordinal))
            .Select(l => JsonDocument.Parse(l).RootElement.Clone()).ToList();
        if (docs.Count == 0 || Str(docs[0], "type") != "layout")
        {
            throw new FormatException("Dòng đầu phải là {\"type\":\"layout\", ...}.");
        }

        var layoutEl = docs[0];
        var layout = ParseLayout(layoutEl);
        var fps = layoutEl.TryGetProperty("fps", out var f) ? f.GetDouble() : 5;
        var ids = 0;
        var pipeline = new ParkingPipeline(layout, p => $"{p}{++ids}", scorer);
        var alerts = new AlertManager(() => $"alt{++ids}");
        var events = docs.Skip(1).Where(d => Str(d, "type") != "expect").OrderBy(d => d.GetProperty("at").GetDouble()).ToList();
        var expect = docs.FirstOrDefault(d => Str(d, "type") == "expect");

        var world = new Dictionary<string, Body>(StringComparer.Ordinal);
        var timeline = new List<string>();
        var decisions = new Dictionary<string, int>(StringComparer.Ordinal);
        int departures = 0, opened = 0, lost = 0, doorExits = 0, raised = 0;
        var end = (events.Count == 0 ? 0 : events.Max(e => e.GetProperty("at").GetDouble() + (e.TryGetProperty("seconds", out var s) ? s.GetDouble() : 0))) + 90;
        var next = 0;
        var lastTick = -1;

        void Log(double t, string msg) => timeline.Add($"{t,7:0.0}s  {msg}");

        void Handle(double t, IEnumerable<PipelineOutput> outs)
        {
            foreach (var o in outs)
            {
                switch (o)
                {
                    case TicketChanged { Change: TicketOpened op }:
                        opened++;
                        Log(t, $"mở phiếu {op.Ticket.DisplayNo:000} ở ô {op.Ticket.SlotId}");
                        break;
                    case TicketChanged { Change: TicketUpdated { Ticket.State: TicketState.Lost } up }:
                        lost++;
                        Log(t, $"phiếu {up.Ticket.DisplayNo:000} mất dấu (không cảnh báo)");
                        break;
                    case TicketChanged { Change: TicketUpdated { Ticket.State: TicketState.Parked } mv }:
                        Log(t, $"phiếu {mv.Ticket.DisplayNo:000} chuyển sang ô {mv.Ticket.SlotId} (xe được xếp lại)");
                        break;
                    case TicketChanged { Change: TicketClosed cl }:
                        Log(t, $"đóng phiếu {cl.Ticket.DisplayNo:000} ({cl.Ticket.CloseReason})");
                        break;
                    case DoorExited dx:
                        doorExits++;
                        Log(t, $"có người ra cửa ({dx.Exit.Source})");
                        break;
                    case DepartureScored ds:
                        departures++;
                        var key = ds.Score.Decision.ToString().ToLowerInvariant();
                        decisions[key] = decisions.GetValueOrDefault(key) + 1;
                        Log(t, $"xe phiếu {ds.Ticket.DisplayNo:000} rời đi: điểm {ds.Score.Score:0.00} → {key} [{string.Join(", ", ds.Score.Reasons.Select(r => $"{r.Code} {r.Delta:+0.00;-0.00}"))}]");
                        if (DepartureAlertBridge.ToAlert(ds.DepartureId, ds.Ticket, ds.Score, layout.CameraId, shadow: false) is { } req)
                        {
                            foreach (var e in alerts.Raise(req, Origin.AddSeconds(t)))
                            {
                                if (e is AlertCreated ac)
                                {
                                    raised++;
                                    Log(t, $"CẢNH BÁO {ac.Alert.Level}: {ac.Alert.Title}");
                                }
                            }
                        }

                        break;
                }
            }
        }

        for (var step = 0; step / fps <= end; step++)
        {
            var t = step / fps;
            var now = Origin.AddSeconds(t);
            while (next < events.Count && events[next].GetProperty("at").GetDouble() <= t + 1e-9)
            {
                var e = events[next++];
                var at = e.GetProperty("at").GetDouble();
                switch (Str(e, "type"))
                {
                    case "appear":
                        world[Str(e, "track")!] = new Body(Str(e, "kind") ?? "vehicle", P(e.GetProperty("pos")));
                        break;
                    case "move":
                        var b = world[Str(e, "track")!];
                        b.From = b.Pos;
                        b.To = P(e.GetProperty("to"));
                        b.T0 = at;
                        b.T1 = at + e.GetProperty("seconds").GetDouble();
                        break;
                    case "disappear":
                        world.Remove(Str(e, "track")!);
                        break;
                    case "hint":
                        pipeline.Hint(Str(e, "track")!, new TakerHint(
                            e.TryGetProperty("owner_sim", out var os) && os.ValueKind == JsonValueKind.Number ? os.GetDouble() : null,
                            e.TryGetProperty("staff", out var st) && st.GetBoolean(),
                            e.TryGetProperty("ridden_within_s", out var rw) && rw.ValueKind == JsonValueKind.Number ? rw.GetDouble() : null,
                            e.TryGetProperty("walked_m", out var wm) ? wm.GetDouble() : 0));
                        break;
                    case "nvr":
                        var ev = new NvrEvent("nvr", 0, Kind(Str(e, "kind")), EventState.Start, Target(Str(e, "target")), Str(e, "rule"),
                            Str(e, "dir") switch { "a_to_b" => LineDirection.AToB, "b_to_a" => LineDirection.BToA, _ => LineDirection.Both },
                            null, Origin.AddSeconds(at), default);
                        Handle(at, pipeline.OnNvrEvent(ev, Str(e, "camera") ?? ""));
                        break;
                    case "armed":
                        pipeline.Armed = e.GetProperty("value").GetBoolean();
                        Log(at, pipeline.Armed ? "bắt đầu giờ giám sát (ngoài giờ)" : "hết giờ giám sát");
                        break;
                    case "staff_mode":
                        pipeline.StaffMode = e.GetProperty("value").GetBoolean();
                        Log(at, pipeline.StaffMode ? "bật chế độ xếp xe" : "tắt chế độ xếp xe");
                        break;
                    case "door_healthy":
                        pipeline.DoorCameraHealthy = e.GetProperty("value").GetBoolean();
                        break;
                }
            }

            foreach (var body in world.Values)
            {
                body.Step(t);
            }

            Handle(t, pipeline.OnFrame(now, [.. world.Select(kv => new GroundTrack(kv.Key, kv.Value.Kind, kv.Value.Pos, kv.Value.Speed))]));
            if ((int)t != lastTick)
            {
                lastTick = (int)t;
                Handle(t, pipeline.Tick(now));
            }
        }

        var failures = expect.ValueKind == JsonValueKind.Object ? Check(expect, departures, decisions, lost, doorExits) : [];
        return new ReplayResult(timeline, departures, decisions, raised, opened, lost, doorExits, failures);
    }

    public static DepartureScorer ApplyOverrides(DepartureScorer s, IEnumerable<string> sets)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(sets);
        foreach (var kv in sets)
        {
            var parts = kv.Split('=', 2);
            if (parts.Length != 2)
            {
                throw new FormatException($"--set cần dạng tên=giá trị: {kv}");
            }

            var prop = typeof(DepartureScorer).GetProperties().FirstOrDefault(p => string.Equals(p.Name, parts[0], StringComparison.OrdinalIgnoreCase))
                ?? throw new FormatException($"Không có tham số {parts[0]}. Có: {string.Join(", ", typeof(DepartureScorer).GetProperties().Where(p => p.PropertyType == typeof(double)).Select(p => p.Name))}");
            var clone = s with { };
            prop.SetValue(clone, double.Parse(parts[1], CultureInfo.InvariantCulture));
            s = clone;
        }

        return s;
    }

    private static List<string> Check(JsonElement expect, int departures, Dictionary<string, int> decisions, int lost, int doorExits)
    {
        var f = new List<string>();
        if (expect.TryGetProperty("departures", out var d) && d.GetInt32() != departures)
        {
            f.Add($"departures: cần {d.GetInt32()}, được {departures}");
        }

        if (expect.TryGetProperty("tickets_lost", out var l) && l.GetInt32() != lost)
        {
            f.Add($"tickets_lost: cần {l.GetInt32()}, được {lost}");
        }

        if (expect.TryGetProperty("door_exits", out var dx) && dx.GetInt32() != doorExits)
        {
            f.Add($"door_exits: cần {dx.GetInt32()}, được {doorExits}");
        }

        if (expect.TryGetProperty("decisions", out var dec))
        {
            foreach (var p in dec.EnumerateObject())
            {
                var got = decisions.GetValueOrDefault(p.Name);
                if (got != p.Value.GetInt32())
                {
                    f.Add($"decisions.{p.Name}: cần {p.Value.GetInt32()}, được {got}");
                }
            }
        }

        return f;
    }

    /// <summary>Đọc khối layout (camera_id, slots, exits, door_lines, door_rules), dùng chung với apg-vision.</summary>
    public static CameraLayout ParseLayout(JsonElement e)
    {
        var cam = Str(e, "camera_id") ?? "cam";
        var slots = e.TryGetProperty("slots", out var s)
            ? s.EnumerateArray().Select(x => (Str(x, "id")!, (IReadOnlyList<Pt>)[.. x.GetProperty("polygon").EnumerateArray().Select(P)])).ToList()
            : [];
        List<ExitLine> Lines(string name) => e.TryGetProperty(name, out var arr)
            ? [.. arr.EnumerateArray().Select(x => new ExitLine(Str(x, "id") ?? name, P(x.GetProperty("a")), P(x.GetProperty("b")), !string.Equals(Str(x, "out"), "left", StringComparison.Ordinal)))]
            : [];
        var rules = e.TryGetProperty("door_rules", out var r)
            ? r.EnumerateArray().Select(x => new DoorRule(Str(x, "camera_id")!, Str(x, "rule_id")!, Str(x, "out") switch
            {
                "a_to_b" => LineDirection.AToB,
                "b_to_a" => LineDirection.BToA,
                _ => LineDirection.Both,
            })).ToList()
            : [];
        return new CameraLayout(cam, slots, Lines("exits"), Lines("door_lines"), rules);
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static Pt P(JsonElement a) => new(a[0].GetDouble(), a[1].GetDouble());

    private static NvrEventKind Kind(string? k) => k switch
    {
        "intrusion" => NvrEventKind.Intrusion,
        "motion" => NvrEventKind.Motion,
        _ => NvrEventKind.LineCross,
    };

    private static EventTarget Target(string? t) => t switch
    {
        "human" => EventTarget.Human,
        "vehicle" => EventTarget.Vehicle,
        _ => EventTarget.Unknown,
    };

    /// <summary>Một vật trong thế giới giả: đứng yên hoặc đi thẳng đều từ From tới To trong [T0, T1].</summary>
    private sealed class Body(string kind, Pt pos)
    {
        public string Kind { get; } = kind;

        public Pt Pos { get; private set; } = pos;

        public double Speed { get; private set; }

        public Pt From { get; set; } = pos;

        public Pt To { get; set; } = pos;

        public double T0 { get; set; }

        public double T1 { get; set; }

        public void Step(double t)
        {
            if (T1 <= T0 || t <= T0)
            {
                Speed = 0;
                return;
            }

            var k = Math.Min(1, (t - T0) / (T1 - T0));
            Pos = new Pt(From.X + ((To.X - From.X) * k), From.Y + ((To.Y - From.Y) * k));
            Speed = t < T1 ? Math.Sqrt(Math.Pow(To.X - From.X, 2) + Math.Pow(To.Y - From.Y, 2)) / (T1 - T0) : 0;
        }
    }

    /// <summary>In kết quả dạng văn bản cho tools/Replay.</summary>
    public static string Format(ReplayResult r, string name)
    {
        ArgumentNullException.ThrowIfNull(r);
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"== {name}");
        foreach (var l in r.Timeline)
        {
            sb.AppendLine(l);
        }

        sb.AppendLine(CultureInfo.InvariantCulture, $"   tổng: {r.TicketsOpened} phiếu mở, {r.Departures} lượt rời ({string.Join(", ", r.Decisions.Select(kv => $"{kv.Key} {kv.Value}"))}), {r.AlertsRaised} cảnh báo, {r.TicketsLost} phiếu mất dấu, {r.DoorExits} lần ra cửa");
        sb.AppendLine(r.Failures.Count == 0 ? "   kiểm: ĐẠT" : "   kiểm: TRƯỢT\n     - " + string.Join("\n     - ", r.Failures));
        return sb.ToString();
    }
}
