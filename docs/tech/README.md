# AI Parking Guard: Thiết kế kỹ thuật (v1.1)

> Ngày: 21/11/2026 · v1.1: runtime tại quán chuyển sang .NET, Python chỉ để nghiên cứu (Tuyển chốt) · v1.2: INT8 chạy qua API OpenVINO với IR thay vì ORT + OpenVINO EP (kết quả đo) · Căn cứ: [kế hoạch v1.0](../ai-parking-guard-plan.md) (ưu tiên cao nhất), [thiết kế v0.2](../ai-parking-guard-thiet-ke.md), [Codex review](../codex-review.md), Linear project "AI Parking Guard" (TUY-99 đến TUY-141).
> Phần UI/UX làm ở luồng riêng; hợp đồng dữ liệu và API cho giao diện nằm ở [06](06-du-lieu-va-api.md).

## Mục lục

| # | Tài liệu | Nội dung | Linear |
|---|---|---|---|
| 01 | [Kiến trúc tổng thể](01-kien-truc.md) | Thành phần, tiến trình, luồng dữ liệu, chế độ quán, trạng thái suy giảm | TUY-106, 112 |
| 02 | [Tích hợp đầu ghi và RTSP](02-tich-hop-nvr-rtsp.md) | Hikvision ISAPI, Dahua CGI, ONVIF, chuẩn hóa sự kiện, nhập RTSP | TUY-107, 108, 109, 115 |
| 03 | [Pipeline AI](03-pipeline-ai.md) | YOLOX, ByteTrack, OSNet, homography, ô đỗ, lượt rời, đếm qua cửa | TUY-116 đến 121 |
| 04 | [Luật và máy trạng thái](04-luat-va-state-machine.md) | R0–R8, chấm điểm, vé xe, vòng đời cảnh báo, shadow | TUY-111, 121, 122, 123 |
| 05 | [Gửi cảnh báo](05-canh-bao.md) | Quầy, tray, Telegram, push, còi camera, định tuyến theo mức | TUY-111, 124, 133, 134 |
| 06 | [Dữ liệu và API](06-du-lieu-va-api.md) | Lược đồ SQLite, hạn lưu, kiểu TypeScript, REST, WebSocket, cloud | TUY-110, 124, 127 |
| 07 | [Vận hành](07-van-hanh.md) | Stack, bộ cài Windows, cập nhật, bảo mật, giám sát, Nghị định 13 | TUY-105, 113, 127, 139 |
| 08 | [Kiểm thử và shadow mode](08-kiem-thu-va-shadow-mode.md) | Tầng test, phục hồi, nghiệm thu, chỉ số, cổng phát hành | TUY-103, 114, 125, 126 |
| 09 | [Cấu trúc repo MVP-0](09-cau-truc-repo-mvp0.md) | Cây thư mục, quy ước, thứ tự làm | TUY-106 |
| 10 | [Onboarding tự động](10-onboarding-tu-dong.md) | Chủ quán tự cài trong 15 phút: tự dò, một mật khẩu, đề xuất vùng, lộ trình OB-1…19 | TUY-143 đến 161 |

## Các quyết định kỹ thuật chính

1. **Runtime tại quán bằng C# trên .NET 10; Python chỉ chạy ở máy của đội** (huấn luyện, INT8, xuất ONNX, đo đạc). Ba tiến trình: dịch vụ Windows `apg-edge` (đầu ghi, luật, cảnh báo, API, DB), tiến trình con `apg-vision` (video + AI, MVP-1, tách riêng để lỗi mã native không làm sập cảnh báo), và ứng dụng khay `apg-tray` (chuông, toast, báo động khi dịch vụ chết).
2. **Suy luận INT8 bằng API C của OpenVINO với mô hình IR** (v1.2, 21/11/2026): ORT + OpenVINO EP cho YOLOX INT8 QDQ ra kết quả sai do lỗi frontend ONNX của OpenVINO, còn IR đúng và nhanh nhất (~36 ms so với 57 ms FP32). ONNX Runtime CPU EP chỉ cho FP32/fallback. Lúc cài đo và chọn giữa CPU INT8 và iGPU FP16, **có kiểm độ khớp** với đầu ra tham chiếu. Chi tiết ở [03](03-pipeline-ai.md) và `research/bench/FINDINGS.md`.
3. **Giải mã video bằng FFmpeg bản LGPL** qua binding .NET, phần cứng D3D11VA. Web app dùng **Preact** (nhẹ cho tablet/điện thoại cũ), bộ cài **MSI (WiX)**.
4. **Đầu ghi là cảm biến chính của MVP-0** qua một connector mỗi hãng (Hikvision `alertStream`, Dahua `eventManager attach`, ONVIF PullPoint), chuẩn hóa về một kiểu `NvrEvent`.
5. **MVP-1 tiết kiệm CPU bằng cách chỉ giải mã khung I khi bãi xe yên tĩnh**, chuyển sang 5–8 fps khi có chuyển động hoặc sự kiện đầu ghi; bộ đệm 15 s gói tin đã mã hóa để cắt clip không cần mã hóa lại.
6. **Ô đỗ không phải là lượt rời.** Ô trống chỉ là gợi ý; lượt rời phải vượt vạch ra và có chuyển động hướng ra ngoài kéo dài, tính bằng mét qua homography 4 điểm.
7. **Chấm điểm cộng dồn có giải thích**, R6 không bao giờ tự đủ để báo, R8 là tín hiệu mạnh nhất, mọi trọng số là giá trị khởi đầu chỉnh trong shadow mode.
8. **Cảnh báo không phản hồi không tự leo thang.** Ban ngày không bao giờ bật loa ngoài; còi camera chỉ cho `critical` ngoài giờ và chỉ ở P2.
9. **Embedding chỉ trong RAM**, media mã hóa AES-GCM trên đĩa (Windows Home không có BitLocker), hạn lưu 24–72 giờ.
10. **Cloud tùy chọn, đặt ở VN, chỉ metadata**, bật theo gói kinh doanh. Không nằm trong pilot MVP-0. Khi có cloud thì cloud cũng là thứ duy nhất báo được "máy đã tắt".
11. **Hợp đồng trước:** record C# → `contracts/openapi.json` → client TypeScript, để giao diện và edge không lệch nhau.

## Việc cần Tuyển chốt

| # | Câu hỏi | Đề xuất trong tài liệu |
|---|---|---|
| 1 | Ngưỡng cổng phát hành shadow mode | Bảng ở [08 mục 8.4](08-kiem-thu-va-shadow-mode.md#84-shadow-mode) |
| 2 | Telegram cho cảnh báo ngoài giờ (dữ liệu ra nước ngoài) | **Đang chờ** (21/11/2026). Code để sẵn kênh nhưng tắt, không dùng trong pilot cho tới khi chốt ([05 mục 5.1](05-canh-bao.md#51-kênh-theo-pha)) |
| 3 | Cloud (heartbeat, push, OTA) | **Đã trả lời** (21/11/2026): tùy gói kinh doanh, khả năng sẽ hỗ trợ nhưng chưa vội. Không có trong pilot MVP-0 |
| 5 | Ngoài giờ, cảnh báo tới chủ quán bằng cách nào khi chưa có Telegram và cloud | Pilot MVP-0 ưu tiên quán mà chủ ở cùng nhà (cùng Wi-Fi), xem [05 mục 5.1](05-canh-bao.md#51-kênh-theo-pha) |
| 4 | Framework web app | **Preact** (viết như React, nhẹ hơn khoảng 10 lần cho máy quầy cũ) |

## Những điểm cần kiểm chứng bằng thiết bị thật

- Đường dẫn API và định dạng sự kiện của từng model/firmware đầu ghi (đặc biệt lọc người/xe có bắt xe máy không).
- Endpoint còi/đèn/loa trên camera Hikvision ColorVu/AcuSense và Dahua TiOC.
- Hiệu năng YOLOX-Tiny INT8 trên i3 gen 6 và i5 gen 8 khi phần mềm bán hàng đang chạy; ONNX Runtime + OpenVINO EP so với API C của OpenVINO.
- Dịch vụ Windows phát âm thanh trực tiếp qua WASAPI có ổn định không (nếu có, tray chỉ còn làm toast và báo dịch vụ chết).
- Kích thước bộ cài thực tế (ước tính 150–250 MB).

## Việc Linear đã sửa theo v1.1 (21/11/2026)

| Mã | Sửa gì |
|---|---|
| TUY-105 | Thêm kiểm giấy phép phụ thuộc .NET: FFmpeg phải là bản LGPL liên kết động, OpenCvSharp, NAudio, ONNX Runtime OpenVINO EP |
| TUY-106 | Dựng solution .NET 10 + `web/` Preact + `research/` Python theo [09](09-cau-truc-repo-mvp0.md) |
| TUY-107, 108, 109 | Viết bằng C# (`Apg.Connectors`); ONVIF dùng client SOAP tối giản tự viết |
| TUY-110 | Web app dùng Preact + TypeScript thay React |
| TUY-111 | Chuông quầy qua `apg-tray` (C#); Telegram đang chờ, không làm trong MVP-0 |
| TUY-113 | Bộ cài MSI bằng WiX v5, dịch vụ .NET thật (không WinSW), ký số Authenticode |
| TUY-115 | FFmpeg LGPL qua binding .NET, D3D11VA, tiến trình `apg-vision` riêng |
| TUY-116 | Huấn luyện và lượng tử hóa NNCF ở `research/`, xuất ONNX QDQ INT8; runtime ONNX Runtime + OpenVINO EP |
| TUY-117 | Đo thêm: OpenVINO EP so với API C của OpenVINO, CPU INT8 so với iGPU FP16 |
| TUY-119, 120, 122 | Viết bằng C# trong `Apg.Core` / `Apg.Vision`; ByteTrack tự viết, kiểm khớp với bản Python gốc |
| TUY-136 | Bản Linux dùng cùng code .NET, chỉ thay `Apg.Platform` |
| TUY-139 | OTA bằng MSI có ký số, cần gói có cloud |
- Hiệu lực và nghị định hướng dẫn của Luật 91/2025.
