"""Tập con BMD-45 (Bengaluru Mobility Dataset, CC BY 4.0) để fine-tune xe máy trong giao thông dày (TUY-116, vòng 2).

    .venv/bin/python -m datasets.bmd45_subset [--train 3000] [--val 400]

BMD-45 (IISc AIM, CVPR 2026 Findings, https://huggingface.co/datasets/iisc-aim/BMD-45): 45.986 khung 1920×1080 từ
~3.600 camera CCTV cố định của Bengaluru, 14 lớp xe, ~482 nghìn hộp. Giấy phép **CC BY 4.0** (dùng thương mại được,
phải ghi công). Gần quán Việt Nam hơn COCO: camera cố định góc cao, xe hai bánh dày, che nhau.

Chọn ngẫu nhiên tất định (seed 0) trong ảnh có ít nhất một xe hai bánh, tải từng PNG (~3 MB), thu về rộng 960 lưu JPEG
vào data/datasets/bmd45/img/<split>/ rồi xóa PNG. Nhãn gốc giữ nguyên ở data/datasets/bmd45/<Split>_ann.json;
đổi lớp và hộp làm ở train.finetune_yolox prepare.
"""

from __future__ import annotations

import argparse
import json
import random
import urllib.request
from collections import defaultdict
from concurrent.futures import ThreadPoolExecutor

import cv2

from apgr.common import DATA_DIR

ROOT = DATA_DIR / "datasets" / "bmd45"
BASE = "https://huggingface.co/datasets/iisc-aim/BMD-45/resolve/main"
TWO_WHEELER = 7


def ann_path(split: str):
    return ROOT / f"{split.capitalize()}_ann.json"


def ensure_ann(split: str) -> dict:
    p = ann_path(split)
    if not p.exists():
        ROOT.mkdir(parents=True, exist_ok=True)
        urllib.request.urlretrieve(f"{BASE}/BMD-45-{split.capitalize()}/_annotations.coco.json", p)
    return json.loads(p.read_text())


def cached(split: str, file_name: str):
    return ROOT / "img" / split / (file_name.replace("/", "_").rsplit(".", 1)[0] + ".jpg")


def choose(split: str, n: int) -> list[dict]:
    d = ensure_ann(split)
    has2w = {a["image_id"] for a in d["annotations"] if a["category_id"] == TWO_WHEELER}
    imgs = sorted((i for i in d["images"] if i["id"] in has2w), key=lambda i: i["id"])
    return random.Random(0).sample(imgs, min(n, len(imgs)))


def fetch(split: str, img: dict) -> bool:
    out = cached(split, img["file_name"])
    if out.exists():
        return True
    out.parent.mkdir(parents=True, exist_ok=True)
    tmp = out.with_suffix(".png")
    for _ in range(4):
        try:
            urllib.request.urlretrieve(f"{BASE}/BMD-45-{split.capitalize()}/{img['file_name']}", tmp)
            im = cv2.imread(str(tmp))
            s = 960 / im.shape[1]
            im = cv2.resize(im, (960, round(im.shape[0] * s)), interpolation=cv2.INTER_AREA)
            cv2.imwrite(str(out), im, [cv2.IMWRITE_JPEG_QUALITY, 92])
            tmp.unlink()
            return True
        except Exception:  # noqa: BLE001 - mạng chập chờn: thử lại
            continue
    return False


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--train", type=int, default=3000)
    ap.add_argument("--val", type=int, default=400)
    args = ap.parse_args()
    stats = defaultdict(int)
    for split, n in (("train", args.train), ("val", args.val)):
        chosen = choose(split, n)
        with ThreadPoolExecutor(12) as ex:
            for k, ok in enumerate(ex.map(lambda i: fetch(split, i), chosen)):
                stats[f"{split}_{'ok' if ok else 'fail'}"] += 1
                if k % 250 == 0:
                    print(f"  {split} {k}/{len(chosen)}", flush=True)
    print(f"OK {dict(stats)} -> {ROOT / 'img'}")


if __name__ == "__main__":
    main()
