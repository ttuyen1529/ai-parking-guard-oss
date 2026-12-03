"""Tập đánh giá xe máy Việt Nam: VnTraffic (Hà Nội) từ Zenodo 18195750, CHỈ dùng để đo, không huấn luyện.

    .venv/bin/python -m datasets.vntraffic [--every 5]

Nguồn: "Vehicle Tracking Dataset", https://zenodo.org/records/18195750 (nhãn CC BY 4.0). Video 1920×1080, 510 khung,
camera giao thông nút Quang Trung - Lê Trọng Tấn, lấy từ kênh YouTube của Đài PT-TH Hà Nội. Bản quyền hình ảnh
thuộc đài, nên chỉ dùng làm tập đo (không đưa vào huấn luyện, không phát hành ảnh).

Nhãn gốc là track (MOT: frame, id, x, y, w, h) không có lớp; hộp xe máy bao cả người ngồi trên (giống HELMET).
Vùng xa (đám xe chờ đèn) không có nhãn, nên chỉ đo được recall. Gán lớp cho mỗi track bằng bỏ phiếu YOLOX COCO trên
mọi khung: hộp ô tô/buýt/tải trùng IoU >= 0,5 -> ô tô; hộp xe máy/xe đạp nằm trong GT (phủ >= 60%) -> xe hai bánh;
không phiếu thì theo tỉ lệ w/h >= 1,5 -> ô tô;
rồi sửa tay theo ảnh cắt từng track (MANUAL). Ghi data/datasets/vntraffic/eval.json và khung JPEG vào frames/.
"""

from __future__ import annotations

import argparse
import json
from collections import Counter, defaultdict

import cv2
import onnxruntime as ort

from apgr.common import DATA_DIR, MODELS_DIR, letterbox, nms_postprocess, yolox_tensor

ROOT = DATA_DIR / "datasets" / "vntraffic"
# Sửa tay sau khi xem ảnh cắt của cả 85 track (24/11/2026): bỏ phiếu YOLOX sai ở các track này.
MANUAL = {**{t: "two_wheeler" for t in (14, 17, 23, 25, 32, 33, 44, 50, 53, 54, 77)},
          **{t: "car" for t in (30, 34, 36, 42, 48, 56, 60, 61, 68)}}
SRC = ROOT / "VNTraffic"


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--every", type=int, default=5)
    args = ap.parse_args()
    tracks = defaultdict(dict)  # frame -> {id: box}
    for line in open(SRC / "VNTraffic_GroundTruth.txt"):
        f, tid, x, y, w, h = (int(float(v)) for v in line.split(",")[:6])
        tracks[f][tid] = (x, y, x + w, y + h)
    teacher = ort.InferenceSession(str(MODELS_DIR / "yolox-tiny-coco" / "0.1.0-fp32" / "model.onnx"),
                                   providers=["CPUExecutionProvider"])
    cap = cv2.VideoCapture(str(SRC / "VNTraffic_Original-video.mp4"))
    votes = defaultdict(Counter)
    (ROOT / "frames").mkdir(parents=True, exist_ok=True)
    kept = []
    f = 0
    while True:
        ok, img = cap.read()
        if not ok:
            break
        lb_img, lb = letterbox(img)
        dets = nms_postprocess(teacher.run(None, {"images": yolox_tensor(lb_img)})[0], lb, conf_thr=0.25,
                               class_ids=[1, 2, 3, 5, 7])
        for tid, g in tracks.get(f, {}).items():
            for d in dets:
                ix = max(0.0, min(d["x2"], g[2]) - max(d["x1"], g[0]))
                iy = max(0.0, min(d["y2"], g[3]) - max(d["y1"], g[1]))
                inter = ix * iy
                ad = (d["x2"] - d["x1"]) * (d["y2"] - d["y1"])
                ag = (g[2] - g[0]) * (g[3] - g[1])
                if d["class_id"] in (2, 5, 7) and inter / (ad + ag - inter) >= 0.5:
                    votes[tid]["car"] += 1
                elif d["class_id"] in (1, 3) and inter / max(ad, 1) >= 0.6:
                    votes[tid]["two_wheeler"] += 1
        if f % args.every == 0 and f in tracks:
            p = ROOT / "frames" / f"{f:06d}.jpg"
            cv2.imwrite(str(p), img, [cv2.IMWRITE_JPEG_QUALITY, 95])
            kept.append(f)
        f += 1
    cls = {}
    shapes = defaultdict(list)
    for fr in tracks.values():
        for tid, g in fr.items():
            shapes[tid].append((g[2] - g[0]) / max(g[3] - g[1], 1))
    for tid, s in shapes.items():
        if votes[tid]:
            cls[tid] = votes[tid].most_common(1)[0][0]
        else:
            cls[tid] = "car" if sorted(s)[len(s) // 2] >= 1.5 else "two_wheeler"
    cls.update({t: c for t, c in MANUAL.items() if t in cls})
    items = [{"file": f"frames/{f:06d}.jpg",
              "boxes": [{"cls": cls[t], "track": t, "xyxy": list(b)} for t, b in tracks[f].items()]} for f in kept]
    (ROOT / "eval.json").write_text(json.dumps({
        "source": "Zenodo 18195750 VnTraffic (nhãn CC BY 4.0, ảnh thuộc HTV: chỉ dùng để đo)",
        "track_classes": Counter(cls.values()), "items": items}, ensure_ascii=False) + "\n")
    print(f"OK {len(items)} khung, track: {Counter(cls.values())}")


if __name__ == "__main__":
    main()
