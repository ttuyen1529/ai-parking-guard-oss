using Apg.Core.Geometry;
using Apg.Core.Tracking;

namespace Apg.Core.Parking;

/// <summary>Kết quả gán chủ cho một vé: 0 người = <c>owner_unknown</c>, 1–2 người kèm điểm.</summary>
public sealed record OwnerAssignment(string TicketId, double At, IReadOnlyList<(string PersonId, double Score)> Owners)
{
    public bool Known => Owners.Count > 0;
}

/// <summary>Điểm của một cặp (vé, người) và các thành phần, để giải thích và chỉnh trọng số.</summary>
public sealed record OwnerCandidateScore(string TicketId, string PersonId, double Score, double Proximity, double Separation, double Dwell, bool BornNear);

/// <summary>
/// Liên kết xe với chủ (docs/tech/03 mục 3.5, TUY-120), hàm thuần theo thời điểm đầu vào, không cần ảnh:
/// <list type="number">
/// <item>Ứng viên của vé mở lúc xe dừng <c>t_stop</c>: track người có footprint trong <see cref="RadiusM"/> quanh xe ở bất kỳ lúc nào
/// trong [t_stop − <see cref="BeforeS"/>, t_stop + <see cref="AfterS"/>].</item>
/// <item>Điểm cặp (0..1): gần (khoảng cách nhỏ nhất), tách khỏi xe sớm (người bước xuống rồi đi), thời gian ở cạnh xe, và track
/// sinh ra ngay cạnh xe (người tách ra từ track "người trên xe").</item>
/// <item>Hết cửa sổ thì giải cùng lúc mọi vé đã đủ cửa sổ bằng Hungarian; chi phí 1 − điểm, cặp dưới <see cref="MinScore"/> coi như
/// "không gán" (cột không gán của Codex review mục 1). Mỗi vé tối đa <see cref="MaxOwners"/> chủ; chủ thứ hai phải đạt
/// <see cref="SecondOwnerMinScore"/> (xe chở 2 người). Một người chỉ là chủ của một vé.</item>
/// </list>
/// Không giữ embedding: tầng ảnh (apg-vision) hỏi <see cref="IsCandidate"/> để biết nên lấy crop của ai, rồi giữ embedding theo kết quả.
/// Không an toàn đa luồng.
/// </summary>
public sealed class OwnerAssociator
{
    private readonly Dictionary<string, List<(double T, Pt P)>> _hist = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _born = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (Pt Pos, double TStop)> _pending = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _assignedPersons = new(StringComparer.Ordinal); // người đã là chủ → thời điểm gán

    public double RadiusM { get; init; } = 1.5;

    public double BeforeS { get; init; } = 3;

    public double AfterS { get; init; } = 15;

    public double MinScore { get; init; } = 0.35;

    public double SecondOwnerMinScore { get; init; } = 0.6;

    public int MaxOwners { get; init; } = 2;

    /// <summary>Phải đứng yên trong bán kính ít nhất chừng này giây (trừ khi track sinh ra ngay cạnh xe) mới là ứng viên.</summary>
    public double MinDwellS { get; init; } = 0.6;

    /// <summary>Trọng số: gần, tách sớm, ở cạnh, sinh cạnh xe (tổng 1).</summary>
    public (double Proximity, double Separation, double Dwell, double BornNear) Weights { get; init; } = (0.35, 0.25, 0.2, 0.2);

    /// <summary>Giữ lịch sử vị trí người bao lâu (giây), đủ cho cửa sổ trước lúc dừng.</summary>
    public double HistoryS { get; init; } = 30;

    public IReadOnlyCollection<string> PendingTickets => _pending.Keys;

    public IReadOnlyList<OwnerCandidateScore> LastScores { get; private set; } = [];

    /// <summary>Vị trí mặt đất của các track người trong khung tại <paramref name="t"/> (giây).</summary>
    public void OnPersons(double t, IEnumerable<(string Id, Pt Ground)> persons)
    {
        ArgumentNullException.ThrowIfNull(persons);
        foreach (var (id, p) in persons)
        {
            if (!_hist.TryGetValue(id, out var h))
            {
                _hist[id] = h = [];
                _born[id] = t;
            }

            h.Add((t, p));
        }

        foreach (var (id, h) in _hist.ToList())
        {
            h.RemoveAll(x => t - x.T > HistoryS);
            if (h.Count == 0)
            {
                _hist.Remove(id);
                _born.Remove(id);
            }
        }

        foreach (var (pid, at) in _assignedPersons.ToList())
        {
            if (t - at > HistoryS * 4)
            {
                _assignedPersons.Remove(pid);
            }
        }
    }

    /// <param name="tStop">Lúc xe dừng (trước lúc mở vé vài giây vì ô cần quan sát ổn định).</param>
    public void OnTicketOpened(string ticketId, Pt vehiclePos, double tStop) => _pending[ticketId] = (vehiclePos, tStop);

    public void OnTicketClosed(string ticketId) => _pending.Remove(ticketId);

    /// <summary>Người này có đang là ứng viên chủ của vé nào còn trong cửa sổ không (để lấy crop/embedding).</summary>
    public bool IsCandidate(string personId, double t)
    {
        if (!_hist.TryGetValue(personId, out var h) || h.Count == 0)
        {
            return false;
        }

        var p = h[^1].P;
        return _pending.Values.Any(v => t <= v.TStop + AfterS && Dist(p, v.Pos) <= RadiusM);
    }

    /// <summary>Giải các vé đã hết cửa sổ (t &gt; t_stop + AfterS). Trả kết quả cho từng vé, kể cả vé không gán được.</summary>
    public IReadOnlyList<OwnerAssignment> Tick(double t)
    {
        var ready = _pending.Where(kv => t > kv.Value.TStop + AfterS).Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (ready.Count == 0)
        {
            return [];
        }

        var scores = new List<OwnerCandidateScore>();
        foreach (var tid in ready)
        {
            var (pos, tStop) = _pending[tid];
            foreach (var (pid, h) in _hist)
            {
                if (_assignedPersons.ContainsKey(pid) || Score(tid, pid, h, pos, tStop) is not { } s)
                {
                    continue;
                }

                scores.Add(s);
            }
        }

        LastScores = scores;
        var persons = scores.Select(s => s.PersonId).Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal).ToList();
        var rows = ready.SelectMany(tid => Enumerable.Range(0, MaxOwners).Select(slot => (tid, slot))).ToList();
        var cost = new double[rows.Count, persons.Count];
        var lookup = scores.ToDictionary(s => (s.TicketId, s.PersonId), s => s.Score);
        var bornNear = scores.Where(s => s.BornNear).Select(s => (s.TicketId, s.PersonId)).ToHashSet();
        for (var r = 0; r < rows.Count; r++)
        {
            var min = rows[r].slot == 0 ? MinScore : SecondOwnerMinScore;
            for (var c = 0; c < persons.Count; c++)
            {
                var ok = lookup.TryGetValue((rows[r].tid, persons[c]), out var s) && s >= min
                    && (rows[r].slot == 0 || bornNear.Contains((rows[r].tid, persons[c]))); // người thứ hai: phải bước xuống từ xe
                cost[r, c] = ok ? 1 - s : 10;
            }
        }

        var (matches, _, _) = Hungarian.Solve(cost, 1 - MinScore);
        var owners = ready.ToDictionary(tid => tid, _ => new List<(string, double)>(), StringComparer.Ordinal);
        foreach (var (r, c) in matches)
        {
            if (cost[r, c] > 1 - MinScore)
            {
                continue;
            }

            owners[rows[r].tid].Add((persons[c], Math.Round(1 - cost[r, c], 3)));
        }

        var result = new List<OwnerAssignment>();
        foreach (var tid in ready)
        {
            var list = owners[tid].OrderByDescending(o => o.Item2).ToList();
            foreach (var (pid, _) in list)
            {
                _assignedPersons[pid] = t;
            }

            result.Add(new OwnerAssignment(tid, t, list));
            _pending.Remove(tid);
        }

        return result;
    }

    private OwnerCandidateScore? Score(string tid, string pid, List<(double T, Pt P)> h, Pt pos, double tStop)
    {
        double t0 = tStop - BeforeS, t1 = tStop + AfterS;
        var inWin = h.Where(x => x.T >= t0 && x.T <= t1).ToList();
        if (inWin.Count == 0)
        {
            return null;
        }

        var dists = inWin.Select(x => (x.T, D: Dist(x.P, pos))).ToList();
        var minD = dists.Min(x => x.D);
        if (minD > RadiusM)
        {
            return null;
        }

        var proximity = 1 - (minD / RadiusM);

        // Thời gian đứng yên cạnh xe: mẫu trong bán kính mà so với vị trí ~1 s trước dịch < 0,6 m (bền với nhiễu vị trí).
        // Người đi ngang qua ở cạnh xe vài giây nhưng không dừng; người đi xe đến thì dừng lại cạnh xe (khóa xe, cất mũ).
        double near = 0;
        for (var i = 1; i < dists.Count; i++)
        {
            if (dists[i].D > RadiusM || dists[i - 1].D > RadiusM)
            {
                continue;
            }

            var ti = inWin[i].T;
            var back = h.LastOrDefault(x => x.T <= ti - 0.9);
            if (back != default && ti - back.T <= 1.6 && Dist(back.P, inWin[i].P) < 0.6)
            {
                near += dists[i].T - dists[i - 1].T;
            }
        }

        var dwell = Math.Min(1, near / 2);
        // Sinh ra cạnh xe này, và xe này là xe đang chờ gần chỗ sinh nhất (hai xe dừng sát nhau: người bước xuống xe nào).
        var bornNear0 = _born.TryGetValue(pid, out var bt0) && bt0 >= t0 && bt0 <= t1 && Dist(h[0].P, pos) <= RadiusM
            && _pending.Values.All(o => Dist(h[0].P, o.Pos) >= Dist(h[0].P, pos) - 1e-9);
        if (near < MinDwellS && !bornNear0)
        {
            return null; // đi ngang qua: không dừng lại cạnh xe
        }

        // Tách khỏi xe: lần đầu ra ngoài bán kính sau khi đã ở cạnh, càng sớm sau t_stop càng cao. Không rời thì 0,3
        // (người đứng cạnh xe suốt: có thể là chủ đang khóa xe, cũng có thể là người đứng chờ).
        var firstNear = dists.First(x => x.D <= RadiusM).T;
        var leave = dists.FirstOrDefault(x => x.T > firstNear && x.D > RadiusM);
        var separation = leave == default ? 0.3 : 1 - Math.Clamp((leave.T - Math.Max(tStop, firstNear)) / AfterS, 0, 1);
        separation *= Math.Min(1, near / 1.0); // chỉ tính "tách khỏi xe" khi đã thật sự ở cạnh xe

        // Track sinh ra ngay cạnh xe quanh lúc dừng: người vừa bước xuống (tracker tách người khỏi khối "người trên xe").
        var bornNear = bornNear0;

        // Đã đứng ở chỗ đó trước khi xe tới (người chờ, người bán hàng): không phải người đi xe đến.
        var waitedBefore = h.Exists(x => x.T < t0 - 1 && Dist(x.P, pos) <= RadiusM);

        var (wp, ws, wd, wb) = Weights;
        var score = (wp * proximity) + (ws * separation) + (wd * dwell) + (wb * (bornNear ? 1 : 0));
        if (waitedBefore)
        {
            score *= 0.5;
        }

        return new OwnerCandidateScore(tid, pid, Math.Round(score, 4), Math.Round(proximity, 3), Math.Round(separation, 3), Math.Round(dwell, 3), bornNear);
    }

    private static double Dist(Pt a, Pt b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
}
