"""Lấy ảnh công khai COCO val2017 làm bộ hiệu chuẩn tạm và ảnh tham chiếu.

    uv run python -m datasets.coco_samples [--calib 300]

Chỉ là dữ liệu tạm cho tới khi có ảnh thật từ quán (camera Ezviz, TUY-102): thiết kế yêu cầu
300 ảnh hiệu chuẩn lấy từ chính quán. Chọn ảnh val2017 có xe máy hoặc xe đạp (thường kèm người),
xếp theo image_id cho tất định. Ảnh COCO thuộc người chụp trên Flickr, mỗi ảnh một giấy phép
Creative Commons; ảnh tham chiếu đưa vào git chỉ lấy loại CC BY 2.0 và ghi công ở CREDITS.md.
"""

from __future__ import annotations

import argparse
import json
import urllib.request
import zipfile
from collections import defaultdict
from pathlib import Path

from apgr.common import CALIB_DIR, DATA_DIR, REFERENCE_DIR

ANN_URL = "http://images.cocodataset.org/annotations/annotations_trainval2017.zip"
ANN_ZIP = DATA_DIR / "coco" / "annotations_trainval2017.zip"
ANN_JSON = DATA_DIR / "coco" / "instances_val2017.json"
CC_BY_2 = 4  # license id "Attribution License" trong annotation COCO
PERSON, BICYCLE, MOTORCYCLE = 1, 2, 4  # category id COCO gốc (không phải chỉ số 0..79)


def download(url: str, dest: Path) -> None:
    if dest.exists():
        return
    dest.parent.mkdir(parents=True, exist_ok=True)
    tmp = dest.with_suffix(dest.suffix + ".part")
    urllib.request.urlretrieve(url, tmp)
    tmp.rename(dest)


def load_ann() -> dict:
    if not ANN_JSON.exists():
        download(ANN_URL, ANN_ZIP)
        with zipfile.ZipFile(ANN_ZIP) as z, open(ANN_JSON, "wb") as f:
            f.write(z.read("annotations/instances_val2017.json"))
    return json.loads(ANN_JSON.read_text())


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--calib", type=int, default=300)
    ap.add_argument("--reference", type=int, default=4)
    args = ap.parse_args()

    ann = load_ann()
    cats = defaultdict(set)
    big_moto = defaultdict(int)
    for a in ann["annotations"]:
        cats[a["image_id"]].add(a["category_id"])
        if a["category_id"] == MOTORCYCLE and a["area"] > 4000:
            big_moto[a["image_id"]] += 1
    images = {im["id"]: im for im in ann["images"]}
    licenses = {l["id"]: l for l in ann["licenses"]}

    wanted = sorted(i for i, c in cats.items() if c & {MOTORCYCLE, BICYCLE})
    # Ảnh tham chiếu: CC BY 2.0, có xe máy rõ và người; nhiều xe máy trước.
    ref_pool = [i for i in wanted if images[i]["license"] == CC_BY_2 and PERSON in cats[i] and big_moto[i] >= 1]
    ref_pool.sort(key=lambda i: (-min(big_moto[i], 4), i))
    ref_ids = ref_pool[: args.reference]
    # Thiếu thì bù bằng ảnh có người (val2017 chỉ có ~280 ảnh xe máy/xe đạp).
    person_only = sorted(i for i, c in cats.items() if PERSON in c and not c & {MOTORCYCLE, BICYCLE})
    calib_ids = [i for i in wanted + person_only if i not in set(ref_ids)][: args.calib]

    CALIB_DIR.mkdir(parents=True, exist_ok=True)
    for n, i in enumerate(calib_ids, 1):
        download(images[i]["coco_url"], CALIB_DIR / images[i]["file_name"])
        if n % 50 == 0:
            print(f"calib {n}/{len(calib_ids)}")

    img_dir = REFERENCE_DIR / "images"
    img_dir.mkdir(parents=True, exist_ok=True)
    lines = ["# Ghi công ảnh tham chiếu", "",
             "Ảnh lấy từ COCO val2017 (cocodataset.org), gốc trên Flickr, giấy phép từng ảnh như dưới.", "",
             "| File | Tác phẩm gốc | Giấy phép |", "|---|---|---|"]
    for i in ref_ids:
        im = images[i]
        download(im["coco_url"], img_dir / im["file_name"])
        lic = licenses[im["license"]]
        lines.append(f"| `images/{im['file_name']}` | {im['flickr_url']} | [{lic['name']} (CC BY 2.0)]({lic['url']}) |")
    (REFERENCE_DIR / "CREDITS.md").write_text("\n".join(lines) + "\n", encoding="utf-8")
    print(f"OK calib={len(calib_ids)} ảnh ở {CALIB_DIR}, reference={ref_ids}")


if __name__ == "__main__":
    main()
