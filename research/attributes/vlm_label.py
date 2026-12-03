"""Gán nhãn thuộc tính người bằng VLM chạy trên Mac (MLX), làm "thầy" để chưng cất sang mô hình nhỏ (hướng 4).

Chạy bằng venv riêng (mlx-vlm kéo transformers mới, không trộn với .venv):
    uv venv --python 3.12 .venv-vlm && uv pip install --python .venv-vlm/bin/python mlx-vlm
    .venv-vlm/bin/python -m attributes.vlm_label --crops data/attributes/crops.json --out data/attributes/vlm.jsonl

Thầy: Qwen3-VL-8B-Instruct 4-bit (mlx-community, Apache-2.0). Chỉ chạy offline trên máy đội, không vào bộ cài.
Hỏi hẹp, đáp JSON với tập giá trị đóng (theo docs/nghien-cuu-vlm-nho.md mục 7): thuộc tính bền với IR, không hỏi
danh tính, không hỏi mặt. "unknown" được phép và bị bỏ khi huấn luyện trò.
Chạy tiếp được: bỏ qua crop đã có trong --out.
"""

from __future__ import annotations

import argparse
import json
import re
import time
from pathlib import Path

MODEL = "mlx-community/Qwen3-VL-8B-Instruct-4bit"

ATTRS = {
    "headwear": ["none", "helmet", "cap_or_hat", "hood_or_scarf"],
    "outerwear": ["no", "yes"],              # áo khoác/áo gió/áo mưa mặc ngoài
    "sleeve": ["long", "short"],
    "lower": ["trousers", "shorts", "skirt_or_dress"],
    "bag": ["none", "backpack", "shoulder_or_hand_bag"],
    "upper_tone": ["dark", "medium", "light"],  # độ sáng áo, không hỏi màu (IR mất màu)
    "carrying": ["no", "yes"],               # đang cầm/xách đồ (ngoài túi đeo)
}

PROMPT = """You see a crop of one person from a CCTV camera. Describe only what is clearly visible.
Answer with one JSON object and nothing else, using exactly these keys and allowed values:
{schema}
Use "unknown" when the body part is not visible, too small, too blurry, or occluded.
"headwear": what is on the head ("helmet" = motorbike helmet). Bare hair is "none".
"outerwear": "yes" only for a jacket, coat, hoodie, windbreaker or raincoat worn over other clothes;
a shirt, T-shirt, blouse or long-sleeve shirt alone is "no".
"upper_tone": brightness of the main upper-body garment.
"carrying": "yes" if the hands hold an object (phone excluded)."""


def schema() -> str:
    return "\n".join(f'"{k}": {" | ".join(json.dumps(v) for v in vals + ["unknown"])}' for k, vals in ATTRS.items())


def parse(text: str) -> dict | None:
    m = re.search(r"\{.*\}", text, re.S)
    if not m:
        return None
    try:
        d = json.loads(m.group(0))
    except json.JSONDecodeError:
        return None
    return {k: (d.get(k) if d.get(k) in ATTRS[k] else "unknown") for k in ATTRS}


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--crops", required=True, help="JSON: danh sách {id, file} (file tương đối với research/data)")
    ap.add_argument("--out", required=True)
    ap.add_argument("--limit", type=int, default=0)
    ap.add_argument("--model", default=MODEL)
    args = ap.parse_args()

    from mlx_vlm import generate, load
    from mlx_vlm.prompt_utils import apply_chat_template

    data_dir = Path(__file__).resolve().parents[1] / "data"
    crops = json.loads(Path(args.crops).read_text())
    out = Path(args.out)
    done = {json.loads(line)["id"] for line in out.open()} if out.exists() else set()
    todo = [c for c in crops if c["id"] not in done][: args.limit or None]
    model, processor = load(args.model)
    prompt = apply_chat_template(processor, model.config, PROMPT.format(schema=schema()), num_images=1)
    t0 = time.time()
    with out.open("a") as f:
        for k, c in enumerate(todo):
            r = generate(model, processor, prompt, image=[str(data_dir / c["file"])], max_tokens=120, temperature=0.0,
                         verbose=False)
            text = r.text if hasattr(r, "text") else str(r)
            f.write(json.dumps({"id": c["id"], "attrs": parse(text), "raw": text.strip()[:400]}, ensure_ascii=False) + "\n")
            f.flush()
            if k % 50 == 0:
                print(f"  {k}/{len(todo)} {(time.time() - t0) / (k + 1):.2f} s/crop", flush=True)
    print(f"OK {len(todo)} crop -> {out}")


if __name__ == "__main__":
    main()
