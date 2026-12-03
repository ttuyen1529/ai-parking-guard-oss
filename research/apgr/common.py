"""Phần dùng chung cho research/: đường dẫn, tiền xử lý, meta.json.

Tiền xử lý ở đây là HỢP ĐỒNG với runtime C# (Apg.Vision). Đổi gì ở đây thì
phải đổi `preprocess` trong meta.json và sinh lại research/reference/.
"""

from __future__ import annotations

import hashlib
import json
import platform
from dataclasses import dataclass
from pathlib import Path

import cv2
import numpy as np

RESEARCH_DIR = Path(__file__).resolve().parents[1]
REPO_DIR = RESEARCH_DIR.parent
DATA_DIR = RESEARCH_DIR / "data"          # gitignored: trọng số, ảnh hiệu chuẩn
WEIGHTS_DIR = DATA_DIR / "weights"
CALIB_DIR = DATA_DIR / "calib"
MODELS_DIR = REPO_DIR / "models"          # gitignored: models/<tên>/<phiên bản>/
REFERENCE_DIR = RESEARCH_DIR / "reference"  # có trong git: đầu ra tham chiếu cho C#

ONNX_OPSET = 17

# COCO-80, đúng thứ tự đầu ra của YOLOX huấn luyện sẵn.
COCO_CLASSES = [
    "person", "bicycle", "car", "motorcycle", "airplane", "bus", "train", "truck", "boat",
    "traffic light", "fire hydrant", "stop sign", "parking meter", "bench", "bird", "cat",
    "dog", "horse", "sheep", "cow", "elephant", "bear", "zebra", "giraffe", "backpack",
    "umbrella", "handbag", "tie", "suitcase", "frisbee", "skis", "snowboard", "sports ball",
    "kite", "baseball bat", "baseball glove", "skateboard", "surfboard", "tennis racket",
    "bottle", "wine glass", "cup", "fork", "knife", "spoon", "bowl", "banana", "apple",
    "sandwich", "orange", "broccoli", "carrot", "hot dog", "pizza", "donut", "cake", "chair",
    "couch", "potted plant", "bed", "dining table", "toilet", "tv", "laptop", "mouse",
    "remote", "keyboard", "cell phone", "microwave", "oven", "toaster", "sink",
    "refrigerator", "book", "clock", "vase", "scissors", "teddy bear", "hair drier",
    "toothbrush",
]

# Lớp pipeline cần (docs/tech/03 mục 3.1) -> chỉ số COCO. Fine-tune (TUY-102) sẽ
# thay bằng mô hình 4 lớp; tới lúc đó runtime lọc theo bảng này.
PIPELINE_CLASS_MAP = {"person": 0, "bicycle": 1, "car": 2, "motorbike": 3}

YOLOX_INPUT = 416
YOLOX_PAD_VALUE = 114
YOLOX_STRIDES = (8, 16, 32)

OSNET_H, OSNET_W = 256, 128
IMAGENET_MEAN = (0.485, 0.456, 0.406)
IMAGENET_STD = (0.229, 0.224, 0.225)


@dataclass(frozen=True)
class Letterbox:
    ratio: float      # tỉ lệ thu nhỏ áp cho ảnh gốc
    new_w: int
    new_h: int


def letterbox(img_bgr: np.ndarray, size: int = YOLOX_INPUT) -> tuple[np.ndarray, Letterbox]:
    """Letterbox kiểu YOLOX: giữ tỉ lệ, đặt ảnh ở góc TRÊN-TRÁI, phần còn lại tô 114.

    Không căn giữa (khác Ultralytics). Resize bằng INTER_LINEAR. Trả uint8 HxWx3 BGR.
    """
    h, w = img_bgr.shape[:2]
    r = min(size / h, size / w)
    new_w, new_h = int(w * r), int(h * r)
    resized = cv2.resize(img_bgr, (new_w, new_h), interpolation=cv2.INTER_LINEAR)
    out = np.full((size, size, 3), YOLOX_PAD_VALUE, dtype=np.uint8)
    out[:new_h, :new_w] = resized
    return out, Letterbox(r, new_w, new_h)


def yolox_tensor(letterboxed_bgr: np.ndarray) -> np.ndarray:
    """uint8 HWC BGR -> float32 NCHW BGR, giá trị 0..255, KHÔNG chuẩn hóa mean/std."""
    return np.ascontiguousarray(letterboxed_bgr.transpose(2, 0, 1)[None].astype(np.float32))


def osnet_resize(crop_bgr: np.ndarray) -> np.ndarray:
    """Crop người BGR -> uint8 256x128 RGB (resize thẳng, không giữ tỉ lệ, INTER_LINEAR)."""
    rgb = cv2.cvtColor(crop_bgr, cv2.COLOR_BGR2RGB)
    return cv2.resize(rgb, (OSNET_W, OSNET_H), interpolation=cv2.INTER_LINEAR)


def osnet_tensor(resized_rgb: np.ndarray) -> np.ndarray:
    """uint8 256x128 RGB -> float32 NCHW, /255 rồi chuẩn hóa ImageNet."""
    x = resized_rgb.astype(np.float32) / 255.0
    x = (x - np.array(IMAGENET_MEAN, np.float32)) / np.array(IMAGENET_STD, np.float32)
    return np.ascontiguousarray(x.transpose(2, 0, 1)[None])


def nms_postprocess(raw: np.ndarray, lb: Letterbox, conf_thr: float = 0.3, nms_thr: float = 0.45,
                    class_ids: list[int] | None = None) -> list[dict]:
    """Hậu xử lý đầu ra YOLOX đã decode ([1, N, 85]) giống cách C# sẽ làm.

    score = obj * max(cls); lọc score >= conf_thr; NMS theo từng lớp (cv2.dnn.NMSBoxes);
    đổi bbox về tọa độ ảnh gốc bằng cách chia cho lb.ratio.
    """
    pred = raw[0]
    boxes_cxcywh = pred[:, :4]
    obj = pred[:, 4]
    cls = pred[:, 5:]
    cls_id = cls.argmax(1)
    score = obj * cls[np.arange(len(cls)), cls_id]
    keep = score >= conf_thr
    if class_ids is not None:
        keep &= np.isin(cls_id, class_ids)
    idx = np.nonzero(keep)[0]
    dets: list[dict] = []
    for c in np.unique(cls_id[idx]):
        ci = idx[cls_id[idx] == c]
        b = boxes_cxcywh[ci]
        xywh = np.stack([b[:, 0] - b[:, 2] / 2, b[:, 1] - b[:, 3] / 2, b[:, 2], b[:, 3]], 1)
        kept = cv2.dnn.NMSBoxes(xywh.tolist(), score[ci].tolist(), conf_thr, nms_thr)
        for k in np.array(kept).reshape(-1):
            x, y, w, h = (xywh[k] / lb.ratio).tolist()
            dets.append({"class_id": int(c), "class": COCO_CLASSES[int(c)], "score": float(score[ci][k]),
                         "x1": x, "y1": y, "x2": x + w, "y2": y + h, "row": int(ci[k])})
    dets.sort(key=lambda d: -d["score"])
    return dets


def iou(a: dict, b: dict) -> float:
    ix = max(0.0, min(a["x2"], b["x2"]) - max(a["x1"], b["x1"]))
    iy = max(0.0, min(a["y2"], b["y2"]) - max(a["y1"], b["y1"]))
    inter = ix * iy
    ua = (a["x2"] - a["x1"]) * (a["y2"] - a["y1"]) + (b["x2"] - b["x1"]) * (b["y2"] - b["y1"]) - inter
    return inter / ua if ua > 0 else 0.0


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def list_images(folder: Path) -> list[Path]:
    return sorted(p for p in folder.glob("*") if p.suffix.lower() in {".jpg", ".jpeg", ".png"})


def tool_versions() -> dict:
    import nncf
    import onnx
    import onnxruntime
    import openvino
    import torch

    return {"python": platform.python_version(), "torch": torch.__version__, "onnx": onnx.__version__,
            "onnxruntime": onnxruntime.__version__, "openvino": openvino.__version__,
            "nncf": nncf.__version__}


def write_meta(model_dir: Path, meta: dict) -> Path:
    """Ghi meta.json, tự thêm SHA-256 và kích thước cho mọi file mô hình trong thư mục."""
    files = {}
    for p in sorted(model_dir.iterdir()):
        if p.name != "meta.json" and p.is_file():
            files[p.name] = {"sha256": sha256_file(p), "bytes": p.stat().st_size}
    meta = {**meta, "files": files, "tools": tool_versions()}
    out = model_dir / "meta.json"
    out.write_text(json.dumps(meta, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    return out


def read_meta(model_dir: Path) -> dict:
    return json.loads((model_dir / "meta.json").read_text(encoding="utf-8"))
