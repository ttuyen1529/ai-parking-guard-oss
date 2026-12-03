"""Chưng cất thuộc tính người từ VLM (attributes.vlm_label) sang đầu nhỏ trên OSNet ReID (hướng 4).

    .venv/bin/python -m attributes.train_student train --epochs 30 --finetune
    .venv/bin/python -m attributes.train_student export      # -> models/osnet-x0_25-attr/0.1.0-fp32/

Thiết kế: thân OSNet x0.25 ReID (train.reid_osnet, MEVID) **đóng băng**, thêm 7 đầu MLP nhỏ (512 -> 128 -> lớp) trên
vector đặc trưng. Một lần chạy ONNX ra cả `embedding` [1,512] (giống hệt mô hình ReID) lẫn `attributes` [1,N]
(xác suất softmax từng nhóm, thứ tự trong meta.json). Runtime không phải chạy thêm mô hình nào: giá trị gần như miễn phí
(thêm ~0,1 M phép nhân so với ~80 M của thân).

Nhãn thầy (VLM, ảnh màu) dùng cho cả bản ảnh màu lẫn bản giả lập IR của cùng crop: trò học đoán thuộc tính trên IR mà
thầy (đọc màu) làm kém. "unknown" của thầy bị bỏ khi tính loss. Chia train/val theo nhóm (cùng ảnh gốc hoặc cùng người
MEVID) để không rò. Đo: độ khớp với thầy trên val, ảnh ngày và IR giả lập.
"""

from __future__ import annotations

import argparse
import json
import random
import time
from collections import defaultdict
from pathlib import Path

import cv2
import numpy as np
import torch
from torch import nn
from torch.nn import functional as F

from apgr.augment import ir_night
from apgr.common import DATA_DIR, MODELS_DIR, OSNET_H, OSNET_W, write_meta
from attributes.vlm_label import ATTRS
from train.reid_osnet import OUT as REID_WEIGHTS
from train.reid_osnet import osnet, to_tensor

ATTR_DIR = DATA_DIR / "attributes"
OUT = DATA_DIR / "train" / "osnet_attr_heads.pth"
NAMES = list(ATTRS)


class Student(nn.Module):
    def __init__(self, backbone):
        super().__init__()
        self.backbone = backbone
        self.heads = nn.ModuleDict({k: nn.Sequential(nn.Linear(512, 128), nn.ReLU(), nn.Dropout(0.2),
                                                     nn.Linear(128, len(v))) for k, v in ATTRS.items()})

    def forward(self, x):
        b = self.backbone  # như OSNet.forward nhưng luôn trả vector 512 (cả khi train), bỏ classifier ReID
        f = b.global_avgpool(b.featuremaps(x)).flatten(1)
        if b.fc is not None:
            f = b.fc(f)
        return f, {k: h(f) for k, h in self.heads.items()}


def load_backbone(weights=REID_WEIGHTS, trainable=False):
    ck = torch.load(weights, map_location="cpu", weights_only=True)
    net = osnet(ck["num_classes"], loss="softmax")
    net.load_state_dict(ck["state_dict"])
    net.eval()
    for p in net.parameters():
        p.requires_grad_(trainable)
    return net


def load_items():
    crops = {c["id"]: c for c in json.loads((ATTR_DIR / "crops.json").read_text())}
    items = []
    for line in (ATTR_DIR / "vlm.jsonl").open():
        r = json.loads(line)
        if r["attrs"] and r["id"] in crops:
            y = [ATTRS[k].index(r["attrs"][k]) if r["attrs"][k] in ATTRS[k] else -1 for k in NAMES]
            items.append({**crops[r["id"]], "y": y})
    groups = sorted({it["group"] for it in items})
    val_groups = set(random.Random(0).sample(groups, max(1, len(groups) * 15 // 100)))
    return [it for it in items if it["group"] not in val_groups], [it for it in items if it["group"] in val_groups]


def load_crop(it, ir: bool, rng: random.Random, train: bool):
    img = cv2.imread(str(DATA_DIR / it["file"]))
    if train and rng.random() < 0.3:
        h = rng.randint(60, 120)
        img = cv2.resize(img, (max(int(img.shape[1] * h / img.shape[0]), 8), h), interpolation=cv2.INTER_AREA)
    img = cv2.resize(img, (OSNET_W, OSNET_H), interpolation=cv2.INTER_LINEAR)
    if ir:
        img = ir_night(img, rng, strength=rng.uniform(0.3, 0.8) if train else 0.7)
    if train and rng.random() < 0.5:
        img = np.ascontiguousarray(img[:, ::-1])
    return to_tensor(cv2.cvtColor(img, cv2.COLOR_BGR2RGB))


class AttrDataset(torch.utils.data.Dataset):
    def __init__(self, items, train=True, ir_prob=0.4, force_ir=False):
        self.items, self.train, self.ir_prob, self.force_ir = items, train, ir_prob, force_ir

    def __len__(self):
        return len(self.items)

    def __getitem__(self, i):
        it = self.items[i]
        rng = random.Random() if self.train else random.Random(it["id"])
        ir = self.force_ir or (self.train and rng.random() < self.ir_prob)
        return load_crop(it, ir, rng, self.train), torch.tensor(it["y"])


@torch.no_grad()
def agreement(model, items, dev, force_ir):
    dl = torch.utils.data.DataLoader(AttrDataset(items, train=False, force_ir=force_ir), batch_size=64, num_workers=4)
    hit, n = defaultdict(int), defaultdict(int)
    model.eval()
    for x, y in dl:
        _, logits = model(x.to(dev))
        for j, k in enumerate(NAMES):
            m = y[:, j] >= 0
            hit[k] += int((logits[k].argmax(1).cpu()[m] == y[m, j]).sum())
            n[k] += int(m.sum())
    return {k: {"acc": round(hit[k] / max(n[k], 1), 3), "n": n[k]} for k in NAMES}


def majority(items):
    out = {}
    for j, k in enumerate(NAMES):
        ys = [it["y"][j] for it in items if it["y"][j] >= 0]
        out[k] = max(set(ys), key=ys.count) if ys else 0
    return out


def train(args) -> None:
    torch.manual_seed(0)
    random.seed(0)
    tr, va = load_items()
    print(f"train {len(tr)} crop, val {len(va)} crop")
    dev = torch.device(args.device)
    model = Student(load_backbone(trainable=args.finetune)).to(dev)
    model.backbone.eval()
    dl = torch.utils.data.DataLoader(AttrDataset(tr), batch_size=64, shuffle=True, num_workers=args.workers,
                                     drop_last=True, persistent_workers=True)
    # cân bằng lớp nhẹ: trọng số ~ 1/sqrt(tần suất)
    weights = {}
    for j, k in enumerate(NAMES):
        cnt = np.bincount([it["y"][j] for it in tr if it["y"][j] >= 0], minlength=len(ATTRS[k])) + 1
        weights[k] = torch.tensor((cnt.sum() / cnt) ** 0.5, dtype=torch.float32, device=dev)
        weights[k] /= weights[k].mean()
    groups = [{"params": model.heads.parameters(), "lr": args.lr}]
    if args.finetune:
        groups.append({"params": model.backbone.parameters(), "lr": args.lr * 0.25})
    opt = torch.optim.AdamW(groups, weight_decay=1e-3)
    sched = torch.optim.lr_scheduler.CosineAnnealingLR(opt, args.epochs * len(dl))
    t0 = time.time()
    for ep in range(args.epochs):
        model.heads.train()
        if args.finetune:
            model.backbone.train()
        tot = 0.0
        for x, y in dl:
            x, y = x.to(dev), y.to(dev)
            _, logits = model(x)
            loss = sum(F.cross_entropy(logits[k], y[:, j], weight=weights[k], ignore_index=-1)
                       for j, k in enumerate(NAMES))
            opt.zero_grad()
            loss.backward()
            opt.step()
            sched.step()
            tot += float(loss.detach())
        print({"epoch": ep + 1, "loss": round(tot / len(dl), 4), "minutes": round((time.time() - t0) / 60, 1)}, flush=True)
    torch.save({"heads": model.heads.state_dict(), "attrs": ATTRS, "epochs": args.epochs, "finetune": args.finetune,
                **({"backbone": model.backbone.state_dict()} if args.finetune else {})}, OUT)
    maj = majority(tr)
    base = {k: round(float(np.mean([it["y"][j] == maj[k] for it in va if it["y"][j] >= 0])), 3)
            for j, k in enumerate(NAMES)}
    res = {"train_crops": len(tr), "val_crops": len(va), "teacher": "Qwen3-VL-8B-Instruct 4-bit (MLX)",
           "finetune_backbone": args.finetune, "agreement_day": agreement(model, va, dev, False), "agreement_ir_sim": agreement(model, va, dev, True),
           "majority_baseline": base}
    out = Path(__file__).resolve().parents[1] / "bench" / "results" / f"attr-student{'-finetune' if args.finetune else '-frozen'}.json"
    out.write_text(json.dumps(res, indent=2, ensure_ascii=False) + "\n")
    print(json.dumps(res, indent=2, ensure_ascii=False))


class Exported(nn.Module):
    def __init__(self, student, with_embedding=True):
        super().__init__()
        self.s, self.with_embedding = student, with_embedding

    def forward(self, x):
        f, logits = self.s(x)
        a = torch.cat([F.softmax(logits[k], 1) for k in NAMES], 1)
        return (F.normalize(f, p=2, dim=1), a) if self.with_embedding else a


def export(args) -> None:
    import onnxruntime as ort

    from export.onnx_utils import save_ir
    from export.osnet import osnet_meta

    ck = torch.load(OUT, map_location="cpu", weights_only=True)
    model = Student(load_backbone())
    model.heads.load_state_dict(ck["heads"])
    if ck.get("finetune"):
        model.backbone.load_state_dict(ck["backbone"])
    # Thân đã học lại cho thuộc tính thì embedding không còn là ReID: chỉ xuất "attributes".
    emb = not ck.get("finetune")
    m = Exported(model.eval(), with_embedding=emb).eval()
    out_dir = MODELS_DIR / args.name / f"{args.version}-fp32"
    out_dir.mkdir(parents=True, exist_ok=True)
    x = torch.randn(1, 3, OSNET_H, OSNET_W)
    names = ["embedding", "attributes"] if emb else ["attributes"]
    with torch.no_grad():
        torch.onnx.export(m, x, out_dir / "model.onnx", input_names=["images"], output_names=names, opset_version=17,
                          dynamo=False)
        ref = m(x)
    ref = [t.numpy() for t in (ref if emb else (ref,))]
    got = ort.InferenceSession(str(out_dir / "model.onnx"), providers=["CPUExecutionProvider"]).run(None, {"images": x.numpy()})
    diff = float(max(np.abs(g - r).max() for g, r in zip(got, ref)))
    assert diff < 1e-3, diff
    save_ir(out_dir / "model.onnx", compress_to_fp16=True)
    layout, off = [], 0
    for k in NAMES:
        layout.append({"name": k, "offset": off, "values": ATTRS[k]})
        off += len(ATTRS[k])
    meta = osnet_meta(args.version, "fp32")
    meta.update(name=args.name,
                license="MIT (code torchreid). Thân: OSNet MEVID (CC BY 4.0). Đầu thuộc tính chưng cất từ "
                        "Qwen3-VL-8B-Instruct (Apache-2.0) trên crop BMD-45, HELMET, MEVID (CC BY 4.0)",
                source={"init": "thân OSNet ReID MEVID (train/reid_osnet.py, osnet-x0_25-apg 0.2.0)",
                        "teacher": "mlx-community/Qwen3-VL-8B-Instruct-4bit (attributes/vlm_label.py)",
                        "train": "research/attributes/train_student.py", "finetune_backbone": not emb,
                        "labels": "VLM trên data/attributes/crops.json"},
                task="reid-embedding+attributes" if emb else "person-attributes",
                output=([{"name": "embedding", "shape": [1, 512], "l2_normalized": True}] if emb else [])
                + [{"name": "attributes", "shape": [1, off], "softmax_per_group": layout}],
                ir="model.xml/.bin trọng số FP16; model.onnx FP32")
    write_meta(out_dir, meta)
    print(f"OK {out_dir} (ONNX so torch: {diff:.2e})")


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("cmd", choices=["train", "export"])
    ap.add_argument("--epochs", type=int, default=30)
    ap.add_argument("--lr", type=float, default=0.002)
    ap.add_argument("--workers", type=int, default=6)
    ap.add_argument("--name", default="osnet-x0_25-attr")
    ap.add_argument("--version", default="0.1.0")
    ap.add_argument("--finetune", action="store_true", help="học cả thân (mô hình thuộc tính riêng, embedding không dùng cho ReID)")
    ap.add_argument("--device", default="mps" if torch.backends.mps.is_available() else "cpu")
    args = ap.parse_args()
    {"train": train, "export": export}[args.cmd](args)


if __name__ == "__main__":
    main()
