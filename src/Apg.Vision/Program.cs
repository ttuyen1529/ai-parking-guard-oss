// apg-vision (MVP-1): chuỗi xử lý từ khung hình tới cảnh báo. Xem src/Apg.Vision/README.md.
//   apg-vision info
//   apg-vision verify-reference [--reference research/reference] [--models models] [--images research/reference/images]
//   apg-vision run --source clip.mp4|rtsp://... --layout layout.json [--fps 6] [--model int8|fp32] [--out dir] [--max-width 960]
//   apg-vision bench --source clip.mp4 [--frames 100]
//   apg-vision serve --camera <id> --layout layout.json [--config vision-config.json]   (tiến trình con của apg-edge, nguồn ở APG_SOURCE)
//   apg-vision autoconfig [--cameras 1] [--load-threads 0] [--out vision-config.json]   (TUY-117, lúc cài)
using System.Globalization;
using Apg.Vision;
using Apg.Vision.Inference;
using Apg.Vision.Reference;

var opts = Cli.Parse(args.Skip(1));
var cmd = args.Length > 0 ? args[0] : "help";
var repo = Cli.FindRepoRoot();
switch (cmd)
{
    case "info":
        Console.WriteLine($"OpenVINO {OpenVinoNativeBackend.Version()}, thiết bị: {string.Join(", ", OpenVinoNativeBackend.AvailableDevices())}");
        Console.WriteLine($"ffmpeg: {(Apg.Vision.Video.FfmpegFrameSource.Available() ? Apg.Vision.Video.FfmpegFrameSource.Tool("ffmpeg") : "KHÔNG CÓ")}");
        Console.WriteLine($"Máy: {Environment.OSVersion}, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}, {Environment.ProcessorCount} luồng CPU");
        return 0;

    case "verify-reference":
    {
        var refDir = opts.Get("reference", Path.Combine(repo, "research", "reference"));
        var lines = ReferenceCheck.Run(refDir, opts.Get("models", Path.Combine(repo, "models")),
            opts.Get("images", Path.Combine(repo, "research", "reference", "images")), opts.Get("device", "CPU"), Console.Out);
        Console.Write(ReferenceCheck.Format(lines));
        return lines.All(l => l.Ok) ? 0 : 1;
    }

    case "run":
        return VisionRunner.Run(opts, repo);

    case "bench":
        return Bench.Run(opts, repo);

    case "autoconfig":
        return AutoConfigRunner.Run(opts, repo);

    case "serve":
        return VisionServe.Run(opts, repo);

    default:
        Console.WriteLine("Dùng: apg-vision info | verify-reference | run --source <file|rtsp> --layout <json> | bench --source <file> | autoconfig");
        return 2;
}

namespace Apg.Vision
{
    internal sealed class Cli
    {
        private readonly Dictionary<string, string> _v = new(StringComparer.Ordinal);

        public static Cli Parse(IEnumerable<string> args)
        {
            var c = new Cli();
            var list = args.ToList();
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].StartsWith("--", StringComparison.Ordinal))
                {
                    var key = list[i][2..];
                    c._v[key] = i + 1 < list.Count && !list[i + 1].StartsWith("--", StringComparison.Ordinal) ? list[++i] : "true";
                }
            }

            return c;
        }

        public string Get(string key, string def) => _v.TryGetValue(key, out var v) ? v : def;

        public string? Get(string key) => _v.GetValueOrDefault(key);

        public double Get(string key, double def) => _v.TryGetValue(key, out var v) ? double.Parse(v, CultureInfo.InvariantCulture) : def;

        public bool Has(string key) => _v.ContainsKey(key);

        /// <summary>Gốc repo (chứa ApgGuard.slnx) tính từ thư mục hiện tại đi lên, để mặc định models/ và research/.</summary>
        public static string FindRepoRoot()
        {
            for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d is not null; d = d.Parent)
            {
                if (File.Exists(Path.Combine(d.FullName, "ApgGuard.slnx")))
                {
                    return d.FullName;
                }
            }

            return Directory.GetCurrentDirectory();
        }
    }
}
