# 07. Công nghệ, đóng gói, cập nhật, giám sát, quyền riêng tư

> Linear: TUY-105 (giấy phép), TUY-112 (giám sát sức khỏe), TUY-113 (bộ cài Windows), TUY-127 (lưu trữ và che vùng), TUY-139 (OTA).

## 7.1 Lựa chọn công nghệ

**Nguyên tắc (Tuyển chốt 21/11/2026):** phần chạy ở quán phải hiệu năng tốt nhất vì chạy trên máy cũ của khách. Vì vậy **runtime tại quán viết bằng .NET (C#)**, còn **Python chỉ dùng ở máy của đội** để huấn luyện, lượng tử hóa, xuất mô hình và đo đạc. Ranh giới giữa hai bên là file mô hình **ONNX** kèm `meta.json`.

### Runtime tại quán

| Lớp | Chọn | Lý do | Đã cân nhắc và bỏ |
|---|---|---|---|
| Ngôn ngữ, runtime | **C# trên .NET 10 (LTS)**, publish self-contained, ReadyToRun | Không có GIL, GC hiện đại, khởi động nhanh, một bộ cài không cần cài thêm gì; chạy được cả Linux cho bản mini PC | Python (nặng khi đóng gói, GIL, tốn RAM); C++ (nhanh nhất nhưng chậm làm, dễ lỗi bộ nhớ); Go/Rust (binding CV/ML kém hơn) |
| Native AOT | Chưa dùng ở MVP | Thư viện native (FFmpeg, ONNX Runtime) không lợi nhiều; ReadyToRun đủ nhanh. Xem lại ở P3 | |
| Dịch vụ Windows | `Microsoft.Extensions.Hosting.WindowsServices` (Generic Host, `BackgroundService`) | Dịch vụ thật, không cần lớp bọc; cấu hình tự khởi động lại bằng recovery của Windows | WinSW, NSSM |
| Đồng thời | `Task`, `System.Threading.Channels`, một luồng riêng mỗi camera | Đơn giản, không khóa, có back-pressure | Actor framework |
| HTTP client | `HttpClient` + `CredentialCache` (Digest), parser multipart trên `System.IO.Pipelines` | Luồng sự kiện dài hạn, cấp phát thấp | RestSharp |
| API | **ASP.NET Core Minimal API trên Kestrel**, `System.Text.Json` với `JsonNamingPolicy.SnakeCaseLower`, source generator | Nhanh, ít RAM, OpenAPI sinh bằng `Microsoft.AspNetCore.OpenApi` | gRPC (trình duyệt dùng khó) |
| WebSocket | WebSocket có sẵn của ASP.NET Core | | SignalR (thêm giao thức riêng, client nặng hơn) |
| DB | **SQLite** (WAL) qua `Microsoft.Data.Sqlite` + **Dapper**, migration SQL đánh số | SQL rõ ràng, nhanh, không cần ORM | EF Core (nặng hơn, khó kiểm soát truy vấn); Postgres |
| Video | **FFmpeg 7 bản LGPL** qua `Sdcb.FFmpeg` (hoặc `FFmpeg.AutoGen`), giải mã **D3D11VA** | Giải mã phần cứng H.264/H.265, remux clip không mã hóa lại. Bản LGPL liên kết động để không bị ràng buộc GPL | Media Foundation (khó với RTSP), GStreamer (đóng gói nặng), OpenCV VideoCapture (không kiểm soát được khung I, giải mã phần cứng) |
| Xử lý ảnh | **OpenCvSharp4** | Resize, homography, phép trừ nền | Emgu CV (giấy phép thương mại) |
| Suy luận | **API C của OpenVINO với mô hình IR** cho INT8 (v1.2); ONNX Runtime CPU EP cho FP32 và fallback; cả hai sau lớp `IInferenceBackend` | ORT + OpenVINO EP cho YOLOX INT8 sai kết quả (xem 03); IR trực tiếp đúng và nhanh nhất trên CPU Intel | DirectML EP (để dự phòng cho máy AMD/không có Intel), TensorRT (không có GPU NVIDIA ở quán) |
| Tracker | ByteTrack tự viết bằng C# | Thuật toán nhỏ, không có thư viện .NET tốt | |
| ONVIF | Client SOAP tối giản tự viết | Chỉ cần khoảng 8 thao tác | WCF / thư viện ONVIF .NET (nặng, ít bảo trì) |
| Mã hóa, bí mật | `System.Security.Cryptography.AesGcm`, `ProtectedData` (DPAPI) | Có sẵn trong .NET | |
| Log | `Microsoft.Extensions.Logging` + **Serilog** (JSON, xoay vòng 10 × 10 MB) | | |
| Tray | **WinForms `NotifyIcon`** (.NET 10), phát âm bằng **NAudio** (WASAPI), toast bằng Windows App Notifications | Nhỏ, cùng bộ cài, cùng ngôn ngữ | WPF/WinUI (nặng hơn cho một biểu tượng khay) |

### Giao diện và thiết bị khác

| Lớp | Chọn | Lý do | Đã cân nhắc và bỏ |
|---|---|---|---|
| Web app | **Preact + TypeScript + Vite** (dùng `preact/compat`, viết như React) | Màn hình quầy chạy trên điện thoại/tablet Android cũ: Preact khoảng 4 KB so với khoảng 45 KB của React, nhanh hơn trên máy yếu, mà vẫn viết như React | React (nặng hơn), Svelte (nhẹ nhưng khác cú pháp), Blazor WebAssembly (tải vài MB, chậm trên máy cũ) |
| CSS | CSS thuần với biến, không framework nặng | Ít byte, dễ làm chế độ tương phản cao ở quầy | |
| Kiểu dữ liệu FE | Sinh từ `contracts/openapi.json` bằng `openapi-typescript` | Một nguồn sự thật với các kiểu C# | |
| Android (P2) | Kotlin, Jetpack Compose, foreground service, ExoPlayer; suy luận (nếu có) bằng LiteRT/ONNX Runtime Mobile | | Flutter, .NET MAUI (nặng hơn trên máy cũ) |
| Cloud (theo gói) | ASP.NET Core + Postgres trên VPS tại VN, FCM cho push | Cùng ngôn ngữ với edge | Firebase toàn bộ (dữ liệu ra nước ngoài) |

### Nghiên cứu (chỉ trên máy của đội)

| Việc | Công cụ |
|---|---|
| Huấn luyện, fine-tune YOLOX, OSNet | Python 3.12, PyTorch, mã gốc YOLOX (Apache-2.0), torchreid (MIT) |
| Lượng tử hóa INT8 | **NNCF** post-training trên ONNX (QDQ), kiểm độ chính xác trước/sau |
| Xuất mô hình | `torch.onnx.export` (opset 17), kiểm bằng `onnxruntime` |
| Đo đạc | Script benchmark trên PC mẫu i3 gen 6, i5 gen 8; công cụ `benchmark_app` của OpenVINO |
| Gán nhãn | CVAT tự host |

## 7.2 Đóng gói và cài đặt trên Windows

**Đóng gói:** `dotnet publish -c Release -r win-x64 --self-contained -p:PublishReadyToRun=true`. Thư mục ứng dụng gồm `apg-edge.exe`, `apg-vision.exe`, `apg-tray.exe`, DLL native (ONNX Runtime + OpenVINO EP, FFmpeg LGPL, OpenCV), web app đã build, và mô hình mặc định. Ước tính 150–250 MB, phần lớn là thư viện OpenVINO và FFmpeg (cần đo). Không yêu cầu cài .NET riêng.

**Đã làm (TUY-115, 23/11/2026):** `packaging/windows/build.ps1` publish thêm `apg-vision` vào cùng thư mục `edge\` và kèm 3 gói
phụ thuộc lấy từ GitHub Release `models-0.1.0` của repo (không có trong git; `-DepsDir` để dùng bản có sẵn, `-NoVision` để
build bản MVP-0): mô hình IR FP32/INT8 + 4 ảnh mẫu cho autoconfig (`edge\models\`, 14,5 MB nén), OpenVINO 2026.4.1 tối thiểu
(runtime, IR frontend, plugin CPU/GPU/AUTO/HETERO, TBB; bỏ frontend ONNX/TF/PyTorch và plugin NPU ~100 MB vì PC mẫu không có NPU;
phẳng cạnh `apg-vision.exe`, 31 MB nén) và FFmpeg n8.1 **LGPL** shared của BtbN (`edge\ffmpeg\`, kèm LICENSE và nguồn, 69 MB nén).
Không dùng ONNX Runtime và OpenCV. MSI ra **180 MB**. Lần đầu có camera bật AI mà chưa có `config\vision-config.json`,
apg-edge chạy `apg-vision autoconfig` trên ảnh mẫu để chọn thiết bị/fps/ReID rồi mới khởi động apg-vision.

**Bộ cài:** **MSI bằng WiX Toolset v5** (`AIParkingGuard-x.y.z.msi`), ký số Authenticode để SmartScreen không chặn. MSI tự cài dịch vụ (`ServiceInstall`, khởi động tự động có trì hoãn, recovery: khởi động lại sau 5 s, 30 s, 60 s), nâng cấp bằng *major upgrade*, gỡ sạch. Tray đăng ký chạy khi đăng nhập qua `HKLM\...\Run` cho mọi người dùng.

**Bộ cài làm gì:**

1. Kiểm tra Windows 10 1909+ 64-bit, RAM ≥ 4 GB, ổ trống ≥ 10 GB.
2. Cài vào `C:\Program Files\AIParkingGuard\`.
3. Tạo `%ProgramData%\AIParkingGuard\` với quyền chỉ SYSTEM và Administrators.
4. Mở firewall cổng 8640 **chỉ cho mạng Private** (không mở cho Public).
5. Đặt Power Plan: không ngủ khi cắm điện, tắt "USB selective suspend"; nhắc bật "Restore on AC power loss" trong BIOS nếu máy hỗ trợ.
6. `apg-vision` tự đặt ưu tiên `BelowNormal` và tự vào một Job Object giới hạn CPU (mặc định 50% tổng) để không làm chậm phần mềm bán hàng; `apg-edge` giữ ưu tiên `Normal` để cảnh báo không bị trễ.
7. Mở trình duyệt `http://127.0.0.1:8640/setup` để bắt đầu trình cài đặt.

**Gỡ cài đặt:** hỏi có xóa dữ liệu không. Mặc định xóa toàn bộ media.

## 7.3 Cập nhật

| Pha | Cách |
|---|---|
| MVP-0, MVP-1 (pilot) | Người cài chạy file MSI mới (major upgrade, giữ dữ liệu, dịch vụ tự chạy migration khi khởi động). Có thể làm từ xa qua công cụ hỗ trợ từ xa mà chủ quán đồng ý |
| P3 (TUY-139), cần gói có cloud | OTA: edge gọi `/v1/updates/manifest` mỗi 6 giờ |

Thiết kế OTA:

- **Manifest** JSON gồm phiên bản, URL gói, SHA-256, kích thước, phiên bản migration tối thiểu, ký bằng **Ed25519** (khóa công khai gắn sẵn trong bản cài). Mô hình AI có manifest riêng.
- Tải file MSI, kiểm chữ ký Ed25519 của manifest, SHA-256 và chữ ký Authenticode của MSI. Sao lưu DB, rồi chạy `msiexec /i … /qn` (dịch vụ tạm dừng khoảng 10–20 s). Giữ MSI của bản trước trong `%ProgramData%\AIParkingGuard\updates\` để quay về.
- **Kiểm tra sau cập nhật** 5 phút: dịch vụ sống, mọi camera trước đó `ok` vẫn `ok`, luồng sự kiện có heartbeat. Hỏng thì một tác vụ đã lên lịch sẵn cài lại MSI cũ và khôi phục DB, rồi báo lỗi về cloud.
- Chỉ cài ngoài khung giờ `armed` và khi không có cảnh báo đang mở. Kênh `pilot` trước, `stable` sau 7 ngày.

## 7.4 Bảo mật

| Mối đe dọa | Biện pháp |
|---|---|
| Lộ mật khẩu đầu ghi | Mã hóa DPAPI phạm vi máy, không trả qua API, không ghi log; khuyến nghị tài khoản `apg` quyền thấp |
| Người lạ trong Wi-Fi quán truy cập API | Mọi endpoint (trừ `pair` và file tĩnh) cần token; mã ghép 6 số hết hạn 10 phút và giới hạn 5 lần thử/phút; khuyến nghị Wi-Fi khách tách mạng |
| Lấy được ổ cứng/PC | Media mã hóa **AES-256-GCM**, khóa bọc DPAPI. (Windows Home không có BitLocker/EFS nên phải mã hóa ở tầng ứng dụng.) Embedding không bao giờ ghi đĩa |
| Mở cổng ra Internet | Không bao giờ. Mọi kết nối cloud là outbound TLS |
| Bản cập nhật giả | Chữ ký Ed25519, kiểm trước khi cài |
| Giả mạo đầu ghi trong LAN | Ghim địa chỉ MAC + serial của đầu ghi sau lần dò đầu; đổi thì báo người cài |
| Lạm dụng quyền xem clip | `audit_log` cho xem/xuất clip; nhân viên chỉ xem được clip gắn với cảnh báo |

## 7.5 Giám sát

**Tại chỗ (TUY-112):** health monitor trong core chạy mỗi 5 s, cập nhật `system_status` và phát `system.status` qua WebSocket. Mỗi phút ghi `health_sample`:

| Chỉ số | Ngưỡng `degraded` | Ngưỡng `down` |
|---|---|---|
| `camera.<id>.fps_in` | < 50% fps mong đợi trong 30 s | Không có khung 15 s |
| `device.<id>.event_age_s` | > 15 s (Dahua) / 30 s (Hikvision) | Kết nối lại thất bại 60 s |
| `inference.p95_ms` | > 1.000 ms | Worker chết 3 lần trong 10 phút |
| `cpu.total_pct` | > 90% trong 2 phút | |
| `ram.free_mb` | < 500 | < 200 |
| `disk.free_gb` | < 2 | < 0,5 (ngừng ghi clip) |
| `clock.skew_s` | > 60 | |
| `alerts.delivery_ms` | > 2.000 ms tới quầy | |

**Từ xa (khi bật cloud):** heartbeat 60 s (mục 6.7), dead-man switch 5 phút trong giờ `armed`. Trang quản trị nội bộ cho đội pilot: danh sách quán, phiên bản, trạng thái, số cảnh báo/ngày. Không có ảnh.

**Báo lỗi:** ngoại lệ không bắt được ghi `logs\crash-*.txt`; crash native của `apg-vision` ghi minidump qua Windows Error Reporting (`LocalDumps`). Người cài có nút "Tạo gói chẩn đoán" (log 3 ngày, cấu hình đã che mật khẩu, `system/info`, không có media) để gửi khi được chủ quán đồng ý.

## 7.6 Quyền riêng tư theo Nghị định 13/2023 và Luật 91/2025

> Tóm tắt kỹ thuật, không phải tư vấn pháp lý. Hiệu lực và nghị định hướng dẫn của Luật Bảo vệ dữ liệu cá nhân 91/2025/QH15 cần xác minh ở TUY-104 trước pilot.

| Yêu cầu | Biện pháp kỹ thuật |
|---|---|
| Mục đích cụ thể | Cấu hình cứng một mục đích "hỗ trợ trông xe". Không có tính năng chấm công, đếm khách theo người, nhận diện khuôn mặt |
| Tối thiểu hóa | Vùng `privacy_mask` được tô đen ngay sau giải mã, **trước** detector, ảnh chụp, crop và clip (camera có `privacy_mask` thì clip được mã hóa lại ở độ phân giải sub stream thay vì remux, tốn thêm CPU chỉ lúc có sự kiện; ảnh chụp từ đầu ghi cũng được che trước khi lưu). Vùng `exclude` chỉ là vùng AI bỏ qua, không che ảnh; camera `indoor` chỉ xử lý vùng cửa/quầy; sub stream độ phân giải thấp; không ghi âm |
| Không xử lý dữ liệu sinh trắc | Không có mô hình khuôn mặt. Embedding OSNet là đặc trưng ngoại hình tạm thời, chỉ trong RAM, xóa khi vé đóng. P2 thêm làm mờ khuôn mặt trong crop hiển thị. **Ảnh ngoại hình nhân viên (TUY-123, chốt 23/11/2026):** chỉ cho ca hiện tại, tối đa 5 ảnh toàn thân, mã hóa; xóa khi tắt ca hoặc cho nghỉ, tự hết hạn sau 16 giờ; embedding chỉ trong RAM của apg-vision. Cần nhân viên đồng ý (ghi vào mẫu thỏa thuận của TUY-104) |
| Giới hạn lưu trữ | Bảng hạn lưu ở mục 6.3, job xóa tự động, chủ quán chỉnh trong 24–72 giờ |
| Thông báo | Bộ cài sinh file in biển thông báo (A4/A5) có nội dung chuẩn và QR tới chính sách ngắn; người cài đánh dấu "đã dán biển" trong nghiệm thu |
| Quyền của chủ thể dữ liệu | `POST /data/erase` theo khoảng thời gian; xuất clip chỉ cho chủ quán, có nhật ký |
| Vai trò | Chủ quán là bên kiểm soát; nhà cung cấp là bên xử lý khi có cloud. Mẫu thỏa thuận xử lý dữ liệu đi kèm hợp đồng |
| Chuyển ra nước ngoài | Mặc định không có. Telegram là opt-in có cảnh báo rõ trong giao diện; cloud đặt tại VN; push FCM chỉ mang văn bản ngắn |
| Đánh giá tác động (DPIA) | Hồ sơ mẫu viết một lần cho sản phẩm, cập nhật mỗi khi thêm loại dữ liệu mới |
| Bảo mật | Mục 7.4 |
| Dữ liệu huấn luyện | Chỉ từ quán pilot đồng ý bằng văn bản, che mặt trước khi gán nhãn, lưu trên máy của đội, xóa sau khi huấn luyện xong |
