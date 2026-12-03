// apg-replay: chạy lại kịch bản .jsonl qua engine MVP-1 (ô đỗ, vé, lượt rời, đếm cửa, chấm điểm, cảnh báo).
//   apg-replay tools/Replay/scenarios                     chạy mọi kịch bản trong thư mục
//   apg-replay a.jsonl b.jsonl --set ThetaLow=0.3 --set R8NoExit=0.3   thử tham số khác
//   apg-replay scenarios --quiet                          chỉ in tổng kết
// Mã thoát 1 nếu có kịch bản trượt dòng "expect". Định dạng: xem src/Apg.Core/Replay/ScenarioRunner.cs.
using Apg.Core.Parking;
using Apg.Core.Replay;

var sets = new List<string>();
var paths = new List<string>();
var quiet = false;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--set" && i + 1 < args.Length)
    {
        sets.Add(args[++i]);
    }
    else if (args[i] == "--quiet")
    {
        quiet = true;
    }
    else
    {
        paths.Add(args[i]);
    }
}

if (paths.Count == 0)
{
    Console.WriteLine("Dùng: apg-replay <thư mục|file.jsonl>... [--set Tên=giá_trị]... [--quiet]");
    return 2;
}

var scorer = ScenarioRunner.ApplyOverrides(new DepartureScorer(), sets);
var files = paths.SelectMany(p => Directory.Exists(p) ? Directory.GetFiles(p, "*.jsonl").Order(StringComparer.Ordinal) : (IEnumerable<string>)[p]).ToList();
var failed = 0;
foreach (var f in files)
{
    var r = ScenarioRunner.Run(File.ReadLines(f), scorer);
    var text = ScenarioRunner.Format(r, Path.GetFileName(f));
    Console.Write(quiet ? string.Join('\n', text.Split('\n').Where(l => l.StartsWith("==", StringComparison.Ordinal) || l.StartsWith("   tổng", StringComparison.Ordinal) || l.StartsWith("   kiểm", StringComparison.Ordinal) || l.StartsWith("     -", StringComparison.Ordinal))) + "\n" : text);
    failed += r.Failures.Count > 0 ? 1 : 0;
}

Console.WriteLine($"\n{files.Count - failed}/{files.Count} kịch bản đạt{(sets.Count > 0 ? " với " + string.Join(", ", sets) : "")}.");
return failed > 0 ? 1 : 0;
