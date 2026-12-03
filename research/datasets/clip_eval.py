"""Chạy detector lên các clip trong research/data/clips/ để xem phát hiện có ổn trên cảnh thật.

    .venv/bin/python -m datasets.clip_eval [--fps 2] [--model int8] [--save-frames 3]

Lấy mẫu `--fps` khung/giây, chạy YOLOX-Tiny (OpenVINO IR, CPU), chỉ giữ 4 lớp của pipeline.
Ghi research/data/clips/eval/<bộ>/<clip>.json (số detection mỗi khung) và vài khung có vẽ bbox
để mắt người duyệt. Tổng hợp in ra và ghi vào research/data/clips/eval/summary.json.

Chưa chấm luật R ở đây: R1/R6/R8 cần tracker, ô đỗ và hình học (Apg.Vision, MVP-1). Danh mục
datasets/theft_clips/catalog.csv đã gán luật cho từng clip để chạy lại bằng tools/Replay sau này.
"""

from __future__ import annotations

import argparse
import json
from pathlib import Path

import cv2
import numpy as np
import openvino as ov

from apgr.common import DATA_DIR, MODELS_DIR, PIPELINE_CLASS_MAP, letterbox, nms_postprocess, yolox_tensor

CLIPS = DATA_DIR / "clips"
EVAL = CLIPS / "eval"
KEEP = list(PIPELINE_CLASS_MAP.values())
COLORS = {0: (0, 200, 0), 1: (255, 160, 0), 2: (0, 160, 255), 3: (0, 0, 255)}


def videos() -> list[Path]:
    return sorted(p for p in CLIPS.rglob("*") if p.suffix.lower() in {".mp4", ".avi", ".mkv", ".mov"}
                  and EVAL not in p.parents)


def image_dirs() -> list[Path]:
    """Thư mục chứa chuỗi ảnh (vd RoadCrime-CCTV chỉ có khung PNG) coi như một clip."""
    exts = {".png", ".jpg", ".jpeg", ".heif", ".heic"}
    return sorted({p.parent for p in CLIPS.rglob("*") if p.suffix.lower() in exts and EVAL not in p.parents})


def imread_any(path: Path):
    """cv2.imread, thử thêm HEIF (RoadCrime-CCTV có file HEIF đặt đuôi .PNG)."""
    img = cv2.imread(str(path))
    if img is not None:
        return img
    try:
        import pillow_heif
        heif = pillow_heif.open_heif(str(path))
        return cv2.cvtColor(np.asarray(heif), cv2.COLOR_RGB2BGR)
    except Exception:  # noqa: BLE001
        return None


def frames_of(path: Path, sample_fps: float):
    """Sinh (chỉ số khung, thời điểm giây, ảnh BGR) cho video hoặc thư mục ảnh."""
    if path.is_dir():
        files = sorted((f for f in path.iterdir() if f.suffix.lower() in {".png", ".jpg", ".jpeg", ".heif", ".heic"}),
                       key=lambda f: (len(f.stem), f.stem))
        for k, f in enumerate(files):
            img = imread_any(f)
            if img is not None:
                yield k, float(k), img
        return
    cap = cv2.VideoCapture(str(path))
    fps = cap.get(cv2.CAP_PROP_FPS) or 25.0
    step = max(int(round(fps / sample_fps)), 1)
    i = 0
    while cap.grab():
        if i % step == 0:
            ok, img = cap.retrieve()
            if not ok:
                break
            yield i, i / fps, img
        i += 1
    cap.release()


def draw(img, dets):
    for d in dets:
        c = COLORS.get(d["class_id"], (255, 255, 255))
        p1, p2 = (int(d["x1"]), int(d["y1"])), (int(d["x2"]), int(d["y2"]))
        cv2.rectangle(img, p1, p2, c, 2)
        cv2.putText(img, f"{d['class']} {d['score']:.2f}", (p1[0], max(p1[1] - 4, 10)),
                    cv2.FONT_HERSHEY_SIMPLEX, 0.5, c, 1)
    return img


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--fps", type=float, default=2.0)
    ap.add_argument("--model", choices=["fp32", "int8"], default="int8")
    ap.add_argument("--version", default="0.1.0")
    ap.add_argument("--name", default="yolox-tiny-coco")
    ap.add_argument("--save-frames", type=int, default=3)
    ap.add_argument("--limit", type=int, default=0, help="chỉ chạy N clip đầu (0 = tất cả)")
    args = ap.parse_args()

    xml = MODELS_DIR / args.name / f"{args.version}-{args.model}" / "model.xml"
    compiled = ov.Core().compile_model(xml, "CPU", {"PERFORMANCE_HINT": "LATENCY"})
    req = compiled.create_infer_request()

    summary = []
    vids = (videos() + image_dirs())[: args.limit or None]
    for n, path in enumerate(vids, 1):
        rel = path.relative_to(CLIPS)
        frames, best, t_last = [], [], 0.0
        for i, t, img in frames_of(path, args.fps):
            lb_img, lb = letterbox(img)
            raw = req.infer({0: yolox_tensor(lb_img)})[0]
            dets = nms_postprocess(np.asarray(raw), lb, class_ids=KEEP)
            cnt = {k: sum(d["class_id"] == v for d in dets) for k, v in PIPELINE_CLASS_MAP.items()}
            frames.append({"t": round(t, 2), **cnt})
            best.append((cnt["motorbike"] + cnt["person"], i, img, dets))
            best = sorted(best, key=lambda b: -b[0])[: args.save_frames]
            t_last = t
        out_dir = EVAL / (rel.parent if path.is_file() else rel.parent)
        out_dir.mkdir(parents=True, exist_ok=True)
        for k, (_, fi, img, dets) in enumerate(sorted(best, key=lambda b: b[1])):
            cv2.imwrite(str(out_dir / f"{path.name}.f{fi}.jpg"), draw(img.copy(), dets))
        res = {"clip": str(rel), "kind": "images" if path.is_dir() else "video", "duration_s": round(t_last, 1), "sampled": len(frames),
               "frames_with_motorbike": sum(f["motorbike"] > 0 for f in frames),
               "frames_with_person": sum(f["person"] > 0 for f in frames),
               "max_motorbike": max((f["motorbike"] for f in frames), default=0),
               "max_person": max((f["person"] for f in frames), default=0)}
        (out_dir / f"{path.name}.json").write_text(json.dumps({**res, "frames": frames}, indent=1))
        summary.append(res)
        print(f"[{n}/{len(vids)}] {rel}: {res['sampled']} khung, xe máy {res['frames_with_motorbike']}, "
              f"người {res['frames_with_person']}")
    EVAL.mkdir(parents=True, exist_ok=True)
    (EVAL / "summary.json").write_text(json.dumps(summary, indent=1, ensure_ascii=False))


if __name__ == "__main__":
    main()
