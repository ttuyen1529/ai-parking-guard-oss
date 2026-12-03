"""Tăng cường dùng chung cho huấn luyện và đo: giả lập camera đêm hồng ngoại, che khuất.

Camera quán (Ezviz, Hikvision, Dahua) ban đêm bật đèn IR 850 nm và chuyển sang ảnh đơn sắc. So với ảnh ngày:
mất màu, tương phản kiểu khác (vải tối có thể sáng lên), sáng ở giữa và tối dần ra rìa (đèn IR gắn trên camera),
nhiễu hạt lớn, mờ do màn trập chậm, nén mạnh. Không có ảnh IR thật có nhãn nên giả lập các yếu tố này;
đây là chỗ hổng lớn nhất, cần clip IR thật (camera Ezviz ở nhà, khảo sát quán) để kiểm.
"""

from __future__ import annotations

import random

import cv2
import numpy as np


def ir_night(img_bgr: np.ndarray, rng: random.Random | None = None, strength: float = 1.0) -> np.ndarray:
    """Ảnh BGR -> ảnh 3 kênh giống nhau, mô phỏng camera đêm IR. strength 0..1 điều chỉnh độ nặng."""
    rng = rng or random.Random(0)
    h, w = img_bgr.shape[:2]
    b, g, r = cv2.split(img_bgr.astype(np.float32))
    # NIR phản xạ mạnh ở kênh đỏ hơn xanh dương; trộn ngẫu nhiên quanh mức đó thay cho độ sáng chuẩn.
    wr = rng.uniform(0.45, 0.75)
    wg = rng.uniform(0.2, 0.45)
    gray = np.clip(wr * r + wg * g + max(1 - wr - wg, 0.0) * b, 0, 255)
    # tương phản/gamma: IR hay cháy sáng gần camera, đen ở xa
    gamma = rng.uniform(0.8, 1.6)
    gray = 255.0 * (gray / 255.0) ** gamma
    # đèn IR: sáng ở một tâm gần giữa, tối dần ra rìa
    cx, cy = w * rng.uniform(0.3, 0.7), h * rng.uniform(0.3, 0.8)
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
    d = np.sqrt(((xx - cx) / w) ** 2 + ((yy - cy) / h) ** 2)
    fall = 1.0 - strength * rng.uniform(0.3, 0.7) * np.clip(d / 0.8, 0, 1) ** 1.5
    gray = gray * fall * rng.uniform(0.7, 1.15)
    if rng.random() < 0.7 * strength:
        k = rng.choice([3, 5])
        gray = cv2.GaussianBlur(gray, (k, k), 0)
    noise = np.random.default_rng(rng.randrange(1 << 30)).normal(0, rng.uniform(3, 12) * strength, gray.shape)
    gray = np.clip(gray + noise, 0, 255).astype(np.uint8)
    if rng.random() < 0.6:
        q = rng.randint(30, 70)
        gray = cv2.imdecode(cv2.imencode(".jpg", gray, [cv2.IMWRITE_JPEG_QUALITY, q])[1], cv2.IMREAD_GRAYSCALE)
    return cv2.merge([gray, gray, gray])


def to_gray3(img_bgr: np.ndarray) -> np.ndarray:
    g = cv2.cvtColor(img_bgr, cv2.COLOR_BGR2GRAY)
    return cv2.merge([g, g, g])


def paste_occluders(img: np.ndarray, boxes: np.ndarray, cls: np.ndarray, rng: random.Random,
                    n: int = 3, min_visible: float = 0.35) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Che khuất kiểu bãi xe dày: dán bản sao một xe khác (hoặc mảng nhiễu/màu) đè lên một phần xe máy.

    Hộp bị che giữ nhãn nếu phần còn thấy >= min_visible (đúng như quán: xe sau bị xe trước che, vẫn cần phát hiện);
    che quá nhiều thì bỏ hộp. Hộp dán (nếu là xe) được thêm làm nhãn mới, như xe đỗ phía trước.
    """
    if not len(boxes):
        return img, boxes, cls
    img = img.copy()
    h, w = img.shape[:2]
    out_b, out_c = [list(b) for b in boxes], list(cls)
    vis = np.ones((h, w), bool)
    masks = []
    moto = [i for i, c in enumerate(cls) if c == 3]
    for _ in range(rng.randint(1, n)):
        if not moto:
            break
        t = boxes[rng.choice(moto)]
        tw, th = t[2] - t[0], t[3] - t[1]
        if tw < 6 or th < 6:
            continue
        src_i = rng.choice(moto)
        s = boxes[src_i]
        sw, sh = int(s[2] - s[0]), int(s[3] - s[1])
        # cỡ tấm che ~ cỡ xe đích; đặt lệch để che 30-70% xe đích, thường từ phía dưới/bên
        scale = rng.uniform(0.8, 1.2) * th / max(sh, 1)
        pw, ph = max(int(sw * scale), 4), max(int(sh * scale), 4)
        ox = int(t[0] + rng.uniform(-0.6, 0.6) * tw)
        oy = int(t[1] + rng.uniform(0.2, 0.7) * th)
        x0, y0 = max(ox, 0), max(oy, 0)
        x1, y1 = min(ox + pw, w), min(oy + ph, h)
        if x1 - x0 < 4 or y1 - y0 < 4:
            continue
        sx0, sy0 = max(int(s[0]), 0), max(int(s[1]), 0)
        src = img[sy0:min(int(s[3]), h), sx0:min(int(s[2]), w)]
        if rng.random() < 0.7 and src.shape[0] >= 4 and src.shape[1] >= 4:
            patch = cv2.resize(src, (pw, ph))
            img[y0:y1, x0:x1] = patch[y0 - oy:y1 - oy, x0 - ox:x1 - ox]
            new = [3, ox, oy, ox + pw, oy + ph]
        else:
            col = np.array([rng.randrange(256) for _ in range(3)], np.uint8)
            img[y0:y1, x0:x1] = col
            new = None
        vis[y0:y1, x0:x1] = False
        masks.append(new)
    keep_b, keep_c = [], []
    for b, c in zip(out_b, out_c):
        x0, y0, x1, y1 = (int(round(v)) for v in b)
        x0, y0, x1, y1 = max(x0, 0), max(y0, 0), min(x1, w), min(y1, h)
        area = max((x1 - x0) * (y1 - y0), 1)
        if x1 > x0 and y1 > y0 and vis[y0:y1, x0:x1].sum() / area >= min_visible:
            keep_b.append(b)
            keep_c.append(c)
    for m in masks:
        if m is not None:
            mb = [max(m[1], 0), max(m[2], 0), min(m[3], w), min(m[4], h)]
            if mb[2] - mb[0] >= 4 and mb[3] - mb[1] >= 4:
                keep_b.append(mb)
                keep_c.append(3)
    return img, np.array(keep_b, np.float32).reshape(-1, 4), np.array(keep_c, np.float32)
