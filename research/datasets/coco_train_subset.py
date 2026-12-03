"""Tập con COCO train2017 để fine-tune mà không quên lớp người/xe đạp/ô tô/xe máy (TUY-116).

    .venv/bin/python -m datasets.coco_train_subset [--max 4000]

Chỉ lấy ảnh có giấy phép cho phép dùng thương mại và tạo bản phái sinh: CC BY 2.0 (4), CC BY-SA 2.0 (5),
"No known copyright restrictions" (7), "United States Government Work" (8). Bỏ mọi loại NC/ND.
Ưu tiên mọi ảnh có xe máy và xe đạp, rồi bổ sung ảnh có người/ô tô cho đủ --max (chọn tất định theo image_id).
Nhãn chỉ giữ 4 lớp pipeline, đổi sang chỉ số YOLOX (0 person, 1 bicycle, 2 car, 3 motorcycle), hộp xyxy pixel.
Ghi data/train/coco_subset.json và ảnh vào data/coco/train2017/ (gitignore). Annotation COCO: CC BY 4.0.
"""

from __future__ import annotations

import argparse
import json
import urllib.request
import zipfile
from collections import defaultdict
from concurrent.futures import ThreadPoolExecutor

from apgr.common import DATA_DIR

ZIP = DATA_DIR / "coco" / "annotations_trainval2017.zip"
TRAIN_JSON = DATA_DIR / "coco" / "instances_train2017.json"
IMG_DIR = DATA_DIR / "coco" / "train2017"
OUT = DATA_DIR / "train" / "coco_subset.json"
OK_LICENSES = {4, 5, 7, 8}
KEEP = {1: 0, 2: 1, 3: 2, 4: 3}


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--max", type=int, default=4000)
    args = ap.parse_args()
    if not TRAIN_JSON.exists():
        with zipfile.ZipFile(ZIP) as z:
            TRAIN_JSON.write_bytes(z.read("annotations/instances_train2017.json"))
    d = json.loads(TRAIN_JSON.read_text())
    imgs = {i["id"]: i for i in d["images"] if i["license"] in OK_LICENSES}
    anns = defaultdict(list)
    crowd = set()
    for a in d["annotations"]:
        if a["image_id"] not in imgs:
            continue
        if a.get("iscrowd"):
            crowd.add(a["image_id"])  # bỏ ảnh có vùng đám đông: không có cách "bỏ qua vùng" trong loss YOLOX
        elif a["category_id"] in KEEP:
            x, y, w, h = a["bbox"]
            anns[a["image_id"]].append([KEEP[a["category_id"]], x, y, x + w, y + h])
    cand = [i for i in sorted(anns) if i not in crowd]
    pri = [i for i in cand if any(c in (1, 3) for c, *_ in anns[i])]
    rest = [i for i in cand if i not in set(pri)]
    chosen = (pri + rest)[: args.max]
    IMG_DIR.mkdir(parents=True, exist_ok=True)

    def fetch(i):
        p = IMG_DIR / imgs[i]["file_name"]
        if not p.exists():
            urllib.request.urlretrieve(imgs[i]["coco_url"], p)
        return p

    with ThreadPoolExecutor(16) as ex:
        list(ex.map(fetch, chosen))
    items = [{"file": str((IMG_DIR / imgs[i]["file_name"]).relative_to(DATA_DIR)), "boxes": anns[i],
              "license": imgs[i]["license"], "flickr_url": imgs[i].get("flickr_url")} for i in chosen]
    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_text(json.dumps({"source": "COCO train2017 (license 4,5,7,8)", "items": items}) + "\n")
    print(f"OK {len(items)} ảnh ({len(pri)} có xe máy/xe đạp) -> {OUT}")


if __name__ == "__main__":
    main()
