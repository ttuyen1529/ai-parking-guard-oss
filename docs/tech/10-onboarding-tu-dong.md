# 10. Onboarding tự động: chủ quán tự cài trong 15 phút

> Ngày: 23/11/2026 · v0.2: Tuyển đồng ý hướng đi ngày 23/11/2026 (mục 10.8) · Căn cứ: [kế hoạch v1.0](../ai-parking-guard-plan.md), [UI/UX 3.5 và 5.3–5.5](../ui-ux/ai-parking-guard-ui-ux.md), [02](02-tich-hop-nvr-rtsp.md), [07 mục 7.2](07-van-hanh.md#72-đóng-gói-và-cài-đặt-trên-windows), code trên `main` ngày 23/11 (`web/src/surfaces/owner/Setup.tsx`, `Acceptance.tsx`, `StaffDevices.tsx`, `Apg.Edge/Devices/DiscoveryService.cs`, `Api/Endpoints.cs`, `packaging/windows/Product.wxs`) và PR 18 (ONVIF PullPoint, đang mở).
>
> Tài liệu này chỉ là kế hoạch. Mọi đường dẫn API của hãng ghi ở đây **phải kiểm chứng trên thiết bị thật** ở pha khảo sát (TUY-100), như quy ước của [02](02-tich-hop-nvr-rtsp.md).

## 10.1 Mục tiêu

Hiện nay quy trình lắp đặt ([UI/UX 3.5](../ui-ux/ai-parking-guard-ui-ux.md)) được viết cho **người lắp đặt** (đội mình hoặc thợ camera), mất 20–40 phút, gồm 9 bước với nhiều khái niệm kỹ thuật: IP, cổng, hãng, mã vùng trên đầu ghi, 4 điểm mặt đất. Muốn bán cho hàng nghìn quán nhỏ thì không thể lần nào cũng cử người tới.

**Mục tiêu đề xuất:** chủ quán không rành kỹ thuật tự cài xong trên máy tính quầy trong **≤ 15 phút**, chỉ phải:

1. chạy file cài đặt,
2. nhập **một** mật khẩu đầu ghi (hoặc mã xác minh trên tem camera),
3. **xác nhận** các đề xuất của hệ thống bằng nút "Đúng" / "Sửa" (không tự vẽ từ đầu),
4. chọn giờ mở cửa,
5. quét một mã QR bằng điện thoại của mình.

Phần còn lại máy tự làm. Khi máy không tự làm được thì nó **nói rõ lý do và việc cần làm**, kèm nút "Nhờ hỗ trợ" (xem 10.6).

**Chỉ số đo** (ghi từ pilot MVP-0 trở đi, vào `audit_log` của trình cài đặt):

| Chỉ số | Mục tiêu MVP-0 | Mục tiêu MVP-1 |
|---|---|---|
| Thời gian từ lúc chạy MSI tới "đang chạy thử" | ≤ 20 phút | ≤ 15 phút |
| Số ô chủ quán phải tự gõ (không tính mật khẩu) | ≤ 3 | ≤ 1 |
| Tỷ lệ quán tự cài xong không cần gọi hỗ trợ | ≥ 50% | ≥ 80% |
| Tỷ lệ đề xuất vùng/vai trò camera được giữ nguyên | đo | ≥ 70% |

## 10.2 Các bước còn làm tay (theo code hiện tại)

Đối chiếu từng bước của luồng LD-01…08 với code trên `main`:

| # | Bước hiện tại | Hiện trạng trong code | Vấn đề với chủ quán |
|---|---|---|---|
| 1 | Sau khi cài, mở trang cài đặt | 07 mục 7.2 ghi bộ cài "mở trình duyệt `/setup`", nhưng `Product.wxs` **chưa có** bước này | Cài xong không thấy gì, không biết làm gì tiếp |
| 2 | Tạo tài khoản chủ quán | Có `POST /auth/bootstrap` (chỉ nhận từ 127.0.0.1) nhưng **web chưa có màn nào gọi nó** | Không vào được trang cài đặt nếu không có người biết gọi API |
| 3 | Mạng Wi-Fi để ở "Riêng tư" | Firewall chỉ mở cổng 8640 cho profile Private; không kiểm tra profile hiện tại | Rất nhiều máy để mạng ở "Công cộng", điện thoại không vào được màn quầy và không ai biết vì sao |
| 4 | Tìm đầu ghi | Có nút "Dò thiết bị trong mạng" (quét cổng + WS-Discovery), rồi bấm "Dùng địa chỉ này" để điền IP | Phải tự chọn đúng dòng trong danh sách IP, tự chọn hãng |
| 5 | Nhập tài khoản | Form IP / cổng / tài khoản / mật khẩu / hãng; khuyên tự tạo tài khoản `apg` quyền thấp trên đầu ghi | Tạo tài khoản trên đầu ghi là việc của thợ camera; chủ quán thường không biết mật khẩu nào là mật khẩu đầu ghi |
| 6 | Bật sự kiện trên đầu ghi | LD-04 chỉ **thử** 30 giây rồi báo "chỉ có chuyển động thô, nên bật Xâm nhập vùng có lọc người/xe trên đầu ghi" | Chủ quán phải vào menu đầu ghi để bật. Với Hikvision, sự kiện chỉ tới `alertStream` khi liên kết "Báo trung tâm giám sát" (Notify Surveillance Center) được bật, một bước ẩn mà ngay cả thợ cũng hay quên |
| 7 | Gán vai trò camera | Bảng chọn tay "Bãi xe / Lối vào / Cửa quán / Trong quán / Khác" cho từng kênh | Đầu ghi 8–16 kênh, chủ quán phải nhớ kênh nào quay đâu |
| 8 | Vẽ vùng, vạch, vùng che | `ZoneEditor` vẽ tay đa giác, vạch có hướng; có nút "Đọc vùng từ đầu ghi" (Hikvision) nhưng vạch đọc về vẫn phải chạm chọn hướng; ô "Mã vùng trên đầu ghi" gõ tay | Khái niệm "vạch lối ra có hướng", "mã vùng" quá kỹ thuật |
| 9 | Hiệu chỉnh mặt đất | `CalibrationEditor`: chạm 4 điểm theo thứ tự, gõ 2 khoảng cách bằng mét, đếm viên gạch | Khó nhất với chủ quán; sai thứ tự điểm là sai cả hình học |
| 10 | Lịch mở cửa | Màn CQ-06 riêng | Ổn, nhưng nằm ngoài luồng cài đặt |
| 11 | Ghép điện thoại | Có mã 6 số + QR (`StaffDevices.tsx`, `Pair.tsx`), hết hạn 10 phút | Ổn; thiếu bước "ghép điện thoại chủ quán" ngay trong luồng cài |
| 12 | Nghiệm thu | `Acceptance.tsx`: dắt xe qua từng lối ra, ngày và hồng ngoại, thử rút dây camera | Phải đứng ngoài bãi nhưng màn nghiệm thu đang ở trên PC quầy |
| 13 | Chọn cấu hình AI | **Đã tự động**: `apg-vision autoconfig` (PR 6) chạy lần đầu có camera bật AI | Không cần làm gì |
| 14 | Biển thông báo Nghị định 13 | 07 mục 7.6: bộ cài sinh file in A4/A5 | Chưa thấy trong luồng; chủ quán cần được nhắc in và dán |

Tóm lại: phần **AI và hiệu năng đã tự động**, còn phần **kết nối đầu ghi, cấu hình đầu ghi và hình học bãi xe** vẫn dựa vào người có kỹ thuật.

## 10.3 Luồng đề xuất: 5 màn hình

```mermaid
flowchart LR
  A[0. Cài MSI<br/>tự kiểm tra máy, mạng] --> B[1. Tìm đầu ghi<br/>tự dò, tự nhận hãng]
  B --> C[2. Mật khẩu đầu ghi<br/>1 ô duy nhất]
  C --> D[3. Xác nhận camera<br/>vai trò + vùng đề xuất]
  D --> E[4. Giờ mở cửa + QR điện thoại]
  E --> F[Chạy thử 14 ngày<br/>nghiệm thu dần trên điện thoại]
```

Mỗi màn có **một** câu hỏi chính, một nút chính ở nửa dưới, tiến trình "Bước 2/4" ở trên. Chữ theo văn phong mục 6 của UI/UX. Chỉ số kỹ thuật (IP, firmware, fps) ẩn sau "Chi tiết cho thợ".

Màn `Setup.tsx` hiện có **giữ nguyên** làm "Chế độ thợ lắp" (link ở cuối mỗi màn) cho người lắp đặt và cho các ca không tự động được.

### Màn 0. Bộ cài MSI (không có màn web)

MSI đang chạy với quyền Administrator nên làm luôn các việc hệ thống, mỗi việc có log và không chặn cài đặt nếu lỗi:

| Việc | Cách | Ghi chú |
|---|---|---|
| Kiểm tra máy | Đã có trong 07 mục 7.2 (Win10 1909+, RAM, ổ đĩa) | Thêm: CPU có iGPU Intel không, báo trước "máy này chỉ chạy được chế độ ngoài giờ" nếu quá yếu, dựa trên ngưỡng của autoconfig |
| Profile mạng | Đọc profile của card đang có default gateway. Nếu là **Public**, hỏi một câu trong MSI: "Cho phép điện thoại trong quán kết nối tới máy này?" → đặt profile **Private** (`Set-NetConnectionProfile`) | Đây là thay đổi cài đặt hệ thống: chỉ làm khi chủ quán bấm đồng ý, ghi lại để gỡ cài đặt trả về như cũ |
| Mở trình duyệt | Custom action cuối MSI mở `http://127.0.0.1:8640/setup` sau khi dịch vụ lên (chờ `GET /health` tối đa 60 s) | Thêm shortcut "Cài đặt AI Parking Guard" trên Desktop và mục trong menu khay |
| Tài khoản chủ quán | Trang `/setup` mở từ 127.0.0.1 và edge chưa có chủ → web tự gọi `POST /auth/bootstrap`, lưu token, **không hỏi gì** | Tên quán hỏi ở màn 4 (có giá trị mặc định "Quán của tôi"). Bootstrap đã giới hạn chỉ 127.0.0.1 nên an toàn |
| Chống ngủ máy | Đã có (Power Plan) | |

### Màn 1. Tìm đầu ghi (tự động hoàn toàn khi chỉ có 1 thiết bị)

Mở màn là dò ngay, không cần bấm. Dò theo **3 lớp song song**, đều không cần mật khẩu:

1. **WS-Discovery ONVIF**: đã có (`WsDiscovery.cs`).
2. **Giao thức dò riêng của hãng** (mới): Hikvision SADP (multicast UDP, cổng 37020) và Dahua DHDiscover (UDP 37810). Hai giao thức này trả **model, serial, firmware, số kênh, trạng thái đã kích hoạt** mà không cần đăng nhập, và vẫn thấy được thiết bị đã tắt ONVIF. Cần kiểm chứng định dạng gói tin trên thiết bị thật (TUY-100) và ghi fixture.
3. **Quét cổng** 80/554/8000/37777 trên /24: đã có (`DiscoveryService.cs`).

Sau đó **xếp hạng** để tự chọn:

- Ưu tiên **đầu ghi** (nhiều kênh) hơn camera lẻ; ưu tiên thiết bị Hikvision/Dahua (có sự kiện thông minh) hơn ONVIF thuần.
- Nếu chỉ có 1 ứng viên hợp lệ: hiện thẳng "Đã tìm thấy đầu ghi Hikvision 8 kênh" + ảnh chụp kênh 1 (sau khi có mật khẩu) và đi tiếp.
- Nếu có nhiều: hiện thẻ to theo **tên dễ hiểu** ("Đầu ghi Dahua 16 kênh", "Camera Ezviz"), không hiện IP. Chọn nhiều cũng được.
- Nếu không thấy gì: chẩn đoán theo thứ tự và nói thành câu: máy không có mạng → máy ở mạng khác với đầu ghi (ví dụ Wi-Fi khách) → chỉ thấy camera cloud (Imou/Ezviz tắt LAN, xếp `unsupported` theo 02 mục 2.5) → "Nhờ hỗ trợ".

Hãng tự nhận theo kết quả dò, **bỏ ô chọn hãng** khỏi luồng chính (vẫn còn ở chế độ thợ).

### Màn 2. Mật khẩu đầu ghi (một ô)

Chỉ một ô "Mật khẩu đầu ghi", tài khoản mặc định `admin` (ẩn sau "Đổi tài khoản"). Gợi ý ngay dưới ô, theo hãng đã nhận:

- Hikvision/Dahua: "Là mật khẩu bạn dùng khi xem camera trên màn hình đầu ghi. Không phải mật khẩu app Hik-Connect / DMSS."
- Ezviz/Imou: "Là **mã xác minh 6 chữ in hoa** trên tem dưới đáy camera" kèm ảnh minh họa tem (xem [hướng dẫn Ezviz](../huong-dan-thu-ezviz.md)).
- Nút "Tôi không biết mật khẩu" → mở mẫu tin nhắn soạn sẵn để gửi thợ lắp camera (copy hoặc chia sẻ qua Zalo bằng share sheet của điện thoại, không gửi thay chủ quán).

**Về thử mật khẩu mặc định:** chỉ thử khi lớp dò của hãng cho biết thiết bị là đời cũ (firmware trước khi hãng bắt buộc đặt mật khẩu lúc kích hoạt), và **tối đa 1 lần** cho mỗi thiết bị (`admin/12345` với Hikvision đời cũ, `admin/admin` với Dahua đời cũ). Lý do giới hạn: đầu ghi khóa tài khoản sau vài lần sai, và 02 mục 2.6 đã chốt dừng sau 3 lần 401. Tổng số lần thử (mặc định + chủ quán gõ) không vượt 3 trong 30 phút; nếu sắp chạm ngưỡng thì UI nói rõ "Còn 1 lần thử, sai nữa đầu ghi sẽ khóa 30 phút". Nếu thử mặc định thành công thì **báo chủ quán đổi mật khẩu** (rủi ro bảo mật lớn của quán, không phải của ta), nhưng không tự đổi.

Thiết bị **chưa kích hoạt** (SADP/DHDiscover báo `inactive`) gần như không gặp ở quán đã dùng camera; nếu gặp thì chuyển sang chế độ thợ, không tự kích hoạt.

Mật khẩu đúng thì edge làm tiếp, **không hỏi thêm**:

| Việc tự động | Hikvision (ISAPI) | Dahua (CGI) | ONVIF | Ghi chú |
|---|---|---|---|---|
| Tạo tài khoản `apg` quyền thấp (xem trực tiếp + nhận sự kiện), mật khẩu ngẫu nhiên 20 ký tự | `POST /ISAPI/Security/users` + quyền | `userManager.cgi?action=addUser` | `CreateUsers` (nếu hỗ trợ) | Dùng `admin` đúng một lần rồi **xóa mật khẩu admin khỏi RAM**, chỉ lưu `apg` (DPAPI). Hỏi một câu xác nhận "Cho phép tạo tài khoản riêng cho AI Parking Guard trên đầu ghi?" vì đây là thay đổi trên thiết bị của quán. Không được thì dùng tiếp `admin` và ghi cảnh báo |
| Bật gửi sự kiện tới phần mềm | Bật `notificationMethod=center` trong `/ISAPI/Event/triggers/{event}-{ch}` cho motion, fielddetection, linedetection | Bật `EventHandler` của `MotionDetect` | Không cần | Bỏ bước ẩn số 6 ở 10.2. Lưu cấu hình cũ để hoàn tác khi gỡ |
| Đồng bộ giờ | `PUT /ISAPI/System/time` (NTP hoặc giờ PC) | `configManager.cgi` NTP | `SetSystemDateAndTime` | Chỉ khi lệch > 60 s (`clock_skew`); hỏi trước vì ảnh hưởng ghi hình của đầu ghi |
| Liệt kê kênh, tên kênh, ảnh chụp từng kênh | Đã có | Đã có | Đã có (PR 18) | Chụp song song, hiện ngay ở màn 3 |
| Ghim MAC + serial | Đã có trong 07 mục 7.4 | | | |

Mọi thay đổi lên đầu ghi đi qua một lớp `IDeviceProvisioner` mới (tách khỏi `IDeviceConnector` để connector chỉ đọc), mỗi thao tác có `Apply` và `Revert`, ghi `audit_log`.

### Màn 3. Xác nhận camera (đề xuất trước, người xác nhận sau)

Hiện **lưới ảnh chụp** mọi kênh (ảnh to, không có bảng). Mỗi ảnh có nhãn vai trò **đã đoán sẵn** và vùng **đã vẽ sẵn**, chủ quán chỉ chạm "Đúng" hoặc đổi.

**Đoán vai trò camera** (theo thứ tự tin cậy):

1. **Tên kênh trên đầu ghi**: nhiều quán đặt "Bai xe", "Cong", "Quay thu ngan", "Kho". So khớp không dấu với từ điển nhỏ tiếng Việt và tiếng Anh. Rẻ, có ngay ở MVP-0.
2. **AI trên ảnh chụp** (MVP-1, dùng YOLOX đã có): lấy 3–5 ảnh mỗi kênh trong 1–2 phút, đếm xe máy và người. Kênh có **nhiều xe máy đứng yên** → `parking`; kênh thấy người đi qua một khung cửa và không có xe → gợi ý `door`; kênh có bàn ghế, nhiều người ngồi → `indoor` (mặc định **không bật AI** với `indoor`, theo nguyên tắc tối thiểu hóa ở 07 mục 7.6).
3. Không đoán được → `other`, không bật AI.

Chỉ kênh `parking` (và `door` nếu có) được bật AI; số kênh bật tối đa bằng số camera mà `autoconfig` cho phép trên máy này. Nếu vượt thì hệ thống chọn kênh có nhiều xe nhất và nói rõ "Máy này trông được 2 camera".

**Đề xuất vùng bãi xe, vạch lối ra, vùng che** (MVP-1, cho kênh `parking`):

| Vùng | Cách đề xuất | Độ tin cậy dự kiến |
|---|---|---|
| `parking_area` | Hợp các khung xe máy **đứng yên** qua nhiều ảnh (và ô đỗ thực tế qua vài giờ chạy thử), nới 15%, lấy đa giác lồi | Cao nếu lúc cài có ≥ 3 xe trong bãi; nếu bãi trống thì nói "Chưa có xe để đoán; hệ thống sẽ tự đề xuất lại sau khi có khách" |
| `exit_line` | Cạnh của vùng bãi xe phía có chuyển động hướng ra khỏi khung (đường), lấy từ track trong 1–2 phút; hướng "ra ngoài" là hướng xe/người rời đi | Trung bình; luôn cần xác nhận |
| `privacy_mask` | Phần ảnh **phía bên kia đường** (vùng có người đi bộ ngang qua mà không bao giờ có xe đỗ, nằm xa hơn vạch lối ra), và cửa nhà bên nếu có | Thấp; chỉ đề xuất, mặc định bật để nghiêng về riêng tư |
| `door_line` | Kênh `door`: đoạn ngang ở nơi track người xuất hiện/biến mất nhiều nhất | Thấp ở MVP-1; R8 chỉ bật khi người lắp xác nhận |
| Vùng từ đầu ghi | Hikvision: đọc vùng/vạch đã cài (đã có `sync-nvr`); tự điền `nvr_rule_id`; **tự chọn hướng** vạch bằng hướng chuyển động thấy trong lúc dò (thay cho chạm mũi tên) | |

Màn xác nhận vùng chỉ có 3 nút: **Đúng rồi** / **Kéo để sửa** (kéo đỉnh, không vẽ lại) / **Vẽ lại** (mở `ZoneEditor` hiện có). Nhãn bằng lời thường: "Khu để xe", "Lối xe ra", "Phần che đi (không quay)".

**Hiệu chỉnh mặt đất tự động** (MVP-1, thay cho chấm 4 điểm):

- Xe máy phổ thông ở VN dài khoảng 1,8–2,0 m, rộng 0,7 m, và thường đỗ song song nhau. Từ nhiều khung xe đứng yên ở các độ sâu khác nhau, ước lượng homography mặt đất bằng tối ưu (giả thiết mặt phẳng, chiều dài xe theo phân phối đã biết), rồi dựng lưới 1 m như hiện nay.
- Kết quả hiện như màn "Kiểm tra lưới" hiện có: "Độ chính xác: tốt / tạm / kém". Nếu `kém` hoặc bãi trống thì lùi về `CalibrationEditor` 4 điểm hiện có, chỉ ở chế độ thợ.
- Tinh chỉnh dần: lượt rời trong chạy thử cho thêm quỹ đạo xe để cập nhật homography (chỉ khi sai số giảm, có log).
- **Đây là phần nghiên cứu**, cần kiểm chứng trên dữ liệu quay ở P0: đo sai số so với chấm 4 điểm thủ công trên ≥ 10 góc camera thật. Nếu sai số > 20% thì giữ chấm tay cho MVP-1 và để tự động sang P2 (cùng lúc với app khảo sát marker).

### Màn 4. Giờ mở cửa, tên quán và điện thoại

- **Giờ mở cửa**: 3 nút mẫu ("Sáng 6h – tối 22h", "Cả ngày 24h", "Tự chọn") thay cho form lịch. Ghi bằng `PUT /schedule` hiện có.
- **Tên quán**: một ô, có sẵn "Quán của tôi".
- **Ghép điện thoại của chủ quán**: hiện ngay QR to (dùng `POST /auth/pairing-codes` với `role=owner`), câu "Mở camera điện thoại, quét mã này". Điện thoại quét xong thì màn PC tự chuyển "Đã ghép điện thoại của bạn". Ghép nhân viên để sau, nhắc ở trang **Hôm nay**.
- **Biển thông báo**: nút "In biển thông báo camera" (file A4/A5 ở 07 mục 7.6). Đánh dấu "đã dán" làm sau trên điện thoại.
- Nút chính: **Bắt đầu chạy thử**. Từ đây theo shadow mode 14 ngày như cũ.

### Sau màn 4: nghiệm thu dần trên điện thoại

Thay vì bắt nghiệm thu đủ ngay hôm cài (LD-08), chuyển phần lớn sang **trong chạy thử**, làm trên **điện thoại** của chủ quán vì phải đứng ngoài bãi:

- Thẻ việc cần làm ở trang **Hôm nay**: "Dắt thử 1 xe qua lối ra (2 phút)". Điện thoại hiện "Bây giờ dắt xe qua…", hệ thống tự chấm bằng `commissioning/runs` hiện có, báo "Đã thấy" hoặc "Chưa thấy, thử đứng gần hơn".
- Thử hồng ngoại: tự nhắc lúc trời tối (ánh sáng `ir` đã có từ TUY-126).
- Thử rút dây camera và thử độ tải 10 phút: bỏ khỏi luồng chủ quán. Độ tải đo **tự động** từ `health_sample` trong 3 ngày đầu (CPU, p95 lúc phần mềm bán hàng chạy); mất camera thì kiểm khi xảy ra thật, hoặc thợ làm ở chế độ thợ.
- Xếp loại quán (`full` / `after_hours_only` / `unsupported`) **tự đề xuất** từ kết quả tích lũy; cổng "Bật cảnh báo thật" giữ nguyên điều kiện ở 08 mục 8.4.

## 10.4 Trước và sau

| | Hiện tại | Sau MVP-0 | Sau MVP-1 |
|---|---|---|---|
| Ai cài | Người lắp đặt | Chủ quán, có hỗ trợ từ xa | Chủ quán |
| Ô phải gõ | IP, cổng, tài khoản, mật khẩu, tên kênh, mã vùng, 2 khoảng cách | Mật khẩu | Mật khẩu |
| Thao tác trên đầu ghi | Tạo tài khoản, bật sự kiện, bật "báo trung tâm" | Không (tự làm qua API) | Không |
| Vai trò camera | Chọn tay | Đoán theo tên kênh, xác nhận | Đoán bằng AI, xác nhận |
| Vùng, vạch, che | Vẽ tay | Đọc từ đầu ghi (Hikvision), còn lại vẽ tay | Đề xuất sẵn, kéo để sửa |
| Hiệu chỉnh | 4 điểm + 2 khoảng cách | (MVP-0 không cần) | Tự động từ xe máy, lùi về 4 điểm khi kém |
| Nghiệm thu | Ngay hôm cài, trên PC | Ngay hôm cài, trên điện thoại | Dần trong chạy thử, trên điện thoại |

## 10.5 Lộ trình theo pha

Ánh xạ vào các pha của [kế hoạch](../ai-parking-guard-plan.md#4-các-pha). Mã `OB-n` là issue Linear trong project "AI Parking Guard":

| OB | Linear | OB | Linear | OB | Linear |
|---|---|---|---|---|---|
| OB-1 | TUY-156 | OB-8 | TUY-147 | OB-14 | TUY-151 |
| OB-2 | TUY-157 | OB-9 | TUY-148 | OB-15 | TUY-161 |
| OB-3 | TUY-143 | OB-10 | TUY-159 | OB-16 | TUY-152 |
| OB-4 | TUY-144 | OB-11 | TUY-149 | OB-17 | TUY-153 |
| OB-5 | TUY-145 | OB-12 | TUY-160 | OB-18 | TUY-154 |
| OB-6 | TUY-146 | OB-13 | TUY-150 | OB-19 | TUY-155 |
| OB-7 | TUY-158 | | | | |

### P0. Khảo sát (23/11 – 14/12/2026): đo trước khi làm

| Mã | Việc | Xong khi |
|---|---|---|
| OB-1 | Thêm cột vào ma trận tương thích (TUY-100): SADP/DHDiscover trả gì, đã kích hoạt chưa, mật khẩu mặc định còn dùng không, có tạo được user quyền thấp qua API không, có bật được `center` linkage qua API không, profile mạng của PC quầy, chủ quán có biết mật khẩu đầu ghi không, tên kênh thường đặt gì | Có số liệu ở 15–20 quán |
| OB-2 | Quay dữ liệu bãi xe cho đề xuất vùng và hiệu chỉnh tự động (gộp với việc quay dữ liệu P0 có sẵn): ảnh tĩnh nhiều giờ + 4 điểm chấm tay làm nhãn đúng | ≥ 10 góc camera có nhãn hiệu chỉnh tay |
| OB-3 | Thử "chủ quán tự cài" bằng giấy (paper prototype 5 màn) với 5 chủ quán, đo chỗ họ bị kẹt | Ghi lại 5 phiên, sửa luồng |

### MVP-0 (15/12/2026 – 11/01/2027): bỏ bước kết nối và cấu hình đầu ghi

| Mã | Việc | Phụ thuộc |
|---|---|---|
| OB-4 | Màn chào lần đầu: `/setup` từ 127.0.0.1 tự gọi `bootstrap`; MSI mở trình duyệt sau khi dịch vụ lên, thêm shortcut Desktop và mục trong menu khay | TUY-113 |
| OB-5 | MSI kiểm tra profile mạng, hỏi và đặt Private; hoàn tác khi gỡ | TUY-113 |
| OB-6 | Dò Hikvision SADP + Dahua DHDiscover trong `Apg.Connectors/Discovery`, gộp vào `DiscoveryService`, xếp hạng và tự chọn thiết bị; fixture từ thiết bị thật | OB-1, PR 18 |
| OB-7 | Luồng mật khẩu một ô: tự nhận hãng, gợi ý theo hãng, thử mặc định có giới hạn, đếm số lần thử chung với chống khóa ở 02 mục 2.6 | OB-6 |
| OB-8 | `IDeviceProvisioner` (Apply/Revert, audit): tạo user `apg`, bật `center` linkage và sự kiện motion, đồng bộ giờ; Hikvision và Dahua trước, ONVIF chỉ đọc | OB-1 |
| OB-9 | Màn xác nhận camera bản MVP-0: lưới ảnh chụp, đoán vai trò theo tên kênh, đọc vùng từ đầu ghi và tự điền `nvr_rule_id` | |
| OB-10 | Màn 4: lịch mẫu, tên quán, QR ghép điện thoại chủ quán (`role=owner`), nút in biển thông báo | |
| OB-11 | Đo onboarding: ghi thời gian từng màn, số lần sửa đề xuất, số lần gọi hỗ trợ; báo cáo theo quán | |

**Tiêu chí xong MVP-0:** ở 5 quán pilot, ≥ 3 quán chủ quán tự cài tới "chạy thử" không cần gõ gì ngoài mật khẩu, thời gian ≤ 20 phút.

### MVP-1 (12/01 – 08/03/2027): bỏ bước vẽ và hiệu chỉnh

| Mã | Việc | Phụ thuộc |
|---|---|---|
| OB-12 | Đoán vai trò camera bằng YOLOX trên ảnh mẫu, chọn kênh bật AI theo giới hạn của `autoconfig` | TUY-116, TUY-117 |
| OB-13 | Đề xuất `parking_area`, `exit_line` (kèm hướng), `privacy_mask`; màn "Đúng / Kéo để sửa / Vẽ lại"; đề xuất lại khi bãi trống lúc cài | Pipeline ô đỗ và tracker (TUY-118–121) |
| OB-14 | Hiệu chỉnh mặt đất từ xe máy đứng yên, chấm chất lượng như `Calibration.cs`, lùi về 4 điểm khi kém; tinh chỉnh dần từ lượt rời | OB-2, quyết định sau khi đo sai số |
| OB-15 | Nghiệm thu dần trên điện thoại: thẻ việc ở **Hôm nay**, dắt thử xe, nhắc thử hồng ngoại, độ tải tự đo từ `health_sample` | TUY-125, TUY-126 |

**Tiêu chí xong MVP-1:** ≥ 80% quán pilot tự cài không gọi hỗ trợ; ≥ 70% đề xuất vùng được giữ nguyên hoặc chỉ kéo sửa; sai số hiệu chỉnh tự động trong 20% so với chấm tay.

### P2 (09/03 – 03/05/2027): khi có app Android và cloud

| Mã | Việc |
|---|---|
| OB-16 | App Android tự tìm máy trông xe trong LAN (UDP broadcast/mDNS) và **tự ghép lại khi PC đổi IP**. Hiện token gắn với origin `http://<IP>:8640`, nên khi router cấp IP khác cho PC thì mọi điện thoại mất ghép; trước P2 thì khay hiện "Địa chỉ máy đã đổi, quét lại mã QR" |
| OB-17 | Hỗ trợ từ xa có kiểm soát (cần gói có cloud): chủ quán bấm "Nhờ hỗ trợ", tạo mã phiên ngắn hạn, đội hỗ trợ xem màn cài đặt (không có ảnh camera nếu chủ quán không đồng ý) |
| OB-18 | App khảo sát marker AR (đã có trong kế hoạch P2) thay cho hiệu chỉnh tự động khi góc camera khó |
| OB-19 | Nối người giữa camera trong và ngoài: đề xuất `door_line` và cặp camera tự động cho R2 |

### P3: sản phẩm hóa

Gói cài sẵn cho thợ camera (cấu hình mẫu theo model đầu ghi), OTA (TUY-139) tự cập nhật bộ nhận diện hãng và từ điển tên kênh.

## 10.6 Khi không tự động được

Mỗi lỗi ở luồng chủ quán phải có **một câu giải thích + một việc cụ thể**, không có mã lỗi trần:

| Tình huống | Câu hiện cho chủ quán | Hướng xử lý |
|---|---|---|
| Không tìm thấy thiết bị | "Máy này chưa thấy đầu ghi. Đầu ghi và máy tính có cắm cùng một modem không?" | Hiện sơ đồ cắm dây; quét lại; chế độ thợ (nhập IP) |
| Chỉ thấy camera cloud | "Camera Ezviz này chưa bật xem trong mạng nội bộ." | Hướng dẫn bật "LAN Live View" trong app; không bật được thì `unsupported` |
| Sai mật khẩu, sắp khóa | "Sai mật khẩu. Còn 1 lần thử trước khi đầu ghi tạm khóa 30 phút." | Mẫu tin nhắn hỏi thợ camera |
| Không tạo được user `apg` | (không hiện cho chủ quán) | Dùng `admin`, ghi cảnh báo cho đội hỗ trợ |
| Đầu ghi không có sự kiện thông minh | "Đầu ghi này chỉ báo chuyển động. Ban đêm có thể báo nhầm nhiều hơn." | MVP-1 dùng AI trên PC cho R0 |
| Máy yếu | "Máy này chỉ đủ trông ngoài giờ." | Theo kết quả `autoconfig`; gợi ý thiết bị dự phòng |
| Bãi trống lúc cài | "Chưa có xe để đoán khu để xe. Hệ thống sẽ đề xuất lại khi có khách." | Thẻ việc ở **Hôm nay** sau vài giờ |

## 10.7 Rủi ro và nguyên tắc an toàn

1. **Thay đổi trên đầu ghi của quán** (tạo user, bật liên kết sự kiện, chỉnh giờ) có thể ảnh hưởng ghi hình hiện có. Mỗi thay đổi phải hỏi một lần, có `Revert`, được hoàn tác khi gỡ cài đặt, và ghi `audit_log`.
2. **Khóa tài khoản đầu ghi** do thử mật khẩu: tổng ≤ 3 lần trong 30 phút, dùng chung bộ đếm với connector.
3. **Đề xuất sai mà chủ quán bấm "Đúng" cho nhanh**: shadow mode 14 ngày và cổng phát hành ở 08 mục 8.4 vẫn là chốt chặn; trang **Hôm nay** hiện "Vùng bãi xe được đề xuất tự động, kiểm lại" cho tới khi có lượt rời đầu tiên khớp.
4. **Quyền riêng tư**: camera `indoor` mặc định tắt AI; vùng che được đề xuất và mặc định bật; không nhận diện khuôn mặt trong bất kỳ bước tự động nào.
5. **Giao thức dò của hãng** (SADP, DHDiscover) không có tài liệu công khai đầy đủ; chỉ đọc gói trả lời, không gửi lệnh cấu hình qua các giao thức này.

## 10.8 Quyết định

Tuyển trả lời ngày 23/11/2026: "Nếu về kĩ thuật làm được thì mình oke". Các đề xuất dưới đây được lấy làm hướng đi, với điều kiện kiểm được trên thiết bị thật ở OB-1.

| # | Câu hỏi | Quyết định |
|---|---|---|
| 1 | Chủ quán tự cài có là luồng chính từ MVP-0 không? | Có. Ở pilot đội mình đứng cạnh quan sát, không làm thay |
| 2 | Phần mềm có được **tự tạo tài khoản và bật liên kết sự kiện** trên đầu ghi của quán không? | Có, luôn hỏi chủ quán trước, có hoàn tác và nhật ký. Đầu ghi không cho làm qua API thì dùng tiếp `admin` |
| 3 | Có thử mật khẩu mặc định đời cũ không? | Có, tối đa 1 lần cho mỗi thiết bị, và nhắc chủ quán đổi mật khẩu |
| 4 | Hiệu chỉnh tự động từ xe máy làm ở MVP-1 hay để P2? | Quyết sau khi đo sai số trên dữ liệu P0 (OB-2): sai số ≤ 20% so với chấm tay thì làm ở MVP-1 |
