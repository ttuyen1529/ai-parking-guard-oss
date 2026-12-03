"""Fine-tune YOLOX-Tiny cho xe máy nhỏ, ở xa trong giao thông kiểu Đông Nam Á (TUY-116), chạy được trên Mac (MPS).

    .venv/bin/python -m train.finetune_yolox prepare        # nhãn giả + gộp dữ liệu -> data/train/dataset.json
    .venv/bin/python -m train.finetune_yolox train [--epochs 12] [--device mps]
    .venv/bin/python -m export.yolox --weights data/train/yolox_tiny_apg.pth --name yolox-tiny-apg --version 0.2.0

Dữ liệu (đều cho phép dùng thương mại):
- HELMET (Siebert & Lin 2020, OSF 4pwj8, CC BY 4.0): camera giao thông Myanmar, 10 khung/clip của tập training.
  Nhãn gốc chỉ có xe máy (hộp bao cả người ngồi trên). Người, xe đạp, ô tô, và xe máy không có nhãn (thường là xe đỗ)
  được thêm bằng nhãn giả từ chính YOLOX-Tiny COCO (điểm >= 0,5; xe máy giả chỉ thêm khi không trùng GT, IoU < 0,3).
- COCO train2017 chỉ ảnh CC BY / CC BY-SA / không rõ bản quyền / chính phủ Mỹ (datasets.coco_train_subset), để
  mô hình không quên người, xe đạp, ô tô, và xe máy đỗ kiểu COCO.
- Vòng 2 (0.3.x): BMD-45 (CCTV Bengaluru, CC BY 4.0, `prepare-bmd45`), thầy YOLOX-L ở 960 (`--teacher l`), che khuất
  giả lập (`--occlude-prob`) và đêm IR giả lập (`--ir-prob`), xem train/README.md.
Giữ đầu ra 80 lớp như mô hình gốc để runtime C# và meta.json không đổi; chỉ 4 lớp pipeline có nhãn.

Tăng cường: letterbox trên-trái như runtime với hệ số thu nhỏ ngẫu nhiên 0,3-1,0 (mô phỏng xe ở xa, nhắm vào lỗi
sót xe nhỏ), thỉnh thoảng cắt phóng to, lật ngang, nhiễu HSV, làm mờ nhẹ. EMA trọng số, SGD + cosine.
"""

from __future__ import annotations

import argparse
import copy
import csv
import json
import math
import random
import time
from collections import defaultdict
from pathlib import Path

import cv2
import numpy as np
import torch

from apgr.augment import ir_night, paste_occluders
from apgr.common import DATA_DIR, WEIGHTS_DIR, YOLOX_INPUT, YOLOX_PAD_VALUE

HELMET = DATA_DIR / "datasets" / "helmet"
TRAIN_DIR = DATA_DIR / "train"
DATASET = TRAIN_DIR / "dataset.json"
CACHE = TRAIN_DIR / "cache"            # khung HELMET thu về rộng 960 để nạp nhanh
OUT_WEIGHTS = TRAIN_DIR / "yolox_tiny_apg.pth"
MAX_LABELS = 200


# --- vá YOLOX cho MPS: mã gốc dùng chuỗi kiểu "torch.cuda.FloatTensor" -----------------------------
def patch_yolox_for_mps() -> None:
    from yolox.models.yolo_head import YOLOXHead
    from yolox.utils import meshgrid

    def get_output_and_grid(self, output, k, stride, dtype):  # noqa: ARG001
        grid = self.grids[k]
        batch_size = output.shape[0]
        n_ch = 5 + self.num_classes
        hsize, wsize = output.shape[-2:]
        if grid.shape[2:4] != output.shape[2:4] or grid.device != output.device:
            yv, xv = meshgrid([torch.arange(hsize), torch.arange(wsize)])
            grid = torch.stack((xv, yv), 2).view(1, 1, hsize, wsize, 2).to(output.device, output.dtype)
            self.grids[k] = grid
        output = output.view(batch_size, 1, n_ch, hsize, wsize)
        output = output.permute(0, 1, 3, 4, 2).reshape(batch_size, hsize * wsize, -1)
        grid = grid.view(1, -1, 2)
        output[..., :2] = (output[..., :2] + grid) * stride
        output[..., 2:4] = torch.exp(output[..., 2:4]) * stride
        return output, grid

    YOLOXHead.get_output_and_grid = get_output_and_grid

    # Các chỗ khác (bboxes_iou, decode_outputs) gọi x.type("torch.mps.FloatTensor"): đổi thành .to(dtype) giữ thiết bị.
    orig_type = torch.Tensor.type
    mps_types = {"torch.mps.FloatTensor": torch.float32, "torch.mps.HalfTensor": torch.float16,
                 "torch.mps.LongTensor": torch.int64, "torch.mps.BoolTensor": torch.bool}

    def type_(self, dtype=None, non_blocking=False, **kw):
        if isinstance(dtype, str) and dtype in mps_types:
            return self.to(mps_types[dtype])
        return orig_type(self, dtype, non_blocking, **kw) if dtype is not None else orig_type(self)

    torch.Tensor.type = type_


def build_model(weights: Path = WEIGHTS_DIR / "yolox_tiny.pth"):
    from yolox.exp.default.yolox_tiny import Exp

    exp = Exp()
    model = exp.get_model()
    ckpt = torch.load(weights, map_location="cpu", weights_only=True)
    model.load_state_dict(ckpt["model"])
    return model


class Teacher:
    """Thầy gán nhãn giả. "tiny": YOLOX-Tiny COCO ONNX ở 416 (như 0.2.0). "l": YOLOX-L COCO (Apache-2.0, trọng số
    Megvii yolox_l.pth) chạy torch ở --teacher-size (mặc định 960): thấy người ngồi trên xe nhỏ và xe ở xa tốt hơn nhiều."""

    def __init__(self, kind="tiny", size=960, device="cpu"):
        from apgr.common import MODELS_DIR

        self.kind, self.size = kind, size
        if kind == "tiny":
            import onnxruntime as ort

            self.sess = ort.InferenceSession(str(MODELS_DIR / "yolox-tiny-coco" / "0.1.0-fp32" / "model.onnx"),
                                             providers=["CPUExecutionProvider"])
        else:
            from yolox.exp.default.yolox_l import Exp

            patch_yolox_for_mps()
            self.dev = torch.device(device)
            m = Exp().get_model()
            m.load_state_dict(torch.load(WEIGHTS_DIR / "yolox_l.pth", map_location="cpu", weights_only=True)["model"])
            m.head.decode_in_inference = False  # giải mã trên CPU: decode_outputs của YOLOX tạo lưới trên CPU
            self.model = m.to(self.dev).eval()

    @torch.no_grad()
    def __call__(self, img, class_ids=(0, 1, 2, 3), conf=0.25):
        from apgr.common import letterbox, nms_postprocess, yolox_tensor

        if self.kind == "tiny":
            lb_img, lb = letterbox(img)
            raw = self.sess.run(None, {"images": yolox_tensor(lb_img)})[0]
        else:
            lb_img, lb = letterbox(img, self.size)
            out = self.model(torch.from_numpy(yolox_tensor(lb_img)).to(self.dev)).float().cpu()
            raw = self.model.head.decode_outputs(out, dtype="torch.FloatTensor").numpy()
        dets = nms_postprocess(raw, lb, conf_thr=conf, class_ids=list(class_ids))
        return [{**t, "b": [t["x1"], t["y1"], t["x2"], t["y2"]]} for t in dets]


# --- chuẩn bị dữ liệu ---------------------------------------------------------------------------
def iou(a, b):
    ix = max(0.0, min(a[2], b[2]) - max(a[0], b[0]))
    iy = max(0.0, min(a[3], b[3]) - max(a[1], b[1]))
    inter = ix * iy
    u = (a[2] - a[0]) * (a[3] - a[1]) + (b[2] - b[0]) * (b[3] - b[1]) - inter
    return inter / u if u > 0 else 0.0


def to_coco_style(gt, dets, n_pseudo, rider_classes=(3,), trim_rider=False):
    """Hộp xe hai bánh GT (HELMET, BMD-45) bao cả người ngồi trên; runtime và COCO chỉ khoanh xe. Nếu thầy có hộp
    cùng lớp nằm trong GT (phủ >= 60% hộp thầy, đáy gần đáy GT) thì dùng hộp thầy; không thì giữ GT (thường là xe
    nhỏ thầy bỏ sót). Sau đó thêm nhãn giả: người >= 0,3; xe đạp, ô tô >= 0,5; xe máy >= 0,6 và không trùng GT.
    gt: [[lớp, x1, y1, x2, y2]], dets: kết quả thầy có khóa "b" (xyxy cùng hệ tọa độ)."""
    boxes, used = [], set()
    for g in gt:
        if g[0] not in rider_classes:
            boxes.append(g)
            continue
        gh = g[4] - g[2]
        best = None
        for k, d in enumerate(dets):
            if d["class_id"] != g[0] or k in used:
                continue
            b = d["b"]
            ix = max(0.0, min(b[2], g[3]) - max(b[0], g[1]))
            iy = max(0.0, min(b[3], g[4]) - max(b[1], g[2]))
            ioa = ix * iy / max((b[2] - b[0]) * (b[3] - b[1]), 1e-6)
            if ioa >= 0.6 and abs(b[3] - g[4]) <= 0.2 * gh and (best is None or d["score"] > dets[best]["score"]):
                best = k
        if best is not None:
            used.add(best)
            boxes.append([g[0], *dets[best]["b"]])
            n_pseudo["rider_box_to_coco_style"] += 1
        elif trim_rider:
            # Thầy không thấy xe nhưng thấy người ngồi trong hộp: cắt phần trên, bắt đầu từ ~hông người (như hộp COCO).
            ps = [d["b"] for d in dets if d["class_id"] == 0 and g[1] <= (d["b"][0] + d["b"][2]) / 2 <= g[3]
                  and d["b"][1] < g[2] + 0.3 * gh and d["b"][3] > g[2] + 0.4 * gh]
            if ps:
                p = max(ps, key=lambda b: (b[2] - b[0]) * (b[3] - b[1]))
                y1 = min(max(g[2], p[1] + 0.45 * (p[3] - p[1])), g[4] - 0.35 * gh)
                boxes.append([g[0], g[1], y1, g[3], g[4]])
                n_pseudo["rider_box_trimmed"] += 1
            else:
                boxes.append(g)
                n_pseudo["rider_box_kept"] += 1
        else:
            boxes.append(g)
    labelled = {c for c, *_ in gt}
    for k, d in enumerate(dets):
        b = d["b"]
        # Người: ngưỡng 0,3 (không phải 0,5). Ngưỡng cao làm người ngồi trên xe/đứng cạnh xe mà thầy chỉ chấm
        # 0,3-0,5 thành mẫu nền, mô hình học sót người (lần 3: mất người chủ đứng cạnh xe, DS02 giảm 24% hộp người).
        if k in used or d["score"] < (0.3 if d["class_id"] == 0 else 0.5):
            continue
        if d["class_id"] != 0 and d["class_id"] in labelled - {3}:
            # tập có nhãn đủ cho lớp này (BMD-45 có mọi loại xe): không thêm nhãn giả trùng GT
            if any(iou(b, g[1:]) >= 0.3 for g in gt):
                continue
            if d["class_id"] != 3 and d["score"] < 0.7:
                continue
        if d["class_id"] == 3 and (d["score"] < 0.6 or any(iou(b, g[1:]) >= 0.3 for g in gt)):
            continue
        boxes.append([d["class_id"], *b])
        n_pseudo[d["class_id"]] += 1
    return boxes


def prepare(args) -> None:
    teacher = Teacher(args.teacher, args.teacher_size, args.device)
    sets = {r["video_id"]: r["Set"] for r in csv.DictReader(open(HELMET / "data_split.csv"))}
    items = {"training": [], "validation": []}
    CACHE.mkdir(parents=True, exist_ok=True)
    clips = sorted(p for p in (HELMET / "frames").iterdir() if sets.get(p.name) in items)
    n_pseudo = defaultdict(int)
    for ci, clip in enumerate(clips):
        gts = defaultdict(list)
        for r in csv.DictReader(open(HELMET / "ann" / "annotation" / f"{clip.name}.csv")):
            x, y, w, h = (int(r[k]) for k in "xywh")
            gts[int(r["frame_id"])].append([3, x, y, x + w, y + h])
        for f in sorted(clip.glob("*.jpg"), key=lambda p: int(p.stem)):
            img = cv2.imread(str(f))
            if img is None:
                continue
            s = 960 / img.shape[1]
            small = cv2.resize(img, (960, round(img.shape[0] * s)), interpolation=cv2.INTER_AREA)
            out = CACHE / f"helmet_{clip.name}_{f.stem}.jpg"
            cv2.imwrite(str(out), small, [cv2.IMWRITE_JPEG_QUALITY, 92])
            gt = [[c, x1 * s, y1 * s, x2 * s, y2 * s] for c, x1, y1, x2, y2 in gts.get(int(f.stem), [])]
            dets = [{**d, "b": [v * s for v in d["b"]]} for d in teacher(img)]
            boxes = to_coco_style(gt, dets, n_pseudo)
            items[sets[clip.name]].append({"file": str(out.relative_to(DATA_DIR)), "boxes": boxes, "src": "helmet"})
        if ci % 50 == 0:
            print(f"  {ci}/{len(clips)} clip")
    subset = TRAIN_DIR / "coco_subset.json"
    coco = json.loads(subset.read_text())["items"] if subset.exists() and not args.no_coco else []
    for it in coco:
        items["training"].append({"file": it["file"], "boxes": it["boxes"], "src": "coco"})
    DATASET.write_text(json.dumps({"items": items, "pseudo_labels": dict(n_pseudo), "teacher": args.teacher}) + "\n")
    print(f"OK train={len(items['training'])} (coco {len(coco)}), val={len(items['validation'])}, nhãn giả {dict(n_pseudo)}")


# BMD-45: xe hai bánh -> xe máy (3), xe đạp -> 1, mọi xe 3-4 bánh (kể cả buýt, tải, xe lam) -> ô tô (2).
# Pipeline chỉ cần phân biệt xe máy với xe khác; COCO subset cũng không có nhãn buýt/tải, nên không tách lớp 5/7.
BMD_MAP = {7: 3, 11: 1, **{c: 2 for c in (0, 1, 2, 3, 4, 5, 6, 8, 9, 10, 12)}}


def prepare_bmd45(args) -> None:
    from datasets.bmd45_subset import ROOT, cached, choose

    teacher = Teacher(args.teacher, args.teacher_size, args.device)
    d = json.loads((ROOT / "Train_ann.json").read_text())
    anns = defaultdict(list)
    for a in d["annotations"]:
        anns[a["image_id"]].append(a)
    data = json.loads(DATASET.read_text())
    items = data["items"]
    items["training"] = [it for it in items["training"] if it["src"] != "bmd45"]
    n_pseudo = defaultdict(int)
    chosen = choose("train", args.bmd_train)
    for k, img in enumerate(chosen):
        p = cached("train", img["file_name"])
        if not p.exists():
            continue
        im = cv2.imread(str(p))
        s = im.shape[1] / img["width"]
        gt = []
        for a in anns[img["id"]]:
            if a["category_id"] in BMD_MAP:
                x, y, w, h = (v * s for v in a["bbox"])
                gt.append([BMD_MAP[a["category_id"]], x, y, x + w, y + h])
        dets = teacher(im)  # thầy chạy trên ảnh 960 đã lưu (ảnh gốc 1920 không giữ)
        boxes = to_coco_style(gt, dets, n_pseudo, rider_classes=(1, 3), trim_rider=True)
        items["training"].append({"file": str(p.relative_to(DATA_DIR)), "boxes": boxes, "src": "bmd45"})
        if k % 500 == 0:
            print(f"  bmd45 {k}/{len(chosen)}", flush=True)
    data["pseudo_labels_bmd45"] = dict(n_pseudo)
    data["teacher_bmd45"] = args.teacher
    DATASET.write_text(json.dumps(data) + "\n")
    n = sum(it["src"] == "bmd45" for it in items["training"])
    print(f"OK bmd45 {n} ảnh, nhãn giả {dict(n_pseudo)}")


# --- dataset huấn luyện ---------------------------------------------------------------------------
class DetDataset(torch.utils.data.Dataset):
    def __init__(self, items, train=True, size=YOLOX_INPUT, occlude_prob=0.0, ir_prob=0.0, min_scale=0.3):
        self.items, self.train, self.size = items, train, size
        self.occlude_prob, self.ir_prob, self.min_scale = occlude_prob, ir_prob, min_scale

    def __len__(self):
        return len(self.items)

    def __getitem__(self, i):
        it = self.items[i]
        img = cv2.imread(str(DATA_DIR / it["file"]))
        boxes = np.array([b[1:] for b in it["boxes"]], np.float32).reshape(-1, 4)
        cls = np.array([b[0] for b in it["boxes"]], np.float32)
        h, w = img.shape[:2]
        rng = random.Random() if self.train else random.Random(i)
        if self.train and rng.random() < 0.2 and len(boxes):
            # cắt phóng to quanh một vật thể (xe gần camera)
            cx, cy = boxes[rng.randrange(len(boxes))][[0, 2]].mean(), boxes[rng.randrange(len(boxes))][[1, 3]].mean()
            cw, ch = w * rng.uniform(0.4, 0.8), h * rng.uniform(0.4, 0.8)
            x0 = int(np.clip(cx - cw / 2, 0, w - cw))
            y0 = int(np.clip(cy - ch / 2, 0, h - ch))
            img = img[y0:y0 + int(ch), x0:x0 + int(cw)]
            boxes = boxes - [x0, y0, x0, y0]
            h, w = img.shape[:2]
        if self.train and rng.random() < self.occlude_prob:
            img, boxes, cls = paste_occluders(img, boxes, cls, rng)
        if self.train and rng.random() < self.ir_prob:
            img = ir_night(img, rng, strength=rng.uniform(0.5, 1.0))
        scale = rng.uniform(self.min_scale, 1.0) if self.train and rng.random() < 0.6 else 1.0
        r = min(self.size / h, self.size / w) * scale
        nw, nh = max(int(w * r), 1), max(int(h * r), 1)
        canvas = np.full((self.size, self.size, 3), YOLOX_PAD_VALUE, np.uint8)
        resized = cv2.resize(img, (nw, nh), interpolation=cv2.INTER_LINEAR)
        ox = oy = 0
        if self.train and scale < 1.0:  # đặt ngẫu nhiên, runtime luôn trên-trái nhưng vị trí không quan trọng
            ox, oy = rng.randrange(self.size - nw + 1), rng.randrange(self.size - nh + 1)
        canvas[oy:oy + nh, ox:ox + nw] = resized
        b = boxes * r + [ox, oy, ox, oy]
        b[:, [0, 2]] = b[:, [0, 2]].clip(ox, ox + nw)
        b[:, [1, 3]] = b[:, [1, 3]].clip(oy, oy + nh)
        if self.train:
            if rng.random() < 0.5:
                canvas = canvas[:, ::-1].copy()
                b[:, [0, 2]] = self.size - b[:, [2, 0]]
            hsv = cv2.cvtColor(canvas, cv2.COLOR_BGR2HSV).astype(np.float32)
            hsv[..., 0] = (hsv[..., 0] + rng.uniform(-5, 5)) % 180
            hsv[..., 1] *= rng.uniform(0.6, 1.4)
            hsv[..., 2] *= rng.uniform(0.6, 1.4)
            canvas = cv2.cvtColor(hsv.clip(0, 255).astype(np.uint8), cv2.COLOR_HSV2BGR)
            if rng.random() < 0.15:
                canvas = cv2.GaussianBlur(canvas, (3, 3), 0)
        keep = ((b[:, 2] - b[:, 0]) >= 2) & ((b[:, 3] - b[:, 1]) >= 2)
        b, c = b[keep], cls[keep]
        t = np.zeros((MAX_LABELS, 5), np.float32)
        n = min(len(b), MAX_LABELS)
        t[:n, 0] = c[:n]
        t[:n, 1] = (b[:n, 0] + b[:n, 2]) / 2
        t[:n, 2] = (b[:n, 1] + b[:n, 3]) / 2
        t[:n, 3] = b[:n, 2] - b[:n, 0]
        t[:n, 4] = b[:n, 3] - b[:n, 1]
        x = torch.from_numpy(np.ascontiguousarray(canvas.transpose(2, 0, 1))).float()
        return x, torch.from_numpy(t)


class Ema:
    def __init__(self, model, decay=0.9998):
        self.ema = copy.deepcopy(model).eval()
        self.decay, self.updates = decay, 0
        for p in self.ema.parameters():
            p.requires_grad_(False)

    @torch.no_grad()
    def update(self, model):
        self.updates += 1
        d = self.decay * (1 - math.exp(-self.updates / 2000))
        msd = model.state_dict()
        for k, v in self.ema.state_dict().items():
            if v.dtype.is_floating_point:
                v.mul_(d).add_(msd[k].detach(), alpha=1 - d)


def train(args) -> None:
    patch_yolox_for_mps()
    torch.manual_seed(0)
    random.seed(0)
    dev = torch.device(args.device)
    data = json.loads(DATASET.read_text())["items"]
    train_items = data["training"] + [it for it in data["training"] if it["src"] == "coco"] * (args.coco_repeat - 1)
    train_items += [it for it in data["training"] if it["src"] == "bmd45"] * (args.bmd_repeat - 1)
    ds = DetDataset(train_items, train=True, occlude_prob=args.occlude_prob, ir_prob=args.ir_prob,
                    min_scale=args.min_scale)
    dl = torch.utils.data.DataLoader(ds, batch_size=args.batch, shuffle=True, num_workers=args.workers,
                                     drop_last=True, persistent_workers=args.workers > 0)
    model = build_model(Path(args.init) if args.init else WEIGHTS_DIR / "yolox_tiny.pth").to(dev).train()
    ema = Ema(model)
    pg_bn, pg_w, pg_b = [], [], []
    for _, m in model.named_modules():
        if hasattr(m, "bias") and isinstance(m.bias, torch.nn.Parameter):
            pg_b.append(m.bias)
        if isinstance(m, torch.nn.BatchNorm2d):
            pg_bn.append(m.weight)
        elif hasattr(m, "weight") and isinstance(m.weight, torch.nn.Parameter):
            pg_w.append(m.weight)
    base_lr = args.lr * args.batch / 64
    opt = torch.optim.SGD(pg_bn, lr=base_lr, momentum=0.9, nesterov=True)
    opt.add_param_group({"params": pg_w, "weight_decay": 5e-4})
    opt.add_param_group({"params": pg_b})
    iters = args.epochs * len(dl)
    warm = len(dl)
    step = 0
    log = []
    t0 = time.time()
    for ep in range(args.epochs):
        model.train()
        sums = defaultdict(float)
        for x, t in dl:
            lr = base_lr * (step / warm) ** 2 if step < warm else \
                0.05 * base_lr + 0.5 * 0.95 * base_lr * (1 + math.cos(math.pi * (step - warm) / max(iters - warm, 1)))
            for g in opt.param_groups:
                g["lr"] = lr
            out = model(x.to(dev), t.to(dev))
            opt.zero_grad()
            out["total_loss"].backward()
            opt.step()
            ema.update(model)
            step += 1
            for k, v in out.items():
                sums[k] += float(v)
            if args.max_iters and step >= args.max_iters:
                break
            if step % 50 == 0:
                print(f"ep {ep + 1} it {step}/{iters} lr {lr:.5f} loss {float(out['total_loss']):.3f} "
                      f"({(time.time() - t0) / 60:.1f} phút)", flush=True)
        rec = {"epoch": ep + 1, **{k: round(v / len(dl), 4) for k, v in sums.items()}, "minutes": round((time.time() - t0) / 60, 1)}
        log.append(rec)
        print(rec, flush=True)
        TRAIN_DIR.mkdir(parents=True, exist_ok=True)
        torch.save({"model": ema.ema.state_dict(), "epoch": ep + 1, "args": vars(args), "log": log}, args.out)
    print(f"OK {args.out}")


def main() -> None:
    global DATASET
    ap = argparse.ArgumentParser()
    ap.add_argument("cmd", choices=["prepare", "prepare-bmd45", "train"])
    ap.add_argument("--epochs", type=int, default=12)
    ap.add_argument("--batch", type=int, default=32)
    ap.add_argument("--lr", type=float, default=0.01)
    ap.add_argument("--workers", type=int, default=8)
    ap.add_argument("--coco-repeat", type=int, default=1, help="lặp ảnh COCO để giảm quên lớp kiểu COCO")
    ap.add_argument("--out", default=str(OUT_WEIGHTS))
    ap.add_argument("--no-coco", action="store_true", help="chỉ HELMET (thử nhanh)")
    ap.add_argument("--max-iters", type=int, default=0, help="dừng sớm (thử nhanh)")
    ap.add_argument("--init", default="", help="khởi tạo từ checkpoint khác (vd. data/train/yolox_tiny_apg_v4.pth)")
    ap.add_argument("--dataset", default=str(DATASET), help="file danh sách ảnh + nhãn (prepare ghi, train đọc)")
    ap.add_argument("--teacher", choices=["tiny", "l"], default="tiny", help="thầy nhãn giả (prepare, prepare-bmd45)")
    ap.add_argument("--teacher-size", type=int, default=960)
    ap.add_argument("--bmd-train", type=int, default=3000)
    ap.add_argument("--bmd-repeat", type=int, default=1)
    ap.add_argument("--occlude-prob", type=float, default=0.0, help="xác suất dán tấm che lên xe máy (bãi xe dày)")
    ap.add_argument("--ir-prob", type=float, default=0.0, help="xác suất đổi ảnh sang giả lập đêm IR")
    ap.add_argument("--min-scale", type=float, default=0.3, help="hệ số thu nhỏ nhỏ nhất (xe ở xa)")
    ap.add_argument("--device", default="mps" if torch.backends.mps.is_available() else "cpu")
    args = ap.parse_args()
    DATASET = Path(args.dataset)
    {"prepare": prepare, "prepare-bmd45": prepare_bmd45, "train": train}[args.cmd](args)


if __name__ == "__main__":
    main()
