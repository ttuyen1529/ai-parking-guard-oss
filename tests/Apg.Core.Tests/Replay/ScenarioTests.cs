using Apg.Core.Parking;
using Apg.Core.Replay;

namespace Apg.Core.Tests.Replay;

/// <summary>Mọi kịch bản trong tools/Replay/scenarios phải đạt dòng "expect" của nó.</summary>
public sealed class ScenarioTests
{
    public static TheoryData<string> Files()
    {
        var data = new TheoryData<string>();
        foreach (var f in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "scenarios"), "*.jsonl").Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetFileName(f));
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Scenario_MeetsExpectations(string file)
    {
        var r = ScenarioRunner.Run(File.ReadLines(Path.Combine(AppContext.BaseDirectory, "scenarios", file)));
        Assert.True(r.Failures.Count == 0, ScenarioRunner.Format(r, file));
    }

    [Fact]
    public void Overrides_ChangeOutcome()
    {
        var lines = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "scenarios", "02-nguoi-la-lay-xe.jsonl")).ToList();
        // Nâng ngưỡng cảnh báo lên 0,9: cùng kịch bản chỉ còn thông báo mềm.
        var r = ScenarioRunner.Run(lines, ScenarioRunner.ApplyOverrides(new DepartureScorer(), ["AlertAt=0.9"]));
        Assert.Equal(1, r.Decisions.GetValueOrDefault("notice"));
        Assert.Throws<FormatException>(() => ScenarioRunner.ApplyOverrides(new DepartureScorer(), ["KhongCo=1"]));
    }
}
