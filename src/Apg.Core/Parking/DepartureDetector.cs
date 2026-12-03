using Apg.Core.Geometry;

namespace Apg.Core.Parking;

/// <summary>Vạch ra trên mặt đất (mét) với phía "ra ngoài" theo quy ước 06: "right" = pháp tuyến (-dy, dx).</summary>
public sealed record ExitLine(string Id, Pt A, Pt B, bool OutIsRight)
{
    /// <summary>Véc-tơ đơn vị chỉ ra ngoài.</summary>
    public Pt OutNormal
    {
        get
        {
            var dx = B.X - A.X;
            var dy = B.Y - A.Y;
            var len = Math.Sqrt((dx * dx) + (dy * dy));
            var s = OutIsRight ? 1 : -1;
            return new Pt(-dy / len * s, dx / len * s);
        }
    }

    /// <summary>Khoảng cách có dấu tới vạch: dương là phía ngoài.</summary>
    public double Side(Pt p)
    {
        var n = OutNormal;
        return ((p.X - A.X) * n.X) + ((p.Y - A.Y) * n.Y);
    }

    /// <summary>Đoạn p→q có cắt đoạn vạch (không chỉ đường thẳng kéo dài) hay không.</summary>
    public bool Crosses(Pt p, Pt q) => Polygon.SegmentsIntersect(p, q, A, B);
}

/// <summary>Một mẫu vị trí của track xe trên mặt đất.</summary>
public sealed record TrackPoint(DateTimeOffset Ts, Pt Ground);

/// <param name="FirstOutAt">t_first_out: lúc bắt đầu chuyển động hướng ra ngoài liên tục (tính độ trễ cảnh báo).</param>
public sealed record Departure(string TrackId, string ExitLineId, DateTimeOffset FirstOutAt, DateTimeOffset CrossedAt, double DistanceFromStartM);

/// <summary>
/// Xác nhận xe rời đi (docs/tech/03 mục 3.6): track xe vượt vạch ra theo hướng ra ngoài, có thành phần vận tốc
/// hướng ra &gt; 0,3 m/s kéo dài ≥ 1,5 s, và đã đi ≥ 3 m từ chỗ bắt đầu. Vận tốc làm mượt trên 1 s.
/// Một track chỉ sinh tối đa một lượt rời.
/// </summary>
public sealed class DepartureDetector(IReadOnlyList<ExitLine> exits)
{
    private readonly Dictionary<string, List<TrackPoint>> _tracks = new(StringComparer.Ordinal);
    private readonly HashSet<string> _done = new(StringComparer.Ordinal);

    public double MinOutSpeed { get; init; } = 0.3;

    public TimeSpan MinOutDuration { get; init; } = TimeSpan.FromSeconds(1.5);

    public double MinDistanceM { get; init; } = 3;

    public Departure? Update(string trackId, TrackPoint p)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (_done.Contains(trackId))
        {
            return null;
        }

        if (!_tracks.TryGetValue(trackId, out var pts))
        {
            _tracks[trackId] = pts = [];
        }

        pts.Add(p);
        if (pts.Count < 2)
        {
            return null;
        }

        var prev = pts[^2];
        foreach (var exit in exits)
        {
            if (!exit.Crosses(prev.Ground, p.Ground) || exit.Side(p.Ground) <= 0 || exit.Side(prev.Ground) > 0)
            {
                continue;
            }

            var firstOut = SustainedOutwardStart(pts, exit);
            var dist = Dist(pts[0].Ground, p.Ground);
            if (firstOut is { } t && p.Ts - t >= MinOutDuration && dist >= MinDistanceM)
            {
                _done.Add(trackId);
                _tracks.Remove(trackId);
                return new Departure(trackId, exit.Id, t, p.Ts, Math.Round(dist, 2));
            }
        }

        return null;
    }

    public void Forget(string trackId) => _tracks.Remove(trackId);

    /// <summary>Đi ngược từ mẫu cuối: lúc sớm nhất mà vận tốc hướng ra (làm mượt 1 s) vẫn liên tục &gt; ngưỡng.</summary>
    private DateTimeOffset? SustainedOutwardStart(List<TrackPoint> pts, ExitLine exit)
    {
        var n = exit.OutNormal;
        DateTimeOffset? start = null;
        for (var i = pts.Count - 1; i >= 1; i--)
        {
            // Mẫu cách i khoảng 1 s về trước để làm mượt.
            var j = i - 1;
            while (j > 0 && pts[i].Ts - pts[j].Ts < TimeSpan.FromSeconds(1))
            {
                j--;
            }

            var dt = (pts[i].Ts - pts[j].Ts).TotalSeconds;
            if (dt <= 0)
            {
                break;
            }

            var v = (((pts[i].Ground.X - pts[j].Ground.X) * n.X) + ((pts[i].Ground.Y - pts[j].Ground.Y) * n.Y)) / dt;
            if (v <= MinOutSpeed)
            {
                break;
            }

            start = pts[j].Ts;
        }

        return start;
    }

    private static double Dist(Pt a, Pt b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
}
