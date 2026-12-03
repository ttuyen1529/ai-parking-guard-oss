# Nghiên cứu: VLM nhỏ và detector open-vocabulary cho AI Parking Guard

> Ngày 23/11/2026. Chỉ là nghiên cứu, không có code sản phẩm (đang tạm dừng code cho P0 đến 03/01/2027).
> Chưa chạy benchmark nào trong tài liệu này: mọi số độ trễ trên PC ở quán là **ước lượng**, ghi rõ ở từng chỗ.

## 0. "vllm" ở đây là gì

Yêu cầu ghi "vllm". Tài liệu này hiểu là **VLM (vision-language model)**: mô hình nhận ảnh + câu hỏi và trả lời bằng
chữ (hoặc toạ độ). **vLLM** (thư viện phục vụ LLM trên GPU NVIDIA) không phù hợp với dự án: cần dGPU/CUDA, chạy server
Linux, không có ở PC quán. Nếu ý là vLLM thật thì kết luận ngắn là "không dùng".

## 1. Kết luận ngắn

1. **Không chạy VLM theo từng khung.** VLM nhỏ nhất (SmolVLM2-256M, 8-bit) cần khoảng **0,5 s mỗi câu hỏi trên CPU
   desktop 20 nhân đời mới** ([HF blog][hf-ov-vlm]); trên i5 đời 8 ước lượng 1,5–3 s, mô hình 1–2B ước lượng 5–15 s.
   Detector hiện tại 5 ms/khung trên iGPU Xe, 20 ms trên CPU INT8. VLM chỉ hợp làm **bộ kiểm tra tầng 2 chạy theo sự
   kiện**, bất đồng bộ, không chặn cảnh báo. Cách tốt nhất là lấy thuộc tính sớm lúc gửi xe và lúc người tiếp cận xe,
   để khi xe rời chỉ còn phép so sánh (pipeline kết hợp, mục 8).
2. **VLM không thay được ReID.** VLM không được huấn luyện để trả lời "hai crop này có phải cùng một người", nhất là
   khi ảnh IR mất màu. Chỗ VLM giúp được là **trích thuộc tính có cấu trúc** bền với IR (mũ bảo hiểm có/không và kiểu,
   áo dài/ngắn tay, quần dài/ngắn, ba lô/túi, dáng người, mang theo đồ) và **mô tả hành vi** ở vài khung hình quanh
   lượt rời. Các thuộc tính này đi vào rules và bộ phân loại P3 như đặc trưng mới, không ra quyết định một mình.
3. **Xe máy nhỏ/xa không cải thiện bằng VLM ở lúc chạy.** Cách hiệu quả hơn là fine-tune YOLOX trên dữ liệu pilot
   (đã có trong TUY-102), cắt ROI rồi suy luận ở độ phân giải cao hơn hoặc tiling vùng xa. Detector open-vocabulary
   (Florence-2, Grounding DINO, OWLv2) có giá trị nhất ở **offline**: làm "thầy" gán nhãn tự động cho bộ dữ liệu
   fine-tune, rồi người kiểm lại.
4. **Giấy phép là bộ lọc mạnh nhất.** Nguyên tắc 8 của plan: chỉ Apache/MIT. Còn lại ứng viên runtime:
   **Qwen3-VL-2B** (Apache-2.0, có trong OpenVINO GenAI), **SmolVLM2-256M/500M** (Apache-2.0, chạy qua optimum-intel),
   **Moondream 2** (Apache-2.0, chưa có đường OpenVINO chính thức), **Florence-2** (MIT, có notebook OpenVINO),
   **InternVL3-1B/2B** (code MIT, trọng số kế thừa Qwen2.5, cần kiểm). Loại: YOLO-World (GPL-3.0), YOLOE (AGPL, qua
   Ultralytics), Moondream 3 (BSL 1.1), Qwen2.5-VL-3B (Qwen Research License), PaliGemma/Gemma (giấy phép Gemma riêng).
5. **Đề xuất tiếp:** benchmark nhẹ trên PC Core Ultra 5 235U và một PC i5 đời 8 với 3 mô hình (SmolVLM2-500M, Florence-2-base,
   Qwen3-VL-2B INT4), trên 50–100 cặp crop chủ/người dắt từ clip dàn dựng có cả IR. Việc này cần tải ~0,5–2 GB mô hình
   từ Hugging Face, nên chờ đồng ý trước khi chạy (mục 7).

## 2. Pipeline hiện tại yếu ở đâu

Theo [03-pipeline-ai.md](tech/03-pipeline-ai.md) và [FINDINGS.md](../research/bench/FINDINGS.md):

| Vấn đề | Nguyên nhân | VLM có giúp không |
|---|---|---|
| Xe máy nhỏ, ở xa, đỗ dày, che nhau | YOLOX-Tiny 416 trên toàn ROI, pretrain COCO không có kiểu bãi xe Việt Nam | Không ở runtime. Có ở offline (gán nhãn tự động) |
| ReID OSNet kém trên IR ban đêm | OSNet huấn luyện trên MSMT17 (ảnh màu), IR mất màu áo là tín hiệu chính | Một phần: thuộc tính có cấu trúc bền với IR hơn embedding màu |
| "Người lấy xe có phải người gửi" khi `owner_sim = null` (thiếu crop, che khuất) | Không có embedding đủ tốt ở một trong hai đầu | Một phần: so thuộc tính + mô tả hành vi trên vài khung |
| Hành vi đáng ngờ (dắt bộ xa, loay hoay ổ khoá, nhìn quanh, hai người phối hợp) | Rules hiện chỉ dùng hình học và thời gian | Có, nếu hỏi đúng câu có/không trên chuỗi khung ngắn; cần đo tỷ lệ báo giả |

## 3. So sánh ứng viên

### 3.1 VLM nhỏ

Độ trễ "đo" lấy từ nguồn công khai; độ trễ "ước lượng i5-8" là suy từ số tham số và tỷ lệ CPU, **chưa đo**.

| Mô hình | Tham số | Giấy phép | OpenVINO | Điểm mạnh cho dự án | Độ trễ | Đánh giá |
|---|---|---|---|---|---|---|
| **SmolVLM2-256M / 500M** (HuggingFaceTB) | 0,26 / 0,5 B | Apache-2.0 | Có qua optimum-intel ([HF blog][hf-ov-vlm]); **không** có trong bảng VLMPipeline ([OV GenAI][ov-models]) | Nhỏ nhất, chạy được trên CPU cũ, hỗ trợ video ngắn | Đo: 256M INT8 WOQ, TTFT 0,25 s, E2E 0,48 s trên Core Ultra 7 265K 20 nhân ([HF blog][hf-ov-vlm]). Ước lượng i5-8: 1,5–3 s | Ứng viên "rẻ" cho câu hỏi có/không và thuộc tính đơn giản. Suy luận yếu, dễ bịa |
| **Qwen3-VL-2B-Instruct** | ~2 B | Apache-2.0 (theo các bản phân phối lại; **kiểm trên model card chính thức** trước khi dùng) | Có trong VLMPipeline ([OV GenAI][ov-models]), cần `transformers>=4.57` để export | Chất lượng tốt nhất trong nhóm ≤2B, trả bbox/điểm (grounding), nhận nhiều ảnh và video | Ước lượng i5-8 INT4: 5–15 s mỗi câu (tuỳ số token ảnh). iGPU Xe nhanh hơn nhiều | Ứng viên chính cho bộ kiểm tra tầng 2 trên máy có iGPU |
| **InternVL3-1B / 2B** (OpenGVLab) | 1 / 2 B | Code MIT; trọng số kế thừa Qwen2.5 (0,5B dùng Apache-2.0) ([LiteRT card][internvl3-1b]); **cần kiểm** | Có trong VLMPipeline | Nhỏ, đã có bản 1B | Ước lượng i5-8: 3–8 s | Phương án dự phòng nếu Qwen3-VL-2B quá nặng |
| **Moondream 2** | 1,86 B | Apache-2.0 ([HF][moondream2]) | Không có trong VLMPipeline; phải tự export | API `detect`, `point`, caption có sẵn; từng công bố gaze ([blog][moondream-gaze]) | Ước lượng tương đương 2B | Hay cho thử nghiệm nhanh bằng Python, khó đưa vào C#/OpenVINO |
| Moondream 3 (preview) | | **BSL 1.1** ([HF commit][moondream3-lic]) | | | | Loại theo nguyên tắc 8 |
| **Florence-2-base / large** (Microsoft) | 0,23 / 0,77 B | MIT ([HF][florence2]) | Có notebook OpenVINO ([OV notebook][ov-florence2]) | Không phải chat: dùng token tác vụ (`<OD>`, `<CAPTION_TO_PHRASE_GROUNDING>`, `<DENSE_REGION_CAPTION>`). Grounding bbox tốt so với kích thước | Chưa có số công khai; ước lượng base 0,5–2 s/ảnh trên i5-8 | Tốt nhất cho **gán nhãn tự động** offline; cũng có thể kiểm "crop này có xe máy không" |
| Qwen2.5-VL-3B | 3 B | Qwen Research License ([HF][qwen25-lic]) | Có | | | Loại (không dùng thương mại) |
| PaliGemma 2 / Gemma 3n / Gemma 3 | 3B / E2B / 4B | Giấy phép Gemma (cho thương mại, có chính sách cấm dùng) ([HF blog][paligemma2]) | Gemma 3n, Gemma 3 có trong VLMPipeline | | | Loại theo nguyên tắc 8 (không phải Apache/MIT) |
| MiniCPM-V-4.7-1B, LFM3-VL-2B, Qwen3.5-0.8B/2B | 0,8–2 B | Giấy phép riêng hoặc chưa kiểm | Có trong VLMPipeline ([OV GenAI][ov-models]) | | | Ghi nhận; chỉ xét nếu giấy phép được xác nhận là Apache/MIT |

### 3.2 Detector open-vocabulary

| Mô hình | Giấy phép | Kích thước | Dùng cho | Đánh giá |
|---|---|---|---|---|
| **Grounding DINO (Swin-T)** | Apache-2.0 ([HF][gdino]) | ~170 M | Gán nhãn "motorbike", "person on motorbike", "helmet" theo câu chữ; COCO zero-shot 48,4 AP ([paper][gdino-paper]) | Có bài hướng dẫn OpenVINO ([OV blog][ov-gdino]). Vài giây/ảnh trên CPU: chỉ offline |
| **OWLv2** (Google) | Apache-2.0 (họ OWL-ViT qua scenic; **kiểm bản v2**) ([Roboflow][owl]) | base ~150 M | Gán nhãn, tìm vật bằng ảnh mẫu (image-conditioned) | Offline |
| **Florence-2** | MIT | 0,23 / 0,77 B | như trên | Offline, và có thể làm verifier runtime |
| YOLO-World | **GPL-3.0** ([Roboflow][yoloworld-lic]) | | | Loại |
| YOLOE | AGPL (qua Ultralytics) | | | Loại (plan đã cấm Ultralytics) |

Lưu ý: detector open-vocabulary zero-shot thường **kém** detector đã fine-tune trên đúng miền dữ liệu. Với 4 lớp cố định
(person, motorbike, bicycle, car), YOLOX-Tiny fine-tune trên ảnh quán sẽ thắng Grounding DINO zero-shot ở cả tốc độ lẫn
độ chính xác. Giá trị của open-vocabulary là giảm công gán nhãn, không phải thay detector.

## 4. VLM nên đặt ở đâu trong pipeline

```mermaid
flowchart LR
  DEP["Departure detector<br/>(đã có, 3.6)"] --> F{"Cần kiểm thêm?<br/>owner_sim null/thấp<br/>light = ir<br/>track_quality thấp"}
  F -- không --> RULES["Rules → Alert"]
  F -- có --> Q["Hàng đợi VLM<br/>(tối đa 1 việc chạy,<br/>ưu tiên thấp)"]
  Q --> V["VLM tầng 2<br/>2–4 crop: chủ lúc gửi,<br/>người dắt lúc lấy"]
  V --> J["JSON thuộc tính + cờ hành vi"]
  J --> RULES
  J --> LOG["Shadow log để đo"]
```

Nguyên tắc:

1. **Chỉ chạy theo sự kiện.** Kích hoạt khi có lượt rời mà `owner_sim` là `null` hoặc dưới ngưỡng, hoặc `light = ir`,
   hoặc `track_quality` thấp. Mỗi quán chỉ vài chục lượt rời mỗi giờ lúc cao điểm, phần lớn khớp chủ rõ ràng, nên tải
   VLM nhỏ.
2. **Không chặn cảnh báo.** Cảnh báo vẫn đi theo rules hiện tại để giữ p95 độ trễ (định nghĩa ở
   [thiết kế](ai-parking-guard-thiet-ke.md), mục 9). Kết quả VLM đến sau vài giây để **bổ sung** vào thẻ cảnh báo
   ("người lấy xe: không đội mũ, áo dài tay; người gửi: mũ bảo hiểm trắng, áo ngắn tay") hoặc **hạ mức** cảnh báo nếu
   thuộc tính khớp rõ. Có hạn chờ; quá hạn thì bỏ qua.
3. **Đầu ra có cấu trúc, hỏi hẹp.** Không hỏi "có trộm không". Hỏi từng thuộc tính đóng (mũ bảo hiểm: có/không/không
   rõ; tay áo: dài/ngắn/không rõ; mang ba lô: có/không/không rõ), mỗi crop riêng, rồi so ở code. Câu hỏi đóng giảm bịa
   và dễ đo độ chính xác. Luôn cho phép "không rõ".
4. **Chạy trên iGPU khi có, CPU ưu tiên thấp khi không.** Tôn trọng giới hạn CPU của `apg-edge` (mục 3.1: CPU tổng dưới
   35%). Máy chỉ có CPU cũ thì dùng SmolVLM2 hoặc tắt hẳn tầng 2.
5. **Không nhận diện khuôn mặt, không gửi ảnh ra ngoài.** VLM chạy cục bộ; crop chỉ ở RAM như embedding OSNet
   (mục 3.5), tuân theo [06-du-lieu-va-api.md](tech/06-du-lieu-va-api.md).
6. **Đánh giá trong shadow mode trước khi cho ảnh hưởng cảnh báo** ([08](tech/08-kiem-thu-va-shadow-mode.md)): đo
   độ chính xác từng thuộc tính theo ngày/IR, và thay đổi báo giả trên 100 lượt rời hợp lệ khi thêm đặc trưng VLM.

Tích hợp C#: OpenVINO GenAI có API C (`openvino_genai_c`), cùng cách binding hiện tại gọi API C OpenVINO. Cần xác nhận
`VLMPipeline` có trong API C ở bản 2026.x trước khi cam kết; nếu không thì chạy một tiến trình worker riêng.

## 5. Ngoài VLM: các hướng có thể đáng hơn cho từng vấn đề

| Vấn đề | Hướng | Ghi chú |
|---|---|---|
| Xe nhỏ/xa | Fine-tune YOLOX trên dữ liệu pilot (TUY-102), nhãn tạo bằng Florence-2/Grounding DINO rồi người sửa | Rẻ nhất, tác động lớn nhất |
| Xe nhỏ/xa | Tăng đầu vào lên 512/640 chỉ cho ROI xa, hoặc tiling 2 ô | Trên iGPU Xe còn dư nhiều (5 ms/khung) |
| Xe nhỏ/xa | So D-FINE-N, RT-DETRv2-S (đã có trong TUY-105) | Apache-2.0 |
| ReID trên IR | Mô hình ReID đa phổ (RGB-IR), huấn luyện trên SYSU-MM01/RegDB | **Chưa khảo sát giấy phép trọng số và bộ dữ liệu**; nhiều bộ dữ liệu chỉ cho nghiên cứu |
| ReID trên IR | Fine-tune OSNet bằng crop IR từ pilot, ảnh xám hoá khi huấn luyện | Giấy phép rõ (MIT + dữ liệu có đồng ý) |
| Chủ xe | Tín hiệu hành vi đã thiết kế: `door_exit_before_s`, `ridden_within_s`, `dwell_min` | Không phụ thuộc ngoại hình, bền với IR |

## 6. Rủi ro

- **Bịa (hallucination)** của VLM nhỏ, nhất là trên crop nhỏ, mờ, IR. Giảm bằng câu hỏi đóng, cho phép "không rõ" và
  ngưỡng chất lượng crop (bbox cao ≥ 96 px như OSNet).
- **Tải CPU** trên PC đang chạy phần mềm bán hàng. Một tác vụ VLM 5–15 s trên CPU 4 nhân có thể làm chậm máy quán.
- **Kích thước gói cài** tăng 0,3–1,5 GB tuỳ mô hình. Nên tải mô hình VLM riêng sau khi cài, chỉ trên máy đạt ngưỡng.
- **Độ ổn định OpenVINO**: FINDINGS đã thấy kết quả sai ở một số tổ hợp backend/INT8. Benchmark lúc cài phải kiểm cả
  đầu ra VLM với mốc tham chiếu, không chỉ tốc độ.
- **Giấy phép**: số liệu giấy phép ở đây lấy từ model card và bản phân phối lại; phải kiểm file LICENSE gốc của từng
  checkpoint trước khi đóng gói.

## 7. Benchmark đề xuất (chưa chạy)

Không chạy trong lần này vì cần tải mô hình (~0,5–2 GB) và cài `optimum-intel`, `openvino-genai`; chờ đồng ý.

- **Máy:** PC Windows (Core Ultra 5 235U, iGPU Xe, NPU) và một PC i5 đời 8 không dGPU.
- **Mô hình:** SmolVLM2-500M (INT8 WOQ), Florence-2-base (FP16/INT8), Qwen3-VL-2B-Instruct (INT4).
- **Dữ liệu:** 50–100 cặp crop (chủ lúc gửi, người lấy lúc lấy) từ clip dàn dựng, có cả ngày và IR, gán nhãn thuộc tính
  bằng tay.
- **Đo:** TTFT, E2E mỗi câu, RAM đỉnh, CPU% khi chạy song song với detector; độ chính xác từng thuộc tính; tỷ lệ "không
  rõ"; độ chính xác "cùng người/khác người" khi so thuộc tính, đặt cạnh OSNet cosine trên cùng cặp.
- **Ngưỡng chấp nhận gợi ý:** E2E ≤ 5 s trên máy mục tiêu; độ chính xác thuộc tính IR ≥ 85% khi không trả "không rõ";
  thêm đặc trưng VLM làm giảm báo giả trên 100 lượt rời hợp lệ mà không giảm recall kịch bản dàn dựng.

## 8. Pipeline kết hợp: nhận diện đặc điểm → liên kết thuộc tính → quyết định hành vi → cảnh báo

Mục 4 đặt VLM sau lượt rời. Có một cách tốt hơn: **lấy thuộc tính sớm, ở hai thời điểm mà hệ thống có thời gian rảnh**.
Lúc gửi xe, xe sẽ đỗ hàng phút đến hàng giờ, nên không cần nhanh. Lúc lấy xe, người thường đi tới xe, mở khoá, lùi xe
ra mất 10–30 s trước khi vượt vạch, đủ để VLM chạy xong **trước** khi lượt rời được xác nhận. Khi đó, lúc cảnh báo chỉ
còn phép so sánh trong vài mili giây, và p95 độ trễ cảnh báo gần như không đổi.

### 8.1 Luồng

```mermaid
flowchart TB
  subgraph L1["Tầng 1: mỗi khung (đã có)"]
    D["YOLOX + ByteTrack + homography"] --> S["Slot engine, owner association, departure detector"]
    D --> R["OSNet embedding (theo yêu cầu)"]
  end
  subgraph L2["Tầng 2: theo thời điểm, nền, ưu tiên thấp"]
    K1["Lúc gửi xe<br/>t_stop−3 s … t_stop+15 s<br/>chọn 2–3 crop chủ tốt nhất"] --> A1["VLM: hồ sơ thuộc tính chủ (JSON)"]
    K2["Lúc tiếp cận xe<br/>người đứng trong 1,2 m quanh xe ≥ 2 s<br/>chọn 2–3 crop"] --> A2["VLM: hồ sơ thuộc tính người tiếp cận"]
  end
  S -- "vé mở" --> K1
  S -- "người tới gần xe có vé" --> K2
  A1 --> M["Liên kết thuộc tính<br/>điểm khớp + độ tin cậy"]
  A2 --> M
  R --> F["Hợp nhất danh tính<br/>OSNet ⊕ thuộc tính, trọng số theo ánh sáng"]
  M --> F
  F --> B["Quyết định hành vi<br/>rules R1/R6/R8 + đặc trưng mới"]
  S -- "lượt rời xác nhận" --> B
  B --> AL["Cảnh báo ở quầy<br/>kèm lý do đọc được"]
```

1. **Nhận diện đặc điểm (tầng 1, có sẵn):** detector, tracker, slot, owner association, departure như mục 3.3–3.6.
2. **Trích thuộc tính (tầng 2):** hai mốc kích hoạt.
   - *Gửi xe:* khi vé mở, lấy 2–3 crop chủ chất lượng tốt nhất (đã chọn sẵn cho OSNet), hỏi VLM **một lần** ra JSON.
   - *Tiếp cận:* khi một track người đứng trong 1,2 m quanh một xe có vé ≥ 2 s (trước khi xe chuyển động), lấy 2–3 crop
     và hỏi VLM. Nếu người đó là chủ đã khớp OSNet chắc chắn (cosine cao, ban ngày) thì **bỏ qua** để tiết kiệm.
   - Hồ sơ mẫu, mỗi trường kèm `unknown`:
     `{"upper":"long|short","lower":"long|short|skirt","tone_upper":"light|dark","bag":"backpack|shoulder|none",
     "helmet_worn":"yes|no","helmet_carried":"yes|no","helmet_type":"full|half|cap","build":"slim|medium|large",
     "carrying":"none|box|bag","footwear":"sandal|shoe"}`
3. **Liên kết thuộc tính:** điểm khớp = tổng có trọng số của các trường cả hai bên đều biết; trường `unknown` bị bỏ,
   không tính là khớp hay lệch. Trả kèm `n_known` để biết điểm có đáng tin không. Trọng số học từ shadow log; khởi
   đầu bằng tay: kiểu quần áo, ba lô, dáng người cao; tông màu chỉ dùng ban ngày.
4. **Hợp nhất danh tính:** `identity = w_light·owner_sim + (1 − w_light)·attr_score`. Ban ngày `w_light` cao (OSNet
   tốt), IR thấp. Khi `owner_sim = null`, chỉ dùng thuộc tính nếu `n_known ≥ 4`; ngược lại để `null` như hiện nay.
5. **Quyết định hành vi:** rules hiện có nhận thêm `attr_score`, `attr_n_known`, `identity`, và các cờ hành vi
   (`loiter_near_bikes_s`: thời gian lảng vảng quanh nhiều xe; `tried_multiple_bikes`: chạm nhiều xe khác vé). Hai cờ
   này tính bằng hình học tầng 1, **không cần VLM**. VLM chỉ cung cấp thuộc tính, không quyết định "đáng ngờ".
6. **Cảnh báo:** thẻ ở quầy hiện lý do đọc được, ví dụ "Người lấy xe khác người gửi: gửi mặc áo ngắn tay, đeo ba lô;
   lấy mặc áo dài tay, không ba lô (IR, 5/6 thuộc tính đọc được)". Nhân viên nhìn là hiểu, dễ quyết định nhanh hơn
   một điểm số.

### 8.2 Ngân sách độ trễ trên i5 đời 8 (ước lượng, chưa đo)

Giả định i5-8xxx 4 nhân, không dGPU, iGPU UHD 620; detector chạy CPU INT8 (iGPU UHD 620 có thể dùng như HD 530 trong
FINDINGS, ~27 ms/khung).

| Việc | Ở đâu | Thời gian mỗi lần | Tần suất | Ghi chú |
|---|---|---|---|---|
| Detector + tracker + slot | iGPU FP16 hoặc CPU INT8 | 25–60 ms/khung | 5–8 fps khi có chuyển động | Như hiện nay, ngân sách < 120 ms |
| OSNet | CPU INT8 | 3–9 ms/crop | ≤ 4 crop mỗi lần gửi/lấy | Như hiện nay |
| VLM lúc gửi xe, SmolVLM2-500M INT8 | CPU, 2 luồng, ưu tiên thấp | ước lượng 3–6 s (2–3 crop, 1 câu JSON) | mỗi vé 1 lần | Không gấp: có thể xếp hàng vài phút lúc cao điểm |
| VLM lúc tiếp cận, SmolVLM2-500M INT8 | như trên | ước lượng 3–6 s | chỉ người chưa khớp chắc | Phải xong trong 10–30 s trước khi vượt vạch |
| Qwen3-VL-2B INT4 | iGPU (nếu có) | ước lượng 8–20 s trên UHD 620 | như trên | Thường quá chậm cho mốc tiếp cận trên i5-8; hợp máy có iGPU Xe |
| Liên kết thuộc tính + hợp nhất + rules | CPU | < 1 ms | mỗi lượt rời | |

Tải: một quán đông có khoảng 30–60 lượt gửi và 30–60 lượt lấy mỗi giờ cao điểm. Với 5 s mỗi lần, tầng 2 bận
5–10 phút mỗi giờ ở 2 luồng, tức trung bình dưới 10% CPU, có đỉnh. Hàng đợi tối đa 1 việc chạy cùng lúc; việc "tiếp
cận" được ưu tiên trước việc "gửi xe". Nếu hàng đợi quá dài (CPU bận vì phần mềm bán hàng), bỏ việc "gửi xe" cũ nhất
và để vé dùng OSNet như hiện nay. Đây là cơ chế giảm cấp giống `inference_slow` ở [01](tech/01-kien-truc.md).

Nếu VLM chưa xong khi lượt rời được xác nhận: cảnh báo vẫn đi theo rules hiện tại, rồi cập nhật thẻ khi có kết quả
(tối đa thêm 10 s). Độ trễ p95 cảnh báo không phụ thuộc VLM.

### 8.3 Thắng cách hiện tại ở đâu

| Tình huống | Hiện tại | Kết hợp |
|---|---|---|
| Ban đêm IR, OSNet cosine kém tin cậy | `owner_sim` nhiễu, dễ báo giả hoặc phải tắt R6 đêm | Thuộc tính kiểu dáng (tay áo, ba lô, mũ, dáng) vẫn đọc được trên IR |
| Thiếu crop tốt ở một đầu (`owner_sim = null`) | Không có tín hiệu danh tính | Có thể vẫn đủ 4+ thuộc tính từ crop kém hơn ngưỡng OSNet |
| Nhân viên ở quầy phải quyết nhanh | Thẻ chỉ có ảnh + điểm | Thẻ có lý do bằng chữ, so sánh hai người |
| Hiệu chỉnh và gỡ lỗi | Khó biết vì sao điểm thấp | Shadow log có thuộc tính từng bên, dễ xem sai ở đâu |

Không thắng: ban ngày khi OSNet đã khớp tốt (tầng 2 bị bỏ qua), và mọi vấn đề phát hiện xe nhỏ/xa (tầng 1 vẫn quyết).

### 8.4 Rủi ro riêng của cách kết hợp

- **Thuộc tính thay đổi giữa lúc gửi và lúc lấy.** Rất hay gặp ở Việt Nam: chủ đội mũ khi tới, cởi mũ để lên xe hoặc
  cầm vào quán, lúc về đội lại; mặc áo chống nắng lúc đi, cởi trong quán, mặc lại khi ra. Vì vậy `helmet_worn` và
  `upper` **không** được dùng như bằng chứng khác người; chỉ dùng các trường ổn định hơn (`lower`, `bag`, `build`,
  `footwear`, kiểu mũ nếu có thấy mũ) và học trọng số từ dữ liệu pilot. Áo chống nắng nên là một giá trị riêng.
- **Người mua hàng xong mang thêm đồ** (túi, hộp): `carrying` chỉ được tăng điểm khớp, không được trừ.
- **Bịa thuộc tính** trên crop nhỏ: bắt buộc cho `unknown`, ngưỡng `n_known`, và đo độ chính xác từng trường theo
  ngày/IR trong shadow mode trước khi bật.
- **Thiên lệch**: không dùng giới tính, tuổi, khuôn mặt, màu da; chỉ quần áo, đồ mang theo, dáng. Ghi vào
  [06](tech/06-du-lieu-va-api.md) như dữ liệu thuộc tính tạm thời, xoá cùng vé.
- **Tải không đều**: giờ tan tầm có nhiều người lấy xe cùng lúc; hàng đợi có thể không kịp mốc tiếp cận. Cần đo tỷ lệ
  lượt rời có thuộc tính sẵn trước khi vượt vạch.
- **Phụ thuộc runtime mới** (OpenVINO GenAI, tokenizer) làm gói cài nặng và thêm chỗ hỏng; nên là thành phần tuỳ chọn,
  chỉ bật trên máy qua benchmark.

### 8.5 Hướng dài hạn: dùng VLM làm "thầy", chạy mô hình thuộc tính nhỏ

Sau khi có vài nghìn crop pilot đã được VLM gán thuộc tính (và người kiểm một phần), huấn luyện một **đầu phân loại
thuộc tính nhỏ** (ví dụ thêm đầu ra vào backbone OSNet, hoặc một CNN nhỏ ~1–3 M tham số) trên chính dữ liệu đó. Mô hình
này chạy vài mili giây mỗi crop, không cần OpenVINO GenAI, hợp với mọi PC cũ, và giấy phép rõ ràng (OSNet MIT + dữ liệu
có đồng ý). VLM khi đó chỉ còn dùng ở `research/` để gán nhãn. Không dùng các bộ dữ liệu thuộc tính người đi bộ công
khai (PA-100K, PETA, RAP) cho sản phẩm khi chưa kiểm giấy phép, vì phần lớn chỉ cho nghiên cứu.

Thứ tự đề xuất: benchmark mục 7, rồi thử pipeline 8.1 ở shadow mode trên clip dàn dựng có IR, rồi chưng cất sang mô
hình nhỏ ở 8.5 nếu thuộc tính chứng minh có ích.

## Nguồn

- [OpenVINO GenAI: supported models][ov-models]
- [Hugging Face blog: Get your VLM running in 3 simple steps on Intel CPUs][hf-ov-vlm]
- [OpenVINO notebook Florence-2][ov-florence2]; [Florence-2-base model card][florence2]
- [Moondream 2 model card][moondream2]; [Moondream 3 preview LICENSE commit][moondream3-lic]; [Moondream gaze][moondream-gaze]
- [Qwen2.5-VL-3B: thảo luận giấy phép][qwen25-lic]; [Qwen3-VL-2B (bản Qualcomm, ghi Apache-2.0)][qwen3vl2b]
- [InternVL3-1B (LiteRT, ghi MIT + Apache-2.0)][internvl3-1b]
- [PaliGemma 2 (HF blog)][paligemma2]
- [Grounding DINO model card][gdino]; [Grounding DINO paper][gdino-paper]; [OpenVINO blog Grounding DINO][ov-gdino]
- [YOLO-World giấy phép (Roboflow)][yoloworld-lic]; [OWL-ViT vs YOLO-World (Roboflow)][owl]
- [SmolVLM paper][smolvlm-paper]

[ov-models]: https://openvinotoolkit.github.io/openvino.genai/docs/supported-models/
[hf-ov-vlm]: https://huggingface.co/blog/openvino-vlm
[ov-florence2]: https://docs.openvino.ai/nightly/notebooks/florence2-with-output.html
[florence2]: https://huggingface.co/microsoft/Florence-2-base
[moondream2]: https://huggingface.co/vikhyatk/moondream2
[moondream3-lic]: https://huggingface.co/moondream/moondream3-preview/commit/0d6e38c8e982c8f1ecdb5394dce19b7ac11ddce8
[moondream-gaze]: https://moondream.ai/blog/announcing-gaze-detection
[qwen25-lic]: https://huggingface.co/Qwen/Qwen2.5-VL-3B-Instruct/discussions/35
[qwen3vl2b]: https://huggingface.co/qualcomm/Qwen3-VL-2B-Instruct
[internvl3-1b]: https://huggingface.co/litert-community/InternVL3-1B
[paligemma2]: https://huggingface.co/blog/paligemma2
[gdino]: https://huggingface.co/ShilongLiu/GroundingDINO
[gdino-paper]: https://arxiv.org/pdf/2303.05499
[ov-gdino]: https://blog.openvino.ai/blog-posts/enable-openvino-tm-optimization-for-groundingdino
[yoloworld-lic]: https://roboflow.com/model-licenses/yolo-world
[owl]: https://playground.roboflow.com/models/compare/owl-vit-vs-yolo-world
[smolvlm-paper]: https://arxiv.org/pdf/2504.05299
