"""Xuất YOLOX-Tiny (COCO, Apache-2.0) -> models/yolox-tiny-coco/<ver>-fp32/.

    uv run python -m export.yolox [--version 0.1.0]

Đầu ra ONNX: `images` [1,3,416,416] float32 BGR 0..255 (letterbox trên-trái, pad 114)
-> `output` [1,3549,85]: cx,cy,w,h (pixel trong ảnh 416), obj, 80 điểm lớp (đã sigmoid).
Runtime C# chỉ cần nhân obj*cls, lọc ngưỡng, NMS, chia cho tỉ lệ letterbox.
"""

from __future__ import annotations

import argparse

import torch
from torch import nn

from apgr.common import (COCO_CLASSES, MODELS_DIR, ONNX_OPSET, PIPELINE_CLASS_MAP, WEIGHTS_DIR,
                         YOLOX_INPUT, YOLOX_PAD_VALUE, YOLOX_STRIDES, write_meta)
from export.onnx_utils import export_and_check, save_ir

WEIGHTS = WEIGHTS_DIR / "yolox_tiny.pth"
WEIGHTS_URL = "https://github.com/Megvii-BaseDetection/YOLOX/releases/download/0.1.1rc0/yolox_tiny.pth"
WEIGHTS_SHA256 = "9de513de589ac98bb92d3bca53b5af7b9acfa9b0bacb831f7999d0f7afaee8f0"


def build_model(weights=WEIGHTS) -> nn.Module:
    from yolox.exp.default.yolox_tiny import Exp
    from yolox.models.network_blocks import SiLU
    from yolox.utils import replace_module

    exp = Exp()
    model = exp.get_model()
    ckpt = torch.load(weights, map_location="cpu", weights_only=False)
    model.load_state_dict(ckpt["model"])
    model.eval()
    model = replace_module(model, nn.SiLU, SiLU)  # SiLU tường minh = Sigmoid*Mul, mọi EP đều chạy
    model.head.decode_in_inference = True
    return model


def yolox_meta(version: str, precision: str, name: str = "yolox-tiny-coco", note: str | None = None) -> dict:
    n = sum((YOLOX_INPUT // s) ** 2 for s in YOLOX_STRIDES)
    return {
        "name": name,
        "version": f"{version}-{precision}",
        "task": "detect",
        "precision": precision,
        "license": "Apache-2.0 (YOLOX, Megvii)",
        "source": {"weights_url": WEIGHTS_URL, "weights_sha256": WEIGHTS_SHA256,
                   "code": "github.com/Megvii-BaseDetection/YOLOX@ac58e0a5e68e57454b7b9ac822aced493b553c53"},
        "onnx_opset": ONNX_OPSET,
        "input": {"name": "images", "shape": [1, 3, YOLOX_INPUT, YOLOX_INPUT], "dtype": "float32"},
        "output": {"name": "output", "shape": [1, n, 5 + len(COCO_CLASSES)], "dtype": "float32",
                   "layout": "cx,cy,w,h (pixel trong ảnh đầu vào 416), obj, cls[80]; đã decode và sigmoid"},
        "preprocess": {
            "color": "BGR", "layout": "NCHW", "scale": "0..255 (không chia 255, không mean/std)",
            "resize": "letterbox giữ tỉ lệ, r = min(416/h, 416/w), new = (int(w*r), int(h*r)), cv2 INTER_LINEAR",
            "pad": {"value": YOLOX_PAD_VALUE, "anchor": "top-left (ảnh ở góc trên trái, không căn giữa)"},
        },
        "postprocess": {"score": "obj * max(cls)", "conf_threshold": 0.3, "nms_iou": 0.45,
                        "nms": "theo từng lớp", "box_to_original": "chia cho r"},
        "classes": COCO_CLASSES,
        "pipeline_class_map": PIPELINE_CLASS_MAP,
        "note": note or "Mô hình COCO huấn luyện sẵn, chưa fine-tune (chờ dữ liệu TUY-102).",
    }


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--version", default="0.1.0")
    ap.add_argument("--weights", default=str(WEIGHTS), help="checkpoint YOLOX (mặc định trọng số COCO gốc)")
    ap.add_argument("--name", default="yolox-tiny-coco", help="tên thư mục models/<name>/, vd yolox-tiny-apg")
    ap.add_argument("--note", default=None)
    args = ap.parse_args()

    out_dir = MODELS_DIR / args.name / f"{args.version}-fp32"
    model = build_model(args.weights)
    torch.manual_seed(0)
    dummy = torch.rand(1, 3, YOLOX_INPUT, YOLOX_INPUT) * 255
    diff = export_and_check(model, dummy, out_dir / "model.onnx", "images", "output", atol=1e-2)
    save_ir(out_dir / "model.onnx", compress_to_fp16=True)  # IR FP16 cho iGPU
    meta = yolox_meta(args.version, "fp32", args.name, args.note)
    if args.weights != str(WEIGHTS):
        meta["source"]["finetuned_weights"] = args.weights
    write_meta(out_dir, {**meta,
                         "ir": "model.xml/.bin trọng số FP16 (dùng cho GPU); model.onnx FP32"})
    print(f"OK {out_dir} (ONNX so torch: max|diff|={diff:.2e})")


if __name__ == "__main__":
    main()
