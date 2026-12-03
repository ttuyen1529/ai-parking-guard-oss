"""MEVID (Kitware, WACV 2023): dữ liệu ReID người nhiều camera, CC BY 4.0, cho mô hình ReID mới (hướng 3).

    .venv/bin/python -m datasets.mevid [--train-per-track 8] [--test-per-track 4]

Nguồn: https://github.com/Kitware/MEVID, dữ liệu trên https://mevadata.org ("All MEVA data is available for use under a
CC BY-4.0 license"). 158 người, 598 bộ quần áo, 8.092 tracklet, 33 camera trong ngoài trời, 9 ngày; diễn viên được
thuê và đồng ý quay (MEVA). Khác MSMT17/Market-1501 (chỉ cho nghiên cứu): dùng thương mại được, ghi công.

Tải vào data/datasets/mevid/: mevid-v1-annotation-data.zip, mevid-v1-bbox-train.tgz (30,5 GB),
mevid-v1-bbox-test.tgz (13 GB), từ https://mevadata-public-01.s3.amazonaws.com/mevid-annotations/.
Không giải nén hết (~44 GB): mỗi tracklet chỉ lấy vài khung cách đều, giải nén đúng các file đó vào chips/.
Ghi data/datasets/mevid/index.json: train/test, mỗi mục {file, pid, outfit, cam, track, query}.
"""

from __future__ import annotations

import argparse
import json
import subprocess

import numpy as np

from apgr.common import DATA_DIR

ROOT = DATA_DIR / "datasets" / "mevid"
ANN = ROOT / "mevid-v1-annotation-data"


def tracks(split: str):
    names = (ANN / f"{split}_name.txt").read_text().split()
    info = np.loadtxt(ANN / f"track_{split}_info.txt").astype(int)
    return names, info


def pick(start: int, end: int, n: int) -> list[int]:
    if end - start + 1 <= n:
        return list(range(start, end + 1))
    return sorted({int(round(v)) for v in np.linspace(start, end, n)})


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--train-per-track", type=int, default=8)
    ap.add_argument("--test-per-track", type=int, default=4)
    ap.add_argument("--splits", default="train,test")
    args = ap.parse_args()
    ip = ROOT / "index.json"
    index = json.loads(ip.read_text()) if ip.exists() else {}
    for split, per in (("train", args.train_per_track), ("test", args.test_per_track)):
        if split not in args.splits.split(","):
            continue
        names, info = tracks(split)
        query = set(np.loadtxt(ANN / "query_IDX.txt").astype(int).tolist()) if split == "test" else set()
        items = []
        for t, (s, e, pid, outfit, cam) in enumerate(info):
            for k in pick(s, e, per):
                items.append({"file": f"bbox_{split}/{names[k][:4]}/{names[k]}", "pid": int(pid), "outfit": int(outfit),
                              "cam": int(cam), "track": t, "query": t in query})
        lst = ROOT / f"{split}_files.txt"
        lst.write_text("\n".join(it["file"] for it in items) + "\n")
        out = ROOT / "chips"
        out.mkdir(exist_ok=True)
        missing = [it for it in items if not (out / it["file"]).exists()]
        if missing:
            print(f"  giải nén {len(missing)} file {split}...", flush=True)
            subprocess.run(["tar", "-xzf", str(ROOT / f"mevid-v1-bbox-{split}.tgz"), "-C", str(out), "-T", str(lst)],
                           check=False)
        items = [it for it in items if (out / it["file"]).exists()]
        index[split] = items
        print(f"  {split}: {len(items)} ảnh, {len({it['track'] for it in items})} tracklet, "
              f"{len({it['pid'] for it in items})} người, {len({(it['pid'], it['outfit']) for it in items})} bộ đồ")
    (ROOT / "index.json").write_text(json.dumps(index) + "\n")
    print(f"OK {ROOT / 'index.json'}")


if __name__ == "__main__":
    main()
