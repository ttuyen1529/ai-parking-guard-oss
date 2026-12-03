"""Đo recall xe máy (nhất là xe nhỏ, ở xa) và kiểm hồi quy trên COCO, cho một model.onnx YOLOX.

    .venv/bin/python -m bench.motorbike_recall --model ../models/yolox-tiny-coco/0.1.0-fp32/model.onnx [--tag coco]

1. HELMET (Myanmar, camera giao thông, CC BY 4.0), tập test theo data_split.csv, 10 khung/clip.
   Xe "ở xa" mô phỏng thêm bằng thu nhỏ khung 0,5× trong letterbox (ảnh chiếm 1/4 diện tích đầu vào 416).
   Nhóm theo chiều cao GT tính bằng pixel ở đầu vào mạng: <16, 16-32, 32-64, >=64.
   Lưu ý: hộp GT của HELMET bao cả xe lẫn người ngồi trên xe; hộp "motorcycle" của COCO thường chỉ có xe,
   nên báo cả IoU >= 0,5, >= 0,3 và "footprint" (điểm chân trong hộp GT, như pipeline dùng). Xe đỗ ven đường trong HELMET thường không có nhãn, nên "precision" là cận dưới.
2. COCO: 300 ảnh val2017 trong data/calib (có xe máy/xe đạp/người), recall/precision theo lớp ở IoU 0,5,
   để chắc fine-tune không làm hỏng người, xe đạp, ô tô.
Ngưỡng như runtime: score = obj*cls >= 0,3, NMS theo lớp 0,45. Ghi bench/results/recall-<tag>.json.
"""

from __future__ import annotations

import argparse
import csv
import json
from collections import defaultdict
from pathlib import Path

import cv2
import numpy as np
import onnxruntime as ort

from apgr.common import CALIB_DIR, DATA_DIR, RESEARCH_DIR, YOLOX_INPUT, YOLOX_PAD_VALUE, Letterbox, nms_postprocess

HELMET = DATA_DIR / "datasets" / "helmet"
COCO_VAL = DATA_DIR / "coco" / "instances_val2017.json"
BUCKETS = [(0, 16), (16, 32), (32, 64), (64, 10_000)]
COCO_KEEP = {1: 0, 2: 1, 3: 2, 4: 3}  # category id COCO -> chỉ số lớp YOLOX (person, bicycle, car, motorcycle)


def letterbox_scaled(img, scale=1.0, size=YOLOX_INPUT):
    """Letterbox trên-trái như apgr.common.letterbox, nhưng r nhân thêm scale (<1 = thu nhỏ, mô phỏng xe ở xa)."""
    h, w = img.shape[:2]
    r = min(size / h, size / w) * scale
    nw, nh = int(w * r), int(h * r)
    out = np.full((size, size, 3), YOLOX_PAD_VALUE, np.uint8)
    out[:nh, :nw] = cv2.resize(img, (nw, nh), interpolation=cv2.INTER_LINEAR)
    return out, Letterbox(r, nw, nh)


def iou_xyxy(a, b):
    ix = max(0.0, min(a[2], b[2]) - max(a[0], b[0]))
    iy = max(0.0, min(a[3], b[3]) - max(a[1], b[1]))
    inter = ix * iy
    u = (a[2] - a[0]) * (a[3] - a[1]) + (b[2] - b[0]) * (b[3] - b[1]) - inter
    return inter / u if u > 0 else 0.0


def match(gts, dets, thr):
    """Ghép tham lam theo điểm giảm dần. Trả (mảng bool GT được bắt, số det khớp)."""
    hit = [False] * len(gts)
    used = 0
    for d in sorted(dets, key=lambda d: -d[4]):
        best, bi = thr, -1
        for i, g in enumerate(gts):
            if not hit[i]:
                v = iou_xyxy(d, g)
                if v >= best:
                    best, bi = v, i
        if bi >= 0:
            hit[bi] = True
            used += 1
    return hit, used


def match_foot(gts, dets):
    """Thước đo theo cách pipeline dùng hộp: điểm chân (giữa cạnh đáy) của detection nằm trong hộp GT, đáy lệch
    không quá 15% chiều cao GT. Không phụ thuộc việc hộp có bao người ngồi trên xe hay không."""
    hit = [False] * len(gts)
    for d in sorted(dets, key=lambda d: -d[4]):
        fx = (d[0] + d[2]) / 2
        for i, g in enumerate(gts):
            if not hit[i] and g[0] <= fx <= g[2] and abs(d[3] - g[3]) <= 0.15 * (g[3] - g[1]):
                hit[i] = True
                break
    return hit


def helmet_items(split="test"):
    sets = {r["video_id"]: r["Set"] for r in csv.DictReader(open(HELMET / "data_split.csv"))}
    for clip_dir in sorted((HELMET / "frames").iterdir()):
        if sets.get(clip_dir.name) != split:
            continue
        ann = defaultdict(list)
        for r in csv.DictReader(open(HELMET / "ann" / "annotation" / f"{clip_dir.name}.csv")):
            x, y, w, h = (int(r[k]) for k in "xywh")
            ann[int(r["frame_id"])].append((x, y, x + w, y + h))
        for f in sorted(clip_dir.glob("*.jpg"), key=lambda p: int(p.stem)):
            yield clip_dir.name, f, ann.get(int(f.stem), [])


def run(sess, img, scale=1.0):
    lb_img, lb = letterbox_scaled(img, scale)
    x = np.ascontiguousarray(lb_img.transpose(2, 0, 1)[None].astype(np.float32))
    raw = sess.run(None, {"images": x})[0]
    return nms_postprocess(raw, lb, conf_thr=0.3, nms_thr=0.45, class_ids=[0, 1, 2, 3]), lb


def eval_helmet(sess, scales=(1.0, 0.5)):
    out = {}
    for s in scales:
        n_gt = defaultdict(int)
        hit5 = defaultdict(int)
        hit3 = defaultdict(int)
        hitf = defaultdict(int)
        dets_total = dets_matched = images = 0
        for _clip, f, gts in helmet_items():
            img = cv2.imread(str(f))
            dets, lb = run(sess, img, s)
            moto = [(d["x1"], d["y1"], d["x2"], d["y2"], d["score"]) for d in dets if d["class_id"] == 3]
            h5, _ = match(gts, moto, 0.5)
            h3, used = match(gts, moto, 0.3)
            hf = match_foot(gts, moto)
            dets_total += len(moto)
            dets_matched += used
            images += 1
            for g, a, b, c in zip(gts, h5, h3, hf):
                hp = (g[3] - g[1]) * lb.ratio
                k = next(f"{lo}-{hi}" if hi < 10_000 else f">={lo}" for lo, hi in BUCKETS if lo <= hp < hi)
                for key in (k, "all"):
                    n_gt[key] += 1
                    hit5[key] += a
                    hit3[key] += b
                    hitf[key] += c
        out[f"scale_{s}"] = {
            "images": images,
            "recall_iou50": {k: round(hit5[k] / n_gt[k], 3) for k in n_gt},
            "recall_iou30": {k: round(hit3[k] / n_gt[k], 3) for k in n_gt},
            "recall_footprint": {k: round(hitf[k] / n_gt[k], 3) for k in n_gt},
            "gt_count": dict(n_gt),
            "precision_iou30_lower_bound": round(dets_matched / max(dets_total, 1), 3),
            "moto_dets": dets_total,
        }
    return out


def eval_coco(sess):
    d = json.loads(COCO_VAL.read_text())
    by_img = defaultdict(list)
    for a in d["annotations"]:
        if a["category_id"] in COCO_KEEP and not a.get("iscrowd"):
            x, y, w, h = a["bbox"]
            by_img[a["image_id"]].append((COCO_KEEP[a["category_id"]], (x, y, x + w, y + h), w * h))
    names = {0: "person", 1: "bicycle", 2: "car", 3: "motorcycle"}
    n_gt, hit, n_det, n_ok = (defaultdict(int) for _ in range(4))
    for f in sorted(CALIB_DIR.glob("*.jpg")):
        img = cv2.imread(str(f))
        dets, _ = run(sess, img)
        gts = by_img.get(int(f.stem), [])
        for c in names:
            # bỏ GT quá nhỏ (< 16x16 px trong ảnh gốc) như "small" của COCO thường rất khó, giữ so sánh ổn định
            g = [b for cc, b, area in gts if cc == c and area >= 256]
            dd = [(x["x1"], x["y1"], x["x2"], x["y2"], x["score"]) for x in dets if x["class_id"] == c]
            h, used = match(g, dd, 0.5)
            n_gt[c] += len(g)
            hit[c] += sum(h)
            n_det[c] += len(dd)
            n_ok[c] += used
    return {names[c]: {"recall": round(hit[c] / max(n_gt[c], 1), 3), "precision": round(n_ok[c] / max(n_det[c], 1), 3),
                       "gt": n_gt[c]} for c in names}


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--model", required=True)
    ap.add_argument("--tag", required=True)
    args = ap.parse_args()
    sess = ort.InferenceSession(args.model, providers=["CPUExecutionProvider"])
    res = {"model": args.model, "helmet_test": eval_helmet(sess), "coco_calib300": eval_coco(sess)}
    out = RESEARCH_DIR / "bench" / "results" / f"recall-{args.tag}.json"
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(res, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(json.dumps(res, indent=2, ensure_ascii=False))


if __name__ == "__main__":
    main()
