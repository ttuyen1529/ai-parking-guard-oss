"""Sinh đầu ra tham chiếu để kiểm runtime C# (TUY-116).

    uv run python -m reference.make_reference [--version 0.1.0]

Với mỗi ảnh trong research/reference/images, ghi vào research/reference/out/:
  <id>.letterbox.png            ảnh 416x416 sau letterbox (= tensor đầu vào YOLOX, ép float)
  <id>.yolox.<prec>.npz         rows (int32) + values (float32 [k,85]): một tập hàng của đầu ra thô
  <id>.dets.json                detection sau NMS cho fp32/int8, từ ORT CPU EP và ORT OpenVINO EP
  <id>.crop<k>.png              crop người đã resize 128x256 RGB (= đầu vào OSNet trước chuẩn hóa)
  <id>.osnet.npz                emb_fp32, emb_int8 [k,512] (ORT CPU EP)
và manifest.json: SHA-256 mô hình, phiên bản công cụ, dung sai đo được giữa các EP.

Chuẩn là ORT CPU EP. Dung sai ghi trong manifest là độ lệch thật giữa CPU EP và OpenVINO EP
trên máy sinh; C# nên dùng dung sai gợi ý (`suggested_tolerance`) rộng hơn một chút.
"""

from __future__ import annotations

import argparse
import json
import shutil
from pathlib import Path

import cv2
import numpy as np
import onnxruntime as ort

from apgr.common import (MODELS_DIR, REFERENCE_DIR, iou, letterbox, list_images, nms_postprocess,
                         osnet_resize, osnet_tensor, read_meta, tool_versions, yolox_tensor)



def sessions(path):
    so = ort.SessionOptions()
    cpu = ort.InferenceSession(str(path), so, providers=["CPUExecutionProvider"])
    if "OpenVINOExecutionProvider" not in ort.get_available_providers():
        return cpu, cpu  # macOS: không có OpenVINO EP, khóa ort_openvino_cpu chép từ CPU EP
    so2 = ort.SessionOptions()
    so2.graph_optimization_level = ort.GraphOptimizationLevel.ORT_DISABLE_ALL
    ovep = ort.InferenceSession(str(path), so2, providers=["OpenVINOExecutionProvider"],
                                provider_options=[{"device_type": "CPU"}])
    return cpu, ovep


def pick_rows(raw: np.ndarray, top: int = 200, stride: int = 37) -> np.ndarray:
    pred = raw[0]
    score = pred[:, 4] * pred[:, 5:].max(1)
    rows = set(np.argsort(-score)[:top].tolist()) | set(range(0, len(pred), stride))
    return np.array(sorted(rows), dtype=np.int32)


def det_match(a, b):
    """Số cặp cùng lớp IoU>=0.9 và độ lệch điểm lớn nhất giữa chúng."""
    m, dscore = 0, 0.0
    for d in a:
        best = max(((iou(d, e), e) for e in b if e["class_id"] == d["class_id"]),
                   key=lambda t: t[0], default=(0, None))
        if best[0] >= 0.9:
            m += 1
            dscore = max(dscore, abs(d["score"] - best[1]["score"]))
    return m, dscore


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--version", default="0.1.0")
    ap.add_argument("--out", default=None,
                    help="thư mục ghi (mặc định research/reference, có trong git). Dùng khi INT8 do NNCF "
                         "sinh trên máy khác ra SHA-256 khác, vd research/data/reference-mac")
    args = ap.parse_args()
    root = Path(args.out).resolve() if args.out else REFERENCE_DIR
    out = root / "out"

    ydirs = {p: MODELS_DIR / "yolox-tiny-coco" / f"{args.version}-{p}" for p in ("fp32", "int8")}
    odirs = {p: MODELS_DIR / "osnet-x0_25-msmt17" / f"{args.version}-{p}" for p in ("fp32", "int8")}
    ysess = {p: sessions(d / "model.onnx") for p, d in ydirs.items()}
    osess = {p: sessions(d / "model.onnx") for p, d in odirs.items()}

    if out.exists():
        shutil.rmtree(out)
    out.mkdir(parents=True)
    stats = {f"yolox_{p}": {"raw_max_abs_cpu_vs_ovep": 0.0, "dets_cpu": 0, "dets_matched_ovep": 0,
                            "score_max_abs_cpu_vs_ovep": 0.0} for p in ydirs}
    stats.update({f"osnet_{p}": {"cosine_min_cpu_vs_ovep": 1.0} for p in odirs})
    stats["osnet_cosine_min_fp32_vs_int8"] = 1.0
    images = []

    for path in list_images(REFERENCE_DIR / "images"):
        stem = path.stem
        img = cv2.imread(str(path))
        lb_img, lb = letterbox(img)
        cv2.imwrite(str(out / f"{stem}.letterbox.png"), lb_img)
        x = yolox_tensor(lb_img)
        entry = {"image": f"images/{path.name}" if root == REFERENCE_DIR else str(path), "width": img.shape[1], "height": img.shape[0],
                 "letterbox": {"ratio": lb.ratio, "new_w": lb.new_w, "new_h": lb.new_h}, "dets": {}}
        dets_json = {}
        for p, (cpu, ovep) in ysess.items():
            raw = cpu.run(None, {"images": x})[0]
            raw_ov = ovep.run(None, {"images": x})[0]
            rows = pick_rows(raw)
            np.savez_compressed(out / f"{stem}.yolox.{p}.npz", rows=rows, values=raw[0, rows])
            d_cpu, d_ov = nms_postprocess(raw, lb), nms_postprocess(raw_ov, lb)
            dets_json[p] = {"ort_cpu": d_cpu, "ort_openvino_cpu": d_ov}
            s = stats[f"yolox_{p}"]
            s["raw_max_abs_cpu_vs_ovep"] = max(s["raw_max_abs_cpu_vs_ovep"], float(np.abs(raw - raw_ov).max()))
            m, ds = det_match(d_cpu, d_ov)
            s["dets_cpu"] += len(d_cpu)
            s["dets_matched_ovep"] += m
            s["score_max_abs_cpu_vs_ovep"] = max(s["score_max_abs_cpu_vs_ovep"], ds)
            entry["dets"][p] = len(d_cpu)
        (out / f"{stem}.dets.json").write_text(json.dumps(dets_json, indent=1), encoding="utf-8")

        # Crop người cho OSNet: lấy từ detection FP32, tối đa 3, cao >= 64 px.
        crops, boxes = [], []
        for d in [d for d in dets_json["fp32"]["ort_cpu"] if d["class_id"] == 0]:
            x1, y1 = max(int(round(d["x1"])), 0), max(int(round(d["y1"])), 0)
            x2, y2 = min(int(round(d["x2"])), img.shape[1]), min(int(round(d["y2"])), img.shape[0])
            if y2 - y1 >= 64 and x2 - x1 >= 16:
                crops.append(osnet_resize(img[y1:y2, x1:x2]))
                boxes.append([x1, y1, x2, y2])
            if len(crops) == 3:
                break
        embs = {}
        for k, c in enumerate(crops):
            cv2.imwrite(str(out / f"{stem}.crop{k}.png"), cv2.cvtColor(c, cv2.COLOR_RGB2BGR))
        for p, (cpu, ovep) in osess.items():
            e = [cpu.run(None, {"images": osnet_tensor(c)})[0][0] for c in crops]
            e_ov = [ovep.run(None, {"images": osnet_tensor(c)})[0][0] for c in crops]
            embs[p] = np.array(e, np.float32).reshape(-1, 512)
            if crops:
                cos = (embs[p] * np.array(e_ov)).sum(1).min()
                s = stats[f"osnet_{p}"]
                s["cosine_min_cpu_vs_ovep"] = min(s["cosine_min_cpu_vs_ovep"], float(cos))
        if crops:
            stats["osnet_cosine_min_fp32_vs_int8"] = min(stats["osnet_cosine_min_fp32_vs_int8"],
                                                         float((embs["fp32"] * embs["int8"]).sum(1).min()))
        np.savez_compressed(out / f"{stem}.osnet.npz", emb_fp32=embs["fp32"], emb_int8=embs["int8"])
        entry["crops"] = [{"file": f"out/{stem}.crop{k}.png", "box_xyxy": b} for k, b in enumerate(boxes)]
        images.append(entry)

    for v in stats.values():
        if isinstance(v, dict):
            for k in v:
                if isinstance(v[k], float):
                    v[k] = round(v[k], 6)
    stats["osnet_cosine_min_fp32_vs_int8"] = round(stats["osnet_cosine_min_fp32_vs_int8"], 6)

    manifest = {
        "models": {f"{n}-{p}": {"dir": f"models/{d.parent.name}/{d.name}",
                                "model_onnx_sha256": read_meta(d)["files"]["model.onnx"]["sha256"]}
                   for n, dd in (("yolox", ydirs), ("osnet", odirs)) for p, d in dd.items()},
        "postprocess": {"conf_threshold": 0.3, "nms_iou": 0.45, "nms": "theo lớp, cv2.dnn.NMSBoxes"},
        "baseline": "ONNX Runtime CPU EP, graph optimization mặc định",
        "measured": stats,
        "suggested_tolerance": {
            "letterbox_png": "khớp từng pixel nếu cùng OpenCV INTER_LINEAR; cho phép lệch ±1 mức xám",
            # OpenVINO CPU (cả x86 lẫn ARM) lệch ORT CPU EP nhiều hơn mức này ở cột bbox của hàng điểm thấp: chỉ để tham khảo.
            "yolox_fp32_raw_abs": 0.05, "yolox_int8_raw_abs": 0.5,
            # Dung sai C# dùng cho đầu ra thô: điểm obj/lớp mọi hàng, bbox (px) của hàng score > 0,1.
            # Đo 23/11/2026: x86 (Core Ultra 5) và ARM (Apple M) cùng lệch FP32 ≤ 0,008 / 0,71 px, INT8 ≤ 0,13 / 6,6 px.
            "yolox_fp32_raw_prob": 0.02, "yolox_fp32_raw_box_px": 1.0,
            "yolox_int8_raw_prob": 0.15, "yolox_int8_raw_box_px": 7.0,
            "dets": "cùng lớp, IoU >= 0.9, |score| <= 0.02 (fp32) / 0.05 (int8)",
            "osnet_cosine_same_precision": 0.999, "osnet_cosine_fp32_vs_int8": 0.9,
        },
        "images": images,
        "tools": tool_versions(),
    }
    (root / "manifest.json").write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n",
                                                 encoding="utf-8")
    print(json.dumps(stats, indent=2))


if __name__ == "__main__":
    main()
