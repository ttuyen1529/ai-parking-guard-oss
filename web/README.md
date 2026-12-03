# web (TUY-110)

Giao diện web của AI Parking Guard: **Preact + TypeScript + Vite + CSS thuần**, tiếng Việt trước, nhẹ cho tablet/điện thoại Android cũ (build `es2017`, ~30 KB gzip JS chính, không tải font hay thư viện ngoài lúc chạy).

Nguồn chuẩn: [docs/ui-ux](../docs/ui-ux/ai-parking-guard-ui-ux.md) cho màn hình, [docs/tech/06](../docs/tech/06-du-lieu-va-api.md) cho tên trường và API (06 thắng khi khác nhau).

## Chạy

```bash
cd web
npm install
npm run dev          # http://localhost:5173/counter, chạy với mock API ngay trong trình duyệt
npm run dev:edge     # chuyển /api và WebSocket tới apg-edge thật (mặc định 127.0.0.1:8640, đổi bằng APG_EDGE=...)
npm test             # vitest: reducer WebSocket, client (Idempotency-Key, lỗi), chuỗi tiếng Việt
npm run build        # tsc + vite build → web/dist (Apg.Edge chép vào wwwroot lúc đóng gói, docs/tech/09)
```

Bản build gọi API thật. Thêm `?mock=1` vào URL để demo bằng mock mà không cần edge (`?mock=0` để tắt).
Với mock: thanh **Mô phỏng** ở góc phải dưới tạo cảnh báo cứng/mềm, ngoài giờ, "Minh nhận", rút camera, đầu ghi mất sự kiện, ngắt WebSocket, chạy thử. Mã ghép thử: `123456`.

## Bề mặt và route

| Route | Màn hình | Ghi chú |
|---|---|---|
| `/counter` | Q-01/Q-02 khi rộng ≥ 900 px; NV-01…NV-06 khi hẹp (điện thoại nhân viên) | Bắt buộc chạm "Bắt đầu trông xe" để mở khóa âm thanh |
| `/pair?code=…` | NV-07 ghép thiết bị | Token lưu `localStorage` (`apg.token`) |
| `/owner` | CQ-01 Hôm nay | |
| `/owner/events` | CQ-02 Sự kiện, dán/sửa nhãn | |
| `/owner/staff` | CQ-04 Nhân viên, thiết bị, mã ghép + QR, thu hồi | QR tải lười (`qrcode-generator`) |
| `/owner/alerts` | CQ-06 Giờ mở cửa, tạm tắt giám sát, chuông | Telegram/Zalo cố ý ẩn (chưa có trong pilot) |
| `/owner/privacy` | CQ-07 Thời gian lưu, biển thông báo | |
| `/owner/system` | CQ-08 Máy chạy, camera, phiên bản | |

Edge cần trả `index.html` cho mọi đường dẫn không phải `/api` (SPA fallback).

## Cấu trúc

```
src/api/types.ts        kiểu theo 06 mục 6.4 (sẽ sinh từ contracts/openapi.json khi có)
src/api/client.ts       REST 6.5: Bearer token, Idempotency-Key gắn theo hành động (bấm 2 lần = 1 khóa)
src/api/transport.ts    HTTP/WebSocket thật, cùng interface với mock
src/store/reduce.ts     áp tin WebSocket 6.6 lên CounterSnapshot (thuần, có test); hở seq → resync
src/store/counter.ts    snapshot + WebSocket, ping 15 s, mất pong 2 lần → "Mất kết nối", backoff 1→30 s
src/mock/edge.ts        mock apg-edge theo hợp đồng, kể cả seq, history 500 tin, mã lỗi, Idempotency-Key
src/i18n/vi.json        mọi chuỗi hiển thị; lý do dịch từ reasons[].rule + code
src/lib/sound.ts        âm theo mức (docs/ui-ux 7.5) bằng WebAudio + rung
src/components/         AlertCard, OutcomePicker, SlotMap, StatusBands...
src/surfaces/           counter/, owner/, pair/
```

## Những điểm hợp đồng 06 chưa chốt (giao diện đang giả định)

1. **Mã lý do `reasons[].code`**: 06 chưa liệt kê. Giao diện dùng `R1.taker_mismatch`, `R1.taker_uncertain`, `R1.taker_match`, `R1.owner_unknown`, `R8.no_door_exit` (`params.window_s`), `R8.door_exit_seen`, `R6.walked_out` (`params.walked_distance_m`), `R5.armed_hours`, `R2.owner_inside`, `STAFF.taker_is_staff`. Mã lạ hiện "Lý do khác (mã)", không vỡ.
2. **`site.updated`**: 06 ghi "Site + StaffMode". Giao diện nhận cả `{...site, staff_mode}` lẫn `{site, staff_mode}`; nên chốt một dạng.
3. **`/metrics/daily`** và **`/settings/privacy`** chưa có hình dạng; xem `DailyMetrics`, `PrivacySettings` trong `types.ts`.
4. **`/auth/me`**: giả định `{role, name, client_id, staff_id, permissions}`.
5. **Ô đỗ trên sơ đồ quầy**: `SlotView` chưa có tọa độ mét nên sơ đồ vẽ dạng lưới theo `depth_order`. Nếu muốn vẽ mặt bằng thật cần thêm `points_ground`.
6. **Bật/tắt từng luật, độ nhạy** (CQ-06): chưa có endpoint, nên hiện chỉ đọc.
7. Thời điểm chuyển `unacknowledged`: 04 mục 4.6 ghi cả "30 s" và "2 phút"; giao diện chỉ hiển thị theo `status` do edge gửi.

## Chưa làm

Lắp đặt LD-01…10 (vẽ vùng, chấm 4 điểm, nghiệm thu), CQ-03 duyệt chạy thử, CQ-05 vẽ vùng che, xuất clip (`POST /media/{id}/export`), xóa dữ liệu (`POST /data/erase`), `en.json`, Playwright e2e với FakeNvr, tự sinh client từ `openapi.json`.
