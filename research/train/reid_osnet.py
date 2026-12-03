"""ReID người nhỏ cho gán chủ xe: OSNet x0.25 huấn luyện lại trên MEVID (CC BY 4.0) thay trọng số MSMT17 (hướng 3).

    .venv/bin/python -m datasets.mevid
    .venv/bin/python -m train.reid_osnet train [--epochs 40]          # -> data/train/osnet_x0_25_mevid.pth
    .venv/bin/python -m train.reid_osnet export --version 0.2.0       # -> models/osnet-x0_25-apg/0.2.0-fp32/
    .venv/bin/python -m quantize.ptq --model osnet --osnet-name osnet-x0_25-apg --version 0.2.0
    .venv/bin/python -m train.reid_osnet eval --model ../models/osnet-x0_25-apg/0.2.0-int8/model.onnx --tag apg020-int8

Vì sao: trọng số hiện tại (osnet-x0_25-msmt17) học trên MSMT17, điều khoản chỉ cho nghiên cứu; và chỉ học ảnh màu,
trong khi người lấy xe ban đêm thường xuất hiện dưới IR. Giữ nguyên kiến trúc OSNet x0.25 (0,2 M tham số, đã đo đủ nhanh
cho PC cũ, runtime C# không đổi: vào [1,3,256,128] RGB chuẩn hóa ImageNet, ra [1,512] L2).

Khởi tạo từ trọng số ImageNet của torchreid (MIT). Lớp = (người, bộ đồ) của MEVID: tình huống quán là gửi và lấy xe
trong cùng ngày, thường cùng quần áo. Loss: softmax có làm mượt nhãn + triplet batch-hard, lấy mẫu P×K.
Tăng cường hướng tới camera quán: giả lập IR (apgr.augment.ir_night), ảnh xám, thu nhỏ rồi phóng lại (người ở xa,
crop mờ), che ngẫu nhiên (random erasing), lật ngang, xê dịch.

Đánh giá (MEVID test, mỗi tracklet 4 khung, embedding trung bình như pipeline lấy ≤ 5 crop/chủ):
- mAP/Rank-1 theo giao thức MEVID (query vs gallery, bỏ cùng người cùng camera), danh tính = người.
- Cặp "cùng người cùng đồ, khác camera" vs "khác người": TPR ở FPR 1% và 0,1% (gần cách pipeline dùng owner_sim).
- Như trên nhưng một phía là ảnh giả lập IR (gửi ban ngày, lấy ban đêm).
"""

from __future__ import annotations

import argparse
import json
import math
import random
import sys
import time
from collections import defaultdict
from pathlib import Path

import cv2
import numpy as np
import torch
from torch import nn
from torch.nn import functional as F

from apgr.augment import ir_night, to_gray3
from apgr.common import (DATA_DIR, IMAGENET_MEAN, IMAGENET_STD, MODELS_DIR, OSNET_H, OSNET_W, RESEARCH_DIR,
                         WEIGHTS_DIR, write_meta)

MEVID = DATA_DIR / "datasets" / "mevid"
OUT = DATA_DIR / "train" / "osnet_x0_25_mevid.pth"
IMAGENET_W = WEIGHTS_DIR / "osnet_x0_25_imagenet.pth"
IMAGENET_SHA256 = "f54941a66bad4ddd07f2907f498c810ce639ce7a1abeaf2a151f8da118d84693"
MEAN = np.array(IMAGENET_MEAN, np.float32)
STD = np.array(IMAGENET_STD, np.float32)


def osnet(num_classes: int, loss: str = "triplet"):
    sys.path.insert(0, str(RESEARCH_DIR / "third_party" / "torchreid"))
    from osnet import osnet_x0_25  # bản sao MIT

    return osnet_x0_25(num_classes=num_classes, pretrained=False, loss=loss)


def to_tensor(rgb: np.ndarray) -> torch.Tensor:
    x = (rgb.astype(np.float32) / 255.0 - MEAN) / STD
    return torch.from_numpy(np.ascontiguousarray(x.transpose(2, 0, 1)))


# --- huấn luyện -----------------------------------------------------------------------------------
class ReidDataset(torch.utils.data.Dataset):
    def __init__(self, items, ir_prob=0.3, gray_prob=0.1, lowres_prob=0.3):
        self.items, self.ir_prob, self.gray_prob, self.lowres_prob = items, ir_prob, gray_prob, lowres_prob

    def __len__(self):
        return len(self.items)

    def __getitem__(self, i):
        it = self.items[i]
        rng = random.Random()
        img = cv2.imread(str(MEVID / "chips" / it["file"]))
        if rng.random() < self.lowres_prob:  # người ở xa / camera 2 MP: crop chỉ cao 60-120 px
            h = rng.randint(60, 120)
            img = cv2.resize(img, (max(int(img.shape[1] * h / img.shape[0]), 8), h), interpolation=cv2.INTER_AREA)
        img = cv2.resize(img, (OSNET_W, OSNET_H), interpolation=cv2.INTER_LINEAR)
        r = rng.random()
        if r < self.ir_prob:
            img = ir_night(img, rng, strength=rng.uniform(0.3, 0.8))
        elif r < self.ir_prob + self.gray_prob:
            img = to_gray3(img)
        else:  # màu: lệch sáng/tương phản/bão hòa nhẹ
            hsv = cv2.cvtColor(img, cv2.COLOR_BGR2HSV).astype(np.float32)
            hsv[..., 1] *= rng.uniform(0.7, 1.3)
            hsv[..., 2] *= rng.uniform(0.7, 1.3)
            img = cv2.cvtColor(hsv.clip(0, 255).astype(np.uint8), cv2.COLOR_HSV2BGR)
        if rng.random() < 0.5:
            img = img[:, ::-1]
        pad = cv2.copyMakeBorder(np.ascontiguousarray(img), 10, 10, 10, 10, cv2.BORDER_CONSTANT, value=0)
        x0, y0 = rng.randint(0, 20), rng.randint(0, 20)
        img = pad[y0:y0 + OSNET_H, x0:x0 + OSNET_W]
        x = to_tensor(cv2.cvtColor(img, cv2.COLOR_BGR2RGB))
        if rng.random() < 0.5:  # random erasing: che một phần (xe, người khác, cột)
            for _ in range(10):
                area = rng.uniform(0.02, 0.4) * OSNET_H * OSNET_W
                ar = math.exp(rng.uniform(math.log(0.3), math.log(3.3)))
                h, w = int(round(math.sqrt(area * ar))), int(round(math.sqrt(area / ar)))
                if h < OSNET_H and w < OSNET_W:
                    y, xx = rng.randint(0, OSNET_H - h), rng.randint(0, OSNET_W - w)
                    x[:, y:y + h, xx:xx + w] = torch.randn(3, 1, 1) * 0.5
                    break
        return x, it["label"]


class PKSampler(torch.utils.data.Sampler):
    def __init__(self, labels, p=16, k=4):
        self.by = defaultdict(list)
        for i, lab in enumerate(labels):
            self.by[lab].append(i)
        self.p, self.k = p, k
        self.n = len(labels) // (p * k)

    def __len__(self):
        return self.n * self.p * self.k

    def __iter__(self):
        labs = list(self.by)
        for _ in range(self.n):
            for lab in random.sample(labs, self.p):
                idx = self.by[lab]
                yield from (random.sample(idx, self.k) if len(idx) >= self.k else random.choices(idx, k=self.k))


def triplet_hard(feat, labels, margin=0.3):
    f = F.normalize(feat, dim=1)
    d = 2 - 2 * f @ f.t()
    same = labels[:, None] == labels[None, :]
    pos = (d * same.float()).max(1).values
    neg = (d + same.float() * 10).min(1).values
    return F.relu(pos - neg + margin).mean()


def train(args) -> None:
    torch.manual_seed(0)
    random.seed(0)
    idx = json.loads((MEVID / "index.json").read_text())["train"]
    classes = sorted({(it["pid"], it["outfit"]) for it in idx})
    cmap = {c: i for i, c in enumerate(classes)}
    for it in idx:
        it["label"] = cmap[(it["pid"], it["outfit"])]
    ds = ReidDataset(idx, ir_prob=args.ir_prob)
    dl = torch.utils.data.DataLoader(ds, batch_size=args.p * args.k, sampler=PKSampler([it["label"] for it in idx],
                                     args.p, args.k), num_workers=args.workers, drop_last=True,
                                     persistent_workers=args.workers > 0)
    dev = torch.device(args.device)
    model = osnet(len(classes))
    sd = torch.load(IMAGENET_W, map_location="cpu", weights_only=True)
    sd = {k.removeprefix("module."): v for k, v in sd.get("state_dict", sd).items() if not k.startswith("classifier")}
    missing = model.load_state_dict(sd, strict=False)
    print("init ImageNet, thiếu:", missing.missing_keys)
    model.to(dev).train()
    opt = torch.optim.Adam(model.parameters(), lr=args.lr, weight_decay=5e-4)
    iters = args.epochs * len(dl)
    ce = nn.CrossEntropyLoss(label_smoothing=0.1)
    step, t0, log = 0, time.time(), []
    for ep in range(args.epochs):
        sums = defaultdict(float)
        # 1 epoch đầu chỉ học classifier để không phá đặc trưng ImageNet (như torchreid fixbase)
        for n, p in model.named_parameters():
            p.requires_grad_(ep >= 1 or n.startswith("classifier"))
        for x, y in dl:
            warm = len(dl) * 2
            lr = args.lr * min(1.0, (step + 1) / warm) * (0.5 * (1 + math.cos(math.pi * step / iters)))
            for g in opt.param_groups:
                g["lr"] = lr
            x, y = x.to(dev), y.to(dev)
            logits, feat = model(x)
            l_ce, l_tri = ce(logits, y), triplet_hard(feat, y)
            loss = l_ce + l_tri
            opt.zero_grad()
            loss.backward()
            opt.step()
            step += 1
            sums["ce"] += float(l_ce)
            sums["tri"] += float(l_tri)
            sums["acc"] += float((logits.argmax(1) == y).float().mean())
        rec = {"epoch": ep + 1, **{k: round(v / len(dl), 4) for k, v in sums.items()},
               "minutes": round((time.time() - t0) / 60, 1)}
        log.append(rec)
        print(rec, flush=True)
        torch.save({"state_dict": model.state_dict(), "num_classes": len(classes), "epoch": ep + 1,
                    "args": vars(args), "log": log}, args.out)
    print(f"OK {args.out}")


# --- xuất ONNX ------------------------------------------------------------------------------------
class Embedder(nn.Module):
    def __init__(self, net):
        super().__init__()
        self.net = net

    def forward(self, x):
        return F.normalize(self.net(x), p=2, dim=1)


def export(args) -> None:
    from export.onnx_utils import export_and_check, save_ir
    from export.osnet import osnet_meta

    ck = torch.load(args.weights, map_location="cpu", weights_only=True)
    net = osnet(ck["num_classes"], loss="softmax")
    net.load_state_dict(ck["state_dict"])
    model = Embedder(net.eval()).eval()
    out_dir = MODELS_DIR / args.name / f"{args.version}-fp32"
    torch.manual_seed(0)
    diff = export_and_check(model, torch.randn(1, 3, OSNET_H, OSNET_W), out_dir / "model.onnx", "images", "embedding",
                            atol=1e-4)
    save_ir(out_dir / "model.onnx", compress_to_fp16=True)
    meta = osnet_meta(args.version, "fp32")
    meta.update(name=args.name, license="MIT (code torchreid). Trọng số: huấn luyện lại trên MEVID (CC BY 4.0, "
                "ghi công Kitware/IARPA MEVA), khởi tạo ImageNet torchreid",
                source={"init": f"torchreid osnet_x0_25 ImageNet, sha256 {IMAGENET_SHA256}",
                        "train": "research/train/reid_osnet.py", "dataset": "MEVID v1 bbox-train, mevadata.org",
                        "epochs": ck["epoch"], "classes": ck["num_classes"]},
                ir="model.xml/.bin trọng số FP16 (dùng cho GPU); model.onnx FP32")
    write_meta(out_dir, meta)
    print(f"OK {out_dir} (ONNX so torch: max|diff|={diff:.2e})")


# --- đánh giá -------------------------------------------------------------------------------------
def embed_all(sess, files, cond):
    out = []
    for f in files:
        img = cv2.imread(str(MEVID / "chips" / f))
        img = cv2.resize(img, (OSNET_W, OSNET_H), interpolation=cv2.INTER_LINEAR)
        if cond == "ir":
            img = ir_night(img, random.Random(f), strength=0.7)
        x = to_tensor(cv2.cvtColor(img, cv2.COLOR_BGR2RGB))[None].numpy()
        out.append(sess.run(None, {"images": x})[0][0])
    return np.stack(out)


def track_feats(items, emb):
    by = defaultdict(list)
    for it, e in zip(items, emb):
        by[it["track"]].append(e)
    meta = {it["track"]: it for it in items}
    tids = sorted(by)
    f = np.stack([np.mean(by[t], 0) for t in tids])
    f /= np.linalg.norm(f, axis=1, keepdims=True)
    return tids, f, meta


def map_rank1(qf, qm, gf, gm):
    aps, r1 = [], []
    sim = qf @ gf.T
    for i, q in enumerate(qm):
        keep = np.array([not (g["pid"] == q["pid"] and g["cam"] == q["cam"]) for g in gm])
        good = np.array([g["pid"] == q["pid"] for g in gm]) & keep
        if not good.any():
            continue
        order = np.argsort(-sim[i][keep])
        hits = good[keep][order]
        r1.append(float(hits[0]))
        pos = np.nonzero(hits)[0]
        aps.append(float(np.mean([(k + 1) / (p + 1) for k, p in enumerate(pos)])))
    return round(float(np.mean(aps)), 4), round(float(np.mean(r1)), 4)


def verification(fa, ma, fb, mb, same_cam=False):
    """Cặp cùng người cùng đồ (dương) và khác người (âm): TPR ở FPR 1% và 0,1%.
    same_cam=False: dương là khác camera. same_cam=True: cả dương lẫn âm cùng camera, khác tracklet (gần tình huống quán:
    một camera bãi xe, gửi và lấy cách nhau vài phút đến vài giờ)."""
    sim = fa @ fb.T
    pa = np.array([(m["pid"], m["outfit"], m["cam"], m["track"]) for m in ma])
    pb = np.array([(m["pid"], m["outfit"], m["cam"], m["track"]) for m in mb])
    cam_eq = pa[:, None, 2] == pb[None, :, 2]
    same = (pa[:, None, 0] == pb[None, :, 0]) & (pa[:, None, 1] == pb[None, :, 1])
    same &= (cam_eq & (pa[:, None, 3] != pb[None, :, 3])) if same_cam else ~cam_eq
    diff = pa[:, None, 0] != pb[None, :, 0]
    if same_cam:
        diff &= cam_eq
    pos, neg = sim[same], np.sort(sim[diff])[::-1]
    res = {"pos_pairs": int(same.sum()), "neg_pairs": int(diff.sum())}
    for fpr in (0.01, 0.001):
        thr = neg[int(fpr * len(neg))]
        res[f"tpr@fpr{fpr}"] = round(float((pos > thr).mean()), 4)
        res[f"thr@fpr{fpr}"] = round(float(thr), 4)
    return res


def evaluate(args) -> None:
    import onnxruntime as ort

    sess = ort.InferenceSession(args.model, providers=["CPUExecutionProvider"])
    test = json.loads((MEVID / "index.json").read_text())["test"]
    files = [it["file"] for it in test]
    res = {"model": args.model}
    feats = {}
    for cond in ("day", "ir"):
        t0 = time.time()
        tids, f, meta = track_feats(test, embed_all(sess, files, cond))
        feats[cond] = (tids, f, meta)
        print(f"  {cond}: {len(files)} crop, {time.time() - t0:.0f} s", flush=True)
    tids, fd, meta = feats["day"]
    _, fi, _ = feats["ir"]
    q = np.array([meta[t]["query"] for t in tids])
    m = [meta[t] for t in tids]
    qm, gm = [x for x, k in zip(m, q) if k], [x for x, k in zip(m, q) if not k]
    res["day"] = {"mAP_R1": map_rank1(fd[q], qm, fd[~q], gm), "cross_cam": verification(fd, m, fd, m),
                  "same_cam": verification(fd, m, fd, m, same_cam=True)}
    res["ir_query_vs_day_gallery"] = {"mAP_R1": map_rank1(fi[q], qm, fd[~q], gm), "cross_cam": verification(fi, m, fd, m),
                                      "same_cam": verification(fi, m, fd, m, same_cam=True)}
    out = RESEARCH_DIR / "bench" / "results" / f"reid-{args.tag}.json"
    out.write_text(json.dumps(res, indent=2, ensure_ascii=False) + "\n")
    print(json.dumps(res, indent=2, ensure_ascii=False))


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("cmd", choices=["train", "export", "eval"])
    ap.add_argument("--epochs", type=int, default=40)
    ap.add_argument("--lr", type=float, default=0.0015)
    ap.add_argument("--p", type=int, default=16)
    ap.add_argument("--k", type=int, default=4)
    ap.add_argument("--ir-prob", type=float, default=0.3)
    ap.add_argument("--workers", type=int, default=6)
    ap.add_argument("--out", default=str(OUT))
    ap.add_argument("--weights", default=str(OUT))
    ap.add_argument("--name", default="osnet-x0_25-apg")
    ap.add_argument("--version", default="0.2.0")
    ap.add_argument("--model", default="")
    ap.add_argument("--tag", default="")
    ap.add_argument("--device", default="mps" if torch.backends.mps.is_available() else "cpu")
    args = ap.parse_args()
    {"train": train, "export": export, "eval": evaluate}[args.cmd](args)


if __name__ == "__main__":
    main()
