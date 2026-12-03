"""Tạo danh sách crop người để VLM gán thuộc tính (hướng 4).

    .venv/bin/python -m attributes.make_crops [--street 1500] [--mevid 3000]

Nguồn (đều cho dùng thương mại):
- street: người trong BMD-45 train (CC BY 4.0, mặt đã làm mờ sẵn) và HELMET train (CC BY 4.0), hộp người lấy từ
  data/train/dataset.json (nhãn giả YOLOX), cao >= 100 px ở ảnh rộng 960. Có nhiều người đi xe máy: cần cho "mũ bảo hiểm".
- mevid: chip MEVID train (CC BY 4.0), mỗi tracklet 1 crop, ưu tiên tracklet khác nhau.
Ghi crop JPEG vào data/attributes/crops/ và danh sách data/attributes/crops.json ({id, file, src, group}).
"group" dùng để chia train/val không rò (cùng ảnh gốc hoặc cùng người MEVID ở cùng một phía).
"""

from __future__ import annotations

import argparse
import json
import random

import cv2

from apgr.common import DATA_DIR

OUT = DATA_DIR / "attributes"


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--street", type=int, default=1500)
    ap.add_argument("--mevid", type=int, default=3000)
    args = ap.parse_args()
    rng = random.Random(0)
    (OUT / "crops").mkdir(parents=True, exist_ok=True)
    crops = []
    items = json.loads((DATA_DIR / "train" / "dataset.json").read_text())["items"]["training"]
    cand = [(it, b) for it in items if it["src"] in ("bmd45", "helmet") for b in it["boxes"]
            if b[0] == 0 and b[4] - b[2] >= 100]
    rng.shuffle(cand)
    for k, (it, b) in enumerate(cand[: args.street]):
        img = cv2.imread(str(DATA_DIR / it["file"]))
        x1, y1, x2, y2 = (int(v) for v in b[1:])
        cr = img[max(y1, 0):y2, max(x1, 0):x2]
        if cr.size == 0:
            continue
        f = f"attributes/crops/s{k:05d}.jpg"
        cv2.imwrite(str(DATA_DIR / f), cr, [cv2.IMWRITE_JPEG_QUALITY, 95])
        crops.append({"id": f"s{k:05d}", "file": f, "src": it["src"], "group": it["file"]})
    idx_p = DATA_DIR / "datasets" / "mevid" / "index.json"
    if args.mevid and idx_p.exists() and "train" in json.loads(idx_p.read_text()):
        tr = json.loads(idx_p.read_text())["train"]
        by = {}
        for it in tr:
            by.setdefault(it["track"], []).append(it)
        tracks = sorted(by)
        rng.shuffle(tracks)
        for t in tracks[: args.mevid]:
            it = by[t][len(by[t]) // 2]
            crops.append({"id": f"m{t:05d}", "file": f"datasets/mevid/chips/{it['file']}", "src": "mevid",
                          "group": f"mevid_pid{it['pid']}"})
    (OUT / "crops.json").write_text(json.dumps(crops) + "\n")
    print(f"OK {len(crops)} crop ({sum(c['src'] != 'mevid' for c in crops)} đường phố) -> {OUT / 'crops.json'}")


if __name__ == "__main__":
    main()
