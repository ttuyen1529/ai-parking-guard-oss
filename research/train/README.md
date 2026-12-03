# train/

Vòng 2 (24/11/2026): xe máy Việt Nam/che khuất/ở xa, đêm IR, ReID người, thuộc tính người: xem mục
[Vòng 2](#vòng-2-yolox-tiny-apg-03x-xe-việt-nam-che-khuất-đêm-ir) và [ReID, thuộc tính](#reid-người-và-thuộc-tính-hướng-3-4).

## Fine-tune YOLOX-Tiny cho xe máy nhỏ, ở xa (TUY-116, bước tạm khi chưa có dữ liệu quán)

```bash
.venv/bin/python -m datasets.coco_train_subset            # 4.000 ảnh COCO train2017, chỉ giấy phép cho phép thương mại
# HELMET: tải part_1..7.zip từ osf.io/4pwj8 (~28 GB), giữ khung 5,15,...,95 mỗi clip vào data/datasets/helmet/frames/<clip>/,
#         annotation.zip giải nén vào data/datasets/helmet/ann/, kèm data_split.csv
.venv/bin/python -m train.finetune_yolox prepare          # nhãn giả + đổi hộp -> data/train/dataset.json
.venv/bin/python -m train.finetune_yolox train --epochs 10 --lr 0.005 --coco-repeat 2   # ~30 phút trên M4 Pro (MPS)
.venv/bin/python -m export.yolox --weights data/train/yolox_tiny_apg.pth --name yolox-tiny-apg --version 0.2.0
.venv/bin/python -m quantize.ptq --model yolox --yolox-name yolox-tiny-apg --version 0.2.0
.venv/bin/python -m bench.motorbike_recall --model ../models/yolox-tiny-apg/0.2.0-int8/model.onnx --tag apg-int8
```

Giữ đầu ra 80 lớp COCO như mô hình gốc (runtime C# không đổi); chỉ person, bicycle, car, motorcycle có nhãn.
`finetune_yolox.py` vá YOLOX để chạy trên MPS (YOLOX gốc dùng chuỗi kiểu `torch.cuda.FloatTensor`).
Chạy trong apg-vision: `--detector yolox-tiny-apg --detector-version 0.2.0`. **Mặc định vẫn là `yolox-tiny-coco`** (xem "Vấn đề").

## Dữ liệu và giấy phép

| Bộ | Nội dung | Giấy phép | Cách dùng |
|---|---|---|---|
| HELMET (Siebert & Lin 2020, [osf.io/4pwj8](https://osf.io/4pwj8/)) | 910 clip camera giao thông Myanmar, 1920×1080, hộp xe máy (bao cả người ngồi trên) | **CC BY 4.0** (trang OSF) | 10 khung/clip; train/val/test theo `data_split.csv` |
| COCO train2017 | Ảnh Flickr + annotation | Annotation CC BY 4.0; ảnh theo từng ảnh | Chỉ license id 4 (CC BY), 5 (CC BY-SA), 7 (không rõ bản quyền), 8 (chính phủ Mỹ) |

Ghi công HELMET: Siebert, F. W., & Lin, H. (2020). Detecting motorcycle helmet use with deep learning.
*Accident Analysis & Prevention*, 134, 105319. Dataset: https://osf.io/4pwj8/ (CC BY 4.0).

Nhãn cho HELMET:
- Hộp xe máy GT bao cả người ngồi trên; runtime và COCO chỉ khoanh xe. Khi YOLOX COCO (thầy) có hộp xe máy nằm trong GT
  (phủ ≥ 60%, đáy lệch ≤ 20% chiều cao) thì dùng hộp thầy (14.840 hộp); còn lại giữ GT (phần lớn là xe nhỏ thầy bỏ sót).
  Bản đầu không đổi hộp thì học luôn kiểu "bao cả người", gộp xe đỗ với người đứng cạnh và làm hỏng gán chủ.
- Người (kể cả người ngồi trên xe, như COCO): nhãn giả từ thầy, điểm ≥ 0,3. Xe đạp, ô tô, và xe máy không nhãn: điểm ≥ 0,5
  (xe máy ≥ 0,6 và không trùng GT). Ngưỡng người 0,5 (lần 3) làm người ngồi trên/đứng cạnh xe mà thầy chấm 0,3–0,5 thành
  mẫu nền: mô hình sót người chủ đứng cạnh xe và mất gán chủ.

Đã cân nhắc, chưa dùng: Roboflow "Vietnamese vehicle" (CC BY 4.0, 1.547 ảnh, cần tài khoản Roboflow để tải),
IDD (Ấn Độ, chỉ cho nghiên cứu), UCF-Crime (giấy phép không rõ).

## Kết quả 0.2.0 (24/11/2026, `bench.motorbike_recall`, kết quả ở bench/results/recall-*.json)

Recall xe máy trên tập test HELMET (182 clip, 1.820 khung, 4.962 xe), tính theo **điểm chân** (giữa cạnh đáy hộp nằm trong
hộp GT, đáy lệch ≤ 15%), là cách pipeline dùng hộp. Nhóm theo chiều cao xe ở đầu vào mạng 416.

| INT8 | Tất cả | 16–32 px | 32–64 px | ≥ 64 px | Thu nhỏ 0,5×: tất cả | 0,5×: < 16 px | 0,5×: 16–32 px |
|---|---|---|---|---|---|---|---|
| yolox-tiny-coco 0.1.0 | 70% | 43% | 74% | 89% | 44% | 3% | 42% |
| **yolox-tiny-apg 0.2.0** | **85%** | **70%** | **88%** | **95%** | **73%** | **41%** | **80%** |

Precision trên HELMET (cận dưới vì xe đỗ thường không có nhãn): 0,66 → 0,77. Bản FP32 cho cùng số.

Kiểm hồi quy trên 300 ảnh COCO val (IoU 0,5, recall / precision), INT8:

| Lớp | coco 0.1.0 | apg 0.2.0 |
|---|---|---|
| person | 0,66 / 0,75 | 0,66 / 0,65 |
| bicycle | 0,39 / 0,79 | 0,42 / 0,73 |
| car | 0,60 / 0,66 | 0,57 / 0,64 |
| motorcycle | 0,59 / 0,78 | 0,56 / 0,80 |

INT8 so FP32 trên 4 ảnh tham chiếu: 0,97 (bằng bản COCO).

Các lần thử (INT8, recall HELMET theo điểm chân / số hộp người trên clip DS02 không nhãn, bản COCO 2.588):
lần 1–2 hộp kiểu HELMET 86% (gộp xe đỗ với người đứng cạnh), lần 3 hộp kiểu COCO 86% / 1.959 người (sót người chủ cạnh xe),
**lần 4 = 0.2.0** thêm ngưỡng người 0,3: 85% / 2.283 người.

Trong apg-vision (`--detector yolox-tiny-apg --detector-version 0.2.0`), 2 clip tổng hợp cho đúng cùng quyết định như bản COCO:
người lạ → Notice (R1 nghi vấn, R8 không ai ra cửa), chủ lấy xe → im lặng (R1 khớp, R8 có người ra cửa).

## Còn lại trước khi làm mặc định

- Precision người trên COCO thấp hơn (0,75 → 0,65), một phần có thể do bắt thêm người nhỏ không nhãn (GT < 256 px² bị bỏ khi chấm).
- Số người trên DS02 vẫn ít hơn bản COCO 12%; không có nhãn nên chưa biết là bớt báo nhầm hay sót.
- Đo trên clip thật từ camera Ezviz rồi mới đổi mặc định. Fine-tune thật vẫn chờ dữ liệu quán (TUY-102): xe đỗ dày, che khuất, IR ban đêm.

## Vòng 2: yolox-tiny-apg 0.3.x (xe Việt Nam, che khuất, đêm IR)

```bash
.venv/bin/python -m datasets.bmd45_subset                      # 3.000 ảnh train + 400 val BMD-45, thu về rộng 960
.venv/bin/python -m datasets.vntraffic                          # tập đo Hà Nội (chỉ đo)
curl -L -o data/weights/yolox_l.pth https://github.com/Megvii-BaseDetection/YOLOX/releases/download/0.1.1rc0/yolox_l.pth
.venv/bin/python -m train.finetune_yolox prepare --teacher l --dataset data/train/dataset_v7.json
.venv/bin/python -m train.finetune_yolox prepare-bmd45 --teacher l --dataset data/train/dataset_v7.json
.venv/bin/python -m train.finetune_yolox train --dataset data/train/dataset_v7.json --init data/train/yolox_tiny_apg_v4.pth \
    --epochs 8 --lr 0.005 --coco-repeat 2 --occlude-prob 0.3 --min-scale 0.25 --ir-prob 0.35 --out data/train/yolox_tiny_apg_v7.pth
.venv/bin/python -m export.yolox --weights data/train/yolox_tiny_apg_v7.pth --name yolox-tiny-apg --version 0.3.2
.venv/bin/python -m quantize.ptq --model yolox --yolox-name yolox-tiny-apg --version 0.3.2
.venv/bin/python -m bench.vn_recall --model ../models/yolox-tiny-apg/0.3.2-int8/model.onnx --tag apg032-int8
```

Khoảng 65–90 phút mỗi lần huấn luyện trên M4 Pro (MPS), tiếp tục từ 0.2.0 (v4).

### Dữ liệu thêm

| Bộ | Nội dung | Giấy phép | Cách dùng |
|---|---|---|---|
| BMD-45 (IISc AIM, CVPR 2026 Findings, [HF iisc-aim/BMD-45](https://huggingface.co/datasets/iisc-aim/BMD-45)) | 46 nghìn khung CCTV cố định Bengaluru, 14 lớp xe, mặt đã làm mờ | **CC BY 4.0** | 3.000 ảnh train (huấn luyện), 400 ảnh val (đo). Hai bánh -> xe máy, xe đạp -> xe đạp, mọi xe 3–4 bánh -> ô tô |
| VnTraffic (Zenodo [18195750](https://zenodo.org/records/18195750)) | 510 khung camera nút Quang Trung - Lê Trọng Tấn, Hà Nội, nhãn track | Nhãn CC BY 4.0; **ảnh thuộc Đài Hà Nội** | **Chỉ đo**, không huấn luyện. 101 khung, 45 track xe hai bánh (lớp track sửa tay) |
| Thầy YOLOX-L COCO (Megvii) | Nhãn giả người, xe, đổi hộp "xe + người ngồi" sang hộp kiểu COCO | Apache-2.0 | Chạy ở 960 thay vì YOLOX-Tiny 416: số hộp người giả HELMET 28,5 → 49,8 nghìn, xe đỗ không nhãn 2,4 → 14,7 nghìn |

Ghi công BMD-45: IISc AIM Lab, "BMD-45: A Large-Scale CCTV Vehicle Detection Dataset for Urban Traffic in Developing
Cities", arXiv:2604.24419, CC BY 4.0.

Tăng cường mới (`apgr/augment.py`): **che khuất** kiểu bãi xe dày (dán bản sao xe khác hoặc mảng màu đè 30–70% lên xe
máy; xe còn thấy ≥ 35% giữ nhãn), **đêm IR giả lập** (đơn sắc trộn kênh như NIR, gamma, đèn IR sáng giữa tối rìa, nhiễu
hạt, mờ, nén JPEG), thu nhỏ tới 0,25×.

### Kết quả (INT8, recall xe máy theo điểm chân, `bench.vn_recall`, kết quả ở bench/results/vn-*.json)

"xa" = thu nhỏ 0,5× trong letterbox; "IR" = ảnh giả lập đêm IR; "che" = xe bị xe khác phủ ≥ 30%.

| Mô hình | HELMET ngày | HELMET IR | Hà Nội ngày | Hà Nội IR | Hà Nội che | Bengaluru ngày | Bengaluru IR | Bengaluru che | Precision Bengaluru |
|---|---|---|---|---|---|---|---|---|---|
| yolox-tiny-coco 0.1.0 (mặc định) | 71% | 59% | 22% | 10% | 6% | 14% | 6% | 8% | 0,96 |
| yolox-tiny-apg 0.2.0 | 86% | 79% | 35% | 14% | 5% | 14% | 9% | 8% | 0,93 |
| 0.3.0: + BMD-45, che khuất | 87% | 79% | 78% | 56% | 60% | 62% | 38% | 52% | 0,88 |
| 0.3.1: 0.3.0 + 35% ảnh IR | 86% | 86% | 77% | 71% | 64% | 62% | 53% | 50% | 0,88 |
| **0.3.2: 0.3.1 + nhãn giả YOLOX-L** | **89%** | **89%** | **79%** | **74%** | **64%** | **62%** | **54%** | **51%** | 0,87 |

Precision Bengaluru = det xe máy có điểm chân rơi vào một hộp xe có nhãn (BMD-45 gán nhãn mọi xe), cận dưới.

- **Đêm IR không cần mô hình riêng**: thêm 35% ảnh IR giả lập vào cùng lần huấn luyện tăng mạnh recall trên ảnh IR
  (Hà Nội 56% → 71%, Bengaluru 38% → 53%) mà ảnh ngày không giảm. Một mô hình cho cả ngày và đêm, runtime khỏi đổi mô hình.
- Mô hình cũ gần như mù với xe nhìn trực diện/từ sau và hàng xe đỗ sát nhau trên CCTV góc cao (Bengaluru 14%); BMD-45 sửa
  phần lớn. Xe máy ở rất xa (Hà Nội "xa": < 10 px) vẫn kém: nên cắt ROI bãi xe trước letterbox thay vì đưa cả khung 1080p.
- 0.3.0 sót người ngồi trên xe (số hộp người trên 75 clip giao thông Indonesia giảm 1.342 → 1.038) vì BMD-45 không có nhãn
  người và thầy YOLOX-Tiny không thấy người nhỏ. 0.3.2 dùng thầy YOLOX-L: 3.974 hộp người, xem mắt thấy đúng là người
  trên xe trong cảnh kẹt xe. Người cạnh xe máy trên COCO (ngưỡng tracker 0,45): coco 84%, 0.2.0 77%, 0.3.2 83%.

Kiểm hồi quy COCO 300 ảnh val (recall / precision, IoU 0,5):

| Lớp | coco 0.1.0 | apg 0.2.0 | apg 0.3.2 |
|---|---|---|---|
| person | 0,66 / 0,75 | 0,66 / 0,65 | 0,68 / 0,63 |
| bicycle | 0,39 / 0,79 | 0,42 / 0,73 | 0,41 / 0,68 |
| car | 0,60 / 0,66 | 0,57 / 0,64 | 0,58 / 0,56 |
| motorcycle | 0,59 / 0,78 | 0,56 / 0,80 | 0,60 / 0,67 |

Precision HELMET (cận dưới) giảm 0,77 → 0,49 với 0.3.2: HELMET không gán nhãn xe đỗ, nay mô hình bắt được chúng.

### Vấn đề trước khi làm mặc định

- **Clip tổng hợp apg-vision**: với 0.3.x, kịch bản "chủ lấy xe" và "người lạ" (crop COCO dán lên nền xám) cho
  `owner_unknown` lúc gửi xe (0.3.0, 0.3.2) hoặc im lặng sai với người lạ (0.3.1). Nguyên nhân: crop người bị mảng ảnh xe
  dán đè nửa dưới, 0.3.x chấm người đó 0,33–0,35, dưới ngưỡng tracker 0,45. Đây là ảnh ghép không thật (trên COCO thật,
  người cạnh xe máy vẫn 83%), nhưng chính là khoảnh khắc gán chủ, nên phải kiểm trên clip thật trước khi đổi mặc định.
- Precision giảm nhẹ (Bengaluru 0,93 → 0,87, COCO xe máy 0,80 → 0,67). Cần đo báo nhầm trên clip quán thật.
- IR chỉ là giả lập. **Chỗ hổng lớn nhất vẫn là clip thật**: camera Ezviz ở nhà (ngày + đêm IR) và clip khảo sát quán.

## ReID người và thuộc tính (hướng 3, 4)

### ReID: osnet-x0_25-apg 0.2.0 (thay osnet-x0_25-msmt17 0.1.0 khi đã kiểm trên clip thật)

```bash
# tải mevid-v1-annotation-data.zip, mevid-v1-bbox-train.tgz (32,7 GB), mevid-v1-bbox-test.tgz (14 GB) vào data/datasets/mevid/
# từ https://mevadata-public-01.s3.amazonaws.com/mevid-annotations/ (curl -C - để tải tiếp khi đứt)
.venv/bin/gdown 1rb8UN5ZzPKRc_xvtHlyDh-cSz88YX9hs -O data/weights/osnet_x0_25_imagenet.pth   # torchreid ImageNet
.venv/bin/python -m datasets.mevid                                  # 8 khung/tracklet train, 4 khung/tracklet test
.venv/bin/python -m train.reid_osnet train --epochs 40              # ~40-100 phút trên M4 Pro
.venv/bin/python -m train.reid_osnet export --version 0.2.0
.venv/bin/python -m quantize.ptq --model osnet --osnet-name osnet-x0_25-apg --version 0.2.0
.venv/bin/python -m train.reid_osnet eval --model ../models/osnet-x0_25-apg/0.2.0-int8/model.onnx --tag apg020-int8
```

Vì sao huấn luyện lại: trọng số 0.1.0 học trên MSMT17 (điều khoản chỉ cho nghiên cứu) và chỉ thấy ảnh màu.
**MEVID** (Kitware, WACV 2023; dữ liệu MEVA "available for use under a CC BY-4.0 license", diễn viên được thuê và đồng ý
quay): 158 người, 598 bộ đồ, 33 camera trong ngoài trời, 9 ngày. Ghi công: Davila et al., "MEVID: Multi-view Extended
Videos with Identities for Video Person Re-Identification", WACV 2023; MEVA, Kitware/IARPA.
Kiến trúc giữ nguyên OSNet x0.25 (cùng đầu vào/ra, runtime C# không đổi, cùng tốc độ: 2,8 ms INT8 trên M4 Pro 2 luồng).
Lớp = (người, bộ đồ) vì tình huống quán là gửi và lấy trong ngày, thường cùng quần áo. Tăng cường: 30% ảnh IR giả lập,
10% ảnh xám, thu nhỏ (crop 60–120 px), che ngẫu nhiên.

Kết quả trên MEVID test (54 người, 1.754 tracklet, 4 khung/tracklet lấy trung bình; INT8; bench/results/reid-*.json).
"TPR@FPR 1%" = tỉ lệ cặp cùng người cùng đồ nhận đúng khi chỉ chấp nhận 1% cặp khác người bị nhận nhầm.

| | msmt17 0.1.0 | **apg 0.2.0** |
|---|---|---|
| Cùng camera (gần tình huống quán), ngày-ngày, TPR@FPR 1% | 45% | **58%** |
| Cùng camera, **IR giả lập vs ngày**, TPR@FPR 1% | 3% | **46%** |
| Khác camera, ngày-ngày, TPR@FPR 1% | 7% | **23%** |
| Giao thức MEVID (khác camera, có đổi đồ), mAP / Rank-1 | 12,5% / 32% | **16,1% / 38%** |
| IR giả lập vs ngày, mAP / Rank-1 | 4,3% / 4,4% | **11,5% / 26%** |

Điểm chính: OSNet cũ gần như không so được người gửi xe ban ngày với người lấy xe ban đêm (IR), bản mới làm được phần
lớn. Ngưỡng `owner_sim` trong rules phải đặt lại theo mô hình mới (FPR 1% cùng camera ứng với cosine ~0,73, cũ là ~0,79; xem `thr@fpr0.01` trong
bench/results/reid-apg020-int8.json). INT8 khớp FP32: cosine nhỏ nhất 0,98.

### Thuộc tính người: VLM làm thầy, chưng cất sang osnet-x0_25-attr 0.1.0

```bash
uv venv --python 3.12 .venv-vlm && uv pip install --python .venv-vlm/bin/python mlx-vlm   # chỉ trên Mac Apple Silicon
.venv/bin/python -m attributes.make_crops --street 1500 --mevid 1500
.venv-vlm/bin/python -m attributes.vlm_label --crops data/attributes/crops.json --out data/attributes/vlm.jsonl   # ~3-4 s/crop
.venv/bin/python -m attributes.train_student train --epochs 30 --finetune
.venv/bin/python -m attributes.train_student export          # models/osnet-x0_25-attr/0.1.0-fp32/
```

Thầy: **Qwen3-VL-8B-Instruct** 4-bit (MLX, Apache-2.0), chạy offline trên Mac, hỏi hẹp ra JSON 7 thuộc tính có giá trị
đóng: mũ (không/mũ bảo hiểm/mũ lưỡi trai, nón/mũ trùm), áo khoác ngoài, tay áo, quần/váy, túi (ba lô/túi đeo), độ sáng
áo (không hỏi màu vì IR mất màu), đang cầm đồ. Không hỏi mặt hay danh tính. Kiểm bằng mắt 40 crop ngẫu nhiên: mũ đúng ~35/40.
Crop: 1.500 người đường phố (BMD-45, HELMET; nhiều người đi xe máy) + 1.500 MEVID.

Trò: OSNet x0.25 khởi tạo từ ReID MEVID, học lại cả thân (đóng băng thân chỉ được mũ 64%), 7 đầu MLP. Nhãn thầy (ảnh màu)
dùng cho cả bản IR giả lập của cùng crop, nên trò đoán được trên IR. Ra `attributes` [1,19] (softmax từng nhóm, thứ tự trong
meta.json). 1,6 ms FP32 trên M4 Pro. Mô hình riêng (embedding của nó không dùng cho ReID).

Độ khớp với thầy trên 448 crop val (chia theo ảnh gốc/người), ảnh ngày / IR giả lập, so với luôn đoán lớp phổ biến nhất:

| Thuộc tính | Ngày | IR giả lập | Đoán lớp phổ biến | Dùng được? |
|---|---|---|---|---|
| Mũ (mũ bảo hiểm...) | 71% | 67% | 30% | Có, kèm độ tin cậy |
| Áo khoác ngoài | 82% | 83% | 53% | Có |
| Tay áo dài/ngắn | 81% | 80% | 67% | Có |
| Độ sáng áo | 81% | 80% | 45% | Có |
| Quần/váy | 87% | 85% | 87% | Chưa (không hơn đoán bừa) |
| Túi | 76% | 78% | 73% | Chưa |
| Đang cầm đồ | 78% | 77% | 83% | Chưa |

Còn thiếu: chỉ 3.000 nhãn (VLM ~4 s/crop; để máy chạy qua đêm được ~10.000), chưa có ảnh IR thật, và "khớp với thầy"
không phải độ đúng thật: cần 200–300 crop gán tay từ clip quán (ngày + đêm) để đo. Chưa nối vào runtime C#.
