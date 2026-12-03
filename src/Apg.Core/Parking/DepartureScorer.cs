namespace Apg.Core.Parking;

/// <summary>Đặc trưng của một lượt rời (docs/tech/03 mục 3.6), đầu vào của luật R1/R6/R8/R5.</summary>
public sealed record DepartureFeatures(
    double? OwnerSim,
    bool OwnerKnown,
    bool TakerIsStaff,
    double? RiddenWithinS,
    double WalkedDistanceM,
    double? DoorExitBeforeS,
    bool DoorCameraHealthy,
    double DwellMin,
    bool Armed,
    bool StaffMode = false,
    bool? OwnerInside = null);

public enum DepartureDecision
{
    Silent,
    Notice,
    Alert,
    Critical,
}

/// <summary>Một dòng của <c>departure.score_breakdown</c>: giao diện dịch <c>code</c> thành "vì sao báo".</summary>
public sealed record ScoreItem(string Rule, string Code, double Delta, IReadOnlyDictionary<string, object?> Params);

public sealed record DepartureScore(double Score, DepartureDecision Decision, IReadOnlyList<ScoreItem> Reasons);

/// <summary>
/// Chấm điểm lượt rời theo bảng docs/tech/04 mục 4.5. Mọi trọng số là giá trị khởi đầu, chỉnh trong shadow mode.
/// Mã lý do khớp với giao diện (web/README: R1.taker_mismatch, R8.no_door_exit, R6.walked_out, ...).
/// </summary>
public sealed record DepartureScorer
{
    public double ThetaLow { get; init; } = 0.35;
    public double ThetaHigh { get; init; } = 0.60;
    public double R1Strong { get; init; } = 0.45;
    public double R1Gray { get; init; } = 0.20;
    public double R1Match { get; init; } = -0.40;
    public double R1Unknown { get; init; } = 0.10;
    public double R6Walked { get; init; } = 0.15;
    public double R8NoExit { get; init; } = 0.40;
    public double R8ExitSeen { get; init; } = -0.20;
    public double Staff { get; init; } = -0.50;
    public double R2Inside { get; init; } = 0.35;
    public double R5Multiplier { get; init; } = 1.5;
    public double NoticeAt { get; init; } = 0.40;
    public double AlertAt { get; init; } = 0.70;
    public double CriticalAt { get; init; } = 0.85;

    public DepartureScore Score(DepartureFeatures f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var items = new List<ScoreItem>();
        void Add(string rule, string code, double delta, params (string K, object? V)[] ps) =>
            items.Add(new ScoreItem(rule, code, delta, ps.ToDictionary(p => p.K, p => p.V, StringComparer.Ordinal)));

        // R1: người dắt xe có giống chủ không.
        var r1Strong = false;
        if (f.TakerIsStaff || f.StaffMode)
        {
            Add("STAFF", "STAFF.taker_is_staff", Staff);
        }
        else if (f.OwnerSim is not { } sim || !f.OwnerKnown)
        {
            Add("R1", "R1.owner_unknown", R1Unknown);
        }
        else if (sim < ThetaLow)
        {
            r1Strong = true;
            Add("R1", "R1.taker_mismatch", R1Strong, ("owner_sim", Math.Round(sim, 2)));
        }
        else if (sim < ThetaHigh)
        {
            Add("R1", "R1.taker_uncertain", R1Gray, ("owner_sim", Math.Round(sim, 2)));
        }
        else
        {
            Add("R1", "R1.taker_match", R1Match, ("owner_sim", Math.Round(sim, 2)));
        }

        // R6: dắt bộ ra xa mà không ngồi lên. Không bao giờ tự đủ để báo.
        if ((f.RiddenWithinS is null || f.RiddenWithinS > 10) && f.WalkedDistanceM > 5)
        {
            Add("R6", "R6.walked_out", R6Walked, ("walked_distance_m", Math.Round(f.WalkedDistanceM, 1)));
        }

        // R8: có ai vừa ra khỏi quán không. Bỏ qua khách mua mang đi (< 3 phút) hoặc camera cửa không khỏe.
        if (f.DoorCameraHealthy && f.DwellMin >= 3)
        {
            if (f.DoorExitBeforeS is { } s && s <= 90)
            {
                Add("R8", "R8.door_exit_seen", R8ExitSeen, ("seconds_before", Math.Round(s)));
            }
            else
            {
                Add("R8", "R8.no_door_exit", R8NoExit, ("window_s", 90));
            }
        }

        // R2 (P2): chủ đang trong quán mà người khác dắt xe.
        if (f.OwnerInside == true && r1Strong)
        {
            Add("R2", "R2.owner_inside", R2Inside);
        }

        var raw = Math.Clamp(items.Sum(i => i.Delta), 0, 1);
        var score = raw;
        if (f.Armed && raw > 0)
        {
            score = Math.Min(1, raw * R5Multiplier);
            Add("R5", "R5.armed_hours", Math.Round(score - raw, 3), ("multiplier", R5Multiplier));
        }

        var decision = score >= CriticalAt && f.Armed ? DepartureDecision.Critical
            : score >= AlertAt ? DepartureDecision.Alert
            : score >= NoticeAt ? DepartureDecision.Notice
            : DepartureDecision.Silent;

        // R6 không bao giờ tự đủ: nếu bỏ R6 mà dưới ngưỡng thông báo thì im lặng.
        var withoutR6 = Math.Clamp(items.Where(i => i.Rule is not ("R6" or "R5")).Sum(i => i.Delta), 0, 1) * (f.Armed ? R5Multiplier : 1);
        if (decision != DepartureDecision.Silent && withoutR6 < NoticeAt && items.Any(i => string.Equals(i.Rule, "R6", StringComparison.Ordinal)))
        {
            decision = DepartureDecision.Silent;
        }

        // Chế độ xếp xe: tối đa là thông báo mềm (docs/tech/04 mục 4.4).
        if (f.StaffMode && decision > DepartureDecision.Notice)
        {
            decision = DepartureDecision.Notice;
        }

        return new DepartureScore(Math.Round(score, 3), decision, items);
    }
}
