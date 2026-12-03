"""Xuất OSNet x0.25 (torchreid, MIT; trọng số MSMT17 combineall) -> models/osnet-x0_25-msmt17/<ver>-fp32/.

    uv run python -m export.osnet [--version 0.1.0]

Đầu ra ONNX: `images` [1,3,256,128] RGB chuẩn hóa ImageNet -> `embedding` [1,512] đã chuẩn hóa L2,
nên độ giống = tích vô hướng (cosine).
"""

from __future__ import annotations

import argparse
import sys

import torch
from torch import nn
from torch.nn import functional as F

from apgr.common import (IMAGENET_MEAN, IMAGENET_STD, MODELS_DIR, ONNX_OPSET, OSNET_H, OSNET_W,
                         RESEARCH_DIR, WEIGHTS_DIR, write_meta)
from export.onnx_utils import export_and_check, save_ir

WEIGHTS = WEIGHTS_DIR / "osnet_x0_25_msmt17.pth"
WEIGHTS_GDRIVE_ID = "1Kkx2zW89jq_NETu4u42CFZTMVD5Hwm6e"
WEIGHTS_SHA256 = "cf55163d78fc44c62c82f85ab62d39f10438679b5abe8c698ae08cfa84aa6e18"


class Embedder(nn.Module):
    def __init__(self, net: nn.Module):
        super().__init__()
        self.net = net

    def forward(self, x):
        return F.normalize(self.net(x), p=2, dim=1)


def build_model() -> nn.Module:
    sys.path.insert(0, str(RESEARCH_DIR / "third_party" / "torchreid"))
    from osnet import osnet_x0_25  # bản sao MIT, xem third_party/torchreid

    sd = torch.load(WEIGHTS, map_location="cpu", weights_only=True)
    sd = sd.get("state_dict", sd)
    sd = {k.removeprefix("module."): v for k, v in sd.items()}
    num_classes = sd["classifier.weight"].shape[0]
    net = osnet_x0_25(num_classes=num_classes, pretrained=False, loss="softmax")
    net.load_state_dict(sd)
    net.eval()  # eval: forward trả vector đặc trưng 512 chiều, bỏ classifier
    return Embedder(net).eval()


def osnet_meta(version: str, precision: str) -> dict:
    return {
        "name": "osnet-x0_25-msmt17",
        "version": f"{version}-{precision}",
        "task": "reid-embedding",
        "precision": precision,
        "license": "MIT (code torchreid). Trọng số huấn luyện trên MSMT17: điều khoản bộ dữ liệu là dùng cho nghiên cứu",
        "source": {"weights_gdrive_id": WEIGHTS_GDRIVE_ID, "weights_sha256": WEIGHTS_SHA256,
                   "code": "github.com/KaiyangZhou/deep-person-reid@f8cd150fdf77e8d9e1ed143b7f308c2c609ded50 torchreid/models/osnet.py"},
        "onnx_opset": ONNX_OPSET,
        "input": {"name": "images", "shape": [1, 3, OSNET_H, OSNET_W], "dtype": "float32"},
        "output": {"name": "embedding", "shape": [1, 512], "dtype": "float32", "l2_normalized": True},
        "preprocess": {
            "color": "RGB", "layout": "NCHW",
            "resize": f"crop bbox người -> {OSNET_W}x{OSNET_H} (rộng x cao), resize thẳng không giữ tỉ lệ, cv2 INTER_LINEAR",
            "scale": "/255 rồi (x-mean)/std", "mean": list(IMAGENET_MEAN), "std": list(IMAGENET_STD),
        },
        "similarity": "dot product (= cosine vì đã chuẩn hóa L2)",
    }


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--version", default="0.1.0")
    args = ap.parse_args()

    out_dir = MODELS_DIR / "osnet-x0_25-msmt17" / f"{args.version}-fp32"
    model = build_model()
    torch.manual_seed(0)
    dummy = torch.randn(1, 3, OSNET_H, OSNET_W)
    diff = export_and_check(model, dummy, out_dir / "model.onnx", "images", "embedding", atol=1e-4)
    save_ir(out_dir / "model.onnx", compress_to_fp16=True)
    write_meta(out_dir, {**osnet_meta(args.version, "fp32"),
                         "ir": "model.xml/.bin trọng số FP16 (dùng cho GPU); model.onnx FP32"})
    print(f"OK {out_dir} (ONNX so torch: max|diff|={diff:.2e})")


if __name__ == "__main__":
    main()
