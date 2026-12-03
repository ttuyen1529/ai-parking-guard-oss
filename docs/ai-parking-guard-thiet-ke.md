# AI Parking Guard: Concept và thiết kế kỹ thuật (v0.3)

> Ngày: 21/11/2026 · Trạng thái: bản nháp v0.2 (ưu tiên phần cứng có sẵn), chưa có code/repo
> Mục tiêu: tận dụng camera có sẵn ở cửa hàng nhỏ (quán cà phê, tạp hóa, tiệm thuốc, quán ăn...) không thuê nổi bảo vệ, để **trông xe khách bằng AI chạy hoàn toàn tại chỗ (edge)**.

---

## 0. Tóm tắt khuyến nghị

1. **MVP không cần nhận diện khuôn mặt.** Liên kết "xe ↔ người" bằng *quỹ đạo* (người bước xuống từ xe nào) + *ReID ngoại hình* (quần áo, mũ, dáng). Như vậy rẻ hơn, chạy nhẹ hơn và tránh được nhóm "dữ liệu sinh trắc học" (dữ liệu nhạy cảm) theo Nghị định 13/2023.
2. **Pipeline MVP:** phát hiện vật thể nano (YOLO-n hoặc D-FINE-N/RT-DETR-lite) → tracker ByteTrack/OC-SORT → ReID nhẹ (OSNet x0.25) → **máy trạng thái theo luật** (rule-based) cho từng xe. Pose (RTMPose-t) chỉ thêm ở pha 2 để bắt hành vi phá khóa.
3. **"jev type" = họ mô hình JEPA** (I-JEPA, V-JEPA, V-JEPA 2 của Meta). Đánh giá: **chưa phù hợp làm lõi realtime trên edge** (backbone ViT-L/H, nặng). Nên dùng ở pha 3 làm *teacher* hoặc trích đặc trưng để học "cảnh bình thường" và phát hiện bất thường, rồi chưng cất (distill) xuống mô hình nhỏ.
4. **Ưu tiên phần cứng cửa hàng đã có (v0.2):** (a) tận dụng **sự kiện thông minh có sẵn của đầu ghi/camera** (vượt hàng rào, xâm nhập vùng có lọc người/xe) làm "cò súng" để đánh thức AI, (b) chạy AI trên **PC/laptop cũ của quán** bằng OpenVINO/ONNX Runtime với chế độ tiết kiệm (chỉ suy luận khi có chuyển động, chỉ vùng bãi xe, độ phân giải thấp), (c) hoặc trên **điện thoại Android cũ** cho quán 1–2 camera, kiêm luôn màn hình quầy và chuông. Thiết bị mới (Pi 5 + Hailo, RK3588, Jetson) chỉ là **phương án dự phòng** khi quán không có máy nào chạy 24/7 đủ sức. Chi tiết ở mục 5.
5. **Cảnh báo 3 cấp:** (1) thông báo kèm ảnh cho nhân viên (Telegram/Zalo), (2) chuông trong quầy, (3) loa ngoài phát câu cảnh báo chung chung. Cấp 3 không bao giờ "buộc tội" ai cụ thể.
6. **Rủi ro số 1 là báo động giả** (nhân viên dắt xe xếp lại, người nhà lấy xe hộ, bãi xe đông che khuất). Thiết kế phải có: danh sách nhân viên, nút "xác nhận/bỏ qua" với phản hồi để hiệu chỉnh ngưỡng, và chế độ "chỉ báo nhân viên" làm mặc định.
7. **Pháp lý:** dán biển thông báo có camera AI, lưu trữ ngắn (ví dụ 24–72 giờ cho ảnh crop, xóa embedding khi xe rời đi), không đưa dữ liệu ra khỏi cửa hàng, chú ý thêm **Luật Bảo vệ dữ liệu cá nhân 2025** (theo hiểu biết hiện tại có hiệu lực từ 01/01/2026; cần xác minh tình trạng và các nghị định hướng dẫn).
8. **Giấy phép mô hình:** Ultralytics YOLO là **AGPL-3.0**. Nếu bán sản phẩm đóng thì phải mua license doanh nghiệp, hoặc chọn mô hình Apache-2.0 (D-FINE, RT-DETRv2, YOLOX, PP-PicoDet).

---

## 1. Bối cảnh và giả định

| Hạng mục | Thực tế ở Việt Nam |
|---|---|
| Camera | Hikvision, Dahua, Imou, Ezviz, KBVision, camera "no-name" Wi-Fi. Phần lớn có RTSP (Imou/Ezviz đôi khi phải bật trong app, có model khóa RTSP). Đầu ghi (NVR/DVR) thường đã có, có thể lấy luồng từ NVR. |
| Độ phân giải | Main stream 2–4MP, sub stream 640×360 hoặc D1. Ban đêm hồng ngoại (ảnh đen trắng). |
| Bãi xe | Vỉa hè trước cửa, xe máy đỗ sát nhau 2–3 hàng, thường có người dắt xếp lại. Một số quán có ô tô đỗ dọc đường. |
| Người dùng | Chủ quán và 1–3 nhân viên, dùng Zalo nhiều, ít kỹ thuật. |
| Mạng | Wi-Fi/cáp quang gia đình, có lúc mất mạng, mất điện. |

**Giả định quan trọng:** hệ thống *hỗ trợ* nhân viên trông xe, không thay thế trách nhiệm pháp lý của việc giữ xe và không phải bảo hiểm.

---

## 2. Luồng người dùng (user flows)

### 2.1 Lắp đặt (10–20 phút)
1. Cắm hộp edge vào router (LAN) và nguồn.
2. Chủ quán quét QR trên hộp → mở web app/PWA (hoặc Zalo Mini App ở bản sau).
3. Hộp tự dò camera qua **ONVIF WS-Discovery**, quét các URL RTSP phổ biến theo hãng. Người dùng nhập user/mật khẩu camera.
4. Chọn camera "ngoài" (thấy bãi xe) và camera "trong" (thấy cửa ra vào/quầy, nếu có).
5. Vẽ vùng trên ảnh chụp: **vùng đỗ xe**, **vùng cửa ra vào**, **vùng lối đi/đường**, (tùy chọn) vùng loại trừ.
6. Đăng ký nhân viên: đứng trước camera 10 giây để lấy embedding ngoại hình theo ca (đồng phục giúp ích rất nhiều), hoặc bật "chế độ nhân viên dắt xe" bằng nút trên app.
7. Kết nối kênh cảnh báo: Telegram bot (miễn phí, làm nhanh) hoặc Zalo OA/ZNS; ghép chuông/loa (xem mục 6).
8. Chạy "thử nghiệm": nhân viên tự dắt 1 xe đi, kiểm tra cảnh báo đến đúng.

### 2.2 Vận hành hằng ngày (không cần thao tác)
- Khách đỗ xe → hệ thống tạo "phiếu xe ảo" (ảnh xe + ảnh người đi xe, không lưu khuôn mặt rõ nét nếu bật chế độ làm mờ).
- Màn hình quầy (tablet/điện thoại cũ) hiện danh sách xe đang trông: thời gian đỗ, ảnh xe, trạng thái chủ (trong quán/không thấy).
- Khách lấy xe → hệ thống tự đối chiếu, khớp thì đóng phiếu im lặng.

### 2.3 Khi có cảnh báo
1. Nhân viên nhận thông báo: ảnh xe, ảnh "người đang lấy xe" cạnh ảnh "người đã đến bằng xe này", độ tin cậy, nút **[Đúng chủ / Người quen] [Kiểm tra ngay] [Báo động]**.
2. Nếu không ai phản hồi trong N giây (mặc định 15s) và mức nghiêm trọng cao → bật chuông trong quầy → nếu vẫn không phản hồi và xe đang rời đi → loa ngoài.
3. Mọi phản hồi được lưu làm nhãn để điều chỉnh ngưỡng cho quán đó.

### 2.4 Xem lại
- Dòng thời gian sự kiện trong ngày, clip ngắn 10–20 giây quanh sự kiện (lưu trên hộp), xuất clip khi cần trình báo công an.

---

## 3. Kiến trúc tổng thể

```
 Camera(s) RTSP ──► [Ingest: GStreamer/FFmpeg, sub stream 5–10 fps]
                        │
                        ▼
              [Detector nano: person, motorbike, bicycle, car]
                        │
                        ▼
              [Tracker: ByteTrack / OC-SORT, mỗi camera]
                        │
          ┌─────────────┼───────────────────────┐
          ▼             ▼                       ▼
 [ReID người      [Vehicle "fingerprint":   [Pose (pha 2) cho
  OSNet x0.25]     màu + ReID xe + (tùy     người ở gần xe]
          │        chọn) biển số]               │
          └─────────────┼───────────────────────┘
                        ▼
        [Association Engine: xe ↔ người, theo vùng & thời gian]
                        ▼
        [Anomaly Engine: máy trạng thái + luật + điểm rủi ro]
                        ▼
   [Alert Manager] ──► Telegram/Zalo · chuông trong · loa ngoài · đèn camera
                        ▼
   [SQLite + ảnh crop + clip vòng (ring buffer)] ── [Web UI cục bộ]
                        ▼ (tùy chọn, chỉ metadata)
   [Cloud nhẹ: quản lý thiết bị, cập nhật OTA, đẩy thông báo]
```

**Nguyên tắc:** video và embedding *không rời khỏi hộp*. Cloud chỉ nhận metadata sự kiện và ảnh thumbnail cảnh báo (nếu chủ quán bật), phục vụ đẩy thông báo khi điện thoại không ở cùng mạng.

**Stack gợi ý:** Python cho prototype (dễ thử), chuyển phần nóng sang C++/Rust hoặc dùng **DeepStream (Jetson) / Hailo TAPPAS / RKNN** khi tối ưu. Message bus nội bộ: MQTT (Mosquitto). DB: SQLite. UI: web app nhỏ (FastAPI + Svelte/React) phục vụ trong LAN.

---

## 4. Pipeline phát hiện và liên kết

### 4.1 Lựa chọn mô hình

| Thành phần | Lựa chọn MVP | Phương án khác | Ghi chú |
|---|---|---|---|
| Phát hiện vật thể | YOLO11n/YOLO26n (Ultralytics) hoặc **D-FINE-N** | RT-DETRv2-S, YOLOX-Nano, PP-PicoDet | Fine-tune trên ảnh bãi xe máy VN (xe đỗ dày, che khuất, ban đêm IR). D-FINE/RT-DETR là Apache-2.0, YOLO Ultralytics là AGPL. Lớp cần: person, motorbike, bicycle, car, (thêm) "người đang ngồi trên xe". |
| Tracking | **ByteTrack** | OC-SORT, BoT-SORT | ByteTrack nhẹ, không cần GPU. OC-SORT tốt hơn khi che khuất. BoT-SORT dùng ReID, nặng hơn. |
| ReID người | **OSNet x0.25** (torchreid, ~0.2M tham số) | OSNet-AIN, MobileNetV3 ReID, CLIP-ReID (nặng) | Chỉ chạy khi cần (lúc đỗ xe và lúc lấy xe), không chạy mọi khung hình. |
| Nhận diện xe | Embedding ReID xe (OSNet huấn luyện trên dữ liệu xe máy) + histogram màu + vị trí đỗ | Biển số: detector biển + PaddleOCR/LPRNet (biển VN 1–2 dòng) | Biển số xe máy thường bị che/khuất, nên là tín hiệu phụ. |
| Pose | (pha 2) **RTMPose-t** hoặc YOLO-pose-n | MoveNet Lightning | Phát hiện cúi/ngồi xổm sát xe, tay ở ổ khóa/bánh xe lâu bất thường. |
| Bất thường học được | (pha 3) JEPA / autoencoder đặc trưng | xem 4.4 | |

### 4.2 Liên kết xe ↔ người (Association)

Ý tưởng cốt lõi: **người "sinh ra" từ chiếc xe**. Khi một xe vừa dừng trong vùng đỗ, track người xuất hiện tách ra khỏi bbox xe (hoặc track "người trên xe" tách thành 2 track) trong vòng vài giây là chủ xe (hoặc người đi cùng).

Thuật toán (mỗi xe):
1. Xe vào vùng đỗ và đứng yên > `T_park` (ví dụ 5s) → tạo `VehicleSession`.
2. Trong cửa sổ `[t_stop − 3s, t_stop + 15s]`, tìm các track người có điểm bắt đầu hoặc quỹ đạo giao với bbox xe (IoU > 0.1 hoặc khoảng cách tâm < 1.2 × chiều rộng xe). Chấm điểm theo: thời gian gần, khoảng cách, hướng đi (từ xe về phía cửa).
3. Gán 1–2 người có điểm cao nhất làm `owners` (xe máy hay chở 2 người). Lưu 3–5 embedding ReID tốt nhất (ảnh rõ, ít che) và ảnh crop.
4. Nếu camera trong thấy người đi qua vùng cửa: so ReID để cập nhật trạng thái chủ = `INSIDE`. Không thấy thì để `UNKNOWN` (hệ thống vẫn hoạt động với 1 camera).
5. Xử lý ca khó: nhiều xe dừng cùng lúc → giải bài toán gán (Hungarian) trên ma trận điểm; người đến bằng xe ôm/Grab → xe rời đi ngay, không tạo session.

### 4.3 Logic bất thường cho MVP (rule-based)

Máy trạng thái mỗi `VehicleSession`:

```
ARRIVING → PARKED(owner_inside | owner_unknown) → OWNER_RETURNING → LEAVING → CLOSED
                         │
                         └─► SUSPICIOUS (điểm rủi ro vượt ngưỡng) → ALERTED → RESOLVED
```

Các luật và điểm rủi ro (cộng dồn, có suy giảm theo thời gian):

| # | Luật | Điều kiện | Mức |
|---|---|---|---|
| R1 | **Người lạ lấy xe** | Xe chuyển động/ra khỏi vị trí > 1m và người gần xe nhất có độ tương đồng ReID với owner < `θ_low` và không phải nhân viên | Cao |
| R2 | **Xe rời đi khi chủ còn trong quán** | R1 xảy ra *và* chủ đang `INSIDE` (thấy ở camera trong trong 60s gần nhất) | Rất cao |
| R3 | **Lảng vảng** | Người không phải owner/nhân viên đứng trong bán kính 1m quanh xe > 20s, hoặc tiếp cận ≥ 3 xe khác nhau trong 2 phút | Trung bình |
| R4 | **Phá khóa (pha 2)** | Pose cúi/ngồi xổm cạnh xe > 10s, tay gần cụm khóa/bánh xe | Cao |
| R5 | **Giờ nhạy cảm** | Hệ số nhân ×1.5 sau giờ đóng cửa hoặc khi quán vắng | hệ số |
| R6 | **Xe bị dắt bộ** | Xe di chuyển ra khỏi vùng đỗ mà người dắt *không ngồi lên* trong 10s (dắt bộ ra xa là dấu hiệu bẻ khóa cổ) | Trung bình→Cao |
| R7 | **Xe bị bỏ lại** | Xe đỗ > X giờ sau khi đóng cửa | Thông tin |

Quy tắc giảm báo giả:
- **Nhân viên** (đã đăng ký hoặc đang bật "chế độ xếp xe") được bỏ qua R1/R3/R6 nếu xe di chuyển < 3m và vẫn trong vùng đỗ.
- Vùng xám `θ_low < sim < θ_high` → chỉ gửi **thông báo mềm** cho nhân viên kèm ảnh đối chiếu, không bật chuông.
- Chỉ báo khi điều kiện giữ ổn định ≥ 2–3 giây (tránh nhiễu tracking).
- Ngưỡng tự điều chỉnh theo từng quán từ nút phản hồi của nhân viên.

### 4.4 Đánh giá họ JEPA ("jev type")

"jev type" nhiều khả năng là **JEPA (Joint-Embedding Predictive Architecture)** của Yann LeCun/Meta: **I-JEPA** (ảnh, 2023), **V-JEPA** (video, 2024), **V-JEPA 2** (2025, có bản dùng cho robot/dự đoán hành động). *Cần xác nhận lại với bạn.*

| Tiêu chí | Đánh giá cho dự án này |
|---|---|
| Điểm mạnh | Học tự giám sát từ video không nhãn, biểu diễn tốt về chuyển động/tương tác, hợp với ý tưởng "học cảnh bình thường của quán, báo khi khác thường". |
| Kích thước | Backbone ViT-L/H/g (300M–1B tham số). Trên Pi 5 + Hailo-8L gần như không chạy realtime. Trên Jetson Orin Nano có thể chạy ViT nhỏ ở vài fps sau khi lượng tử hóa, nhưng rất tốn công. |
| Hỗ trợ NPU | Hailo/RKNN hỗ trợ ViT còn hạn chế (attention, LayerNorm), phải tự convert và kiểm tra. |
| Kết luận | **Không đưa vào MVP.** Dùng ở pha 3 theo 2 hướng: (a) chạy offline/ban đêm trên clip sự kiện để chấm điểm bất thường, học ngưỡng; (b) làm teacher, distill embedding clip ngắn (crop vùng quanh xe, 16 khung hình) xuống một encoder nhỏ (MobileViT/EfficientFormer, vài triệu tham số) rồi dùng khoảng cách so với "phân phối bình thường" của quán làm thêm một tín hiệu điểm rủi ro. |

So sánh nhanh các họ mô hình:

| Mô hình | Vai trò | Chạy edge rẻ? | Dùng khi nào |
|---|---|---|---|
| YOLO-nano / D-FINE-N / RT-DETR-lite | Phát hiện | Có (20–60 fps trên Hailo-8L/RK3588 ở 640) | MVP |
| ByteTrack / OC-SORT | Tracking | Có (CPU) | MVP |
| OSNet x0.25 | ReID | Có | MVP |
| RTMPose-t / YOLO-pose-n | Pose | Có, chạy theo crop | Pha 2 |
| V-JEPA 2 / I-JEPA | Bất thường, hiểu hành động | Không (trừ bản distill) | Pha 3, nghiên cứu |
| VLM nhỏ (ví dụ Qwen-VL/SmolVLM cỡ nhỏ) | Mô tả sự kiện bằng lời | Chậm, chỉ hậu xử lý | Tùy chọn, tóm tắt cảnh báo |

---

## 5. Phần cứng: ưu tiên thiết bị cửa hàng đã có

### 5.1 Nguyên tắc
Phần mềm phải chạy được trên **bất kỳ máy nào quán đang có và để bật 24/7**, theo thứ tự ưu tiên dưới đây. Lúc cài đặt, ứng dụng tự chạy **benchmark 60 giây** rồi chọn cấu hình (số camera, fps, độ phân giải, có bật ReID/pose hay không). Chỉ khi không đạt mức tối thiểu mới gợi ý mua thiết bị.

### 5.2 Các tầng tận dụng

| Tầng | Thiết bị có sẵn | Làm được gì | Giới hạn |
|---|---|---|---|
| **T0. Đầu ghi / camera** | NVR/DVR Hikvision, Dahua, KBVision; camera AcuSense/SMD/IVS | Sự kiện có sẵn: vượt line, xâm nhập vùng, lọc người/xe (đầu ghi đời mới). Hệ thống đăng ký nhận sự kiện qua **Hikvision ISAPI `alertStream`**, **Dahua `eventManager.cgi?action=attach`**, hoặc ONVIF events. Kéo luồng của *tất cả* camera từ một đầu ghi duy nhất. Dùng còi/đèn/loa trên camera làm cảnh báo ngoài. | Không hiểu "ai là chủ xe". Đầu ghi rẻ/đời cũ chỉ có motion detection thô. Hãng Imou/Ezviz dùng cloud, API cục bộ hạn chế. |
| **T1. PC/laptop cũ của quán** (máy tính tiền, máy xem camera) | Intel Core i3/i5 đời 6–10, 8GB RAM, Windows 10/11 là phổ biến | Chạy toàn bộ pipeline bằng **OpenVINO** (CPU + iGPU Intel) hoặc ONNX Runtime/DirectML. Ước tính (cần đo thực tế): detector nano ở 320–416px khoảng 15–30 fps trên CPU i5 gen 8, đủ cho 2–4 camera ở 3–5 fps khi có chuyển động. Loa máy tính làm chuông trong quầy, màn hình làm bảng xe đang trông. | Máy có thể bị tắt, dùng chơi game, cài lại Windows. Phải chạy dạng Windows Service, tự khởi động, giới hạn CPU để không làm chậm phần mềm bán hàng. |
| **T2. Điện thoại Android cũ** (Android 9+, chip Snapdragon 6xx/7xx trở lên) | Điện thoại cũ của chủ quán | App Android kéo RTSP sub stream, chạy **TFLite/LiteRT** (GPU delegate hoặc NNAPI) hoặc ONNX Runtime Mobile. Ước tính 1–2 camera ở 2–5 fps. Điện thoại kiêm màn hình quầy, loa chuông và gửi thông báo. | Nóng và phồng pin khi cắm sạc 24/7 (nên tháo pin hoặc dùng bộ sạc hẹn giờ). Android hay tự tắt app nền, phải dùng foreground service. |
| **T3. Kết hợp** | Đầu ghi + PC hoặc điện thoại | Đầu ghi lọc sự kiện (T0), máy tính/điện thoại chỉ xử lý nặng khi có sự kiện. Đây là **cấu hình khuyến nghị mặc định**. | Phụ thuộc hãng đầu ghi. |
| **T4. Dự phòng: thiết bị mới** | Xem bảng 5.4 | Khi quán không có máy chạy 24/7 hoặc máy quá yếu | Thêm 3–9 triệu chi phí |

### 5.3 Kỹ thuật tiết kiệm tính toán (bắt buộc cho T1, T2)
1. **Kích hoạt theo sự kiện:** chạy 1 fps khi yên tĩnh. Khi có chuyển động (phép trừ nền rẻ trên CPU) hoặc khi đầu ghi bắn sự kiện, tăng lên 5–10 fps trong 30–60 giây.
2. **Chỉ xử lý vùng bãi xe:** cắt ROI của vùng đỗ trước khi đưa vào detector, ảnh nhỏ hơn nên chạy nhanh hơn và chính xác hơn.
3. **Luôn dùng sub stream** cho suy luận. Chỉ lấy 1 khung main stream khi cần ảnh crop sắc nét lúc có sự kiện.
4. **ReID chạy theo sự kiện**, không chạy mọi khung: lúc gán chủ xe và lúc có người chạm vào xe.
5. **Giải mã video phần cứng**: Intel Quick Sync qua FFmpeg/GStreamer trên PC, MediaCodec trên Android. Giải mã thường tốn CPU hơn cả mô hình.
6. **Lượng tử hóa INT8** cho detector và ReID (OpenVINO NNCF, TFLite full-integer).
7. **Chế độ "không AI"** cho máy quá yếu: chỉ dùng sự kiện xâm nhập vùng của đầu ghi sau giờ đóng cửa và khi không có nhân viên, kèm ảnh chụp gửi điện thoại. Kém thông minh hơn nhưng vẫn có ích.

### 5.4 Phương án dự phòng: thiết bị mới (giá tham khảo, cần cập nhật khi mua)

Giá ước lượng theo thị trường VN cuối 2026, chưa kèm vỏ/tản nhiệt/nguồn chất lượng/thẻ nhớ/SSD (cộng thêm khoảng 0,5–1,5 triệu).

| Phương án | Hiệu năng AI | Số camera thực tế (5–10 fps) | Giá ước tính | Ưu | Nhược |
|---|---|---|---|---|---|
| **Raspberry Pi 5 (8GB) + Hailo-8L (AI Kit / AI HAT+ 13 TOPS)** | 13 TOPS | 2–4 | 4,5–6 triệu | Rẻ, cộng đồng lớn, tiêu thụ ~10W | Giải mã H.265 nhiều luồng hạn chế, Hailo cần convert mô hình |
| Pi 5 + AI HAT+ 26 TOPS (Hailo-8) | 26 TOPS | 4–6 | 6–8 triệu | Dư sức cho pose | Giới hạn giải mã video vẫn là CPU |
| **Rockchip RK3588 (Orange Pi 5/5 Plus, Radxa Rock 5B)** | NPU 6 TOPS + giải mã phần cứng 8K | 4–8 | 3,5–6 triệu | Giải mã phần cứng nhiều luồng, rẻ nhất cho nhiều camera | RKNN toolkit khó hơn, hỗ trợ phần mềm phân mảnh |
| **Jetson Orin Nano Super (8GB)** | ~67 TOPS (INT8) | 4–8 | 7–9 triệu (dev kit) | DeepStream, TensorRT, dễ chạy mô hình mới (kể cả ViT) | Đắt nhất, nguồn hàng chính hãng ở VN hạn chế |
| **Mini PC cũ** (Dell/HP/Lenovo micro, i5 gen 8–10, iGPU Intel) | OpenVINO trên iGPU | 2–4 | 3–5 triệu (hàng cũ) | Dễ mua, dễ sửa, x86 | Tiêu thụ 15–35W, iGPU chậm hơn NPU; có thể gắn thêm Hailo M.2 hoặc Coral |

**Khuyến nghị:**
- **Mặc định:** phần mềm cài trên PC/laptop có sẵn (Windows trước, vì phổ biến nhất ở quán), kết hợp sự kiện của đầu ghi. Bản Android cho quán chỉ có điện thoại.
- **Chỉ khi cần mua thêm:** mini PC cũ (3–5 triệu, chạy chung phần mềm Windows/Linux x86) là lựa chọn đầu tiên vì cùng code với T1. Sau đó mới đến Pi 5 + Hailo hoặc RK3588.
- **Máy dev:** laptop của đội phát triển là đủ cho giai đoạn đầu. Jetson chỉ cần khi thử mô hình lớn như JEPA.
- Luôn dùng **sub stream** để suy luận, chỉ kéo main stream khi cần ảnh crop sắc nét lúc có sự kiện.
- Kèm **UPS mini 12V** (~300–600 nghìn) cho hộp và router, vì mất điện là lúc dễ mất xe.

---

## 6. Hệ thống cảnh báo trong và ngoài

| Kênh | Cách làm | Chi phí |
|---|---|---|
| Điện thoại nhân viên | Telegram bot (nhanh, miễn phí, MVP); Zalo OA + ZNS (người VN quen dùng hơn, có phí theo tin, cần duyệt mẫu) | 0 / vài trăm đồng mỗi tin |
| Màn hình quầy | Web app trên tablet/điện thoại cũ, nhấp nháy + âm thanh | Thiết bị cũ có sẵn |
| Chuông trong quầy | ESP32 + relay + chuông/còi 12V, nhận lệnh qua MQTT trong LAN; hoặc loa Bluetooth/USB cắm vào hộp | 150–400 nghìn |
| Loa ngoài | Loa IP/loa phát thanh mini qua relay; **hoặc tận dụng camera có loa và đèn cảnh báo** (Hikvision ColorVu/AcuSense, Dahua TiOC, Imou/Ezviz có còi) qua ISAPI/HTTP API | 0 nếu camera có sẵn, 300 nghìn–1,5 triệu nếu mua thêm |
| Đèn | Đèn chớp 12V qua relay | 100–200 nghìn |

Nội dung loa ngoài nên trung tính: *"Khu vực để xe đang được giám sát. Nhân viên vui lòng kiểm tra xe."*, không nêu "trộm" hay chỉ đích danh ai, để tránh rủi ro xúc phạm danh dự khi báo nhầm.

---

## 7. Quyền riêng tư và pháp lý

**Căn cứ chính:** Nghị định 13/2023/NĐ-CP về bảo vệ dữ liệu cá nhân (hiệu lực 01/07/2023), và **Luật Bảo vệ dữ liệu cá nhân số 91/2025/QH15** (thông qua 2025, theo hiểu biết hiện tại có hiệu lực từ 01/01/2026, có thể thay thế/bổ sung Nghị định 13; cần xác minh). Lưu ý thêm: vỉa hè là không gian công cộng nên người đi đường không thể đồng ý, cần giới hạn vùng quay vào khu để xe; chưa rõ embedding ngoại hình có bị coi là dữ liệu sinh trắc học không; quảng cáo "AI trông xe" có thể làm tăng trách nhiệm giữ xe của quán. *Đây là tóm tắt kỹ thuật, không phải tư vấn pháp lý; nên hỏi luật sư trước khi thương mại hóa.*

Những điểm ảnh hưởng thiết kế:
1. **Hình ảnh người là dữ liệu cá nhân; dữ liệu sinh trắc học (khuôn mặt dùng để nhận dạng) là dữ liệu cá nhân nhạy cảm.** Vì vậy MVP dùng ReID ngoại hình tạm thời, không làm nhận diện khuôn mặt, không lưu kho khuôn mặt, không nhận dạng danh tính.
2. **Thông báo và sự đồng ý:** biển thông báo ở lối vào và khu để xe ("Khu vực có camera AI hỗ trợ trông xe; hình ảnh chỉ dùng cho mục đích an ninh, tự xóa sau X giờ"). Cân nhắc QR dẫn tới chính sách ngắn.
3. **Giới hạn mục đích và tối thiểu hóa:** embedding người bị xóa khi phiếu xe đóng; ảnh crop và clip sự kiện bình thường xóa sau 24–72 giờ; chỉ giữ lâu hơn clip có cảnh báo được nhân viên xác nhận.
4. **Vai trò pháp lý:** chủ cửa hàng là **bên kiểm soát dữ liệu**, nhà cung cấp phần mềm là **bên xử lý dữ liệu** (nếu có cloud). Cần hợp đồng/điều khoản xử lý dữ liệu mẫu cho chủ quán ký.
5. **Đánh giá tác động** xử lý dữ liệu cá nhân (hồ sơ DPIA theo quy định) có thể bắt buộc với bên cung cấp khi triển khai quy mô. Chuẩn bị mẫu sẵn.
6. **Chuyển dữ liệu ra nước ngoài:** tránh đặt server cloud ngoài VN hoặc gửi ảnh qua dịch vụ nước ngoài nếu có thể. Telegram là dịch vụ nước ngoài, nên Zalo hoặc thông báo cục bộ hợp lý hơn về lâu dài.
7. **Bảo mật:** mã hóa ổ đĩa của hộp, đổi mật khẩu camera mặc định, không mở cổng ra Internet, cập nhật OTA có ký số.
8. **Biển số:** khi gắn với hình ảnh người cũng có thể coi là dữ liệu cá nhân. Nếu dùng, chỉ lưu tạm trong phiên.

---

## 8. Rủi ro chính và cách giảm

| Rủi ro | Mức | Giảm thiểu |
|---|---|---|
| Báo động giả gây "nhờn cảnh báo" | Rất cao | Cảnh báo phân tầng, mặc định chỉ báo nhân viên, đăng ký nhân viên, học ngưỡng từ phản hồi, chỉ số mục tiêu < 1 báo giả/ngày/quán |
| Góc camera không bao hết bãi xe, xe đỗ dày che khuất | Cao | Công cụ kiểm tra góc lúc lắp đặt (chấm điểm độ phủ), gợi ý thêm 1 camera rẻ (~500 nghìn–1 triệu), huấn luyện trên dữ liệu che khuất |
| Ban đêm/hồng ngoại, mưa, ngược sáng | Cao | Fine-tune dữ liệu IR, giảm hệ số tin cậy ban đêm, khuyên dùng camera có đèn trắng (ColorVu) |
| RTSP không ổn định, camera Wi-Fi rớt | Trung bình | Tự kết nối lại, giám sát "camera mất tín hiệu" cũng là một cảnh báo, ưu tiên lấy luồng từ NVR |
| Camera khóa RTSP (một số Imou/Ezviz) | Trung bình | Danh sách tương thích, hướng dẫn bật RTSP, fallback qua NVR hoặc ONVIF |
| Người quen/người nhà lấy xe hộ | Trung bình | Vùng xám chỉ thông báo mềm, khách có thể "gửi kèm người lấy hộ" bằng nhân viên bấm nút |
| Kỳ vọng sai: khách nghĩ là dịch vụ giữ xe có đền bù | Trung bình | Ghi rõ đây là công cụ hỗ trợ, không bảo hiểm, trong điều khoản và biển báo |
| Giấy phép AGPL của Ultralytics | Trung bình | Chọn D-FINE/RT-DETR (Apache-2.0) cho bản thương mại, hoặc mua license |
| Pháp lý dữ liệu cá nhân | Trung bình | Mục 7, không nhận diện khuôn mặt, dữ liệu ở lại cửa hàng |
| Giá: chủ quán nhạy cảm chi phí | Cao | Mục tiêu tổng phần cứng < 5 triệu + phí dịch vụ 50–150 nghìn/tháng; so sánh với lương bảo vệ 5–7 triệu/tháng |
| Mất điện/mất mạng | Trung bình | UPS, cảnh báo cục bộ vẫn chạy khi mất Internet |
| Máy có sẵn bị tắt, quá yếu hoặc dùng việc khác | Cao | Benchmark lúc cài, chạy dạng service tự khởi động, cảnh báo "hệ thống ngừng giám sát" lên điện thoại, giới hạn CPU, chế độ "không AI" dựa vào đầu ghi |
| Mỗi hãng/đời đầu ghi có API sự kiện khác nhau | Trung bình | Bắt đầu với Hikvision và Dahua (chiếm phần lớn thị trường), ONVIF làm phương án chung, lập danh sách tương thích từ quán pilot |
| Điện thoại cũ cắm sạc 24/7 bị phồng pin | Trung bình | Khuyến cáo rõ, bộ sạc hẹn giờ, không khuyến nghị cho quán nhiều camera |

---

## 9. Lộ trình MVP

| Pha | Thời gian | Nội dung | Tiêu chí đạt |
|---|---|---|---|
| **0. Khảo sát phần cứng và nhu cầu** | 2–3 tuần | **15–20 quán**: ghi hãng/đời/firmware đầu ghi và camera, sự kiện thông minh có sẵn, cấu hình PC/điện thoại, sơ đồ mạng, và **chủ quán có sẵn sàng trả tiền không, bao nhiêu**. Trong đó 3–5 quán pilot (cà phê, tạp hóa, tiệm thuốc). Ghi video sub stream (có thông báo và đồng ý), phỏng vấn chủ quán về sự cố thật. Diễn tập "lấy trộm" có kịch bản với người quen. | 50+ giờ video, 100+ đoạn đỗ/lấy xe gán nhãn, 20+ kịch bản bất thường dàn dựng |
| **MVP-0. Chỉ dùng sự kiện, không ML** | 3–4 tuần | App Windows/Android nhận sự kiện xâm nhập/vượt line từ đầu ghi, áp vùng và lịch (sau giờ đóng cửa, lúc không có nhân viên), gửi ảnh chụp qua Telegram/Zalo, điện thoại quầy làm còi. Bán trước giá trị "bảo vệ ngoài giờ". | Chạy ổn 2 tuần ở 5 quán, đo số cảnh báo/ngày |
| **1. MVP 1 camera, ban ngày ở chế độ im lặng** | 6–8 tuần | Trạng thái ô đỗ (có xe / trống / không rõ, có trễ chống nhiễu) + tracklet ngắn + vạch xuất phát để xác nhận xe rời đi. Sự kiện đầu ghi chỉ là gợi ý đánh thức; giữ bộ đệm video trước sự kiện và lấy mẫu định kỳ. ReID OSNet là tín hiệu phụ. Luật R1, R6 (bỏ R3 ban ngày). **Chạy trên PC/laptop Windows có sẵn** (OpenVINO, YOLOX-Nano/Tiny). Cảnh báo chỉ cục bộ cho nhân viên, gộp trùng theo lượt xe rời, chế độ xếp xe có hẹn giờ, lỗi camera/dịch vụ hiện rõ ở quầy. Shadow mode 2 tuần trước khi bật. | Báo giả trên 100 lượt rời hợp lệ và trên mỗi ngày có nhân viên; recall kịch bản dàn dựng; độ phủ; p95 thời gian từ chuyển động ra ngoài đầu tiên đến cảnh báo cục bộ; chia theo quán và ánh sáng (ngày/IR) |
| **2. Nhiều camera và hành vi** | 6–8 tuần | Camera trong (trạng thái chủ `INSIDE`, luật R2), pose R4, đăng ký nhân viên, loa ngoài/đèn camera, Zalo, học ngưỡng từ phản hồi. **App Android cho quán chỉ có điện thoại**; bản Linux cho mini PC dự phòng. | Pilot 10 quán trong 1 tháng, ≥ 70% chủ quán muốn tiếp tục dùng |
| **3. Sản phẩm hóa** | 2–3 tháng | Bộ phân loại nhỏ có giám sát học từ nhãn phản hồi của nhân viên (thay cho JEPA); biển số tùy chọn; quản lý thiết bị từ xa, OTA; mô hình kinh doanh (phần mềm thuê bao, thiết bị dự phòng). | Giảm báo giả thêm ≥ 30% so với rule-only mà không giảm độ nhạy |

**Việc nên làm ngay tuần này:**
1. Chọn 2–3 quán quen để xin quay video thử và ghi chú hãng/model camera.
2. Ghi lại cấu hình máy tính, điện thoại và đầu ghi (hãng, đời) đang có ở từng quán pilot; chạy prototype trên một laptop Windows cũ với video đã quay.
3. Tạo repo GitHub cho prototype (có thể nhờ mình dựng khung code: ingest RTSP, detector, tracker, máy trạng thái, Telegram bot).

---

## 10. Thay đổi sau review của Fable (v0.2)

Fable (một mô hình Claude khác) review độc lập bản v0.1. Các điểm đã chấp nhận và sẽ áp dụng khi viết code:

1. **Mô hình "ô đỗ" thay cho bám từng xe.** Xe đỗ 2–3 hàng ở 640×360 sẽ làm tracker mất ID liên tục, nhất là khi nhân viên xếp lại xe. Bãi xe được chia thành các ô (slot) tĩnh; sự kiện là "ô chuyển từ có xe sang trống". `VehicleSession` gắn với ô và ảnh xe, không gắn với track ID.
2. **ReID yếu hơn giả định.** Khách tháo/đội mũ bảo hiểm, khẩu trang, áo chống nắng, áo mưa giữa lúc đến và lúc về; ban đêm hồng ngoại mất màu. Vì vậy phần lớn lượt lấy xe sẽ rơi vào vùng xám. Hệ quả: MVP coi ReID là tín hiệu phụ, cảnh báo ban ngày chủ yếu là thông báo mềm cho nhân viên.
3. **Tỷ lệ nền rất thấp.** Vài trăm lượt lấy xe hợp lệ mỗi ngày so với khoảng một vụ trộm mỗi năm, nên dù độ đặc hiệu 99% vẫn sinh vài báo giả mỗi ngày. **Bỏ R3 (lảng vảng) ban ngày** vì vỉa hè lúc nào cũng có người qua lại, shipper, khách quán bên cạnh.
4. **Không kịp ngăn trộm theo thời gian thực.** Một vụ trộm mất 10–30 giây, chuỗi chờ xác nhận 15 giây là quá chậm. Giá trị thật là **răn đe** (biển báo, loa) và **bảo vệ ngoài giờ/lúc vắng**, nên định vị sản phẩm như vậy. Ở luật rủi ro cao ban đêm, loa và đèn camera bật ngay, không chờ.
5. **Chạy "shadow mode" 2 tuần** (ghi log, không báo) ở mỗi quán trước khi bật cảnh báo, để đo báo giả thực tế và chỉnh ngưỡng.
6. **Đổi chỉ số thành công:** số cảnh báo thật mỗi ngày và tỷ lệ nhân viên xác nhận, thay vì "phát hiện 90% kịch bản dàn dựng".
7. **Mô hình cho CPU:** ưu tiên **YOLOX-Nano/Tiny (Apache-2.0)** ở 416, INT8, trên OpenVINO. D-FINE-N có thể chậm hơn trên CPU (chưa chắc chắn). Đóng gói dạng **Windows installer + service**, không dùng Docker; laptop có pin là UPS miễn phí.
8. **Android:** dùng LiteRT với GPU delegate hoặc XNNPACK (NNAPI đã bị deprecate). Vai trò chính của điện thoại là màn hình quầy, còi và nghe sự kiện từ đầu ghi, không phải máy suy luận chính.
9. **Lưu ý đầu ghi:** bộ lọc "vehicle" của camera thường tối ưu cho ô tô, có thể bỏ sót xe máy; nhiều NVR chỉ phân tích thông minh trên 1–4 kênh; DVR analog đời cũ chỉ có motion; Imou/Ezviz chủ yếu đẩy sự kiện qua cloud (đều cần kiểm chứng theo model).
10. **JEPA: bỏ khỏi lộ trình.** V-JEPA 2 nhỏ nhất là ViT-L (~300M tham số), không chạy được trên phần cứng có sẵn. Quan trọng hơn, một vụ trộm *trông giống* một lần lấy xe bình thường; khác biệt nằm ở "ai được phép lấy", điều mà mô hình "học cảnh bình thường" không biết. Nếu sau này cần tín hiệu học được, dùng **bộ phân loại nhỏ có giám sát** trên đặc trưng sự kiện, huấn luyện từ nhãn phản hồi của nhân viên. Cần kiểm tra giấy phép I-JEPA/V-JEPA nếu vẫn muốn thử.
11. **Kinh doanh:** Hikvision/Dahua/Ezviz đã cho cảnh báo người/xe miễn phí, nên điểm khác biệt duy nhất là liên kết xe ↔ chủ, cũng là phần khó nhất. Chi phí lắp đặt và hỗ trợ với camera đủ loại có thể vượt mức phí 50–150 nghìn/tháng; cần kiểm chứng ở pha 0.

Những điểm trên **được ưu tiên hơn** nội dung tương ứng ở các mục 0, 4 và 9 nếu mâu thuẫn.

## 11. Thay đổi sau review của Codex (v0.2)

Codex (chạy trên máy của Tuyển, bản tóm tắt: [codex-review.md](codex-review.md)) đồng ý hướng đi: **MVP mạnh nhất là giám sát ngoài giờ bằng đầu ghi có sẵn, sau đó pilot 1 camera trên Windows cho ban ngày.** Các điểm mới đã áp dụng (bảng lộ trình ở mục 9 đã được sửa theo):

1. **Ô đỗ vẫn chưa đủ:** xe đỗ lấn 2 ô, đỗ 2 lớp, bị xếp lại, hoặc bị che khuất đều làm ô "trống" giả. Thêm trạng thái **không rõ**, trễ chống nhiễu (hysteresis), và **vạch xuất phát + chuyển động hướng ra ngoài kéo dài** để xác nhận xe thật sự rời đi. Ngưỡng "1 mét" phải hiệu chỉnh theo từng vùng ảnh.
2. **Gán chủ xe dễ sai:** cửa sổ thời gian rộng và luật "người gần nhất" có thể gán nhầm người đi đường hoặc người ngồi sau. Thuật toán Hungarian phải cho phép **không gán** khi không đủ chắc chắn. Lần thấy chủ ở camera trong có thể đã cũ, nên R2 cộng dồn nhiều bất định. Dắt bộ xe ra là chuyện bình thường, nên R6 không đủ để báo một mình.
3. **Kiểm chứng đầu ghi theo model, firmware và kênh, bằng xe máy thật.** Hỗ trợ ONVIF streaming không có nghĩa là có sự kiện phân tích; có quán chỉ dùng được motion thô.
4. **Windows:** benchmark 60 giây không đủ. Phải đo **giải mã + suy luận + độ trễ cảnh báo cùng lúc**, khi có chuyển động liên tục và phần mềm bán hàng đang chạy. Mục tiêu pilot: 1 sub stream.
5. **Android:** bắt đầu chỉ với màn hình quầy và chuông. Muốn chạy AI phải thử từng máy: tắt màn hình, khởi động lại, nhiệt độ khi chạy lâu. Foreground service không đảm bảo tự phục hồi.
6. **Cảnh báo ở pilot chỉ cục bộ và chỉ cho nhân viên.** Không tự động bật loa ngoài, vì nhân viên không bấm xác nhận có thể chỉ là đang bận, và bật loa sẽ biến sự mơ hồ thành sự cố trước đám đông. Gửi ảnh crop qua Telegram/Zalo mâu thuẫn với nguyên tắc dữ liệu ở lại cửa hàng, nên chỉ bật khi chủ quán chọn và đã thông báo.
7. **Cổng nghiệm thu khi lắp đặt:** dắt xe thật qua từng lối ra, cả ban ngày và hồng ngoại, kiểm tra sự kiện và video, rồi xếp quán vào chế độ **đầy đủ / chỉ ngoài giờ / không hỗ trợ** trước khi tính đến chuyện mua thiết bị.
8. **Trạng thái suy giảm và phục hồi:** định nghĩa rõ khi mất camera, mất đầu ghi, máy chủ khởi động lại; có bài kiểm tra phục hồi.
9. **Định nghĩa độ trễ:** tính từ chuyển động ra ngoài đầu tiên quan sát được đến cảnh báo cục bộ (p95). Mục tiêu "< 3 giây" cũ mâu thuẫn với cửa sổ 10 giây của R6 nên đã bỏ.
10. **Shadow mode phải lấy mẫu cả các lượt rời không có cảnh báo** để đo bỏ sót; xác nhận của nhân viên chỉ đo được báo giả.
11. **Kết quả shadow mode là cổng phát hành:** độ phủ, báo giả trên 100 lượt rời hợp lệ và trên mỗi ngày có nhân viên, recall kịch bản dàn dựng, p95 độ trễ, chia theo quán và ánh sáng.

Các mục 10 đến 13 được ưu tiên hơn nội dung tương ứng ở các mục 0, 4, 6 và 9 nếu mâu thuẫn.

## 12. Dùng điện thoại (iPhone LiDAR, Android ARCore) làm thiết bị khảo sát

**Ý tưởng:** lúc lắp đặt, người cài dùng điện thoại quét khu để xe để có kích thước thật, rồi hiệu chỉnh camera có sẵn. Từ đó hệ thống tính được khoảng cách bằng mét thay vì bằng pixel.

**Mô hình AI có đổi không?** Các mô hình phát hiện, tracking và ReID **giữ nguyên**. Phần thay đổi là thêm một **lớp hình học (geometry layer)** cho mỗi camera: ma trận homography từ ảnh xuống mặt đất, hoặc tư thế camera (vị trí, góc nghiêng, độ cao). Lớp này chỉ tính một lần lúc cài đặt, gần như không tốn tính toán khi chạy, nên vẫn hợp với PC/điện thoại cũ.

**Lợi ích so với cách 2D hiện tại:**
1. Ô đỗ, vạch ra và bán kính "gần xe" được định nghĩa bằng **mét thật**, thay vì ngưỡng pixel phải chỉnh tay cho từng vùng ảnh (Codex đã chỉ ra vấn đề này).
2. Lọc detection sai bằng **kích thước thật** (xe máy dài khoảng 1,8–2 m, người cao 1,5–1,9 m).
3. Ước lượng **tốc độ và hướng thật** của xe khi rời đi, giúp phân biệt "dắt xếp lại 1 m" với "dắt ra đường".
4. Biết thứ tự **trước/sau** của các ô đỗ để suy luận ô nào đang che ô nào, giảm báo nhầm "ô trống".
5. Làm cho **bước nghiệm thu** (mục 11.7) có hướng dẫn: app trên điện thoại chỉ người cài đi qua từng lối ra, ghi lại và tự chấm điểm độ phủ.

**Khó khăn thật:**
- Phần khó **không phải** là dựng bản đồ 3D, mà là **khớp bản đồ đó với góc nhìn của camera CCTV** (camera đặt cao, ống kính góc rộng, méo, độ phân giải thấp). Cần điểm tham chiếu chung mà cả hai cùng thấy.
- LiDAR chỉ có trên iPhone/iPad Pro (từ 12 Pro). Tầm khoảng 5 m và kém hơn dưới nắng gắt ngoài vỉa hè. Android phần lớn không có cảm biến độ sâu, ARCore Depth ước lượng từ chuyển động nên kém chính xác hơn.
- Camera bị xoay hoặc va chạm thì phải hiệu chỉnh lại. Cần tự phát hiện bằng cách so ảnh nền với ảnh lúc cài.
- Viết app AR riêng tốn khoảng 3–5 tuần cho mỗi nền tảng.

**Khuyến nghị theo mức độ:**

| Mức | Cách làm | Khi nào |
|---|---|---|
| **A. Không cần app AR** | Trên web UI, người cài chấm 4 điểm trên mặt đất trong ảnh camera và nhập 1–2 khoảng cách thật. Có thể đo bằng thước, bằng ô gạch vỉa hè (thường 40×40 hoặc 50×50 cm), hoặc bằng app đo có sẵn (iPhone Measure, Google Measure/ARCore). Hệ thống tự tính homography. | **MVP-1** |
| **B. App khảo sát có marker** | In 2–4 tấm marker ArUco khổ A4 đặt trên mặt đất. Camera CCTV thấy marker, điện thoại AR đo vị trí marker, rồi hệ thống tính tư thế camera tự động. App kiêm luôn quy trình nghiệm thu dắt xe. | **Pha 2** |
| **C. Bản đồ 3D đầy đủ** (LiDAR/photogrammetry, Gaussian splatting) | Dựng mô hình 3D toàn khu, khớp với nhiều camera | **Không khuyến nghị** cho sản phẩm này, chi phí cao hơn nhiều so với lợi ích |

Phương án phụ không cần điện thoại: chạy một mô hình độ sâu đơn ảnh (ví dụ Depth Anything V2 bản small) **một lần** trên ảnh camera lúc cài để gợi ý mặt phẳng đất, rồi người cài xác nhận. Độ sâu này chỉ là tương đối, vẫn cần 1 khoảng cách thật để quy ra mét.

Về pháp lý, ảnh quét khu để xe lúc lắp đặt có thể lọt người đi đường, nên chỉ giữ các điểm hiệu chỉnh và xóa ảnh/video quét sau khi xong.

## 13. Kết hợp camera trong cửa hàng

**Ý chính:** thay vì cố chứng minh "người lấy xe *không phải* chủ" (khó, vì ReID yếu khi khách thay mũ, áo), camera trong giúp kiểm tra điều dễ hơn nhiều: **"chủ xe vừa đi ra chưa?"**

### 13.1 Được thêm gì
1. **"Bắt tay lúc rời đi" (departure handshake).** Xe chỉ được coi là rời đi bình thường nếu có người **đi ra qua cửa** trong khoảng 0–90 giây trước đó. Xe rời đi mà **không có ai vừa ra khỏi quán** là tín hiệu mạnh, kể cả khi không dùng ReID. Đây là luật mới **R8**, rẻ và ít báo nhầm hơn R1.
2. **R2 đáng tin hơn.** Trạng thái chủ xe `INSIDE` được cập nhật từ camera cửa và camera trong, không còn phải đoán.
3. **Thời điểm thanh toán.** Khách trả tiền ở quầy là dấu hiệu sắp ra về. Hệ thống "chờ sẵn" lượt rời của xe gắn với khách đó, để lượt lấy xe ngay sau đó được đóng phiếu im lặng. Tín hiệu này lấy được từ camera quầy, hoặc tốt hơn là từ **sự kiện in hóa đơn của phần mềm bán hàng** (POS), không cần AI.
4. **Ảnh đối chiếu rõ hơn.** Camera trong thường gần, đủ sáng, không bị mưa nắng, nên ảnh người để nhân viên so sánh khi có cảnh báo rõ hơn ảnh ngoài vỉa hè.

### 13.2 Thay đổi pipeline
- **Camera cửa:** đếm người vào/ra bằng **vạch qua cửa**. Ưu tiên dùng sự kiện vượt line có sẵn của đầu ghi (không tốn tính toán). Nếu không có thì chạy detector + tracker ở 5 fps khi có chuyển động.
- **Camera trong quán:** chỉ cần biết "có người này trong quán", chạy 1–2 fps, chỉ xử lý vùng cửa và vùng quầy. Không theo dõi khách ngồi ở bàn.
- **Nối người giữa camera ngoài và trong:** dựa chủ yếu vào **thời gian và vị trí** (người rời xe, 5–20 giây sau qua cửa vào trong), ReID chỉ là tín hiệu phụ. Lý do: khách thường tháo mũ bảo hiểm, khẩu trang khi vào, ánh sáng trong và ngoài khác nhau, nên ngoại hình thay đổi đúng ở điểm chuyển tiếp.
- **Đồ thị camera:** khai báo camera nào nối với camera nào và thời gian đi lại thông thường. Phần khai báo này làm ở bước cài đặt.

### 13.3 Chi phí tính toán trên PC cũ
Ước tính (cần đo thực tế): thêm 1 camera cửa và 1 camera trong làm tải tăng khoảng 30–50% so với chỉ dùng camera ngoài. Nếu camera cửa dùng được sự kiện vượt line của đầu ghi thì phần tăng thêm rất nhỏ. Thứ tự ưu tiên: **camera cửa trước** (giá trị cao nhất), camera quầy sau, các camera trong còn lại thường không cần.

### 13.4 Rủi ro
- Cửa đông người, khách đi theo nhóm, nhiều người ra cùng lúc. Khi đó R8 chỉ xác nhận "có người ra", không chắc là đúng chủ.
- Khách ra ngoài nghe điện thoại hoặc hút thuốc rồi người đi cùng lấy xe. Trường hợp này chỉ nên gửi thông báo mềm.
- Khách mua mang đi đứng ngoài cửa, không vào quán: không có sự kiện vào/ra, cần nhận ra kiểu "đỗ ngắn dưới 3 phút" và bỏ qua R8.
- Nhân viên ra vào liên tục: cần loại trừ nhân viên (đồng phục, đăng ký).

### 13.5 Quyền riêng tư
Camera trong quán nhạy cảm hơn camera vỉa hè: quay cảnh khách ăn uống và nhân viên làm việc.
- **Chỉ xử lý vùng cửa và quầy**, che (mask) các vùng còn lại ngay từ đầu vào. Không ghi âm. Tuyệt đối không dùng camera ở nhà vệ sinh hoặc khu thay đồ.
- Không lưu video trong quán ngoài các clip sự kiện. Sự kiện vào/ra chỉ lưu dạng số đếm và mốc thời gian.
- Thông báo cho **nhân viên** bằng văn bản rằng camera được dùng cho trông xe, không dùng để chấm công hay giám sát năng suất (nếu chủ quán muốn dùng thêm vào việc đó thì phải tách mục đích và thông báo riêng).
- Biển thông báo đặt ở cửa vào, ghi rõ trong quán cũng có camera.

### 13.6 Đưa vào lộ trình
- **MVP-1:** nếu quán có camera nhìn thấy cửa, thêm **R8** (đếm qua cửa bằng sự kiện đầu ghi). Chi phí thấp, lợi ích cao.
- **Pha 2:** trạng thái `INSIDE` đầy đủ cho R2, nối người giữa camera trong và ngoài, tích hợp sự kiện thanh toán từ phần mềm bán hàng phổ biến (KiotViet, Sapo, iPOS... cần kiểm tra khả năng tích hợp).

## 14. Câu hỏi mở

- "jev type" có đúng là JEPA không, hay bạn đang nói tới mô hình khác?
- Đối tượng ưu tiên: chỉ xe máy, hay cả ô tô đỗ trước cửa?
- Bạn muốn bán hộp phần cứng trọn gói, hay phần mềm cài vào thiết bị khách tự mua?
- Có sẵn quán pilot nào và camera hãng gì không?

---

## 15. Tính năng bổ sung sau đánh giá khả thi (v0.3)

> Ngày: 23/11/2026. Ba tính năng này nhắm vào hai rủi ro lớn nhất của bản đánh giá khả thi: cảnh báo ban ngày đến khi xe đã đi, và chủ quán không thấy rõ mình được gì. Tất cả đều **chờ kiểm chứng ở P0** ([kế hoạch P0](p0-khao-sat-thuc-dia.md), giả thuyết H4–H7) trước khi viết code. Tóm tắt và pha nằm ở [kế hoạch mục 6](ai-parking-guard-plan.md#6-tính-năng-bổ-sung-sau-đánh-giá-khả-thi-chờ-kiểm-chứng).

### 15.1 F1. Cảnh báo sớm khi xe bắt đầu bị dắt đi (luật R9)

**Vấn đề:** luật R1/R8 chỉ chấm điểm sau khi xe vượt vạch ra, tức là lúc xe đã gần ra tới đường. Một vụ trộm mất 10–30 giây, nên thông báo đến quầy khi đó thường đã muộn.

**Cách làm:**
1. **Báo từ lúc xe bắt đầu bị dịch.** Khi vé chuyển sang `moving` và xe đã rời vị trí đỗ hơn 0,5–1 m, engine xác định người đang dắt xe (taker tạm thời) và so với người gửi. Nếu người dắt không khớp người gửi (`owner_sim < θ_low`), không phải nhân viên, không đang bật chế độ xếp xe, và (nếu có camera cửa) không có ai vừa ra qua cửa, quầy nhận một **thông báo mềm**: "Xe ở ô A3 đang bị dắt ra, người dắt khác người gửi". Thẻ có ảnh người gửi và ảnh người đang dắt cạnh nhau.
2. **Đặt vạch ra xa chỗ đỗ hơn.** Vạch ra hiện nằm ngay giữa bãi xe và lối đi. Đề xuất đặt ở mép lòng đường hoặc mép khung hình, cách chỗ đỗ 3–8 m nếu camera thấy được, và thêm một **vùng trước vạch ra** giữa hai đường. Thời gian xe đi qua vùng này là khoảng thời gian để nhân viên nhìn ra và để loa răn đe (F2) phát kịp.
3. **Không thay thế chấm điểm lượt rời.** Khi xe vượt vạch ra, lượt rời vẫn được chấm như cũ; thông báo sớm và lượt rời được gộp thành một thẻ. Nếu xe dừng lại trong vùng đỗ (xếp lại, xê dịch), thông báo sớm tự đóng với lý do `returned_to_slot`.

**Rủi ro:** báo sớm hơn thì ít thông tin hơn. Lúc xe mới bị dịch 1 m, người dắt có thể chưa rõ mặt sau, chưa ngồi lên xe, và nhân viên xếp xe hay khách dịch xe người khác để lấy xe mình rất hay gặp. Vì vậy R9 không bao giờ bật chuông một mình, chỉ hiện thẻ và âm "ting". P0 đo số lần "người không phải người gửi" dịch xe hợp lệ mỗi ngày (H5) để quyết định có bật R9 ban ngày không.

### 15.2 F2. Răn đe tại chỗ bằng giọng nói

**Vấn đề:** nhân viên ra chặn người lạ vừa chậm vừa nguy hiểm. Răn đe ngay tại khu để xe là cách duy nhất có thể làm kẻ trộm dừng lại trong 10–30 giây.

**Cách làm:**
- **Nguồn phát:** loa của camera (Hikvision, Dahua, Imou, Ezviz có dòng nói chuyện hai chiều hoặc còi) qua connector `trigger_output` hoặc phát file âm thanh; nếu camera không có loa thì dùng loa PC ở quầy hướng ra cửa, hoặc loa bluetooth đặt ở cửa ghép với PC.
- **Nội dung trung tính, không buộc tội:** *"Xe đang được camera ghi hình. Mời anh/chị liên hệ quầy trước khi lấy xe."* Không dùng từ "trộm", không nêu đặc điểm người.
- **Ban ngày, bấm tay:** thẻ cảnh báo ở quầy (R9, R1, R8) có nút "Phát loa". Đây là mặc định.
- **Ban ngày, tự phát (tùy chọn, P2):** chỉ khi chủ quán bật riêng cho từng camera, sau 2 tuần shadow mode, và chỉ với lượt có R9 mạnh cộng R8 (không ai vừa ra cửa). Giới hạn 1 lần mỗi 2 phút cho mỗi camera.
- **Ngoài giờ:** như mục 6 và [05 mục 5.4](tech/05-canh-bao.md), tự phát cho `critical`.

**Biển báo đi kèm:** loa chỉ răn đe được khi người ở khu để xe biết nơi này có camera. Biển "Khu để xe có camera ghi hình" là một phần của tính năng.

### 15.3 F3. Clip bằng chứng cho tranh chấp

**Vấn đề:** đầu ghi đã lưu video, nhưng chủ quán thường mất nhiều phút hoặc không tìm được đúng đoạn khi cần, và không có ảnh lúc đến để đối chiếu với lúc đi.

**Cách làm:**
- Mỗi lượt rời đã có clip 20 giây, ảnh người lúc đến và lúc đi ([05 mục 5.5](tech/05-canh-bao.md)). F3 làm cho chúng **tìm được và xuất được** cho mọi lượt rời, không chỉ lượt có cảnh báo.
- Tìm theo giờ và ô đỗ trên màn hình quầy và trang chủ quán ("Xe ở ô B2 khoảng 14 giờ").
- Nút "Xuất bằng chứng" đóng gói clip, ảnh lúc đến và lúc đi, thời điểm, ô đỗ và mã SHA-256 thành một file, dựng trên `POST /media/{id}/export` đã có. Gói xuất được ghim 30 ngày.
- Thời gian lưu không đổi (24–72 giờ) cho lượt bình thường; chỉ gói đã xuất được giữ lâu hơn.

**Pháp lý:** clip có hình người khác. Trước khi giao cho khách cần hỏi luật sư có phải làm mờ người không liên quan không (kế hoạch P0 mục 10).

### 15.4 Đã cân nhắc và không đưa vào

Gắn vé hoặc thẻ cho từng xe lúc gửi đã được cân nhắc và loại, vì không hợp với cách app vận hành: app không thêm thao tác nào cho khách hay nhân viên lúc gửi xe.
