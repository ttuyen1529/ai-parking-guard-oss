"""Recall xe máy theo điểm chân trên 3 tập, 3 điều kiện ảnh: thước đo vòng 2 của TUY-116 (xe VN, che khuất, ở xa, đêm IR).

    .venv/bin/python -m bench.vn_recall --model ../models/yolox-tiny-apg/0.2.0-int8/model.onnx --tag apg020-int8

Tập (hộp xe máy GT đều bao cả người ngồi trên, nên dùng điểm chân như bench.motorbike_recall):
- helmet: HELMET test (Myanmar, 182 clip), lấy 1/2 khung (910) cho nhanh.
- vntraffic: Hà Nội, 101 khung (datasets.vntraffic), chỉ track xe hai bánh. Chỉ dùng để đo.
- bmd45: 400 ảnh val BMD-45 (Bengaluru CCTV, datasets.bmd45_subset), lớp Two-wheeler.
Điều kiện: day (ảnh gốc), far (thu nhỏ 0,5× trong letterbox), ir (apgr.augment.ir_night, seed theo ảnh).
Nhóm: kích thước (chiều cao ở đầu vào 416), "occluded" = GT bị GT khác phủ >= 30% diện tích.
Precision trên bmd45 (mọi xe đều có nhãn): det xe máy có điểm chân trong một hộp xe bất kỳ / tổng det xe máy.
Ghi bench/results/vn-<tag>.json.
"""

from __future__ import annotations

import argparse
import csv
import json
import random
from collections import defaultdict

import cv2
import onnxruntime as ort

from apgr.augment import ir_night
from apgr.common import DATA_DIR, RESEARCH_DIR
from bench.motorbike_recall import BUCKETS, HELMET, match_foot, run

VN = DATA_DIR / "datasets" / "vntraffic"
BMD = DATA_DIR / "datasets" / "bmd45"


def helmet():
    sets = {r["video_id"]: r["Set"] for r in csv.DictReader(open(HELMET / "data_split.csv"))}
    for clip in sorted((HELMET / "frames").iterdir()):
        if sets.get(clip.name) != "test":
            continue
        ann = defaultdict(list)
        for r in csv.DictReader(open(HELMET / "ann" / "annotation" / f"{clip.name}.csv")):
            x, y, w, h = (int(r[k]) for k in "xywh")
            ann[int(r["frame_id"])].append((x, y, x + w, y + h))
        for f in sorted(clip.glob("*.jpg"), key=lambda p: int(p.stem))[::2]:
            yield f"helmet/{clip.name}/{f.stem}", cv2.imread(str(f)), ann.get(int(f.stem), []), None


def vntraffic():
    d = json.loads((VN / "eval.json").read_text())
    for it in d["items"]:
        gts = [tuple(b["xyxy"]) for b in it["boxes"] if b["cls"] == "two_wheeler"]
        others = [tuple(b["xyxy"]) for b in it["boxes"] if b["cls"] != "two_wheeler"]
        yield f"vn/{it['file']}", cv2.imread(str(VN / it["file"])), gts, others


def bmd45():
    from datasets.bmd45_subset import cached, choose

    d = json.loads((BMD / "Val_ann.json").read_text())
    anns = defaultdict(list)
    for a in d["annotations"]:
        anns[a["image_id"]].append(a)
    for img in choose("val", 400):
        p = cached("val", img["file_name"])
        if not p.exists():
            continue
        s = 960 / img["width"]
        boxes = [(a["category_id"], [v * s for v in (a["bbox"][0], a["bbox"][1], a["bbox"][0] + a["bbox"][2],
                                                       a["bbox"][1] + a["bbox"][3])]) for a in anns[img["id"]]]
        yield (f"bmd/{img['file_name']}", cv2.imread(str(p)), [tuple(b) for c, b in boxes if c == 7],
               [tuple(b) for c, b in boxes if c != 7])


SETS = {"helmet": helmet, "vntraffic": vntraffic, "bmd45": bmd45}


def occluded(g, others):
    a = (g[2] - g[0]) * (g[3] - g[1])
    for o in others:
        if o is g:
            continue
        ix = max(0.0, min(g[2], o[2]) - max(g[0], o[0]))
        iy = max(0.0, min(g[3], o[3]) - max(g[1], o[1]))
        if ix * iy >= 0.3 * a:
            return True
    return False


def evaluate(sess, name, conds=("day", "far", "ir")):
    res = {}
    data = list(SETS[name]())
    for cond in conds:
        n, hit = defaultdict(int), defaultdict(int)
        n_det = n_det_ok = 0
        for key, img, gts, others in data:
            x = ir_night(img, random.Random(key)) if cond == "ir" else img
            dets, lb = run(sess, x, 0.5 if cond == "far" else 1.0)
            moto = [(d["x1"], d["y1"], d["x2"], d["y2"], d["score"]) for d in dets if d["class_id"] == 3]
            hits = match_foot(list(gts), moto)
            allb = list(gts) + list(others or [])
            for g, h in zip(gts, hits):
                hp = (g[3] - g[1]) * lb.ratio
                keys = ["all", next(f"{lo}-{hi}" if hi < 10_000 else f">={lo}" for lo, hi in BUCKETS if lo <= hp < hi)]
                if occluded(g, allb):
                    keys.append("occluded")
                for k in keys:
                    n[k] += 1
                    hit[k] += h
            if name == "bmd45":
                n_det += len(moto)
                n_det_ok += sum(any(b[0] <= (m[0] + m[2]) / 2 <= b[2] and b[1] <= m[3] <= b[3] + 0.15 * (b[3] - b[1])
                                    for b in allb) for m in moto)
        res[cond] = {"recall": {k: round(hit[k] / n[k], 3) for k in sorted(n)}, "gt": dict(n)}
        if name == "bmd45":
            res[cond]["precision_any_vehicle"] = round(n_det_ok / max(n_det, 1), 3)
        print(name, cond, res[cond]["recall"].get("all"), res[cond]["recall"].get("occluded"), flush=True)
    return res


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--model", required=True)
    ap.add_argument("--tag", required=True)
    ap.add_argument("--sets", default="helmet,vntraffic,bmd45")
    args = ap.parse_args()
    sess = ort.InferenceSession(args.model, providers=["CPUExecutionProvider"])
    res = {"model": args.model, **{s: evaluate(sess, s) for s in args.sets.split(",")}}
    out = RESEARCH_DIR / "bench" / "results" / f"vn-{args.tag}.json"
    out.write_text(json.dumps(res, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"OK {out}")


if __name__ == "__main__":
    main()
