# research (Python, chỉ chạy ở máy của đội)

Xuất ONNX, lượng tử INT8 (NNCF), đo độ trễ và sinh đầu ra tham chiếu cho runtime C#.
Không vào bộ cài. Thiết kế: [docs/tech/03](../docs/tech/03-pipeline-ai.md), [07](../docs/tech/07-van-hanh.md), [09](../docs/tech/09-cau-truc-repo-mvp0.md).

Chỉ dùng mô hình Apache/MIT: **YOLOX-Tiny** (Megvii, Apache-2.0) và **OSNet x0.25** (torchreid, MIT).
Không dùng Ultralytics.

## Cài đặt

Cần Python 3.12 và [uv](https://docs.astral.sh/uv/). Torch lấy bản CPU.

```bash
cd research
uv venv --python 3.12 .venv
uv sync
# YOLOX: cài từ git, không kéo phụ thuộc cũ (onnx-simplifier...) của nó
uv pip install --no-deps --no-build-isolation \
  "yolox @ git+https://github.com/Megvii-BaseDetection/YOLOX@ac58e0a5e68e57454b7b9ac822aced493b553c53"
```

Mọi lệnh dưới đây chạy trong `research/` bằng `.venv/bin/python -m ...` (hoặc `uv run python -m ...`).
Đừng dùng `python3` hệ thống: trên home server nó là 3.15 của linuxbrew, torch/OpenVINO chưa hỗ trợ.

**macOS (Apple Silicon):** không có wheel `onnxruntime-openvino`, `pyproject.toml` tự lấy `onnxruntime` (CPU EP);
`make_reference` khi đó chép khóa `ort_openvino_cpu` từ CPU EP. Export FP32 ra đúng SHA-256 như home server; INT8 (NNCF)
ra SHA-256 khác, nên sinh tham chiếu riêng: `.venv/bin/python -m reference.make_reference --out data/reference-mac`.

## Trọng số gốc

Không có trong git. Tải vào `research/data/weights/` (thư mục `data/` bị gitignore):

| File | Nguồn | SHA-256 |
|---|---|---|
| `yolox_tiny.pth` | `curl -L -o data/weights/yolox_tiny.pth https://github.com/Megvii-BaseDetection/YOLOX/releases/download/0.1.1rc0/yolox_tiny.pth` | `9de513de…aee8f0` |
| `osnet_x0_25_msmt17.pth` | `.venv/bin/gdown 1Kkx2zW89jq_NETu4u42CFZTMVD5Hwm6e -O data/weights/osnet_x0_25_msmt17.pth` (torchreid MODEL_ZOO, MSMT17 combineall) | `cf55163d…aa6e18` |

## Quy trình

```bash
.venv/bin/python -m datasets.coco_samples          # 300 ảnh hiệu chuẩn + 4 ảnh tham chiếu (COCO val2017)
.venv/bin/python -m export.yolox                   # models/yolox-tiny-coco/0.1.0-fp32/
.venv/bin/python -m export.osnet                   # models/osnet-x0_25-msmt17/0.1.0-fp32/
.venv/bin/python -m quantize.ptq                   # ...-int8/ + độ khớp FP32/INT8 ghi vào meta.json
.venv/bin/python -m bench.latency [--threads 2]    # bench/results/<host>-t<threads>.json
.venv/bin/python -m reference.make_reference       # reference/out/ + reference/manifest.json
```

Kết quả nằm ở `models/<tên>/<phiên bản>/` tại gốc repo (gitignore, sẽ tải theo manifest), mỗi thư mục gồm
`model.onnx`, `model.xml`/`model.bin` (IR OpenVINO) và `meta.json` (lớp, kích thước, tiền xử lý,
ngưỡng, SHA-256 từng file, phiên bản công cụ). Runtime kiểm SHA-256 trước khi nạp.

| Thư mục | Nội dung |
|---|---|
| `apgr/common.py` | **Hợp đồng tiền xử lý** với C#: letterbox YOLOX, chuẩn hóa OSNet, hậu xử lý NMS |
| `datasets/` | Lấy ảnh công khai (tạm, chờ ảnh thật từ quán) |
| `export/` | torch → ONNX opset 17, batch 1 tĩnh, kiểm bằng onnxruntime; lưu thêm IR |
| `quantize/` | NNCF PTQ trên ONNX → QDQ INT8, preset mixed |
| `bench/` | Đo độ trễ ORT CPU EP / ORT + OpenVINO EP / OpenVINO trực tiếp; iGPU Intel nếu có |
| `reference/` | Ảnh và đầu ra tham chiếu **có trong git** để test C# (xem `reference/README.md`) |
| `train/` | Chưa có: fine-tune chờ dữ liệu TUY-102 |
| `third_party/torchreid/` | `osnet.py` chép nguyên từ torchreid (MIT, kèm LICENSE) để khỏi kéo cả thư viện |

## Hợp đồng đầu vào, đầu ra

**YOLOX-Tiny**: `images` [1,3,416,416] float32, **BGR**, giá trị 0..255, không mean/std. Letterbox giữ tỉ lệ,
`r = min(416/h, 416/w)`, resize `(int(w*r), int(h*r))` INTER_LINEAR, ảnh đặt **góc trên trái**, phần thừa tô 114.
`output` [1,3549,85]: cx, cy, w, h (pixel trong ảnh 416), obj, 80 điểm lớp, đã decode và sigmoid.
C# chỉ cần `score = obj * max(cls)`, lọc 0,3, NMS theo lớp 0,45, chia bbox cho `r`.
Mô hình đang là COCO-80; lớp pipeline cần lấy theo `pipeline_class_map` (person 0, bicycle 1, car 2, motorbike 3).

**OSNet x0.25**: `images` [1,3,256,128] float32, **RGB**, `/255` rồi chuẩn hóa ImageNet; crop resize thẳng
về 128×256. `embedding` [1,512] **đã chuẩn hóa L2**, độ giống = tích vô hướng.

## Lưu ý

- Bộ hiệu chuẩn hiện là COCO, không phải ảnh quán. Khi có camera Ezviz/ảnh TUY-102, chép ~300 khung vào
  `data/calib/` rồi chạy lại `quantize.ptq` và `reference.make_reference`.
- Trên Linux, OpenVINO chỉ thấy iGPU Intel khi có driver compute (`intel-opencl-icd`) và user thuộc nhóm
  `render`. Home server đã cài (21/11/2026); trong phiên chưa đăng nhập lại thì chạy qua `sg render -c "..."`.
  Card NVIDIA mà OpenVINO thấy qua OpenCL bị bỏ qua.
- `datasets/theft_clips/`: danh mục clip trộm xe công khai; `datasets/clip_eval.py` chạy detector lên clip đã tải.
- `datasets/synth_clip.py`: 2 clip tổng hợp có kịch bản (người lạ / chủ lấy xe) để chạy `apg-vision` từ video tới cảnh báo,
  xem [src/Apg.Vision/README.md](../src/Apg.Vision/README.md).
- Home server là i7-6820HQ, không phải PC mẫu (i3 gen 6, i5 gen 8). Con số ở đây chỉ để so tương đối.
