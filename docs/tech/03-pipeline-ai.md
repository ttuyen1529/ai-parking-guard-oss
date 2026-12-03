# 03. Pipeline AI (MVP-1)

> Linear: TUY-116 (detector), TUY-117 (đo tải), TUY-118 (hình học), TUY-119 (ô đỗ và lượt rời), TUY-120 (liên kết chủ xe và ReID), TUY-121 (đếm qua cửa). MVP-0 không có phần này.

## 3.1 Tổng quan

```mermaid
flowchart LR
  F["Khung sub stream<br/>5–8 fps khi hoạt động"] --> M["Che vùng loại trừ<br/>+ cắt ROI bãi xe"]
  M --> D["Detector YOLOX-Tiny 416 INT8<br/>person · motorbike · bicycle · car"]
  D --> T["ByteTrack (mỗi camera)"]
  T --> G["Geometry: footprint → mét<br/>lọc theo kích thước thật"]
  G --> S["Slot engine<br/>occupied / empty / unknown"]
  G --> DEP["Departure detector<br/>vạch ra + hướng ra ngoài"]
  S --> TK["Ticket engine"]
  DEP --> TK
  T -- "crop người khi cần" --> R["OSNet x0.25 INT8<br/>embedding 512 chiều"]
  R --> TK
  DOOR["Sự kiện vượt vạch cửa<br/>(đầu ghi hoặc tracker)"] --> TK
  TK --> RULES["Rules → Alert manager"]
```

Ngân sách tính toán mục tiêu trên i5 đời 8, 1 camera: giải mã + detector + tracker dưới 120 ms mỗi khung ở 6 fps, CPU tổng của `apg-edge` dưới 35% khi bãi xe có chuyển động liên tục. Con số phải đo ở TUY-117.

## 3.2 Mô hình

| Thành phần | Lựa chọn | Đầu vào | Giấy phép | Ghi chú |
|---|---|---|---|---|
| Detector | **YOLOX-Tiny** (dự phòng YOLOX-Nano cho máy yếu) | 416×416, ROI đã cắt, letterbox | Apache-2.0 | Fine-tune trên dữ liệu pilot (TUY-102): xe đỗ dày, che khuất, IR ban đêm. Lượng tử hóa INT8 bằng OpenVINO NNCF với 300 ảnh hiệu chỉnh từ chính dữ liệu quán |
| Phương án thay | D-FINE-N, RT-DETRv2-S | | Apache-2.0 | So sánh trên CPU ở TUY-105, chỉ đổi nếu thắng rõ ở cả độ chính xác lẫn tốc độ |
| Tracker | **ByteTrack**, viết lại bằng C# (khoảng 400 dòng: Kalman filter + ghép 2 tầng bằng thuật toán Jonker-Volgenant) | detection | MIT (thuật toán gốc) | Kiểm bằng cách so kết quả với bản Python gốc trên cùng dữ liệu. `track_thresh=0.45`, `match_thresh=0.8`, `track_buffer=` 3 s × fps. Không dùng ReID trong tracker |
| ReID người | **OSNet x0.25** (torchreid, huấn luyện sẵn MSMT17) | crop 256×128 | MIT | Chỉ chạy theo yêu cầu: lúc gán chủ xe và lúc có người dắt xe đi. Tối đa 4 crop mỗi lần |
| Runtime ở quán | **v1.2: API C của OpenVINO gọi trực tiếp, nạp mô hình IR (`model.xml` + `.bin`)** cho mô hình INT8 (`OpenVinoNativeBackend`). ONNX Runtime (CPU EP, hoặc OpenVINO EP) chỉ dùng cho **FP32** và làm fallback | | Apache-2.0 / MIT | Đo 21/11/2026 ([`research/bench/FINDINGS.md`](../../research/bench/FINDINGS.md)): YOLOX INT8 QDQ qua ORT + OpenVINO EP **cho kết quả sai** (1/5 khớp FP32) do lỗi frontend ONNX của OpenVINO; IR qua API trực tiếp đúng (5/5) và nhanh nhất (~36 ms so với 57 ms FP32). ORT CPU EP chạy QDQ còn chậm hơn FP32, nên fallback CPU dùng FP32. Vẫn giữ lớp `IInferenceBackend`; benchmark lúc cài **phải kiểm độ khớp** với đầu ra tham chiếu (`research/reference/`), không chỉ đo tốc độ |
| Lượng tử hóa | **INT8 tĩnh (QDQ)** bằng NNCF trên ONNX, 300 ảnh hiệu chỉnh từ dữ liệu quán; xuất kèm IR bằng `ov.convert_model` (v1.2) | | Apache-2.0 | Làm ở `research/` bằng Python. Lúc cài, benchmark chọn giữa **CPU INT8** và **iGPU FP16** (OpenVINO `GPU`), vì trên máy có iGPU Intel đời 8+ iGPU thường nhanh hơn và để CPU cho phần mềm bán hàng |
| Tiền xử lý | OpenCvSharp4 (OpenCV, Apache-2.0) cho resize, letterbox, `findHomography`, `perspectiveTransform` | | Apache-2.0 | Bộ đệm ảnh dùng lại (`ArrayPool`), không cấp phát mỗi khung |

Không dùng Ultralytics (AGPL) và không dùng JEPA (plan, nguyên tắc 8).

## 3.3 Lớp hình học (homography)

Hiệu chỉnh mỗi camera một lần lúc cài (mức A trong thiết kế mục 12):

1. Người cài chấm **4 điểm trên mặt đất** trong ảnh camera (góc ô gạch, vạch sơn, chân cột).
2. Nhập **1–2 khoảng cách thật** giữa các điểm (ô gạch 40×40 hoặc 50×50 cm, thước, app đo trên điện thoại).
3. Hệ thống dựng hệ tọa độ mặt đất: điểm 1 là gốc, cạnh 1–2 là trục x, các điểm còn lại tính bằng các khoảng cách đã nhập (giả định hình chữ nhật nếu chỉ có 2 khoảng cách) rồi `cv2.findHomography(img_pts, ground_pts)`.
4. Kiểm tra: chiếu ngược 4 điểm, sai số phải dưới 5 cm; hiển thị lưới 1 m chồng lên ảnh để người cài nhìn xem có "nằm phẳng" trên mặt đất không. Camera góc rộng méo nhiều thì cảnh báo và cho phép thêm hệ số méo `k1` (tùy chọn).
5. Lưu `H` (3×3) và `H_inv`, cùng ảnh tham chiếu thu nhỏ (chỉ nền, đã che người) để sau này phát hiện camera bị xoay (TUY-140).

Dùng lúc chạy:

- **Footprint** của một detection = điểm giữa cạnh đáy bbox, chiếu qua `H` ra mét.
- **Lọc theo kích thước thật:** chiều ngang bbox xe máy chiếu ra phải trong khoảng 0,5–2,3 m; người cao (ước lượng theo cột đứng tại footprint) 1,2–2,0 m. Ngoài khoảng thì bỏ.
- **Vận tốc và hướng** của track tính trên mặt đất (m/s), làm mượt bằng trung bình trượt 1 s.
- Ô đỗ, vạch ra, bán kính "gần xe" đều định nghĩa bằng mét.

## 3.4 Mô hình ô đỗ (slot)

Mỗi ô là một đa giác trên mặt đất (thường 0,7 × 2,0 m cho xe máy), vẽ ở bước cài. Ô có thứ tự **trước/sau** theo khoảng cách tới camera để biết ô nào có thể che ô nào.

**Bằng chứng mỗi lần quan sát** (mỗi khung được suy luận, hoặc mỗi lần lấy mẫu định kỳ):

| Quan sát | Kết quả |
|---|---|
| Có detection xe máy/xe đạp mà footprint nằm trong ô (hoặc giao ô > 40%) | `+` có xe |
| Không có detection xe, ô **nhìn thấy được** | `-` trống |
| Ô bị che: bbox người/xe khác ở phía trước phủ > 50% hình chiếu của ô, hoặc chất lượng khung thấp (tối, mờ, nhiễu IR) | `?` không rõ |

**Trễ chống nhiễu (hysteresis)** trên cửa sổ trượt:

```mermaid
stateDiagram-v2
  [*] --> unknown
  unknown --> occupied: ≥ 5/8 quan sát "+" trong 10 s
  unknown --> empty: ≥ 6/8 quan sát "-", ô nhìn thấy được
  empty --> occupied: ≥ 5/8 "+" và xe đứng yên (v < 0,2 m/s) ≥ 5 s
  occupied --> vacating: ≥ 4 quan sát "-" liên tiếp, ô nhìn thấy được
  vacating --> occupied: lại có "+" trong 8 s (che tạm, xe bị xê dịch)
  vacating --> empty: 8 s không có "+" (ghi nhận ô trống)
  occupied --> unknown: "?" kéo dài > 20 s
  empty --> unknown: "?" kéo dài > 20 s
```

Quan trọng: **ô trống không phải là lượt rời.** Ô chuyển `occupied → empty` chỉ đánh dấu vé là "mất dấu tại ô". Lượt rời chỉ được xác nhận bởi departure detector (3.6). Nếu ô trống mà không có lượt rời tương ứng trong 60 s, vé chuyển `lost` (thường là bị xếp lại hoặc che lâu), không cảnh báo, chỉ ghi log để đo trong shadow mode.

## 3.5 Liên kết xe với chủ (owner association)

Khi một vé mở (ô sang `occupied` với một track xe đứng yên) tại thời điểm `t_stop`:

1. Ứng viên: các track người có footprint trong bán kính **1,5 m** quanh xe tại bất kỳ lúc nào trong `[t_stop − 3 s, t_stop + 15 s]`, hoặc track "người trên xe" tách ra từ track xe.
2. Điểm của mỗi cặp (vé, người): gần về thời gian (tách khỏi xe càng sớm càng cao), gần về khoảng cách, hướng đi khỏi xe về phía cửa (nếu đã khai báo vùng cửa), thời gian ở cạnh xe.
3. Nếu nhiều xe dừng cùng lúc: thuật toán **Hungarian** trên ma trận điểm, **có cột "không gán"** với chi phí bằng ngưỡng `assign_min_score`. Cặp nào dưới ngưỡng thì vé để `owner_unknown` (Codex review mục 1).
4. Mỗi vé giữ tối đa 2 chủ (xe máy hay chở 2 người). Với mỗi chủ, lấy tối đa 5 crop chất lượng tốt (bbox cao ≥ 96 px, không bị che, không mờ) và tính embedding OSNet.
5. Embedding **chỉ giữ trong RAM** của tiến trình core, gắn với `ticket_id`. Xóa khi vé đóng. Ảnh crop đại diện (1 ảnh người, 1 ảnh xe) lưu đĩa, có hạn xóa (xem [06](06-du-lieu-va-api.md)).
6. Xe máy đến rồi đi trong dưới 60 s (xe ôm, shipper dừng) không mở vé.

## 3.6 Xác nhận xe rời đi (departure)

Mỗi camera có ít nhất một **vạch ra** (polyline trên mặt đất, có hướng "ra ngoài") giữa bãi xe và lòng đường hoặc lối đi.

Lượt rời được xác nhận khi một track xe:

1. Có thể quy về một vé đang mở: track bắt đầu ở trong ô của vé, hoặc nối với vị trí cuối của vé trong vòng 2 m và 10 s (để xử lý việc tracker mất ID trong bãi xe dày).
2. **Vượt vạch ra** theo hướng ra ngoài.
3. Có **chuyển động hướng ra ngoài kéo dài**: thành phần vận tốc theo hướng ra ngoài > 0,3 m/s trong ≥ 1,5 s, tổng quãng đường từ ô ≥ 3 m.

Thời điểm `t_first_out` = lần đầu tiên track bắt đầu chuyển động hướng ra ngoài liên tục. **Độ trễ cảnh báo** = thời gian từ `t_first_out` đến khi cảnh báo hiện ở quầy (định nghĩa theo Codex review, đo p95).

Đồng thời, engine xác định **người dắt xe** (taker): track người có footprint trong 1,2 m quanh xe trong ≥ 60% thời gian từ `t_first_out` đến lúc vượt vạch, hoặc track "người trên xe". Nếu xe đi mà không có người nào khớp (che khuất), `taker = null`.

Đặc trưng ghi cho mỗi lượt rời (đầu vào của rules và bộ phân loại P3):

| Đặc trưng | Ý nghĩa |
|---|---|
| `owner_sim` | max cosine giữa embedding taker và embedding chủ; `null` nếu thiếu một trong hai |
| `taker_is_staff` | taker khớp nhân viên đã đăng ký, hoặc đang bật chế độ xếp xe |
| `ridden_within_s` | số giây từ khi xe chuyển động đến khi người ngồi lên xe (bbox người và xe hợp nhất, tốc độ > 2 m/s); `null` nếu không ngồi lên trước khi ra khỏi khung |
| `walked_distance_m` | quãng đường xe bị dắt bộ |
| `door_exit_before_s` | số giây từ lần gần nhất có người ra qua cửa đến `t_first_out`; `null` nếu không có trong 90 s |
| `dwell_min` | thời gian đỗ (phút) |
| `light` | `day` / `ir` / `low_light` |
| `track_quality` | tỷ lệ khung có detection, số lần đổi ID |

## 3.7 Đếm người qua cửa (cho R8)

- **Ưu tiên** sự kiện `line_cross` có hướng của đầu ghi trên camera thấy cửa (không tốn tính toán). Người cài vẽ vạch trên đầu ghi hoặc trong web app của chúng ta rồi ánh xạ `rule_id` và hướng "ra".
- **Nếu không có:** chạy detector + ByteTrack trên camera cửa ở 5 fps khi có chuyển động, đếm track vượt vạch cửa theo hướng ra.
- Mỗi lần ra là một `DoorExit(ts, camera_id, is_staff_guess)`. Lưu thành số đếm và mốc thời gian, không lưu ảnh (thiết kế mục 13.5).
- Nhân viên ra vào liên tục: sau P2 loại bằng đồng phục hoặc đăng ký; ở MVP-1 người cài có thể đánh dấu một vùng "cửa nhân viên" không tính.

## 3.8 Mô hình và dữ liệu cập nhật

- Mô hình đóng gói thành `models/<tên>/<phiên bản>/` gồm `model.xml`, `model.bin`, `meta.json` (lớp, kích thước đầu vào, ngưỡng mặc định, hash SHA-256). Cập nhật tách riêng khỏi bản cập nhật phần mềm (xem [07](07-van-hanh.md)).
- Dữ liệu huấn luyện chỉ lấy từ quán đã đồng ý bằng văn bản ở pha khảo sát. Edge **không** tự gửi ảnh về để huấn luyện.
