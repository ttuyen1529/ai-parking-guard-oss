"""Dựng clip tổng hợp có kịch bản để chạy apg-vision từ video tới cảnh báo khi chưa có camera quán.

    .venv/bin/python -m datasets.synth_clip            # research/data/clips/synth/{nguoi-la,chu-lay}.mp4

Nền xám có nhiễu (không có vật thể), dán crop thật từ ảnh tham chiếu COCO (research/reference/images, CC BY 2.0):
xe máy 000000338219, chủ xe 000000011149, người lạ 000000147740. Nhìn gần như thẳng từ trên xuống: 80 px = 1 m,
khớp layout tools/Replay/vision/synth-layout.json (4 điểm hiệu chỉnh, ô A1, vạch ra ở đáy khung).

Kịch bản (giây), cửa quán ở mép trái (vạch cửa x = 0,5 m):
  0-15     xe đỗ ở ô A1, chủ đứng cạnh (15 s sau khi mở vé, ReID lấy embedding chủ)
  15-22    chủ đi vào quán (qua vạch cửa theo hướng vào)
  nguoi-la 220-224 người lạ tới từ lòng đường bên phải; không ai từ trong quán ra
  chu-lay  216-224 chủ từ trong quán ra (qua vạch cửa theo hướng ra) tới xe
  226-233  người dắt xe đi xuống, vượt vạch ra, ra khỏi khung (xe đã đỗ ~3,8 phút nên R8 có hiệu lực)
Không phải dữ liệu thật: chỉ để kiểm đường ống (khung → detector → tracker → ô/vé → lượt rời → điểm → cảnh báo).
"""

from __future__ import annotations

import subprocess

import cv2
import numpy as np

from apgr.common import DATA_DIR, REFERENCE_DIR

W, H, FPS, SECONDS = 960, 540, 10, 245
OUT = DATA_DIR / "clips" / "synth"


def crop(img_id: str, box, width: int) -> np.ndarray:
    img = cv2.imread(str(REFERENCE_DIR / "images" / f"000000{img_id}.jpg"))
    x1, y1, x2, y2 = box
    c = img[y1:y2, x1:x2]
    h = round(c.shape[0] * width / c.shape[1])
    return cv2.resize(c, (width, h), interpolation=cv2.INTER_AREA)


def lerp(t, keys):
    """keys: [(t, x, y), ...] tuyến tính từng đoạn; trước/sau thì giữ đầu/cuối. None = không hiện."""
    if t < keys[0][0] or t > keys[-1][0]:
        return None
    for (t0, x0, y0), (t1, x1, y1) in zip(keys, keys[1:]):
        if t0 <= t <= t1:
            a = 0 if t1 == t0 else (t - t0) / (t1 - t0)
            return x0 + a * (x1 - x0), y0 + a * (y1 - y0)
    return keys[-1][1:]


def paste(frame, sprite, foot):
    """Đặt sprite sao cho điểm giữa cạnh đáy ở foot (x, y); cắt phần ra ngoài khung."""
    if foot is None:
        return
    h, w = sprite.shape[:2]
    x, y = int(round(foot[0] - w / 2)), int(round(foot[1] - h))
    fx1, fy1, fx2, fy2 = max(x, 0), max(y, 0), min(x + w, W), min(y + h, H)
    if fx1 >= fx2 or fy1 >= fy2:
        return
    frame[fy1:fy2, fx1:fx2] = sprite[fy1 - y:fy2 - y, fx1 - x:fx2 - x]


def render(name: str, taker: np.ndarray, from_door: bool) -> None:
    bike = crop("338219", (12, 80, 523, 535), 150)          # ~1,9 m ngang
    owner = crop("011149", (427, 3, 499, 303), 40)          # ~150 px cao
    rng = np.random.default_rng(7)
    bg = np.clip(rng.normal(112, 10, (H, W, 3)), 0, 255).astype(np.uint8)
    bg = cv2.GaussianBlur(bg, (3, 3), 0)

    bike_k = [(0, 480, 230), (226, 480, 230), (233, 480, 560), (240, 480, 900)]
    owner_k = [(0, 572, 232), (15, 572, 232), (22, -60, 150)]
    approach = [(216, -60, 150), (224, 572, 232)] if from_door else [(220, 1010, 240), (224, 572, 232)]
    taker_k = [*approach, (226, 572, 232), (233, 572, 562), (240, 572, 900)]

    OUT.mkdir(parents=True, exist_ok=True)
    path = OUT / f"{name}.mp4"
    ff = subprocess.Popen(["ffmpeg", "-v", "error", "-y", "-f", "rawvideo", "-pix_fmt", "bgr24", "-s", f"{W}x{H}",
                           "-r", str(FPS), "-i", "pipe:0", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-crf", "20",
                           str(path)], stdin=subprocess.PIPE)
    for k in range(SECONDS * FPS):
        t = k / FPS
        f = bg.copy()
        paste(f, bike, lerp(t, bike_k))
        paste(f, owner, lerp(t, owner_k))
        paste(f, taker, lerp(t, taker_k))
        ff.stdin.write(f.tobytes())
    ff.stdin.close()
    ff.wait()
    print("OK", path)


def main() -> None:
    stranger = crop("147740", (546, 99, 640, 480), 40)
    render("nguoi-la", stranger, from_door=False)
    render("chu-lay", crop("011149", (427, 3, 499, 303), 40), from_door=True)


if __name__ == "__main__":
    main()
