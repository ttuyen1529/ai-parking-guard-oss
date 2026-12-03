# 09. Cấu trúc repo cho MVP-0

> Linear: TUY-106 (dựng repo và khung dự án). Một repository GitHub, ví dụ `ai-parking-guard`, gồm solution .NET cho runtime tại quán, web app, và thư mục `research/` Python cho mô hình.

## 9.1 Cây thư mục

```text
ai-parking-guard/
├── README.md
├── ApgGuard.sln
├── Directory.Build.props        # net10.0, nullable, TreatWarningsAsErrors, analyzers
├── Directory.Packages.props     # quản lý phiên bản NuGet tập trung
├── global.json                  # ghim SDK .NET 10
├── THIRD_PARTY_LICENSES.md      # sinh tự động, CI chặn GPL/AGPL
├── contracts/
│   ├── openapi.json             # sinh từ Apg.Edge, commit để web/ và Android dùng chung
│   └── ws-events.schema.json    # JSON Schema cho tin WebSocket (06 mục 6.6)
├── src/
│   ├── Apg.Core/                # thư viện thuần, không I/O: dễ test, dùng lại ở Linux/replay
│   │   ├── Events/              # NvrEvent, DoorExit, TrackUpdate, SlotObservation
│   │   ├── Schedule/            # tính armed
│   │   ├── Rules/               # R0Intrusion.cs (MVP-0); R1, R6, R8, Scoring (MVP-1)
│   │   ├── Tickets/             # SlotStateMachine, TicketStateMachine (MVP-1)
│   │   ├── Alerts/              # AlertManager: gộp trùng, cấp độ, vòng đời, shadow
│   │   └── Text/TitlesVi.cs     # câu tiêu đề tiếng Việt
│   ├── Apg.Connectors/
│   │   ├── IDeviceConnector.cs
│   │   ├── Multipart/           # parser multipart dài hạn trên PipeReader
│   │   ├── Hikvision/           # ISAPI alertStream, snapshot, probe
│   │   ├── Dahua/               # eventManager attach, snapshot, probe
│   │   ├── Onvif/               # SOAP tối giản, WS-Discovery, PullPoint
│   │   └── Discovery/           # quét subnet
│   ├── Apg.Edge/                # dịch vụ Windows: Generic Host + Kestrel
│   │   ├── Program.cs           # UseWindowsService, DI, Serilog
│   │   ├── Api/                 # Minimal API theo nhóm: Auth, Site, Schedule, Devices, Cameras,
│   │   │                        # Alerts, Incidents, Media, Settings, Commissioning, Health, Data
│   │   ├── Api/Contracts/       # record DTO = nguồn của openapi.json
│   │   ├── Realtime/            # WebSocket /api/v1/stream, seq, resync
│   │   ├── Db/                  # Dapper repo, MigrationRunner, Migrations/0001_init.sql
│   │   ├── Media/               # MediaStore (AES-GCM + DPAPI), SignedUrl, RetentionJob
│   │   ├── Health/              # HealthMonitor, VisionSupervisor (MVP-1), Heartbeat (theo gói)
│   │   ├── Channels/            # CounterChannel; TelegramChannel (đang chờ, tắt)
│   │   └── wwwroot/             # web/dist được chép vào lúc build
│   ├── Apg.Vision/              # MVP-1: tiến trình con apg-vision (chưa làm ở MVP-0)
│   ├── Apg.Platform/            # IPlatform: DPAPI, Job Object, power plan, âm thanh; Windows + Linux
│   └── Apg.Tray/                # WinForms NotifyIcon, NAudio, WebSocket tới 127.0.0.1:8640
├── tests/
│   ├── Apg.Core.Tests/          # lịch, R0, AlertManager với FakeTimeProvider
│   ├── Apg.Connectors.Tests/    # parser trên fixture thật
│   ├── Apg.Edge.Tests/          # API qua WebApplicationFactory + FakeNvr
│   └── fixtures/
│       ├── hikvision/           # alertStream thật đã ghi, theo model/firmware
│       ├── dahua/
│       └── onvif/
├── tools/
│   ├── FakeNvr/                 # ASP.NET Core giả lập ISAPI + Dahua CGI, phát lại fixture
│   ├── Capture/                 # CLI ghi luồng sự kiện thật ở pha khảo sát (1 file .exe tự chạy)
│   └── LoadGen/                 # giả lập tải CPU của phần mềm bán hàng
├── web/                         # Preact + TypeScript + Vite
│   ├── package.json
│   ├── src/
│   │   ├── api/                 # client sinh từ contracts/openapi.json + ws.ts
│   │   ├── surfaces/
│   │   │   ├── counter/         # màn hình quầy
│   │   │   ├── setup/           # trình cài đặt, vẽ vùng, nghiệm thu
│   │   │   └── owner/           # lịch, cài đặt, lịch sử, xuất clip
│   │   ├── components/          # ZoneEditor (canvas), AlertCard, StatusBanner...
│   │   └── i18n/vi.json
│   └── tests/e2e/               # Playwright với FakeNvr
├── research/                    # Python, CHỈ chạy ở máy của đội, không vào bộ cài
│   ├── pyproject.toml           # uv; torch, yolox, torchreid, nncf, onnx, onnxruntime-openvino
│   ├── train/                   # fine-tune YOLOX, OSNet
│   ├── quantize/                # NNCF PTQ → ONNX QDQ INT8
│   ├── export/                  # xuất ONNX + meta.json + SHA-256
│   └── bench/                   # đo trên PC mẫu, so CPU INT8 với iGPU FP16
├── packaging/
│   └── windows/
│       ├── Product.wxs          # WiX v5: ServiceInstall, Run key cho tray, firewall Private
│       └── build.ps1            # build web → dotnet publish (R2R, self-contained) → ký số → MSI
└── .github/
    └── workflows/
        ├── ci.yml               # dotnet build/test (windows-latest + ubuntu), web lint/test, kiểm openapi.json khớp, kiểm giấy phép
        └── release.yml          # build MSI có ký số khi có tag v*
```

MVP-1 thêm vào `src/Apg.Vision/`: `VideoWorker.cs` (FFmpeg, D3D11VA, khung I khi nhàn), `Motion.cs`, `PacketRingBuffer.cs`, `Inference/IInferenceBackend.cs` (+ `OrtOpenVinoBackend`, `OpenVinoNativeBackend`), `Detector.cs`, `ByteTrack.cs`, `Reid.cs`, `Geometry.cs`, `Ipc/` (named pipe + MessagePack). Thêm `tools/Replay/` và thư mục `models/` (ngoài git, tải theo manifest).

## 9.2 Quy ước

- **.NET:** `TreatWarningsAsErrors`, nullable bật, analyzer mặc định + `Meziantou.Analyzer`. `Apg.Core` không được tham chiếu I/O, mạng hay thời gian thật (dùng `TimeProvider`).
- **Hiệu năng:** đường nóng (parser sự kiện, xử lý khung) không cấp phát mỗi lần gọi; dùng `ArrayPool`, `Span<T>`. Benchmark bằng BenchmarkDotNet cho parser và tiền xử lý.
- **Giấy phép:** chỉ nhận phụ thuộc MIT/Apache/BSD/LGPL liên kết động. FFmpeg build bản LGPL, không có `--enable-gpl` hay `--enable-nonfree`. CI kiểm danh sách NuGet và npm.
- **Hợp đồng trước:** đổi API thì sửa record trong `Api/Contracts/`, chạy `dotnet run --project src/Apg.Edge -- export-openapi`, commit `contracts/openapi.json`. CI báo lỗi nếu file không khớp. Web sinh client bằng `npm run gen:api`.
- **Chạy dev không cần thiết bị:** `dotnet run --project tools/FakeNvr` + `dotnet run --project src/Apg.Edge -- --dev` (chạy như ứng dụng console, không cần cài dịch vụ). Dev được trên macOS/Linux nhờ `Apg.Platform`.
- **Mô hình:** `research/export` sinh `models/<tên>/<phiên bản>/{model.onnx, meta.json}`. Runtime kiểm SHA-256 trong `meta.json` trước khi nạp.
- **Nhánh:** `main` luôn chạy được; nhánh tính năng theo mã Linear, ví dụ `tuy-107-hikvision-connector`.

## 9.3 Thứ tự làm MVP-0 (khớp Linear)

```mermaid
gantt
  dateFormat YYYY-MM-DD
  title MVP-0 (15/12/2026 – 11/01/2027)
  section Nền
  TUY-106 Solution .NET, CI, Kestrel, DB      :a1, 2026-12-15, 3d
  section Đầu ghi
  TUY-107 Hikvision connector                :a2, after a1, 4d
  TUY-108 Dahua connector                    :a3, after a1, 4d
  TUY-109 ONVIF dò + pull-point              :a4, after a2, 4d
  section Luật và cảnh báo
  R0 + lịch + alert manager                  :a5, after a2, 3d
  TUY-111 Tray chuông + màn hình quầy        :a6, after a5, 3d
  section Giao diện
  TUY-110 Web: thêm camera, vẽ vùng, lịch     :a7, after a1, 9d
  section Vận hành
  TUY-112 Health + trạng thái suy giảm       :a8, after a5, 3d
  TUY-113 MSI WiX, dịch vụ, ký số            :a9, after a6, 3d
  section Pilot
  TUY-114 Pilot 5 quán (2 tuần, chạy sang MVP-1) :a10, 2027-01-05, 14d
```

Fixture từ pha khảo sát (TUY-100) là điều kiện để làm TUY-107/108 đúng: mỗi quán khảo sát nên chạy `tools/Capture` 10 phút để ghi luồng sự kiện thật của đầu ghi. Song song với MVP-0, `research/` bắt đầu fine-tune và đo YOLOX trên dữ liệu TUY-102 để MVP-1 có mô hình ngay từ 12/01/2027.
