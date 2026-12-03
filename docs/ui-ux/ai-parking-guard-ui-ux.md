# AI Parking Guard: Thiết kế UI/UX và kỹ thuật giao diện (v0.1)

> Ngày 21/11/2026. Dựa trên [kế hoạch v1.0](../ai-parking-guard-plan.md) (được ưu tiên) và [tài liệu thiết kế v0.2](../ai-parking-guard-thiet-ke.md).
> Prototype bấm được: [prototype.html](prototype.html) (mở bằng trình duyệt, không cần mạng ngoài trừ font).
> Phần kiến trúc backend do thread "Thiết kế kiến trúc kỹ thuật" phụ trách. Mục 2 và 8 ở đây là **hợp đồng dữ liệu phía giao diện**, cần khớp với thread đó.

## 0. Tóm tắt

- **4 bề mặt, 1 ứng dụng web cục bộ.** Máy chạy AI (PC Windows của quán) phục vụ một web app trong LAN. Ở MVP, điện thoại nhân viên mở trang quầy (chỉ reo khi màn hình bật); app Android có push là P2.
- **Một cảnh báo phải đọc được trong 2 giây:** ô nào, chuyện gì, ảnh đối chiếu "người đến bằng xe này" và "người đang lấy xe", một nút lớn "Tôi ra xem".
- **Không buộc tội.** Chữ "trộm" không xuất hiện ở đâu trong giao diện. Dùng "Kiểm tra xe", "Không chắc là chủ xe".
- **Phản hồi của nhân viên là dữ liệu.** Mỗi kết quả (đúng chủ, người quen, nhân viên dắt, có vấn đề, không rõ) là nhãn cho shadow mode và cho việc chỉnh ngưỡng.
- **Trạng thái hệ thống luôn hiện rõ.** Mất camera, mất đầu ghi, máy tắt, đang chạy thử, đang xếp xe: đều có dải trạng thái riêng, không tắt được bằng tay.
- **Lắp đặt là một quy trình có cổng nghiệm thu,** kết thúc bằng xếp loại quán: Đầy đủ / Chỉ ngoài giờ / Không hỗ trợ, rồi mới vào 14 ngày chạy thử.

## 1. Người dùng và nguyên tắc UX

| Vai | Thiết bị | Bối cảnh | Cần gì |
|---|---|---|---|
| Nhân viên phục vụ / trông xe | Điện thoại Android của mình hoặc của quán | Tay bận, đang bưng đồ, ồn | Biết ngay ô nào, ra xem, bấm 1 lần |
| Thu ngân / quầy | PC Windows (đang chạy phần mềm bán hàng) hoặc tablet/điện thoại cũ đặt ở quầy | Nhìn lướt, ở xa 1 m | Sơ đồ xe đang trông, chuông, nút "xếp xe" |
| Người lắp đặt (đội mình hoặc thợ camera) | Laptop hoặc điện thoại, trong LAN quán | Đứng ngoài bãi, 20–40 phút | Từng bước, có kiểm tra tự động, có kết luận rõ |
| Chủ quán | Điện thoại (chủ yếu), đôi khi PC | Xem cuối ngày hoặc khi có sự cố | Hôm nay ổn không, xem lại clip, chỉnh nhân viên, lịch, vùng che |

**Nguyên tắc**
1. **Tiếng Việt trước, câu ngắn, động từ rõ.** Không dùng thuật ngữ (ReID, homography, tracklet) trên màn hình của nhân viên và chủ quán. Chỉ màn hình lắp đặt mới hiện chỉ số kỹ thuật, và cũng kèm diễn giải.
2. **Mọi màn hình dùng một tay, ngón cái.** Vùng bấm tối thiểu 56 px, nút hành động chính ở nửa dưới màn hình.
3. **Màu đi kèm chữ và hình.** Đỏ = cần ra xem ngay, vàng = xem giúp, xanh = ổn, xám gạch chéo = không rõ. Không truyền thông tin chỉ bằng màu.
4. **Âm thanh và rung có "giọng" riêng** cho từng mức (mục 7.5), để nhân viên phân biệt mà không cần nhìn.
5. **Không ai bị bắt phải bấm.** Không bấm thì cảnh báo vẫn được ghi, chuyển lên quầy theo lịch leo thang, nhưng không bao giờ tự bật loa ngoài vào ban ngày (nguyên tắc 3 của kế hoạch).
6. **Một lượt xe rời = tối đa một cảnh báo.** Nhiều luật cùng kích hoạt thì gộp vào một thẻ, liệt kê lý do.
7. **Ảnh chỉ để đối chiếu, không để nhận dạng.** Ảnh crop nhỏ, không phóng to khuôn mặt, tự hết hạn cùng phiếu xe.
8. **Trạng thái lỗi to hơn trạng thái bình thường.** Khi hệ thống không nhìn thấy, phải nói rõ "đang không trông được ô A1–A4".

## 2. Mô hình dữ liệu mà giao diện hiển thị

Tên trường và giá trị theo đúng hợp đồng [06-du-lieu-va-api.md](../tech/06-du-lieu-va-api.md) mục 6.4. Bảng này chỉ ghi giao diện dùng trường nào để hiển thị gì; khi khác nhau, hợp đồng thắng.

| Kiểu (API) | Trường giao diện dùng | Hiển thị |
|---|---|---|
| `Site` | `name`, `mode` (`full` / `after_hours_only` / `unsupported`), `alert_mode` (`shadow` / `live`), `shadow_started_at`, `shadow_target_days`, `now_armed`, `unattended_until` | Dải trạng thái đầu mọi màn hình, thanh "Chạy thử ngày 5/14" |
| `Camera` | `name`, `role`, `status` (`online` / `offline` / `unknown`), `snapshot`, `calibrated` | Ảnh nền cho sơ đồ, vùng che |
| `SlotView` | `label` (A1…), `state` (`occupied` / `empty` / `unknown`), `ticket_id`, `since` | Sơ đồ quầy; `unknown` vẽ gạch chéo |
| `Zone` | `kind`: `slot`, `exit_line` (`out_direction`), `door_line`, `exclude` (AI bỏ qua), `privacy_mask` (tô đen ngay sau giải mã, chỉ có kiểu che đen) | Bước lắp đặt 6, màn vùng che CQ-05 |
| `Ticket` | `display_no` (hiện 3 chữ số, vd 047), `slot_id`, `state` (`parked` / `moving` / `lost` / `flagged` / `closed`), `opened_at`, `dwell_minutes`, `vehicle_image` | Phiếu xe trên quầy và điện thoại |
| `Alert` | `level` (`notice` / `alert` / `critical` / `system`), `status` (`active` / `acknowledged` / `unacknowledged` / `resolved`), `reasons[]` (`rule`, `code`, `params`), `images.arrival_person`, `images.taker`, `images.snapshot`, `clip`, `first_outward_at`, `acknowledged_by {id, name}`, `resolution` | Thẻ cảnh báo; "không ai nhận" là **trạng thái** `unacknowledged`, không phải kết quả |
| `Resolution` | `owner`, `acquaintance`, `staff`, `normal` (nút "Bình thường" của thông báo mềm), `false_detection`, `suspicious_checked`, `unknown`, `theft` | Nút kết quả NV-03 |
| Nhãn duyệt chạy thử | `legit`, `false_detection`, `theft_staged`, `missed_departure`, `unclear` | Màn CQ-03 |
| `StaffMode` | `active`, `started_by`, `ends_at` (5–15 phút) | Dải đếm ngược "Đang xếp xe" |
| `SystemStatusItem` | `component`, `status` (`ok` / `degraded` / `down`), `code` (`camera_offline`, `nvr_events_down`, …), `since` | Dải đỏ / vàng |
| Nhân viên, thiết bị đã ghép | `/staff`, `/clients`, `/staff/{id}/appearance` | Không có ảnh khuôn mặt cận. Ảnh ngoại hình toàn thân chỉ cho ca hiện tại (tự xóa khi hết ca, tối đa 16 giờ), chỉ chủ quán xem |

Tên gọi trong phần còn lại của tài liệu ("cảnh báo cứng", "thông báo mềm", "ngoài giờ") là tên hiển thị cho người dùng, tương ứng `alert`, `notice` và `alert`/`critical` ngoài giờ.

## 3. User flows

### 3.1 Cảnh báo cứng ban ngày (R1 hoặc R8, có thể cộng R6)

```mermaid
flowchart TD
  A[Xe ô A3 qua vạch ra, hướng ra ngoài] --> B{Gộp luật theo lượt rời}
  B -->|Điểm cao: R1 người dắt không khớp, R8 không ai ra cửa 90 giây| C[Cảnh báo CỨNG]
  B -->|Vùng xám| S[Thông báo MỀM, xem 3.2]
  B -->|Khớp chủ, hoặc đang xếp xe| Z[Đóng phiếu im lặng]
  C --> D[Màn quầy phủ thẻ đỏ + chuông, điện thoại đang mở cùng reo]
  D -->|Bấm Tôi ra xem| E[Đã nhận: các máy khác thấy Hoa đang ra xem]
  D -->|30 giây không ai nhận| G[Nhắc chuông lần 2, ghi chưa nhận, KHÔNG bật loa ngoài]
  E --> H{Chọn kết quả}
  H --> H1[Đúng chủ xe]
  H --> H2[Người quen / lấy hộ]
  H --> H3[Nhân viên dắt xe]
  H --> H5[Hệ thống nhận nhầm / Đáng ngờ đã kiểm tra / Không rõ]
  H --> H4[Mất xe, bấm 2 lần]
  H1 & H2 & H3 & H5 --> I[Đóng cảnh báo, lưu nhãn]
  H4 --> J[Clip được giữ, chủ quán nhận báo, có nút Xuất clip]
```

### 3.2 Thông báo mềm (vùng xám)
1. Chỉ gửi tới điện thoại, âm ngắn 1 lần, không lên quầy, không leo thang.
2. Thẻ vàng: "Xem giúp: xe ô B1 vừa rời, chưa chắc là chủ xe", 2 ảnh, 2 nút: **Bình thường** / **Ra xem**.
3. Không bấm sau 2 phút: tự gom vào "Đã bỏ qua", vẫn hiện trong lịch sử để chủ quán dán nhãn.

### 3.3 Ngoài giờ (R0, từ sự kiện đầu ghi)
1. Đầu ghi báo xâm nhập vùng để xe khi lịch là "đóng cửa".
2. Điện thoại của người trực đêm (chủ quán hoặc nhân viên ở lại) reo kiểu báo động, màn hình đen chữ đỏ.
3. Nếu chủ quán đã bật "Còi và đèn camera khi có người vào ban đêm", còi/đèn bật ngay (không chờ), app có nút **Tắt còi**.
4. Nút **Xem trực tiếp** mở ảnh mới nhất mỗi 1 giây; **Gọi 113** hiện số để bấm, app không tự gọi.

### 3.4 Chế độ xếp xe
1. Nhân viên bấm **Xếp xe 10 phút** trên điện thoại hoặc quầy (chọn 5/10/15 phút).
2. Mọi màn hình hiện dải xanh dương đếm ngược "Đang xếp xe, còn 08:12, do Minh bật".
3. Trong thời gian này, xe di chuyển dưới 3 m trong vùng đỗ không tạo cảnh báo; xe **qua vạch ra** vẫn báo (thông báo mềm).
4. Hết giờ tự tắt; có nút **Xong sớm**.

### 3.5 Lắp đặt và nghiệm thu (người lắp đặt, 20–40 phút)
```mermaid
flowchart LR
  L1[1. Máy chạy và kết nối] --> L2[2. Tìm camera và đầu ghi]
  L2 --> L3[3. Gán vai trò camera]
  L3 --> L4[4. Kiểm tra sự kiện đầu ghi]
  L4 --> L5[5. Chấm 4 điểm mặt đất + khoảng cách thật]
  L5 --> L6[6. Ô đỗ, vạch ra, cửa, vùng che]
  L6 --> L7[7. Lịch mở cửa và ghép thiết bị]
  L7 --> L8[8. Nghiệm thu: dắt xe qua từng lối ra, ngày và hồng ngoại, thử rút camera]
  L8 --> L9{Xếp loại quán}
  L9 -->|Đầy đủ| L10[Bật chạy thử 14 ngày]
  L9 -->|Chỉ ngoài giờ| L11[Chỉ bật R0, chạy thử 14 ngày]
  L9 -->|Không hỗ trợ| L12[Ghi lý do, đề xuất đổi góc camera hoặc thiết bị dự phòng]
```
Bước 4 chạy tự động: người lắp đặt đi qua vùng, hệ thống ghi lại đầu ghi có phát sự kiện "vượt hàng rào / xâm nhập" có lọc người/xe hay chỉ có motion thô. Kết quả quyết định R0 dùng sự kiện hay dùng AI trên PC.

### 3.6 Chạy thử (shadow mode) và duyệt mẫu
1. Trong 14 ngày, cảnh báo không gửi cho nhân viên. Chúng vào hàng "Duyệt chạy thử" của chủ quán/đội triển khai.
2. Mỗi ngày hệ thống lấy mẫu thêm 10–20 **lượt rời không có cảnh báo** để người duyệt xác nhận "bình thường" hay "đáng lẽ phải báo" (đo bỏ sót).
3. Màn duyệt hiển thị: ảnh trước/sau, clip 10 giây, 4–5 nút nhãn theo API review, phím tắt số trên PC.
4. Bảng chỉ số: báo giả / 100 lượt rời hợp lệ, báo giả / ngày có nhân viên, bỏ sót trong mẫu, p95 độ trễ, chia theo ngày/hồng ngoại. Cuối ngày 14 có nút **Bật cảnh báo thật**, chỉ sáng khi đạt ngưỡng đã thống nhất.

### 3.7 Mất camera hoặc máy chạy
- Camera mất hình > 10 giây: dải đỏ trên quầy và app "Camera Bãi xe mất hình từ 14:02. Đang không trông được ô A1–A6." Ô đỗ chuyển `UNKNOWN`.
- Đầu ghi mất kết nối: dải đỏ, R0 tạm không hoạt động.
- Máy chạy AI tắt: app điện thoại tự phát hiện mất nhịp tim (> 60 giây) và hiện "Máy trông xe đang tắt". Đây là lý do app phải có vỏ native riêng: web trong LAN chết theo máy chạy.
- Khi phục hồi: dải xanh 1 phút "Đã trông lại từ 14:09", và một mục trong lịch sử ghi khoảng thời gian mất trông.

## 4. Danh sách màn hình

| Mã | Bề mặt | Màn hình | Mục đích | Pha |
|---|---|---|---|---|
| NV-01 | Nhân viên | Trang chính | Trạng thái, xe đang trông, nút xếp xe | MVP-1 |
| NV-02 | Nhân viên | Cảnh báo cứng | Ảnh đối chiếu, lý do, "Tôi ra xem" | MVP-1 |
| NV-03 | Nhân viên | Chọn kết quả | 7 kết quả sau khi ra xem | MVP-1 |
| NV-04 | Nhân viên | Thông báo mềm | Bình thường / Ra xem | MVP-1 |
| NV-05 | Nhân viên | Báo động ngoài giờ | R0, tắt còi, xem trực tiếp | MVP-0 |
| NV-06 | Nhân viên | Chi tiết phiếu xe | Ảnh xe, giờ đến, ô | MVP-1 |
| NV-07 | Nhân viên | Ghép thiết bị | Quét QR từ quầy | MVP-0 |
| NV-08 | Nhân viên | Mất kết nối | Máy chạy tắt / camera mất | MVP-0 |
| Q-01 | Quầy | Sơ đồ bãi + dòng sự kiện | Nhìn lướt từ 1 m | MVP-1 |
| Q-02 | Quầy | Cảnh báo phủ màn hình | Giống NV-02, nút to hơn | MVP-1 |
| Q-03 | Quầy | Thông báo nổi trên Windows | Khi phần mềm bán hàng che trình duyệt | MVP-0 |
| Q-04 | Quầy | Chế độ ngoài giờ | Màn tối, chỉ trạng thái | MVP-0 |
| LD-01…09 | Lắp đặt | 9 bước ở mục 3.5 | Lắp và nghiệm thu | MVP-0 (1–4, 7–8), MVP-1 (5–6) |
| LD-10 | Lắp đặt | Báo cáo nghiệm thu | Xuất PDF cho chủ quán ký | MVP-1 |
| CQ-01 | Chủ quán | Hôm nay | Tóm tắt, tình trạng, việc cần làm | MVP-0 |
| CQ-02 | Chủ quán | Sự kiện | Lịch sử, lọc, xem clip, xuất clip | MVP-0 |
| CQ-03 | Chủ quán | Duyệt chạy thử | Dán nhãn, chỉ số, bật cảnh báo thật | MVP-1 |
| CQ-04 | Chủ quán | Nhân viên và thiết bị | Thêm, ghép QR, ai nhận cảnh báo đêm | MVP-0 |
| CQ-05 | Chủ quán | Vùng che riêng tư | Vẽ vùng che trên từng camera | MVP-0 |
| CQ-06 | Chủ quán | Cảnh báo và lịch | Giờ mở cửa, các luật bằng lời thường, còi đêm | MVP-0 |
| CQ-07 | Chủ quán | Dữ liệu và quyền riêng tư | Thời gian lưu, biển thông báo QR, Zalo (tắt mặc định) | MVP-0 |
| CQ-08 | Chủ quán | Hệ thống | Camera, máy chạy, cập nhật | MVP-0 |

## 5. Chi tiết các màn hình chính

### 5.1 Cảnh báo cứng (NV-02 / Q-02), thứ tự từ trên xuống
1. Dải đỏ: **KIỂM TRA XE Ô A3** + "vừa xong · 19:42:07".
2. Hai ảnh cạnh nhau, cùng kích thước: **Người đến bằng xe này (18:55)** và **Người đang dắt xe (bây giờ)**. Dưới mỗi ảnh là mô tả thô tự sinh nếu có (áo xanh, mũ trắng), không có tên.
3. Lý do bằng lời thường, mỗi dòng một luật, tag luật nhỏ ở cuối để đội kỹ thuật đọc:
   - "Người dắt xe không giống người đã đến" (R1)
   - "Không thấy ai đi ra từ cửa quán trong 90 giây trước" (R8)
   - "Xe bị dắt bộ, chưa nổ máy" (R6)
4. Ảnh toàn cảnh nhỏ, khung xe được tô viền.
5. Nút chính (cao 64 px, đỏ): **Tôi ra xem**. Bên dưới: liên kết nhỏ "Bỏ qua, có người khác xem".
6. Sau khi bấm: tên người nhận hiện cho mọi máy; mở NV-03 với 7 nút kết quả.

### 5.2 Màn quầy (Q-01)
- Bố cục ngang 16:9, chữ tối thiểu 20 px. Trái 2/3: sơ đồ bãi nhìn từ trên (vẽ từ hình học mét), mỗi ô hiện số phiếu và thời gian đỗ. Phải 1/3: dòng sự kiện và nút **Xếp xe**.
- Trên cùng: tên quán, chế độ (Ban ngày / Ngoài giờ / Chạy thử ngày 5/14), sức khỏe camera dạng chấm có chữ.
- Khi có cảnh báo cứng: viền màn hình nhấp đỏ 1 Hz (tắt nếu người dùng chọn giảm chuyển động), thẻ cảnh báo phủ giữa màn.
- Trên PC có phần mềm bán hàng: app khay hệ thống (tray) bật thông báo nổi luôn-ở-trên (Q-03), bấm vào mở thẻ cảnh báo.

### 5.3 Chấm 4 điểm mặt đất (LD-05)
- Ảnh tĩnh từ camera bãi xe. Người lắp đặt chạm lần lượt 4 điểm theo thứ tự: gần-trái, gần-phải, xa-phải, xa-trái (có hình minh họa thứ tự).
- Nhập 2 khoảng cách: cạnh 1→2 (ngang) và 2→3 (sâu). Gợi ý: "Gạch vỉa hè thường 40×40 hoặc 50×50 cm; đếm số viên gạch".
- Bấm **Kiểm tra lưới**: hệ thống vẽ lưới 1 m chồng lên ảnh. Người lắp đặt so lưới với vạch sơn, gạch, chiều dài xe máy (khoảng 1,9 m). Nếu xe trông dài 3 ô lưới là sai.
- Kết quả lưu `homography` + sai số ước lượng; hiện "Độ chính xác: tốt / tạm / kém" kèm lý do.

### 5.4 Ô đỗ, vạch ra, vùng che (LD-06)
- Hệ thống đề xuất lưới ô đỗ 0,8 × 2,0 m trên mặt đất trong vùng đã chấm; người lắp đặt chạm để bật/tắt từng ô, kéo để dời.
- Vạch ra: vẽ 1 đoạn thẳng, chạm mũi tên để đổi hướng "ra ngoài".
- Vùng che: chọn vỉa hè đối diện, cửa nhà hàng xóm, bàn khách. Vùng che được áp ngay khi giải mã khung hình, trước khi AI và lưu trữ thấy.

### 5.5 Nghiệm thu (LD-08)
- Bảng từng lối ra × ánh sáng (ngày, hồng ngoại). Mỗi dòng: **Bắt đầu thử** → người lắp đặt dắt xe thật đi qua → hệ thống tự chấm: thấy xe rời (có/không), qua vạch (có/không), độ trễ (giây), sự kiện đầu ghi (có/không).
- Thử hỏng: "Rút dây camera 15 giây" → phải thấy dải đỏ ở quầy và điện thoại trong 15 giây; cắm lại → hồi phục.
- Thử độ tải: chạy 10 phút khi phần mềm bán hàng mở, hiện CPU và độ trễ p95.
- Kết luận tự đề xuất, người lắp đặt có thể hạ mức (không được nâng mức khi có dòng trượt).

### 5.6 Chủ quán (CQ-01…08)
- Trang **Hôm nay** trả lời 3 câu: hệ thống có đang trông không, hôm nay có chuyện gì, có việc gì cần mình làm không (dán nhãn, ghép lại thiết bị).
- **Vùng che riêng tư** và **Dữ liệu**: viết bằng lời thường kèm lý do pháp lý ngắn ("Không quay vỉa hè đối diện để không thu hình người đi đường").
- Zalo/Telegram **không có trong pilot MVP-0** (ẩn). Khi có, mặc định tắt, bật phải đọc một câu: "Ảnh sẽ được gửi qua máy chủ của Zalo, ra ngoài quán." (theo review Codex).
- Còi ngoài trời chỉ có lựa chọn cho **ngoài giờ**; ban ngày chỉ có nút bật tay trên điện thoại.

## 6. Văn phong và từ ngữ

| Dùng | Không dùng | Lý do |
|---|---|---|
| Kiểm tra xe | Trộm xe, kẻ gian | Báo nhầm thì không xúc phạm ai |
| Không chắc là chủ xe | Người lạ | Có thể là người nhà |
| Người đang dắt xe | Đối tượng | Trung tính |
| Phiếu xe 047 | Session, track | Quen thuộc với vé giữ xe |
| Đang xếp xe | Staff mode | Lời thường |
| Chạy thử (im lặng) | Shadow mode | Lời thường; màn lắp đặt có thể ghi kèm "shadow mode" |
| Không trông được ô A1–A6 | Camera offline | Nói hậu quả, không nói lỗi kỹ thuật |
| Ngoài giờ | After-hours | |

Câu loa ngoài trời (chỉ ngoài giờ hoặc bật tay): *"Khu vực để xe đang được giám sát. Nhân viên vui lòng kiểm tra xe."*

## 7. Ghi chú design system

### 7.1 Ý tưởng
Lấy cảm hứng từ **vé giữ xe giấy** (số to, màu vàng, góc cắt) và **khung hình camera an ninh** (chữ đơn cách, dấu thời gian). Phiếu xe ảo là "vé" số 3 chữ số; mọi dấu thời gian hiển thị bằng font đơn cách.

### 7.2 Màu (token)
| Token | Sáng | Tối | Dùng cho |
|---|---|---|---|
| `--ink` | #13202B | #E7EDF2 | Chữ chính |
| `--paper` | #F3F6F8 | #0E161D | Nền |
| `--panel` | #FFFFFF | #16212A | Thẻ, bảng |
| `--muted` | #5B6B78 | #93A3B0 | Chữ phụ |
| `--ticket` | #F2C230 | #F2C230 | Số phiếu, điểm nhấn thương hiệu |
| `--alert` | #D12F27 | #FF5A4F | Cảnh báo cứng |
| `--warn` | #C77700 | #FFB547 | Thông báo mềm |
| `--ok` | #1E8457 | #3CCB8A | Ổn, đã đóng |
| `--info` | #2463C9 | #6EA2FF | Xếp xe, đang chạy thử |
| `--unknown` | gạch chéo `--muted` | | Ô không rõ |

Màu ngữ nghĩa luôn đi kèm biểu tượng và chữ. Độ tương phản chữ ≥ 4.5:1 trên cả hai nền.

### 7.3 Chữ
- **Be Vietnam Pro** (thiết kế cho tiếng Việt, dấu không bị dính): tiêu đề 700, nội dung 400/500.
- **Roboto Mono**: giờ, số phiếu, mã ô, chỉ số.
- Thang chữ: 13 / 15 / 17 / 20 / 26 / 34. Điện thoại nội dung 17, quầy tối thiểu 20.

### 7.4 Thành phần
- **Phiếu xe** (ticket): số phiếu nền vàng, ô, giờ đến, thời gian đỗ, ảnh xe nhỏ.
- **Ô đỗ** (slot tile): 4 trạng thái có xe / trống / không rõ (gạch chéo) / đang cảnh báo (viền đỏ nhấp).
- **Thẻ cảnh báo**: 3 mức SOFT (vàng), HARD (đỏ), NIGHT (nền đen, chữ đỏ).
- **Cặp ảnh đối chiếu**: luôn cùng tỉ lệ 3:4, nhãn trên ảnh, giờ dưới ảnh.
- **Dải trạng thái** (status band): đỏ (mất trông), xanh dương (xếp xe / chạy thử), xanh lá (đã phục hồi). Không có nút đóng.
- **Nút**: chính 56–64 px, phụ 48 px, liên kết chữ cho hành động hiếm.
- **Bước** (stepper) cho lắp đặt: số bước, trạng thái xong / đang / chưa, tự kiểm tra có biểu tượng.

### 7.5 Âm thanh và rung
| Mức | Âm | Rung | Lặp |
|---|---|---|---|
| SOFT | 1 tiếng "ting" | 1 nhịp ngắn | Không |
| HARD | 3 tiếng tăng dần | Dài–ngắn–dài | Mỗi 5 giây tới khi có người nhận, tối đa 45 giây |
| NIGHT | Còi liên tục | Liên tục | Tới khi bấm Tắt còi |
| Mất trông | 2 tiếng trầm | 2 nhịp | Một lần, nhắc lại sau 10 phút |

### 7.6 Tiếp cận
Vùng bấm ≥ 56 px, giảm chuyển động khi hệ điều hành yêu cầu, hỗ trợ chữ to của Android tới 130% không vỡ bố cục, không dựa vào màu, mọi ảnh có chú thích.

## 8. Kỹ thuật phía giao diện

> **Nguồn chuẩn là [06-du-lieu-va-api.md](../tech/06-du-lieu-va-api.md) và [05-canh-bao.md](../tech/05-canh-bao.md) của thread kiến trúc.** Khi mục 2–3 ở trên khác tên với hợp đồng đó, dùng tên trong hợp đồng. Mục này chỉ ghi cách giao diện dùng hợp đồng và những gì giao diện cần bổ sung.

### 8.1 Ánh xạ thiết kế sang hợp đồng
| Trong tài liệu này | Trong API |
|---|---|
| Thông báo mềm / cảnh báo cứng / ngoài giờ / mất trông | `AlertLevel`: `notice` / `alert` / `critical` (P2, có còi) / `system` |
| Mới, đã nhận, chưa ai nhận, đã đóng | `AlertStatus`: `active` / `acknowledged` / `unacknowledged` / `resolved` |
| 7 nút kết quả (NV-03) | `Resolution`: `owner`, `acquaintance`, `staff`, `false_detection`, `suspicious_checked`, `unknown`, `theft` (nút "Mất xe", bấm 2 lần) |
| "Bình thường" trên thông báo mềm | `resolve {resolution: "normal"}` (lượt rời hợp lệ, không khẳng định là chủ, để không làm sai nhãn ReID) |
| Nhãn duyệt chạy thử | `POST /review/{id}`: `legit`, `false_detection`, `theft_staged`, `missed_departure`, `unclear` |
| Xếp xe 5/10/15 phút | `POST /site/staff-mode {minutes: 5..15}` |
| Quán đang vắng | `POST /site/unattended {minutes}` |
| Lý do bằng lời thường | Dịch `reasons[].code` + `params` bằng `vi.json` phía giao diện |
| Dải trạng thái đỏ/vàng | `system.status` (`camera_offline`, `nvr_events_down`, `inference_slow`, …, mục 1.6 kiến trúc) |

### 8.2 Định tuyến cảnh báo (theo 05-canh-bao 5.2)
- `alert` trong giờ: màn quầy phủ thẻ + chuông tray **và** mọi điện thoại đang mở trang cùng lúc; chưa ai nhận sau 30 giây thì nhắc chuông lần 2 và chuyển `unacknowledged`. **Bản đầu của tài liệu này đề xuất điện thoại trước, quầy sau 15 giây; đã bỏ** vì ở MVP điện thoại chỉ là trang web, chỉ reo khi màn hình bật.
- Ngoài giờ / quán vắng: chỉ tới các thiết bị trong cùng Wi-Fi (màn quầy, điện thoại đang mở trang). Telegram **đang chờ quyết định** và cloud tùy gói kinh doanh, nên cả hai không có trong pilot MVP-0; giao diện chỉ để chỗ cho cài đặt này, ẩn mặc định. Còi camera chỉ ở P2, mức `critical`.
- Shadow mode: không gửi kênh nào trừ `system`; mọi cảnh báo vào `/review/queue`.

### 8.3 Bề mặt và route
- Web app: `/counter` (quầy, cũng dùng trên điện thoại nhân viên ở MVP), cài đặt/lắp đặt, chủ quán. Một SPA viết bằng **Preact + TypeScript + Vite** (kiểu React qua `preact/compat`), CSS thuần với biến (token ở mục 7.2), không dùng thư viện UI nặng, vì màn quầy chạy trên điện thoại/tablet Android cũ (xem [07-van-hanh.md](../tech/07-van-hanh.md) mục 7.1). Chạy trong LAN tại cổng 8640; dịch vụ tại quán viết bằng .NET, hợp đồng API không đổi.
- Màn quầy bắt buộc chạm **"Bắt đầu trông xe"** khi mở để mở khóa âm thanh; `apg-tray` là nguồn chuông chính trên PC.
- App Android (P2, TUY-131): vỏ native dùng lại giao diện `/counter` bản dọc, thêm push FCM chỉ văn bản và full-screen intent.

### 8.4 Bổ sung vào hợp đồng (thread kiến trúc đã thêm vào 06, 21/11)
1. `CounterSnapshot.slots[]` `{label, camera_id, state: occupied|empty|unknown, ticket_id}` và sự kiện `slot.updated`, để vẽ sơ đồ bãi ở quầy.
2. `Ticket.display_no` 1..999, đặt lại 04:00 mỗi ngày; giao diện hiện 3 chữ số trên nền vàng ("047").
3. `POST /alerts/{id}/seen {shown_at}` để đo p95 từ chuyển động ra ngoài đầu tiên tới lúc thẻ hiện trên màn hình; và `Alert.first_outward_at`.
4. `Site.shadow_started_at` (hoặc ngày thứ mấy) cho thanh "ngày 5/14".
5. Hai loại vùng tách riêng: `exclude` chỉ để AI bỏ qua, không che ảnh; `privacy_mask` tô đen ngay sau giải mã, trước AI, ảnh, crop và clip. Màn "Vùng che riêng tư" (CQ-05) chỉ tạo `privacy_mask`.
6. `acknowledged_by` / `resolved_by` là `{id, name}` để hiện "Hoa đang ra xem" trên mọi máy.

### 8.5 Quy tắc giao diện
- Mọi POST phản hồi có `Idempotency-Key`, bấm 2 lần không tạo 2 nhãn.
- Ảnh từ `MediaRef` hết hạn sau 15 phút: tự lấy lại URL; ảnh đã bị xóa theo hạn lưu thì hiện "Ảnh đã hết hạn lưu", không hiện lỗi.
- Mất `pong` 2 lần: dải đỏ toàn trang "Mất kết nối tới máy trông xe".
- Chuỗi hiển thị ở `vi.json`, sẵn cấu trúc cho `en.json`.

## 9. Câu hỏi mở
1. Nhân viên dùng điện thoại riêng hay quán cấp 1 máy chung? Ảnh hưởng ghép thiết bị và ai nhận cảnh báo.
2. Màn quầy chủ yếu là PC bán hàng (phải dùng thông báo nổi) hay một điện thoại/tablet riêng?
3. Ai trực đêm nhận R0: chủ quán ở nhà (ngoài LAN, cần Zalo hoặc kênh từ xa ở pha 2) hay người ở lại quán?
4. Ngưỡng nào để bật cảnh báo thật sau 14 ngày (ví dụ ≤ 2 báo giả mỗi ngày có nhân viên)?
