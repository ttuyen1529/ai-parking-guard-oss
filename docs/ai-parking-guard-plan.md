# AI Parking Guard: Kế hoạch triển khai (v1.1)

> Ngày chốt v1.0: 21/11/2026 · Cập nhật v1.1: 23/11/2026 sau bản đánh giá khả thi (xem mục 7). Tổng hợp từ [tài liệu thiết kế](ai-parking-guard-thiet-ke.md) (mục 0–15, gồm review của Fable và Codex). Khi hai tài liệu mâu thuẫn, **kế hoạch này được ưu tiên**.
>
> **Trạng thái 23/11/2026: dừng viết code 6 tuần để kiểm chứng thực địa** theo [kế hoạch P0](p0-khao-sat-thuc-dia.md). Chỉ sửa lỗi và làm công cụ phục vụ khảo sát cho tới cổng 2 ngày 03/01/2027.

## 1. Sản phẩm trong một câu
Phần mềm chạy trên **phần cứng cửa hàng đã có** (đầu ghi, PC/laptop Windows cũ, điện thoại Android cũ) dùng camera sẵn có để trông xe khách. Hệ thống phát hiện xe bị dắt đi bất thường và báo cho nhân viên. Giá trị chính là **răn đe tại chỗ, cảnh báo sớm khi xe bắt đầu bị dắt đi, clip bằng chứng khi có tranh chấp, và bảo vệ ngoài giờ**; ban ngày nó hỗ trợ nhân viên, không thay thế họ. Không bán như "AI bắt trộm" hay "dịch vụ giữ xe".

## 2. Nguyên tắc đã chốt
1. **Phần cứng có sẵn trước.** Thứ tự ưu tiên: sự kiện đầu ghi/camera → PC Windows → Android. Thiết bị mới (mini PC cũ, rồi Pi 5 + Hailo hay RK3588) chỉ là dự phòng.
2. **Dữ liệu ở lại cửa hàng.** Không nhận diện khuôn mặt, embedding bị xóa khi phiếu xe đóng, clip lưu 24–72 giờ.
3. **Cảnh báo ở pilot chỉ gửi cục bộ cho nhân viên.** Loa ngoài không tự bật ban ngày, trừ khi chủ quán bật riêng tính năng răn đe tự động (F2, mục 6) sau shadow mode. Ngoài giờ, loa chỉ bật cho sự kiện rủi ro cao.
4. **Bãi xe được mô hình hóa bằng ô đỗ** (có xe / trống / không rõ, có trễ chống nhiễu), xác nhận xe rời đi bằng vạch ra và chuyển động hướng ra ngoài. ReID chỉ là tín hiệu phụ.
5. **Tín hiệu mạnh nhất là "có ai vừa đi ra khỏi quán không" (R8),** lấy từ camera cửa, không phải từ so khớp ngoại hình.
6. **Hình học bằng mét:** hiệu chỉnh mỗi camera bằng 4 điểm trên mặt đất và 1–2 khoảng cách thật. App AR dùng marker để sau.
7. **Shadow mode là cổng phát hành:** mỗi quán chạy 2 tuần ở chế độ im lặng trước khi bật cảnh báo.
8. **Chỉ dùng mô hình giấy phép Apache/MIT** (YOLOX, D-FINE, RT-DETR, OSNet). Không dùng JEPA trong lộ trình.
9. **Kiểm chứng trước khi làm tiếp (mới ở v1.1).** Không mở lại việc code tính năng mới cho tới khi qua cổng P0; thứ tự làm tính năng theo giá trị đã chứng minh ở thực địa, không theo độ khó kỹ thuật.

## 3. Luật cảnh báo đã chốt

| Luật | Nội dung | Pha |
|---|---|---|
| R0 | Xâm nhập vùng để xe ngoài giờ hoặc khi không có nhân viên (sự kiện của đầu ghi) | MVP-0 |
| R1 | Xe rời ô và vượt vạch ra, người dắt xe không khớp chủ (thông báo mềm khi rơi vào vùng xám) | MVP-1 |
| R6 | Xe bị dắt bộ ra xa (chỉ là tín hiệu cộng điểm, không báo một mình) | MVP-1 |
| R8 | Xe rời đi mà không có ai ra qua cửa trong 0–90 giây trước đó | MVP-1 (quán có camera thấy cửa) |
| **R9** | **Cảnh báo sớm:** xe bắt đầu bị dịch ra khỏi ô bởi người không khớp người gửi, trước khi vượt vạch ra (thông báo mềm, F1 ở mục 6) | MVP-1, chờ cổng P0 |
| R2 | Xe rời đi khi chủ đang ở trong quán (trạng thái `INSIDE` đầy đủ) | Pha 2 |
| R4 | Tư thế phá khóa (pose) | Pha 2, chỉ ngoài giờ |
| R3 | Lảng vảng | Chỉ ngoài giờ, đã bỏ ban ngày |

## 4. Các pha

| Pha | Thời gian dự kiến | Mục tiêu | Tiêu chí hoàn thành |
|---|---|---|---|
| **P0. Khảo sát và kiểm chứng** | 23/11/2026 – 03/01/2027 | Phỏng vấn 22–26 chủ quán và các nhóm phụ, khảo sát phần cứng, kiểm tra đặt cọc và giá, quay dữ liệu ở 3–5 quán pilot, thử cảnh báo sớm bằng người thật, thử loa, thử tìm clip, rà soát pháp lý. Chi tiết: [p0-khao-sat-thuc-dia.md](p0-khao-sat-thuc-dia.md) | Qua cổng 1 (20/12) và cổng 2 (03/01/2027) theo bảng tiêu chí ở mục 9 của kế hoạch P0 |
| **MVP-0. Chỉ dùng sự kiện, ngoài giờ** | Phần còn lại sau cổng P0 | App Windows nhận sự kiện đầu ghi Hikvision/Dahua, theo vùng và lịch, gửi ảnh, chuông quầy | Chạy ổn 2 tuần ở 5 quán; đo số cảnh báo mỗi ngày |
| **MVP-1. Ban ngày, 1 camera, PC Windows** | Dời theo kết quả cổng P0 | Phát hiện, ô đỗ, liên kết xe với chủ, R1/R6/R8, **R9 cảnh báo sớm, răn đe tại chỗ bấm tay, clip bằng chứng** (nếu P0 chứng minh giá trị), hiệu chỉnh hình học, nghiệm thu, shadow mode | Báo giả trên 100 lượt rời hợp lệ, recall kịch bản dàn dựng, p95 độ trễ, độ phủ, tách theo quán và ánh sáng; thêm thời gian cảnh báo sớm đến trước lúc xe vượt vạch ra |
| **P2. Nhiều camera và Android** | Dời theo kết quả cổng P0 | Trạng thái `INSIDE` (R2), nối người giữa camera trong và ngoài, tích hợp POS, app Android, app khảo sát bằng marker, Zalo, loa ngoài, **răn đe tự động ban ngày** (nếu chủ quán bật) | Pilot 10 quán trong 1 tháng, ≥ 70% muốn dùng tiếp |
| **P3. Sản phẩm hóa** | Dời theo kết quả cổng P0 | Bộ phân loại học từ phản hồi, quản lý từ xa/OTA, cập nhật, gói bán, SKU thiết bị dự phòng | Giảm báo giả ≥ 30% so với chỉ dùng luật, sẵn sàng bán |

## 5. Rủi ro hàng đầu cần theo dõi
1. **Người trả tiền không phải người mất xe.** Quán thường chỉ phải đền khi đã nhận giữ xe; một quán có thể vài năm mới gặp một vụ. Kiểm ở P0 (H1, H2).
2. **Ngoài giờ đã có app camera làm miễn phí** (Hikvision, Dahua, Imou, Ezviz), nên MVP-0 một mình không đủ để bán.
3. **Cảnh báo ban ngày đến khi xe đã đi.** Một vụ mất 10–30 giây. Giảm bằng F1 (báo từ lúc xe bắt đầu bị dịch, vạch ra đặt xa hơn) và F2 (răn đe ngay tại chỗ); đo cửa sổ thời gian thật ở P0 (H4).
4. Báo giả do nhân viên xếp xe, người nhà lấy hộ, vỉa hè đông. F1 làm rủi ro này tăng, vì báo sớm hơn thì ít thông tin hơn (H5).
5. Máy có sẵn bị tắt hoặc quá yếu; mỗi hãng/đời đầu ghi có API khác nhau; nhiều quán dùng camera Wi-Fi cloud khóa RTSP (H3).
6. Góc camera không bao hết bãi xe, che khuất, hồng ngoại ban đêm.
7. Pháp lý: dữ liệu cá nhân (Nghị định 13/2023, Luật 91/2025), quảng cáo "trông xe" có thể làm quán thành bên nhận giữ xe, nội dung loa, trọng số OSNet huấn luyện trên MSMT17.

## 6. Tính năng bổ sung sau đánh giá khả thi (chờ kiểm chứng)

Ba tính năng dưới đây nhắm thẳng vào rủi ro 1 và 3. Chúng **chưa được làm** cho tới khi P0 cho thấy giá trị; thiết kế chi tiết ở [thiết kế mục 15](ai-parking-guard-thiet-ke.md#15-tính-năng-bổ-sung-sau-đánh-giá-khả-thi-v03), [04 mục 4.9](tech/04-luat-va-state-machine.md) và [05 mục 5.6–5.7](tech/05-canh-bao.md).

| # | Tính năng | Tóm tắt | Pha dự kiến | Kiểm chứng ở P0 |
|---|---|---|---|---|
| **F1** | **Cảnh báo sớm khi xe bắt đầu bị dắt đi (R9)** | Ngay khi xe bị dịch khỏi ô hơn khoảng 0,5–1 m bởi người không khớp người gửi, không phải nhân viên, không đang bật chế độ xếp xe, quầy nhận một thông báo mềm. **Vạch ra đặt xa chỗ đỗ hơn** (mục tiêu 3–8 m, ở mép lòng đường hoặc mép khung hình) để có thêm vài giây giữa lúc báo sớm và lúc xe ra khỏi tầm. Khi xe vượt vạch ra, lượt rời được chấm điểm như cũ và có thể nâng lên chuông. | MVP-1 | H4, H5, thử nghiệm Wizard of Oz |
| **F2** | **Răn đe tại chỗ bằng giọng nói** | Phát một câu trung tính qua loa của camera (nói chuyện hai chiều, còi) hoặc loa ở quầy hướng ra cửa. Ban ngày: nhân viên bấm một nút trên thẻ cảnh báo (MVP-1); tự phát chỉ khi chủ quán bật riêng, sau shadow mode, với lượt có R9 mạnh cộng R8 (P2). Ngoài giờ: tự phát cho `critical` như trước. | Bấm tay: MVP-1; tự phát: P2 | H6, thử loa 1 tuần |
| **F3** | **Clip bằng chứng cho tranh chấp** | Mỗi lượt đến và rời có sẵn ảnh xe, ảnh người lúc đến và lúc đi, và clip ngắn, tìm được theo giờ và ô đỗ. Xuất một gói gồm clip, ảnh, thời điểm và mã SHA-256 để đưa công an hoặc giải quyết với khách (lấy nhầm xe, mất mũ, xe trầy). Dựng trên chức năng xuất clip đã có (`POST /media/{id}/export`). | MVP-1 | H7, câu hỏi C10 và D14 |

**Đã cân nhắc và không đưa vào:** gắn vé hoặc thẻ cho từng xe lúc gửi. Cách này không hợp với cách app vận hành (không thêm thao tác cho khách hay nhân viên lúc gửi xe).

## 7. Đánh giá khả thi ngày 23/11/2026

Kết luận: làm được về kỹ thuật nhưng chưa có bằng chứng nên làm; ước lượng (phán đoán, không phải số đo) cơ hội thành việc kinh doanh sống được với mô hình hiện tại khoảng 10–20%. Lời khuyên: dừng code 4–6 tuần để kiểm chứng ở quán thật, thử thêm hai phân khúc có nỗi đau rõ hơn (chuỗi nhỏ 5–50 điểm, nhà trọ và chung cư mini), bán qua thợ và đại lý camera, thu phí lắp và bán theo năm. Các tiêu chí dừng của bản đánh giá đã được đưa vào [kế hoạch P0 mục 9](p0-khao-sat-thuc-dia.md#9-tiêu-chí-đi-tiếp-đổi-hướng-hoặc-dừng).

Danh sách công việc chi tiết nằm trong Linear project "AI Parking Guard".
