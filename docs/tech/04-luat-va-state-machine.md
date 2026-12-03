# 04. Engine luật R0–R8 và máy trạng thái vé xe

> Linear: TUY-111 (R0), TUY-121 (R8), TUY-122 (engine R1/R6/R8), TUY-123 (nhân viên và chế độ xếp xe). Luật theo bảng ở [plan mục 3](../ai-parking-guard-plan.md#3-luật-cảnh-báo-đã-chốt).

## 4.1 Hai loại đối tượng

| Đối tượng | Sinh ra từ | Luật | Pha |
|---|---|---|---|
| **Incident** (sự cố vùng) | Sự kiện đầu ghi hoặc chuyển động trong vùng đã "armed" | R0, R3 (ngoài giờ), R4 (P2), R7 | MVP-0 |
| **Ticket** (vé xe) và **Departure** (lượt rời) | Slot engine và departure detector | R1, R2 (P2), R6, R8, hệ số R5 | MVP-1 |

Cả hai đều đi qua cùng một **Alert manager** để có chung cách gộp trùng, cấp độ và phản hồi.

## 4.2 Lịch và trạng thái giám sát (armed)

Mỗi camera có trạng thái `armed` tính lại mỗi phút và ngay khi có thay đổi:

```
armed(camera, t) =
     site.monitoring_enabled
  && (schedule.after_hours(t)            # ngoài giờ mở cửa theo lịch tuần
      || site.unattended_override_until > t)   # nhân viên bấm "Quán đang vắng" (có hẹn giờ)
  && camera.role in {parking, entrance}
```

Chủ quán có thể tắt giám sát tạm thời (`pause_until`) từ app, có ghi nhật ký. Lịch hỗ trợ ngày lễ và "đóng cửa sớm hôm nay".

## 4.3 R0: xâm nhập vùng để xe ngoài giờ (MVP-0)

**Điều kiện:** nhận `NvrEvent` với `kind ∈ {intrusion, line_cross, region_enter}` (hoặc `motion` nếu đầu ghi chỉ có motion thô và người cài đã cho phép) trên camera đang `armed`, `target ∈ {human, vehicle, unknown}` theo bộ lọc của quán.

**Xử lý:**

1. **Chống dội:** cùng camera, cùng `rule_id`, trong 20 s thì gộp vào incident đang mở (tăng `event_count`), không tạo mới.
2. **Lọc motion thô:** nếu `kind = motion`, chỉ tạo incident khi có ≥ 2 sự kiện trong 10 s (giảm nhiễu do côn trùng, đèn xe, mưa). Ở MVP-1 có thể kiểm tra thêm bằng detector trên ảnh chụp.
3. Lấy ảnh chụp ngay lúc nhận sự kiện và thêm 1 ảnh sau 2 s.
4. Tạo `Incident(rule=R0, severity)`:
   - `high` nếu `target=human` hoặc `vehicle` từ bộ lọc thông minh;
   - `medium` nếu chỉ có motion thô.
5. Incident đóng tự động sau 2 phút không có sự kiện mới, hoặc khi người dùng phản hồi.

## 4.4 Máy trạng thái vé xe (MVP-1)

```mermaid
stateDiagram-v2
  [*] --> parked: ô ổn định "occupied", xe đứng yên ≥ 5 s
  parked --> parked: cập nhật chủ xe (≤ 15 s sau khi đỗ)
  parked --> moving: track xe của vé chuyển động > 0,5 m
  moving --> parked: dừng lại trong vùng đỗ (xếp lại, xê dịch)
  moving --> departed: departure detector xác nhận vượt vạch ra
  parked --> lost: ô trống/không rõ > 60 s mà không có lượt rời
  lost --> parked: xe xuất hiện lại trong ô ≤ 2 m so với vị trí cũ
  departed --> closed: điểm rủi ro < ngưỡng thông báo (im lặng)
  departed --> flagged: điểm ≥ ngưỡng thông báo mềm
  flagged --> closed: nhân viên phản hồi, hoặc hết hạn chờ phản hồi
  lost --> closed: hết ngày / đóng cửa (dọn vé)
  closed --> [*]
```

| Trạng thái | Ý nghĩa | Hiện ở quầy |
|---|---|---|
| `parked` | Xe đang đỗ, đã hoặc chưa gán được chủ (`owner_status = known / unknown`) | Thẻ xe trong danh sách "Đang trông" |
| `moving` | Xe đang bị dịch chuyển trong bãi | Thẻ nhấp nháy nhẹ |
| `lost` | Mất dấu, có thể do xếp lại hoặc che khuất | Mục "Không rõ" thu gọn |
| `departed` | Đã xác nhận rời đi, đang chấm điểm (tức thời) | |
| `flagged` | Lượt rời có cảnh báo, đang chờ phản hồi | Thẻ cảnh báo |
| `closed` | Kết thúc; `close_reason ∈ {left_normal, left_flagged, lost_timeout, day_end, manual}` | Lịch sử |

**Chế độ xếp xe (TUY-123):** nhân viên bấm "Đang xếp xe" ở quầy, mặc định 5 phút, tối đa 15 phút, tự tắt. Trong thời gian này: chuyển động trong vùng đỗ không sinh lượt rời nếu xe không vượt vạch ra; lượt rời vẫn được chấm điểm nhưng giới hạn ở mức thông báo mềm. Thời gian bật và người bật được ghi lại.

## 4.5 Chấm điểm lượt rời

Mỗi luật trả về một tín hiệu có trọng số; điểm tổng giới hạn trong `[0, 1]` rồi nhân hệ số giờ (R5). **Mọi con số dưới đây là giá trị khởi đầu, sẽ chỉnh trong shadow mode** và lưu theo từng quán trong `rule_config`.

| Luật | Điều kiện | Đóng góp |
|---|---|---|
| R1 mạnh | `owner_sim < θ_low` (khởi đầu 0,35) và `taker_is_staff = false` và chủ đã biết | +0,45 |
| R1 vùng xám | `θ_low ≤ owner_sim < θ_high` (0,35–0,60) | +0,20 |
| R1 khớp | `owner_sim ≥ θ_high` | −0,40 |
| Không đối chiếu được | `owner_sim = null` (chủ không rõ hoặc taker bị che) | +0,10 |
| R6 dắt bộ | `ridden_within_s = null` hoặc > 10 và `walked_distance_m > 5` | +0,15 (không bao giờ tự đủ để cảnh báo) |
| R8 không ai ra | Camera cửa đang khỏe, vé có `dwell_min ≥ 3`, và không có `DoorExit` chưa dùng trong `[t_first_out − 90 s, t_first_out]` | +0,40 |
| R8 có người ra | Có `DoorExit` chưa dùng trong cửa sổ | −0,20 (đánh dấu exit đó đã "giải thích" một lượt rời) |
| Nhân viên | `taker_is_staff = true` | −0,50 |
| R5 giờ nhạy cảm | Camera đang `armed` (ngoài giờ hoặc quán vắng) | × 1,5 |
| R2 (P2) | Chủ đang `INSIDE` (thấy ở camera trong/cửa trong 60 s gần nhất) và R1 mạnh | +0,35 |

Mỗi `DoorExit` giải thích tối đa 1 lượt rời, gán tham lam theo thứ tự thời gian. Vé đỗ dưới 3 phút (khách mua mang đi) bỏ qua R8.

**Ngưỡng ra quyết định:**

| Điểm | Kết quả | Kênh |
|---|---|---|
| < 0,40 | Đóng im lặng (`left_normal`) | Chỉ log |
| 0,40–0,69 | **Thông báo mềm** (`level = notice`) | Thẻ ở quầy + âm "ting" nhẹ, không chuông |
| ≥ 0,70 | **Cảnh báo** (`level = alert`) | Thẻ ở quầy + chuông quầy; ngoài giờ thêm push tới chủ |
| ≥ 0,85 và ngoài giờ | **Rủi ro cao** (`level = critical`) | Như trên, P2 thêm còi/đèn camera nếu chủ quán bật |

Ban ngày không bao giờ tự bật loa ngoài (plan, nguyên tắc 3).

Tất cả đóng góp được lưu trong `departure.score_breakdown` (JSON) để màn hình quầy giải thích được "vì sao báo" và để shadow mode phân tích.

## 4.6 Alert manager: gộp trùng và vòng đời cảnh báo

- **Khóa gộp trùng:** `departure_id` cho lượt rời; `incident_id` cho R0. Một lượt rời sinh tối đa 1 cảnh báo; điểm tăng sau đó chỉ **nâng cấp** cảnh báo đang mở (notice → alert), không tạo cái mới.
- **Giới hạn tần suất:** tối đa 1 chuông mỗi 10 s ở quầy; nhiều cảnh báo dồn lại hiển thị thành chồng thẻ.
- **Không phản hồi không có nghĩa là trộm** (Codex review mục 3): cảnh báo không được phản hồi chỉ nhắc lại chuông 1 lần sau 30 s, rồi chuyển `unacknowledged` và nằm lại ở quầy. Không tự leo thang ra loa ngoài.

```mermaid
stateDiagram-v2
  [*] --> active: tạo
  active --> active: nâng cấp mức (gộp trùng)
  active --> acknowledged: nhân viên bấm "Đang kiểm tra"
  active --> unacknowledged: 2 phút không phản hồi
  acknowledged --> resolved: chọn kết quả
  unacknowledged --> resolved: chọn kết quả (muộn)
  resolved --> [*]
```

**Kết quả phản hồi** (`resolution`), cũng là nhãn huấn luyện cho P3:

| Giá trị | Nút ở quầy |
|---|---|
| `normal` | Bình thường (nút nhanh của thông báo mềm: lượt rời hợp lệ, không rõ là chủ hay người đi cùng) |
| `owner` | Đúng chủ xe |
| `acquaintance` | Người quen / lấy hộ |
| `staff` | Nhân viên dắt xe |
| `false_detection` | Hệ thống nhận sai (không có xe rời đi) |
| `suspicious_checked` | Đáng ngờ, đã kiểm tra, không mất |
| `theft` | Mất xe thật |
| `unknown` | Không rõ / bỏ qua |

## 4.7 Shadow mode

`site.alert_mode ∈ {shadow, live}`. Ở `shadow`, toàn bộ pipeline và chấm điểm chạy như thật, Alert manager tạo bản ghi `alert` với `delivered = false` và không gửi kênh nào. R0 có cờ riêng `r0_mode` để MVP-0 bật thật trong khi phần ban ngày vẫn ở shadow. Chi tiết đo lường ở [08](08-kiem-thu-va-shadow-mode.md).

## 4.8 Tính quyết định và tái lập

Engine luật là **hàm thuần** trên dòng sự kiện có dấu thời gian: cùng một dòng `NvrEvent`, `SlotObservation`, `TrackUpdate`, `DoorExit` cho ra cùng kết quả. Đồng hồ được truyền vào (không gọi `now()` bên trong) để test và chạy lại (replay) dữ liệu đã quay. Toàn bộ đầu vào của engine có thể ghi thành file `.jsonl` để tái hiện lỗi ở máy dev.

## 4.9 R9: cảnh báo sớm khi xe bắt đầu bị dắt đi (chờ cổng P0)

> Thiết kế: [thiết kế mục 15.1](../ai-parking-guard-thiet-ke.md#151-f1-cảnh-báo-sớm-khi-xe-bắt-đầu-bị-dắt-đi-luật-r9). Chưa code cho tới khi P0 đo được H4 và H5 ([kế hoạch P0](../p0-khao-sat-thuc-dia.md)). Mọi con số là giá trị khởi đầu.

**Khi nào chấm:** vé đang `moving`, xe đã rời vị trí đỗ ≥ 0,8 m, có taker tạm thời bám xe ≥ 1 s. Chấm lại mỗi 0,5 s cho tới khi xe vượt vạch ra, quay về ô, hoặc hết 20 s.

| Điều kiện | Đóng góp |
|---|---|
| `owner_sim < θ_low` và taker không phải nhân viên | +0,35 |
| `θ_low ≤ owner_sim < θ_high` | +0,10 |
| `owner_sim ≥ θ_high` hoặc taker là nhân viên | Không báo |
| Đang bật chế độ xếp xe | Không báo |
| Camera cửa khỏe và không có `DoorExit` chưa dùng trong 90 s | +0,30 |
| Có `DoorExit` chưa dùng trong 90 s | −0,20 |
| Xe đi về phía vạch ra (vận tốc hướng ra > 0,3 m/s) | +0,10 |

Điểm ≥ 0,45 thì tạo `early_notice` (mức `notice`: thẻ ở quầy và âm "ting", **không chuông**). Một vé chỉ có tối đa một `early_notice`. Khi lượt rời được xác nhận, `early_notice` gộp vào cảnh báo của lượt rời (cùng `alert_id`); nếu xe quay về ô, đóng với `close_reason = returned_to_slot`.

**Đặt vạch ra:** mỗi camera có thể có **vạch ra xa** (ở mép lòng đường hoặc mép khung hình) và **vùng trước vạch ra** nằm giữa vùng đỗ và vạch ra. Đo trong shadow mode: `lead_time_s = t_cross_exit − t_early_notice`; mục tiêu trung vị ≥ 5 s.

Shadow mode ghi `early_notice` như các cảnh báo khác nhưng không gọi kênh nào. Thêm chỉ số: số `early_notice` mỗi ngày, tỷ lệ `returned_to_slot`, và `lead_time_s`.
