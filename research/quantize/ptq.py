"""Lượng tử INT8 tĩnh (QDQ) bằng NNCF trên ONNX, rồi đo độ khớp FP32 và INT8.

    uv run python -m quantize.ptq [--model yolox|osnet|all] [--subset 300]

Bộ hiệu chuẩn: ảnh trong research/data/calib (tạm là COCO, sau thay bằng 300 ảnh từ quán).
OSNet hiệu chuẩn bằng crop người do YOLOX FP32 phát hiện trên chính các ảnh đó.
Kiểm trên research/reference/images (không nằm trong bộ hiệu chuẩn).
"""

from __future__ import annotations

import argparse
import json
import shutil

import cv2
import nncf
import numpy as np
import onnx
import onnxruntime as ort

from apgr.common import (CALIB_DIR, MODELS_DIR, REFERENCE_DIR, iou, letterbox, list_images,
                         nms_postprocess, osnet_resize, osnet_tensor, read_meta, write_meta,
                         yolox_tensor)
from export.onnx_utils import save_ir

YOLOX = MODELS_DIR / "yolox-tiny-coco"  # đổi bằng --yolox-name
OSNET = MODELS_DIR / "osnet-x0_25-msmt17"


def cpu_session(path):
    so = ort.SessionOptions()
    so.graph_optimization_level = ort.GraphOptimizationLevel.ORT_ENABLE_ALL
    return ort.InferenceSession(str(path), so, providers=["CPUExecutionProvider"])


def person_crops(images, det_sess, max_per_image=4, min_h=64):
    crops = []
    for p in images:
        img = cv2.imread(str(p))
        lb_img, lb = letterbox(img)
        raw = det_sess.run(None, {"images": yolox_tensor(lb_img)})[0]
        for d in nms_postprocess(raw, lb, conf_thr=0.4, class_ids=[0])[:max_per_image]:
            x1, y1, x2, y2 = (int(round(v)) for v in (d["x1"], d["y1"], d["x2"], d["y2"]))
            x1, y1 = max(x1, 0), max(y1, 0)
            x2, y2 = min(x2, img.shape[1]), min(y2, img.shape[0])
            if y2 - y1 >= min_h and x2 - x1 >= 16:
                crops.append(img[y1:y2, x1:x2])
    return crops


def quantize(fp32_dir, int8_dir, inputs, subset, ignored=None):
    model = onnx.load(str(fp32_dir / "model.onnx"))
    name = model.graph.input[0].name
    q = nncf.quantize(model, nncf.Dataset(inputs, lambda x: {name: x}), subset_size=min(subset, len(inputs)),
                      preset=nncf.QuantizationPreset.MIXED, ignored_scope=ignored)
    if int8_dir.exists():
        shutil.rmtree(int8_dir)
    int8_dir.mkdir(parents=True)
    onnx.save(q, str(int8_dir / "model.onnx"))
    save_ir(int8_dir / "model.onnx", compress_to_fp16=False)


def yolox_ignored(model_path):
    """Bỏ lượng tử phần decode cuối đồ thị (Exp, cộng lưới, nhân stride): toạ độ pixel cần dải
    rộng, INT8 làm lệch bbox mấy pixel. Phần này rẻ, để FP32 không tốn gì đáng kể."""
    m = onnx.load(str(model_path))
    tail = [n.name for n in m.graph.node if n.op_type in {"Exp"}]
    return nncf.IgnoredScope(names=tail, types=["Exp", "Concat"], validate=False)


def compare_dets(a, b, thr=0.5):
    matched = 0
    used = set()
    for d in a:
        best, bj = 0.0, -1
        for j, e in enumerate(b):
            if j in used or e["class_id"] != d["class_id"]:
                continue
            v = iou(d, e)
            if v > best:
                best, bj = v, j
        if best >= thr:
            matched += 1
            used.add(bj)
    return matched


def run_yolox(version, subset):
    fp32_dir, int8_dir = YOLOX / f"{version}-fp32", YOLOX / f"{version}-int8"
    calib = list_images(CALIB_DIR)[:subset]
    inputs = [yolox_tensor(letterbox(cv2.imread(str(p)))[0]) for p in calib]
    quantize(fp32_dir, int8_dir, inputs, subset, yolox_ignored(fp32_dir / "model.onnx"))

    s32, s8 = cpu_session(fp32_dir / "model.onnx"), cpu_session(int8_dir / "model.onnx")
    n32 = n8 = matched = 0
    for p in list_images(REFERENCE_DIR / "images"):
        lb_img, lb = letterbox(cv2.imread(str(p)))
        x = yolox_tensor(lb_img)
        d32 = nms_postprocess(s32.run(None, {"images": x})[0], lb)
        d8 = nms_postprocess(s8.run(None, {"images": x})[0], lb)
        n32, n8, matched = n32 + len(d32), n8 + len(d8), matched + compare_dets(d32, d8)
    report = {"calib_images": len(calib), "eval_images": "research/reference/images",
              "fp32_dets": n32, "int8_dets": n8, "matched_iou50": matched,
              "recall_vs_fp32": round(matched / max(n32, 1), 3),
              "precision_vs_fp32": round(matched / max(n8, 1), 3)}
    meta = read_meta(fp32_dir)
    for k in ("files", "tools", "ir"):
        meta.pop(k, None)
    meta.update(version=f"{version}-int8", precision="int8",
                quantization={"tool": "NNCF PTQ trên ONNX", "format": "QDQ", "preset": "mixed",
                              "ignored": "Exp/Concat ở phần decode", "calibration": "COCO val2017 (tạm)",
                              "agreement_vs_fp32": report},
                ir="model.xml/.bin INT8 (chuyển từ ONNX QDQ)")
    write_meta(int8_dir, meta)
    return report


def run_osnet(version, subset):
    fp32_dir, int8_dir = OSNET / f"{version}-fp32", OSNET / f"{version}-int8"
    # crop người lấy bằng detector COCO gốc (cố định), không phụ thuộc phiên bản OSNet
    det = cpu_session(MODELS_DIR / "yolox-tiny-coco" / "0.1.0-fp32" / "model.onnx")
    crops = person_crops(list_images(CALIB_DIR), det)
    inputs = [osnet_tensor(osnet_resize(c)) for c in crops][:subset]
    quantize(fp32_dir, int8_dir, inputs, subset)

    eval_crops = person_crops(list_images(REFERENCE_DIR / "images"), det, max_per_image=8)
    s32, s8 = cpu_session(fp32_dir / "model.onnx"), cpu_session(int8_dir / "model.onnx")
    e32 = np.concatenate([s32.run(None, {"images": osnet_tensor(osnet_resize(c))})[0] for c in eval_crops])
    e8 = np.concatenate([s8.run(None, {"images": osnet_tensor(osnet_resize(c))})[0] for c in eval_crops])
    cos = (e32 * e8).sum(1)
    # Thứ hạng: hàng xóm gần nhất của mỗi crop có giữ nguyên không
    nn32 = np.argsort(-(e32 @ e32.T), 1)[:, 1]
    nn8 = np.argsort(-(e8 @ e8.T), 1)[:, 1]
    report = {"calib_crops": len(inputs), "eval_crops": len(eval_crops),
              "cosine_fp32_int8_min": round(float(cos.min()), 4),
              "cosine_fp32_int8_mean": round(float(cos.mean()), 4),
              "nearest_neighbour_same": round(float((nn32 == nn8).mean()), 3)}
    meta = read_meta(fp32_dir)
    for k in ("files", "tools", "ir"):
        meta.pop(k, None)
    meta.update(version=f"{version}-int8", precision="int8",
                quantization={"tool": "NNCF PTQ trên ONNX", "format": "QDQ", "preset": "mixed",
                              "calibration": "crop người YOLOX phát hiện trên COCO val2017 (tạm)",
                              "agreement_vs_fp32": report},
                ir="model.xml/.bin INT8 (chuyển từ ONNX QDQ)")
    write_meta(int8_dir, meta)
    return report


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--model", choices=["yolox", "osnet", "all"], default="all")
    ap.add_argument("--version", default="0.1.0")
    ap.add_argument("--subset", type=int, default=300)
    ap.add_argument("--osnet-name", default="osnet-x0_25-msmt17", help="thư mục models/<name>/ của OSNet cần lượng tử")
    ap.add_argument("--yolox-name", default="yolox-tiny-coco", help="thư mục models/<name>/ của YOLOX cần lượng tử")
    args = ap.parse_args()
    out = {}
    global YOLOX, OSNET
    YOLOX = MODELS_DIR / args.yolox_name
    OSNET = MODELS_DIR / args.osnet_name
    if args.model in ("yolox", "all"):
        out["yolox"] = run_yolox(args.version, args.subset)
    if args.model in ("osnet", "all"):
        out["osnet"] = run_osnet(args.version, args.subset)
    print(json.dumps(out, indent=2, ensure_ascii=False))


if __name__ == "__main__":
    main()
