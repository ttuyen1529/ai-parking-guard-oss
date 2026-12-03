# 05. Gửi cảnh báo: quầy, điện thoại, còi camera

> Linear: TUY-111 (Telegram và chuông quầy), TUY-124 (màn hình quầy), TUY-131 (Android), TUY-133 (Zalo), TUY-134 (còi/đèn camera).

## 5.1 Kênh theo pha

| Kênh | Đến ai | Cần Internet? | Dữ liệu đi ra ngoài quán | Pha | Mặc định |
|---|---|---|---|---|---|
| **Màn hình quầy** (trình duyệt, WebSocket) | Nhân viên tại quầy | Không | Không | MVP-0 | Bật |
| **Chuông quầy** qua `apg-tray` (loa PC) | Nhân viên tại quầy | Không | Không | MVP-0 | Bật |
| **Điện thoại trong LAN** (PWA mở sẵn) | Nhân viên đang trong quán | Không | Không | MVP-0 | Bật |
| **Telegram bot** | Chủ quán ngoài quán (ngoài giờ) | Có | Văn bản, tùy chọn ảnh chụp | Đang chờ quyết định | **Tắt** |
| **Push qua cloud** (FCM tới app Android) | Chủ quán, nhân viên | Có | Văn bản + mã sự kiện, không ảnh | P2 | Tắt |
| **Zalo OA/ZNS** | Chủ quán | Có | Văn bản theo mẫu đã duyệt | P2 | Tắt |
| **Còi/đèn/loa trên camera** | Người ở bãi xe | Không | Không | P2 | Tắt, chỉ `critical` ngoài giờ |
| **Chuông ESP32** | Nhân viên | Không | Không | P2 | Tùy chọn |

**Trạng thái (21/11/2026): Telegram đang chờ quyết định, cloud tùy gói kinh doanh và không có trong pilot MVP-0.** Code connector Telegram có thể viết sẵn nhưng không bật.

Lý do Telegram là câu hỏi mở: Telegram là dịch vụ nước ngoài, gửi ảnh qua đó mâu thuẫn với "dữ liệu ở lại cửa hàng" (Codex review mục 3, thiết kế mục 7.6). Nhưng ngoài giờ không có ai ở quầy, nên R0 chỉ có giá trị khi tới được điện thoại chủ quán. Các phương án (khi chốt sẽ chọn một):

- Chủ quán chọn một trong ba mức: `off`, `text_only` (mặc định khi bật: "Có người vào khu để xe lúc 23:14, camera Cổng"), `with_snapshot`.
- Bấm vào tin dẫn tới trang chi tiết trên edge (chỉ mở được khi điện thoại ở trong LAN, hoặc qua cloud relay từ P3).
- Từ P2 thay bằng push qua cloud đặt tại VN, chỉ gửi văn bản và mã sự kiện (phụ thuộc gói có cloud).

**Hệ quả cho pilot MVP-0 khi không có Telegram và cloud:** cảnh báo ngoài giờ chỉ tới được người ở trong cùng mạng Wi-Fi. Vì vậy pilot MVP-0 ưu tiên các quán mà chủ ở cùng nhà (nhà mặt phố, ở tầng trên), để điện thoại hoặc tablet đặt ở phòng ngủ mở màn hình quầy và kêu chuông. Quán mà chủ không ở lại qua đêm chỉ đo được số sự cố mỗi đêm (giống shadow mode) cho tới khi có kênh từ xa.

## 5.2 Định tuyến theo mức và thời điểm

| Mức | Trong giờ, có nhân viên | Ngoài giờ / quán vắng |
|---|---|---|
| `notice` | Thẻ quầy + âm "ting" | Thẻ quầy; push tới chủ nếu bật `notify_notice_after_hours` |
| `alert` | Thẻ quầy + chuông quầy (nhắc 1 lần sau 30 s) | Thẻ quầy + chuông + push/Telegram tới chủ |
| `critical` | (không có ban ngày) | Như `alert` + còi/đèn camera **ngay**, không chờ xác nhận (P2, chỉ khi bật) |
| `system` (suy giảm) | Băng trạng thái ở quầy + âm báo lỗi riêng | Push/Telegram tới chủ (`camera_offline`, `nvr_events_down`, `host_offline`) |

Ở shadow mode không kênh nào được gọi, trừ `system`.

## 5.3 Màn hình quầy và tray

- Màn hình quầy là route `/counter` của web app, chạy toàn màn hình (kiosk) trên PC hoặc trên tablet/điện thoại cũ trong LAN. Nhận dữ liệu qua `GET /api/v1/counter/snapshot` lúc mở và WebSocket `/api/v1/stream` sau đó (xem [06](06-du-lieu-va-api.md)).
- Trình duyệt chặn tự phát âm thanh cho đến khi người dùng chạm một lần. Màn hình quầy bắt buộc một lần chạm "Bắt đầu trông xe" khi mở, và hiện cảnh báo nếu âm thanh vẫn bị chặn.
- `apg-tray` (C#, NAudio/WASAPI) là nguồn chuông chính trên PC vì nó không phụ thuộc trình duyệt. Tray có 3 âm khác nhau: `notice`, `alert`, `system_error`. Tray tự phát `system_error` khi mất kết nối tới dịch vụ quá 10 s.
- Âm lượng chuông của tray ghi đè âm lượng hệ thống lên tối thiểu 70% trong lúc phát (có thể tắt trong cài đặt).

## 5.4 Còi, đèn, loa trên camera (P2)

- Chỉ dùng cho `critical` **ngoài giờ** và khi chủ quán bật cho từng camera.
- Lệnh qua connector `trigger_output(channel, kind, seconds)` (xem [02](02-tich-hop-nvr-rtsp.md)), mặc định 15 s, giới hạn 1 lần mỗi 2 phút.
- Nội dung loa (nếu camera phát được file âm thanh) trung tính: *"Khu vực để xe đang được giám sát. Nhân viên vui lòng kiểm tra xe."* Không bao giờ dùng từ "trộm".
- Có nút "Tắt còi" ở quầy và trên app chủ quán.
- Người cài phải bấm "Thử còi" lúc nghiệm thu; kết quả ghi vào `device_capability`.

## 5.5 Nội dung một cảnh báo

| Trường | Ví dụ | Ghi chú |
|---|---|---|
| Tiêu đề | "Xe ở ô A3 vừa bị dắt ra, không thấy ai ra khỏi quán" | Sinh từ `score_breakdown`, câu trung tính |
| Ảnh "lúc đến" | Crop người + xe lúc đỗ | Chỉ hiện ở quầy/LAN |
| Ảnh "lúc đi" | Crop người dắt xe | |
| Clip | 20 s quanh lượt rời | Phát từ edge |
| Lý do | Danh sách đóng góp điểm | Ví dụ "Không có ai ra qua cửa trong 90 s (+0,40)" |
| Hành động | Các nút `resolution` ở mục 4.6 | |

## 5.6 Răn đe tại chỗ bằng giọng nói ban ngày (chờ cổng P0)

> Thiết kế: [thiết kế mục 15.2](../ai-parking-guard-thiet-ke.md#152-f2-răn-đe-tại-chỗ-bằng-giọng-nói). Chưa code cho tới khi P0 thử loa 1 tuần (H6).

- **Nút "Phát loa"** trên thẻ cảnh báo ở quầy (R9, R1, R8) và trên điện thoại nhân viên trong LAN. Bấm là phát ngay câu: *"Xe đang được camera ghi hình. Mời anh/chị liên hệ quầy trước khi lấy xe."*
- **Nguồn phát theo thứ tự:** loa hoặc còi của camera thấy bãi xe (`trigger_output` hoặc phát file âm thanh qua two-way audio, nếu đã "Thử loa" thành công lúc nghiệm thu) → loa ở quầy/cửa qua `apg-tray`.
- **Tự phát ban ngày (P2, mặc định tắt):** chủ quán bật riêng cho từng camera, chỉ sau 2 tuần shadow mode, chỉ với R9 ≥ 0,65 có thành phần R8. Giới hạn 1 lần mỗi 2 phút mỗi camera và tối đa 10 lần mỗi ngày; vượt giới hạn thì tự tắt và báo chủ quán.
- Mỗi lần phát ghi `audit_log` (ai bấm hoặc luật nào, camera, giờ) để xem lại phản ứng.

## 5.7 Xuất clip bằng chứng (chờ cổng P0)

> Thiết kế: [thiết kế mục 15.3](../ai-parking-guard-thiet-ke.md#153-f3-clip-bằng-chứng-cho-tranh-chấp).

- Mọi lượt rời (không chỉ lượt có cảnh báo) giữ ảnh lúc đến, ảnh lúc đi và clip 20 s trong `retention_hours`.
- Màn hình "Tìm lượt xe" cho chủ quán và nhân viên: lọc theo khoảng giờ và ô đỗ, hiện ảnh đến và đi cạnh nhau.
- Nút "Xuất bằng chứng" (quyền `owner`) gọi `POST /media/{id}/export` với clip, hai ảnh, thời điểm, ô đỗ và SHA-256; gói xuất được ghim 30 ngày và ghi `audit_log`.
