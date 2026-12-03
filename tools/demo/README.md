# tools/demo: GIF demo và ảnh social preview

Dựng lại `docs/media/demo.gif`, `demo.mp4`, `demo-en.gif`, `demo-en.mp4` và `social-preview.png`.

- `scene.js`: cảnh bãi xe **mô phỏng** nhìn từ trên xuống, vẽ bằng SVG. Không có ảnh camera, khuôn mặt hay biển số.
  Bố cục khớp màn quầy ở chế độ mock (ô A1…A6, phiếu 047…050).
- `record-demo.mjs`: quay cảnh mô phỏng, rồi quay **màn quầy thật** (`web/`, chế độ `?mock=1`) bằng Playwright,
  thêm chú thích và ghép thành GIF/MP4 bằng ffmpeg.
- `social-preview.mjs`: ảnh 1280×640 cho GitHub.

```bash
# cửa sổ 1
cd web && npm ci && npm run dev
# cửa sổ 2
cd tools/demo && npm install && npx playwright install chromium
npm run gif       # cần ffmpeg trong PATH
npm run social
```

Khung hình tạm nằm ở `artifacts/demo-frames/` (đã bỏ qua trong git). Đổi địa chỉ web bằng `APG_WEB=http://...`.

Giữ nguyên tắc: GIF/video quảng bá chỉ dùng cảnh vẽ hoặc dữ liệu mock, hoặc cảnh quay có sự đồng ý và đã che mặt, biển số.
