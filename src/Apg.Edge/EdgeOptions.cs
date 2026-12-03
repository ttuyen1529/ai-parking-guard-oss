namespace Apg.Edge;

/// <summary>Cấu hình mục "Apg" trong appsettings.json.</summary>
public sealed class EdgeOptions
{
    /// <summary>Thư mục dữ liệu. Windows: %ProgramData%\AIParkingGuard; dev: ./.apg-data.</summary>
    public string DataDir { get; set; } = DefaultDataDir();

    public string Urls { get; set; } = "http://0.0.0.0:8640";

    /// <summary>Thư mục web/dist. Mặc định wwwroot cạnh apg-edge (bộ cài chép vào); dev: trỏ tới web/dist.</summary>
    public string? WebRoot { get; set; }

    /// <summary>Tắt kết nối đầu ghi (dùng trong test API).</summary>
    public bool DisableDeviceConnections { get; set; }

    /// <summary>apg-vision (MVP-1, TUY-115): tiến trình con cho mỗi camera bật AI.</summary>
    public VisionOptions Vision { get; set; } = new();

    public string DbPath => Path.Combine(DataDir, "data", "apg.db");

    public string MediaDir => Path.Combine(DataDir, "media");

    public string ConfigDir => Path.Combine(DataDir, "config");

    private static string DefaultDataDir() =>
        OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AIParkingGuard")
            : Path.Combine(Directory.GetCurrentDirectory(), ".apg-data");
}

/// <summary>Mục "Apg:Vision". Mặc định chạy <c>apg-vision(.exe)</c> cạnh apg-edge (bộ cài chép vào); dev trỏ tới DLL qua <c>dotnet</c>.</summary>
public sealed class VisionOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>Lệnh chạy. Null: <c>apg-vision.exe</c> (Windows) hoặc <c>apg-vision</c> cạnh apg-edge. Dev: "dotnet".</summary>
    public string? Command { get; set; }

    /// <summary>Tham số đặt trước "serve" (dev: đường dẫn apg-vision.dll).</summary>
    public string[] PrefixArgs { get; set; } = [];

    /// <summary>Thư mục mô hình. Null: <c>models</c> cạnh apg-edge.</summary>
    public string? ModelsDir { get; set; }

    /// <summary>vision-config.json do <c>apg-vision autoconfig</c> sinh. Null: <c>config/vision-config.json</c> trong DataDir.</summary>
    public string? ConfigPath { get; set; }

    /// <summary>Giải mã phần cứng cho apg-vision: none | d3d11va | auto (xem apg-vision README).</summary>
    public string HwAccel { get; set; } = "none";

    /// <summary>Giới hạn CPU của mỗi apg-vision (Job Object, % tổng CPU máy). 0 = không giới hạn (docs/tech/07 mục 7.3).</summary>
    public int CpuLimitPercent { get; set; } = 50;

    public double RestartDelaySeconds { get; set; } = 2;

    public double MaxRestartDelaySeconds { get; set; } = 30;
}
