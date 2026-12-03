namespace Apg.Core.Tracking;

/// <summary>Một detection trong khung (toạ độ pixel, tlbr), lớp theo bộ COCO rút gọn của detector.</summary>
public sealed record Detection(double X1, double Y1, double X2, double Y2, double Score, int ClassId);

public enum TrackState
{
    New,
    Tracked,
    Lost,
    Removed,
}

/// <summary>Track đang theo, trả ra cho tầng trên (ô đỗ, lượt rời, đếm cửa).</summary>
public sealed record TrackOut(int TrackId, double X1, double Y1, double X2, double Y2, double Score, int ClassId, bool Activated);

public sealed class STrack
{
    private static readonly Lock IdGate = new();

    internal STrack(Detection d)
    {
        Tlbr = [d.X1, d.Y1, d.X2, d.Y2];
        Score = d.Score;
        ClassId = d.ClassId;
    }

    public int TrackId { get; private set; }

    public TrackState State { get; internal set; } = TrackState.New;

    public bool IsActivated { get; private set; }

    public double Score { get; private set; }

    public int ClassId { get; private set; }

    public int FrameId { get; private set; }

    public int StartFrame { get; private set; }

    public int TrackletLen { get; private set; }

    internal double[] Tlbr { get; private set; }

    internal double[]? Mean { get; private set; }

    internal double[]? Cov { get; private set; }

    /// <summary>Hộp hiện tại (tlbr): từ trạng thái Kalman nếu có, nếu chưa thì từ detection.</summary>
    public double[] Box
    {
        get
        {
            if (Mean is null)
            {
                return Tlbr;
            }

            var w = Mean[2] * Mean[3];
            var h = Mean[3];
            return [Mean[0] - (w / 2), Mean[1] - (h / 2), Mean[0] + (w / 2), Mean[1] + (h / 2)];
        }
    }

    internal void Predict()
    {
        if (Mean is null || Cov is null)
        {
            return;
        }

        if (State != TrackState.Tracked)
        {
            Mean[7] = 0; // như bản gốc: track mất dấu không dự đoán thay đổi chiều cao
        }

        KalmanXyah.Predict(Mean, Cov);
    }

    internal void Activate(int frameId, ref int nextId)
    {
        lock (IdGate)
        {
            TrackId = ++nextId;
        }

        (Mean, Cov) = KalmanXyah.Initiate(ToXyah(Tlbr));
        TrackletLen = 0;
        State = TrackState.Tracked;
        IsActivated = frameId == 1;
        FrameId = frameId;
        StartFrame = frameId;
    }

    internal void ReActivate(STrack det, int frameId)
    {
        KalmanXyah.Update(Mean!, Cov!, ToXyah(det.Tlbr));
        TrackletLen = 0;
        State = TrackState.Tracked;
        IsActivated = true;
        FrameId = frameId;
        Score = det.Score;
        ClassId = det.ClassId;
    }

    internal void Update(STrack det, int frameId)
    {
        FrameId = frameId;
        TrackletLen++;
        KalmanXyah.Update(Mean!, Cov!, ToXyah(det.Tlbr));
        State = TrackState.Tracked;
        IsActivated = true;
        Score = det.Score;
        ClassId = det.ClassId;
    }

    private static double[] ToXyah(double[] t)
    {
        var w = t[2] - t[0];
        var h = t[3] - t[1];
        return [t[0] + (w / 2), t[1] + (h / 2), w / h, h];
    }
}

/// <summary>
/// ByteTrack (Zhang và cộng sự, 2022) viết lại bằng C# theo bản gốc <c>yolox/tracker/byte_tracker.py</c>:
/// ghép hai tầng (detection điểm cao rồi điểm thấp), Kalman xyah, IoU nhân điểm (fuse_score), giữ track mất dấu
/// <see cref="BufferFrames"/> khung. Không an toàn đa luồng; mỗi camera một instance.
/// </summary>
public sealed class ByteTracker
{
    private readonly List<STrack> _tracked = [];
    private readonly List<STrack> _lost = [];
    private int _frameId;
    private int _nextId;

    /// <param name="frameRate">fps thật của luồng đưa vào tracker (giữ track mất dấu đúng 1 giây × track_buffer/30).</param>
    public ByteTracker(double frameRate = 30, int trackBuffer = 30)
    {
        BufferFrames = (int)(frameRate / 30.0 * trackBuffer);
    }

    public double TrackThresh { get; init; } = 0.5;

    public double MatchThresh { get; init; } = 0.8;

    public bool FuseScore { get; init; } = true;

    public int BufferFrames { get; }

#pragma warning disable MA0051 // giữ nguyên thứ tự các bước như byte_tracker.py để dễ đối chiếu
    public IReadOnlyList<TrackOut> Update(IReadOnlyList<Detection> dets)
    {
        ArgumentNullException.ThrowIfNull(dets);
        _frameId++;
        var activated = new List<STrack>();
        var refind = new List<STrack>();
        var lost = new List<STrack>();
        var removed = new List<STrack>();

        var high = dets.Where(d => d.Score > TrackThresh).Select(d => new STrack(d)).ToList();
        var low = dets.Where(d => d.Score > 0.1 && d.Score <= TrackThresh).Select(d => new STrack(d)).ToList();

        var unconfirmed = _tracked.Where(t => !t.IsActivated).ToList();
        var trackedConfirmed = _tracked.Where(t => t.IsActivated).ToList();

        // Tầng 1: track đang theo + track mất dấu với detection điểm cao.
        var pool = JoinStracks(trackedConfirmed, _lost);
        foreach (var t in pool)
        {
            t.Predict();
        }

        var dist = IouDistance(pool, high);
        if (FuseScore)
        {
            Fuse(dist, high);
        }

        var (m1, uTrack, uDet) = Hungarian.Solve(dist, MatchThresh);
        foreach (var (ti, di) in m1)
        {
            var t = pool[ti];
            if (t.State == TrackState.Tracked)
            {
                t.Update(high[di], _frameId);
                activated.Add(t);
            }
            else
            {
                t.ReActivate(high[di], _frameId);
                refind.Add(t);
            }
        }

        // Tầng 2: track đang theo còn lại với detection điểm thấp (người bị che, xe trong bóng tối).
        var remain = uTrack.Select(i => pool[i]).Where(t => t.State == TrackState.Tracked).ToList();
        var dist2 = IouDistance(remain, low);
        var (m2, uTrack2, _) = Hungarian.Solve(dist2, 0.5);
        foreach (var (ti, di) in m2)
        {
            var t = remain[ti];
            t.Update(low[di], _frameId);
            activated.Add(t);
        }

        foreach (var i in uTrack2)
        {
            var t = remain[i];
            if (t.State != TrackState.Lost)
            {
                t.State = TrackState.Lost;
                lost.Add(t);
            }
        }

        // Track mới chưa xác nhận với detection điểm cao còn lại.
        var highLeft = uDet.Select(i => high[i]).ToList();
        var dist3 = IouDistance(unconfirmed, highLeft);
        if (FuseScore)
        {
            Fuse(dist3, highLeft);
        }

        var (m3, uUnconf, uDet3) = Hungarian.Solve(dist3, 0.7);
        foreach (var (ti, di) in m3)
        {
            unconfirmed[ti].Update(highLeft[di], _frameId);
            activated.Add(unconfirmed[ti]);
        }

        foreach (var i in uUnconf)
        {
            unconfirmed[i].State = TrackState.Removed;
            removed.Add(unconfirmed[i]);
        }

        // Mở track mới.
        foreach (var i in uDet3)
        {
            var t = highLeft[i];
            if (t.Score < TrackThresh + 0.1)
            {
                continue;
            }

            t.Activate(_frameId, ref _nextId);
            activated.Add(t);
        }

        // Bỏ track mất dấu quá lâu.
        foreach (var t in _lost)
        {
            if (_frameId - t.FrameId > BufferFrames)
            {
                t.State = TrackState.Removed;
                removed.Add(t);
            }
        }

        var tracked = _tracked.Where(t => t.State == TrackState.Tracked).ToList();
        tracked = JoinStracks(tracked, activated);
        tracked = JoinStracks(tracked, refind);
        var lostAll = SubStracks(_lost, tracked);
        lostAll.AddRange(lost);
        lostAll = SubStracks(lostAll, removed);
        (tracked, lostAll) = RemoveDuplicates(tracked, lostAll);

        _tracked.Clear();
        _tracked.AddRange(tracked);
        _lost.Clear();
        _lost.AddRange(lostAll);

        return [.. _tracked.Where(t => t.IsActivated).Select(t =>
        {
            var b = t.Box;
            return new TrackOut(t.TrackId, b[0], b[1], b[2], b[3], t.Score, t.ClassId, t.IsActivated);
        })];
    }
#pragma warning restore MA0051

    public static double Iou(double[] a, double[] b)
    {
        var iw = Math.Min(a[2], b[2]) - Math.Max(a[0], b[0]);
        var ih = Math.Min(a[3], b[3]) - Math.Max(a[1], b[1]);
        if (iw <= 0 || ih <= 0)
        {
            return 0;
        }

        var inter = iw * ih;
        var union = ((a[2] - a[0]) * (a[3] - a[1])) + ((b[2] - b[0]) * (b[3] - b[1])) - inter;
        return union <= 0 ? 0 : inter / union;
    }

    private static double[,] IouDistance(List<STrack> tracks, List<STrack> dets)
    {
        var d = new double[tracks.Count, dets.Count];
        for (var i = 0; i < tracks.Count; i++)
        {
            var tb = tracks[i].Box;
            for (var j = 0; j < dets.Count; j++)
            {
                d[i, j] = 1 - Iou(tb, dets[j].Tlbr);
            }
        }

        return d;
    }

    private static void Fuse(double[,] dist, List<STrack> dets)
    {
        for (var i = 0; i < dist.GetLength(0); i++)
        {
            for (var j = 0; j < dist.GetLength(1); j++)
            {
                dist[i, j] = 1 - ((1 - dist[i, j]) * dets[j].Score);
            }
        }
    }

    private static List<STrack> JoinStracks(List<STrack> a, List<STrack> b)
    {
        var ids = new HashSet<int>(a.Select(t => t.TrackId));
        var res = new List<STrack>(a);
        res.AddRange(b.Where(t => ids.Add(t.TrackId)));
        return res;
    }

    private static List<STrack> SubStracks(List<STrack> a, List<STrack> b)
    {
        var ids = new HashSet<int>(b.Select(t => t.TrackId));
        return [.. a.Where(t => !ids.Contains(t.TrackId))];
    }

    /// <summary>Track đang theo và track mất dấu chồng nhau (IoU &gt; 0,85): giữ cái sống lâu hơn.</summary>
    private static (List<STrack>, List<STrack>) RemoveDuplicates(List<STrack> a, List<STrack> b)
    {
        var dupA = new HashSet<int>();
        var dupB = new HashSet<int>();
        for (var i = 0; i < a.Count; i++)
        {
            for (var j = 0; j < b.Count; j++)
            {
                if (1 - Iou(a[i].Box, b[j].Box) < 0.15)
                {
                    var ta = a[i].FrameId - a[i].StartFrame;
                    var tb = b[j].FrameId - b[j].StartFrame;
                    if (ta > tb)
                    {
                        dupB.Add(j);
                    }
                    else
                    {
                        dupA.Add(i);
                    }
                }
            }
        }

        return ([.. a.Where((_, i) => !dupA.Contains(i))], [.. b.Where((_, i) => !dupB.Contains(i))]);
    }
}
