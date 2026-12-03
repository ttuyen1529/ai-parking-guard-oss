using Apg.Core.Geometry;
using Apg.Core.Parking;

namespace Apg.Core.Tests.Parking;

public sealed class OwnerAssociatorTests
{
    [Fact]
    public void RiderWhoStepsOff_IsOwner_PasserByIsNot()
    {
        var a = new OwnerAssociator();
        var bike = new Pt(2, 2);
        a.OnTicketOpened("t1", bike, tStop: 5);
        for (var t = 0.0; t <= 25; t += 0.2)
        {
            var persons = new List<(string, Pt)>();
            if (t >= 5)
            {
                // chủ bước xuống lúc 5 s, đứng 2 s rồi đi về phía cửa (x giảm)
                persons.Add(("owner", t < 7 ? new Pt(2.4, 2) : new Pt(2.4 - ((t - 7) * 1.2), 2)));
            }

            // người đi ngang qua (1,1 m/s) cách xe 1,2 m, không dừng
            persons.Add(("walker", new Pt(-8 + (t * 1.1), 3.2)));
            a.OnPersons(t, persons);
            foreach (var r in a.Tick(t))
            {
                Assert.Equal("t1", r.TicketId);
                Assert.Equal(["owner"], r.Owners.Select(o => o.PersonId));
                return;
            }
        }

        Assert.Fail("không có kết quả");
    }

    [Fact]
    public void NobodyNear_IsUnknown()
    {
        var a = new OwnerAssociator();
        a.OnTicketOpened("t1", new Pt(0, 0), tStop: 0);
        for (var t = 0.0; t <= 20; t += 0.5)
        {
            a.OnPersons(t, [("far", new Pt(5, 5))]);
            if (a.Tick(t) is [var r])
            {
                Assert.False(r.Known);
                return;
            }
        }

        Assert.Fail("không có kết quả");
    }

    [Fact]
    public void TwoBikesStopTogether_EachGetsItsOwnRider()
    {
        var a = new OwnerAssociator();
        a.OnTicketOpened("A", new Pt(0, 0), 0);
        a.OnTicketOpened("B", new Pt(1.6, 0), 0);
        IReadOnlyList<OwnerAssignment> res = [];
        for (var t = 0.0; t <= 20; t += 0.2)
        {
            // người của A đứng giữa hai xe một lúc (gần B hơn lúc đầu) rồi đi; Hungarian phải tách đúng nhờ "sinh cạnh xe" và tách sớm
            a.OnPersons(t, [("pa", new Pt(0.3 + Math.Min(t, 2) * 0.1, -0.2 - (t > 3 ? (t - 3) : 0))), ("pb", new Pt(1.9, 0.3 + (t > 4 ? (t - 4) : 0)))]);
            if (a.Tick(t) is { Count: > 0 } r)
            {
                res = r;
                break;
            }
        }

        Assert.Equal(2, res.Count);
        Assert.Equal("pa", res.Single(r => r.TicketId == "A").Owners.Single().PersonId);
        Assert.Equal("pb", res.Single(r => r.TicketId == "B").Owners.Single().PersonId);
    }

    [Fact]
    public void TwoRiders_BothOwners()
    {
        var a = new OwnerAssociator();
        a.OnTicketOpened("t", new Pt(0, 0), 0);
        for (var t = 0.0; t <= 20; t += 0.2)
        {
            var leave = t > 2 ? (t - 2) * 1.1 : 0;
            a.OnPersons(t, [("r1", new Pt(0.3, -leave)), ("r2", new Pt(-0.3, -leave))]);
            if (a.Tick(t) is [var r])
            {
                Assert.Equal(["r1", "r2"], r.Owners.Select(o => o.PersonId).Order(StringComparer.Ordinal));
                return;
            }
        }

        Assert.Fail("không có kết quả");
    }

    /// <summary>
    /// Đo tỷ lệ gán đúng trên kịch bản tổng hợp có nhãn (seed cố định), để chỉnh trọng số và làm hồi quy. Không thay cho đo trên
    /// clip quán (TUY-120 "xong khi"): chuyển động người thật khác xa mô hình đơn giản này.
    /// </summary>
    [Fact]
    public void SyntheticScenarios_AssignmentRates()
    {
        var m = OwnerScenarioBench.Run(seed: 1, scenarios: 400);
        Console.WriteLine(m + " | nhầm: " + string.Join(", ", OwnerScenarioBench.WrongKinds.Select(kv => $"{kv.Key} {kv.Value}")));
        Assert.True(m.CorrectRate >= 0.9, m.ToString());
        Assert.True(m.WrongOwnerRate <= 0.05, m.ToString());
    }
}

/// <summary>Bộ sinh kịch bản gán chủ có nhãn (dùng trong test và để in số đo).</summary>
public static class OwnerScenarioBench
{
    public sealed record Metrics(int Tickets, int Correct, int WrongOwner, int MissedOwner, int UnknownCorrect)
    {
        public double CorrectRate => (double)Correct / Tickets;

        public double WrongOwnerRate => (double)WrongOwner / Tickets;

        public override string ToString() =>
            $"{Tickets} vé: đúng {CorrectRate:P1} (trong đó không chủ đúng là unknown {UnknownCorrect}), gán nhầm người {WrongOwnerRate:P1}, sót chủ {(double)MissedOwner / Tickets:P1}";
    }

    /// <summary>
    /// Mỗi kịch bản: 1–2 xe dừng gần nhau (cách 0,9–2,5 m, lệch 0–4 s); mỗi xe 1–2 người bước xuống, đứng 0,5–4 s rồi đi về cửa,
    /// 10% xe có chủ đi khuất ngay (không thấy track, đúng là "không biết chủ"); 0–3 người qua đường cắt ngang bãi, một số đi sát xe;
    /// 20% có người đứng chờ cạnh xe từ trước đến sau. Nhiễu vị trí σ = 0,15 m, mất 15% khung mỗi track, 5 fps.
    /// </summary>
    public static IDictionary<string, int> WrongKinds { get; } = new Dictionary<string, int>(StringComparer.Ordinal);

    public static Metrics Run(int seed, int scenarios)
    {
        var rng = new Random(seed);
        int tickets = 0, correct = 0, wrong = 0, missed = 0, unknownOk = 0;
        double N(double s) => s * Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
        for (var sc = 0; sc < scenarios; sc++)
        {
            var a = new OwnerAssociator();
            var paths = new Dictionary<string, Func<double, Pt?>>(StringComparer.Ordinal);
            var truth = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var nBikes = rng.NextDouble() < 0.4 ? 2 : 1;
            var gap = 0.9 + (rng.NextDouble() * 1.6);
            for (var b = 0; b < nBikes; b++)
            {
                var pos = new Pt(b * gap, 0);
                var tStop = 5 + (b == 1 ? rng.NextDouble() * 4 : 0);
                var tid = $"s{sc}b{b}";
                a.OnTicketOpened(tid, pos, tStop);
                truth[tid] = new HashSet<string>(StringComparer.Ordinal);
                if (rng.NextDouble() < 0.1)
                {
                    continue; // chủ đi khuất ngay
                }

                var riders = rng.NextDouble() < 0.3 ? 2 : 1;
                for (var k = 0; k < riders; k++)
                {
                    var id = $"{tid}r{k}";
                    truth[tid].Add(id);
                    var side = (k == 0 ? 1 : -1) * (0.25 + (rng.NextDouble() * 0.35));
                    var stand = 0.5 + (rng.NextDouble() * 3.5);
                    var dir = Math.Atan2(-1, -0.3 + (rng.NextDouble() * 0.6)) + N(0.3); // về phía cửa (y âm)
                    var speed = 0.8 + (rng.NextDouble() * 0.6);
                    var start = tStop + (rng.NextDouble() * 1.0);
                    paths[id] = t => t < start ? null
                        : t < start + stand ? new Pt(pos.X + side, pos.Y + 0.2)
                        : new Pt(pos.X + side + (Math.Cos(dir) * speed * (t - start - stand)), pos.Y + 0.2 + (Math.Sin(dir) * speed * (t - start - stand)));
                }
            }

            var walkers = rng.Next(0, 4);
            for (var w = 0; w < walkers; w++)
            {
                var y = -1.5 + (rng.NextDouble() * 3);
                var t0 = rng.NextDouble() * 20;
                var v = (rng.NextDouble() < 0.5 ? 1 : -1) * (0.9 + (rng.NextDouble() * 0.6));
                var x0 = v > 0 ? -6 : 8;
                paths[$"s{sc}w{w}"] = t => t < t0 ? null : new Pt(x0 + (v * (t - t0)), y);
            }

            if (rng.NextDouble() < 0.2)
            {
                var wait = new Pt((rng.NextDouble() * gap * (nBikes - 1)) + 0.9, 0.6);
                paths[$"s{sc}wait"] = _ => wait;
            }

            var done = new List<OwnerAssignment>();
            for (var t = 0.0; t <= 40 && done.Count < nBikes; t += 0.2)
            {
                var obs = new List<(string, Pt)>();
                foreach (var (id, f) in paths)
                {
                    if (f(t) is { } p && rng.NextDouble() >= 0.15)
                    {
                        obs.Add((id, new Pt(p.X + N(0.15), p.Y + N(0.15))));
                    }
                }

                a.OnPersons(t, obs);
                done.AddRange(a.Tick(t));
            }

            foreach (var r in done)
            {
                tickets++;
                var got = r.Owners.Select(o => o.PersonId).ToHashSet(StringComparer.Ordinal);
                var want = truth[r.TicketId];
                if (got.SetEquals(want))
                {
                    correct++;
                    unknownOk += want.Count == 0 ? 1 : 0;
                }

                if (got.Except(want).Any())
                {
                    wrong++;
                    foreach (var x in got.Except(want))
                    {
                        var kind = x.Contains("wait", StringComparison.Ordinal) ? "người chờ" : x.Contains('w', StringComparison.Ordinal) && !x.Contains('r', StringComparison.Ordinal) ? "người qua đường" : "người của xe khác";
                        WrongKinds[kind] = (WrongKinds.TryGetValue(kind, out var c) ? c : 0) + 1;
                    }
                }
                else if (want.Except(got).Any())
                {
                    missed++;
                }
            }
        }

        return new Metrics(tickets, correct, wrong, missed, unknownOk);
    }
}
