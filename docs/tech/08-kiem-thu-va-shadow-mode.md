# 08. Kiểm thử và shadow mode

> Linear: TUY-103 (kịch bản dàn dựng), TUY-114 (pilot MVP-0), TUY-117 (đo tải), TUY-125 (nghiệm thu), TUY-126 (shadow mode làm cổng phát hành).

## 8.1 Các tầng kiểm thử

| Tầng | Kiểm cái gì | Công cụ | Chạy khi |
|---|---|---|---|
| Unit | Chuẩn hóa sự kiện, lịch `armed`, chấm điểm, state machine vé, alert manager, hạn lưu | xUnit + FluentAssertions, `TimeProvider` giả (`FakeTimeProvider`) | Mỗi commit (CI) |
| Connector (fixture) | Parser luồng `alertStream` của Hikvision, `eventManager attach` của Dahua, `PullMessages` ONVIF | File ghi lại từ thiết bị thật ở pha khảo sát, đặt ở `tests/fixtures/` | Mỗi commit |
| Tích hợp với đầu ghi giả | Kết nối lại, heartbeat, sai mật khẩu, luồng đứt giữa chừng | `tools/FakeNvr` (ASP.NET Core giả lập ISAPI và Dahua CGI, phát lại fixture) | Mỗi commit |
| Replay video | Detector, tracker, ô đỗ, lượt rời, rules trên video đã quay và gán nhãn | `tools/Replay` (C#, chạy đúng code `apg-vision` của bản phát hành): phát file qua **MediaMTX** làm RTSP, so kết quả với nhãn. Script Python ở `research/` chỉ dùng để so độ chính xác mô hình, không thay cho replay | Hằng đêm + trước mỗi bản phát hành MVP-1 |
| Hiệu năng | Giải mã + suy luận + độ trễ cảnh báo **cùng lúc**, so ONNX Runtime + OpenVINO EP với API C của OpenVINO, CPU INT8 với iGPU FP16, chuyển động liên tục, có phần mềm bán hàng chạy song song | `tools/loadgen` (giả lập tải CPU của POS), PC mẫu i3 gen 6, i5 gen 8 | Trước pilot, khi đổi mô hình |
| Ngâm (soak) | Chạy 72 giờ, rò bộ nhớ, đầy ổ, xoay log | PC mẫu | Trước pilot |
| Phục hồi | Mục 8.2 | Danh sách kiểm tra thủ công + script | Trước pilot, mỗi bản phát hành lớn |
| E2E giao diện | Ghép thiết bị, nhận cảnh báo, phản hồi, chế độ xếp xe | Playwright với đầu ghi giả | Mỗi PR có đổi `web/` |

## 8.2 Bài kiểm tra phục hồi (Codex review mục 4)

| Tình huống | Kỳ vọng |
|---|---|
| Rút cáp mạng của đầu ghi 2 phút | `nvr_events_down` và `camera_offline` hiện ở quầy trong 60 s; tự hồi phục trong 30 s sau khi cắm lại; không sinh lượt rời giả |
| Khởi động lại đầu ghi | Như trên, không cần thao tác |
| Kill tiến trình `apg-edge` | Tray phát âm `system_error` trong 10 s; Windows Service recovery khởi động lại trong 5 s; vé được nạp lại ở `owner_unknown` |
| Kill `apg-vision` (hoặc làm nó crash trong mã native) | `apg-edge` khởi động lại nó trong 2 s; luật R0, API và cảnh báo không bị gián đoạn |
| Mất điện rồi có điện lại | PC tự bật (nếu BIOS hỗ trợ), dịch vụ chạy trước khi đăng nhập Windows; DB không hỏng (WAL) |
| Windows Update khởi động lại máy | Như trên; giờ cài đặt của Windows Update khuyến nghị đặt trong giờ mở cửa |
| Đổi giờ hệ thống / lệch giờ đầu ghi | Không cảnh báo sai; `clock_skew` hiện cho người cài |
| Ổ đầy | Xóa clip cũ trước hạn, tiếp tục cảnh báo bằng ảnh chụp |
| Sai mật khẩu đầu ghi | Dừng sau 3 lần, `device_auth_failed`, tài khoản trên đầu ghi không bị khóa |

## 8.3 Nghiệm thu lắp đặt (cổng vào pilot)

1. Thêm đầu ghi, kiểm tra từng kênh: sub stream mở được, fps, codec.
2. Nghe sự kiện 60 s trong khi người cài đi qua vùng (`/devices/{id}/event-test`). Ghi lại đầu ghi có lọc người/xe không và **có bắt được xe máy không**.
3. Vẽ vùng, (MVP-1) hiệu chỉnh 4 điểm, kiểm tra lưới 1 m.
4. **Dắt xe thật qua từng lối ra**, ban ngày và lúc hồng ngoại, mỗi lối 3 lần. MVP-0 cần đầu ghi bắn sự kiện; MVP-1 cần thấy lượt rời với độ trễ p95 dưới mục tiêu.
5. Thử từng kênh cảnh báo (quầy, tray, Telegram nếu bật).
6. Dán biển thông báo, chụp ảnh lưu hồ sơ.
7. Chọn `site.mode`. Quán `unsupported` thì dừng ở đây.

## 8.4 Shadow mode

**Thời gian:** 2 tuần cho mỗi quán trước khi bật `live` (plan, nguyên tắc 7). MVP-0 dùng `r0_mode = shadow` trong 3–4 ngày đầu để đo số sự cố ngoài giờ mỗi đêm.

**Ghi gì:** mọi `departure` (kể cả `silent`), mọi `alert` với `delivered = 0`, mọi vé `lost`, clip của tất cả lượt rời được chọn mẫu.

**Lấy mẫu để đo bỏ sót** (Codex review mục 4): xác nhận của nhân viên chỉ đo được báo giả. Mỗi ngày đưa vào `review_sample`:

- 100% lượt rời có `decision ≠ silent`;
- 10% lượt rời `silent` chọn ngẫu nhiên (tối thiểu 10 lượt/ngày);
- 100% vé `lost`;
- 100% kịch bản dàn dựng (nhóm pilot ghi giờ dàn dựng, hệ thống tự gắn `reason = staged`).

Đội pilot gán nhãn qua `/review/queue` (một màn hình riêng trong web app cho vai trò installer).

**Chỉ số** (tính bởi `/metrics/daily`, chia theo quán và theo ánh sáng `day/ir`):

| Chỉ số | Định nghĩa |
|---|---|
| Độ phủ | Tỷ lệ lượt rời thật (trong mẫu đã gán nhãn) mà hệ thống phát hiện được |
| Báo giả / 100 lượt rời hợp lệ | Số `alert`/`critical` trên lượt rời được gán `legit`, chia cho tổng lượt rời hợp lệ ước lượng |
| Báo giả / ngày có nhân viên | Số `alert` sai trong giờ mở cửa mỗi ngày |
| Thông báo mềm / ngày | Để đo mức "ồn" chấp nhận được |
| Recall kịch bản dàn dựng | Kịch bản `theft_staged` có `decision ≥ notice` (và tỷ lệ `≥ alert`) |
| Độ trễ p95 | `alert.first_outward_at` → `shown_at` sớm nhất từ `POST /alerts/{id}/seen` (thẻ thật sự hiện trên màn hình). Ở shadow mode thẻ không hiện, nên dùng thời điểm Alert manager quyết định + độ trễ WebSocket đo được ở pha live; bổ sung đo thủ công bằng đồng hồ trên màn hình quầy quay cùng camera |
| Thời gian giám sát thực | Tỷ lệ thời gian trong giờ `armed` mà mọi thành phần `ok` |

**Cổng phát hành (đề xuất, cần Tuyển chốt):**

| Chỉ số | Ngưỡng để bật `live` |
|---|---|
| Độ phủ | ≥ 90% (cả ngày và IR) |
| Báo giả mức `alert` | ≤ 1 trên 100 lượt rời hợp lệ **và** ≤ 1 mỗi ngày có nhân viên |
| Recall kịch bản dàn dựng ở mức ≥ `notice` | ≥ 80% |
| Độ trễ p95 | ≤ 8 s |
| Thời gian giám sát thực | ≥ 98% |
| MVP-0: sự cố R0 mỗi đêm | Trung vị ≤ 3 (nếu cao hơn, chỉnh vùng/bộ lọc trước khi bật) |

Không đạt thì giữ `shadow`, chỉnh `rule_config` của quán, chạy thêm 1 tuần.

**Đã làm (TUY-126, 23/11/2026):** `ReviewStore` lấy mẫu mỗi ngày của quán (đổi ngày 04:00), GuardEngine tự chạy cho các
ngày đã qua; `POST /review/sample-day` chạy tay. Mẫu silent có `weight` = số silent / số lấy để ước lượng tổng lượt hợp lệ.
Giờ dàn dựng ghi qua `POST /review/staged`. Nhãn: `legit`, `theft_staged`, `theft`, `not_departure` (không có xe rời; báo
alert là báo giả), `departed` (chỉ cho vé lost: xe đi mà hệ thống không thấy, tính là bỏ sót), `unclear` (bỏ khỏi chỉ số).
`GET /metrics/shadow?from&to` trả chỉ số theo quán và theo `departure.lighting`, kèm cổng: mỗi chỉ số `pass`, `fail` hoặc
`insufficient` (dưới cỡ mẫu tối thiểu: 20 lượt rời thật mỗi loại ánh sáng, 100 lượt hợp lệ ước lượng, 5 kịch bản, 10 ngày).
Thời gian giám sát thực lấy từ `health_sample` (`monitoring_ok`, mỗi phút lúc đang giám sát). Ngưỡng ở `GateThresholds`. Kết quả từng quán tổng hợp vào báo cáo pilot (TUY-114, TUY-126).

## 8.5 Bộ dữ liệu

Từ TUY-102 và TUY-103: tối thiểu 50 giờ video sub stream, 100 lượt đỗ/lấy xe gán nhãn, 20 kịch bản dàn dựng, mỗi quán có cả ban ngày và hồng ngoại. Nhãn gồm: bbox (mẫu 1 khung/giây cho fine-tune detector), sự kiện đỗ/rời theo ô, ai là người lấy xe (chủ, người quen, nhân viên, "kẻ trộm" dàn dựng). Chia train/test **theo quán** để đo khả năng chạy ở quán mới.
