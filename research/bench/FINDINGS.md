# Kết quả đo lần đầu (21/11/2026, home server)

Máy: i7-6820HQ (Skylake, 4 nhân 8 luồng), 16 GB, Linux. **Không phải PC mẫu** (i3 gen 6, i5 gen 8), máy đang
chạy các việc khác (load ~6–9) nên con số chỉ để so tương đối. Số liệu đầy đủ ở `results/*.json`.
Cột "khớp" so detection/embedding với FP32 trên ORT CPU EP, trên ảnh tham chiếu đầu tiên.

## YOLOX-Tiny 416, luồng tự chọn (p50, ms)

| Backend | FP32 | INT8 | INT8 khớp FP32? |
|---|---|---|---|
| ORT CPU EP | 57 | 81 | có (5/5) |
| ORT + OpenVINO EP (CPU) | 57 | 35 | **KHÔNG (1/5)** |
| OpenVINO trực tiếp, IR (CPU) | 58 | 36 | có (5/5) |

OSNet x0.25: 3–9 ms mọi tổ hợp, INT8 cosine ≈ 0,987 so với FP32, kể cả qua OpenVINO EP.

## Phát hiện quan trọng: YOLOX INT8 sai khi đi qua ONNX Runtime + OpenVINO EP

- Cùng file `model.onnx` QDQ: ORT CPU EP cho kết quả khớp FP32 (34/35 detection trên 4 ảnh), còn
  ORT + OpenVINO EP gần như không ra detection nào đúng. Đổi `precision`, `enable_qdq_optimizer`, mức tối ưu đồ thị
  đều không đỡ.
- Lỗi nằm ở OpenVINO, không ở ORT: `core.read_model("model.onnx")` (frontend ONNX, đúng đường EP dùng) cũng sai,
  ở cả OpenVINO 2025.4.1 (bản ORT-OV 1.24.1 đóng gói) lẫn 2026.4.1. Còn `ov.convert_model("model.onnx")` rồi lưu IR
  thì chạy đúng. Khi lộ các tensor trung gian ra làm output thì hết sai, tức là do một phép gộp (fusion) của plugin CPU.
- Thu hẹp bằng cách chỉ lượng tử từng khối: lượng tử phần neck (PAFPN: upsample + concat + C3) gây sai nặng nhất,
  dark5 (SPP) sai nhẹ. Bỏ lượng tử neck thì EP khớp 29/35 (vẫn chưa đạt), chậm hơn ~10%.
- PRESET `performance` (activation đối xứng) cũng sai như vậy.

**Hệ quả cho C# (TUY-116/117):** với mô hình INT8, đường **API OpenVINO trực tiếp nạp IR `model.xml`** là đường
đúng và nhanh nhất hiện tại. ORT + OpenVINO EP chỉ dùng được cho FP32 (và OSNet INT8). Nên giữ
`IInferenceBackend` như thiết kế, chọn backend bằng benchmark **có kiểm độ khớp**, không chỉ đo tốc độ.
Đáng báo lỗi lên openvinotoolkit/openvino kèm file QDQ để tái hiện (chưa gửi).

## iGPU Intel HD 530 (đo lại sau khi cài intel-opencl-icd, 21/11/2026 tối)

p50 ms, cùng máy, cùng lúc máy đang bận. Luồng tự chọn / giới hạn 2 luồng CPU:

| YOLOX-Tiny | Luồng tự chọn | 2 luồng | Khớp FP32 |
|---|---|---|---|
| OpenVINO CPU FP32 | 36 | 95 | có |
| OpenVINO CPU INT8 (IR) | 21 | 65 | có |
| OpenVINO iGPU FP16 | 26 | 28 | có |
| ORT + OpenVINO EP iGPU FP16 | 26 | 28 | có |
| OpenVINO iGPU INT8 (IR) | 27 | 29 | có |
| ORT + OpenVINO EP iGPU INT8 | 47 | 51 | có |

- **iGPU FP16 giữ ~27 ms dù CPU bận**, trong khi CPU INT8 tụt từ 21 xuống 65 ms khi chỉ còn 2 luồng. Đúng như thiết kế
  dự đoán: ở quán có phần mềm bán hàng chạy song song, iGPU FP16 là lựa chọn mặc định tốt khi máy có iGPU Intel.
- Trên iGPU, INT8 không nhanh hơn FP16 (Gen 9 không có lệnh INT8 riêng), nên với GPU dùng IR FP16.
- Đường ORT + OpenVINO EP trên iGPU cho YOLOX INT8 lại **đúng** (lỗi ở mục trên chỉ xảy ra với plugin CPU).
- OSNet INT8 trên iGPU: OpenVINO trực tiếp **không biên dịch được** (lỗi trình biên dịch kernel Intel cho Gen 9),
  ORT + OpenVINO EP thì chạy nhưng cosine chỉ 0,785. **OSNet trên iGPU chỉ dùng FP16** (5 ms, cosine 1,000), hoặc để CPU (2–3 ms).

## Việc còn mở

- INT8 chỉ nhanh hơn FP32 khi qua OpenVINO CPU (~1,6×); ORT CPU EP chạy QDQ còn chậm hơn FP32. Fallback CPU EP nên dùng FP32.
- Benchmark lúc cài ở quán phải kiểm độ khớp cho từng tổ hợp (như `bench/latency.py` đang làm), vì có tổ hợp chạy nhanh nhưng ra sai.

# Đo trên PC Windows Intel thế hệ mới (23/11/2026, PC Core Ultra 5 235U)

Máy: Dell Pro 14, **Core Ultra 5 235U** (12 nhân 14 luồng), iGPU Intel Graphics (Xe), NPU Intel AI Boost, 32 GB,
Windows 11 24H2. Máy văn phòng, không phải PC mẫu ở quán (i3 gen 6, i5 gen 8): con số chỉ để so tương đối.
OpenVINO 2026.4.1 (pip), mô hình sinh lại trên máy này (export + PTQ ra cùng SHA-256 FP32; INT8 SHA khác home server,
tham chiếu riêng ở `research/data/reference-win`, không vào git). Số liệu: `results/win-ultra5-*.json`.

## YOLOX-Tiny 416, p50 ms (luồng tự chọn / 2 luồng), tất cả 5/5 detection khớp FP32

| Backend | FP32 | INT8 |
|---|---|---|
| ORT CPU EP | 38 / 85 | 55 / 107 |
| OpenVINO CPU (IR) | 66 / 44 | **20 / 16** |
| OpenVINO iGPU (FP16 / INT8 IR) | **4,3 / 5,0** | 6,2 / 4,4 |
| OpenVINO NPU (thử tay, ngoài bench) | 5,2 | 5,1 |

OSNet x0.25: OpenVINO CPU INT8 2,1–2,4 ms, iGPU FP16 2,5–4,4 ms, NPU FP32 1,9 ms (cosine 1,000).

- **ORT + OpenVINO EP không nạp được trên Windows** với wheel `onnxruntime-openvino==1.24.1`
  (`onnxruntime_providers_openvino.dll`, lỗi 127: thiếu hàm, do lệch bản DLL OpenVINO với gói `openvino` 2026.4.1).
  Các dòng "ORT OpenVINO EP" trong `win-ultra5-*.json` thực chất đã rơi về CPU EP, **bỏ qua**. Không ảnh hưởng C#
  (C# gọi thẳng API C OpenVINO).
- iGPU Xe nhanh gấp ~4 lần CPU INT8 và không phụ thuộc số luồng CPU: với máy có iGPU Xe, mặc định nên là iGPU FP16.
- NPU: YOLOX FP32 lệch điểm ≤ 0,016 so với ORT; **YOLOX INT8 trên NPU lệch điểm tới 0,19**, không dùng.
  OSNet INT8 NPU cosine ≥ 0,996. NPU là lựa chọn thứ ba (FP32/FP16) khi iGPU bận, cần thêm đánh giá trên clip thật.

## verify-reference (C#, x86)

`dotnet run --project src/Apg.Vision -- verify-reference [--reference research/data/reference-win]`, `APG_OPENVINO_LIB`
trỏ vào `openvino_c.dll` của wheel, ffmpeg từ BtbN.

| Bước | FP32 | INT8 (tham chiếu sinh trên máy này) |
|---|---|---|
| Letterbox | khớp, ≤ 3 mức xám ở ~0,1% điểm | như FP32 |
| YOLOX thô | điểm ≤ 0,008, bbox (score > 0,1) ≤ 0,71 px, nhưng **SAI** theo dung sai 0,05 của manifest | điểm ≤ 0,13, bbox ≤ 6,6 px, **SAI** theo dung sai 0,5 |
| Detection sau NMS | 35/35 khớp, Δscore ≤ 0,002 | 33/35 khớp, Δscore ≤ 0,021 |
| OSNet | cosine ≥ 0,99999 | cosine ≥ 0,997 |

- OpenVINO Python chạy thẳng trên `letterbox.png` tham chiếu cho **đúng cùng con số** với C#: binding C# không sai.
- Phần lệch thô giống hệt số trên Mac ARM, tức là **không riêng ARM**: đó là khác biệt OpenVINO CPU plugin so với
  ORT CPU EP, có cả trên x86. Dung sai thô `suggested_tolerance` của manifest (0,05 / 0,5) quá chặt cho mốc ORT;
  nên đặt dung sai thô theo điểm/bbox như `ReferenceCheck` đang nới cho ARM, áp dụng cho mọi nền, hoặc sinh thêm
  mốc `openvino_cpu` trong `make_reference` để so C# với chính OpenVINO.
