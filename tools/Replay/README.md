# apg-replay

Chạy lại kịch bản qua engine MVP-1 (ô đỗ → vé → lượt rời → đếm người ra cửa → chấm điểm R1/R6/R8/R5 → cảnh báo)
với đồng hồ giả, để chỉnh luật mà không cần camera (docs/tech/04 mục 4.8).

```bash
source env.sh
dotnet run --project tools/Replay -- tools/Replay/scenarios                 # mọi kịch bản, in dòng thời gian
dotnet run --project tools/Replay -- tools/Replay/scenarios --quiet         # chỉ tổng kết
dotnet run --project tools/Replay -- tools/Replay/scenarios --set ThetaLow=0.3 --set R8NoExit=0.3
```

`--set` đổi tham số của `DepartureScorer` (ThetaLow, ThetaHigh, R1Strong, R1Gray, R1Match, R1Unknown, R6Walked,
R8NoExit, R8ExitSeen, Staff, R2Inside, R5Multiplier, NoticeAt, AlertAt, CriticalAt). Mã thoát 1 khi có kịch bản trượt
dòng `expect`, nên dùng được làm kiểm thử hồi quy khi đổi trọng số. Các kịch bản cũng chạy trong `Apg.Core.Tests`.

## Định dạng kịch bản (.jsonl)

Mỗi dòng một đối tượng JSON, dòng bắt đầu bằng `//` là ghi chú. Toạ độ là mét trên mặt đất, `at` là giây từ đầu.

| `type` | Trường | Ý nghĩa |
|---|---|---|
| `layout` (dòng đầu) | `camera_id`, `fps`, `slots[{id, polygon}]`, `exits[{id, a, b, out}]`, `door_lines`, `door_rules[{camera_id, rule_id, out}]` | Hình học camera. `out` của vạch: `right` = pháp tuyến (-dy, dx), như quy ước ở 06 |
| `appear` / `move` / `disappear` | `track`, `kind` (vehicle/person), `pos`, `to`, `seconds` | Dựng chuyển động; runner tự nội suy và phát khung theo `fps` |
| `hint` | `track`, `owner_sim`, `staff`, `ridden_within_s`, `walked_m` | Thay cho đầu ra ReID/nhân viên (chưa có apg-vision) |
| `nvr` | `camera`, `kind`, `rule`, `dir` (a_to_b/b_to_a), `target` | Sự kiện đầu ghi, dùng cho đếm cửa |
| `armed`, `staff_mode`, `door_healthy` | `value` | Ngoài giờ, chế độ xếp xe, camera cửa khỏe |
| `expect` | `departures`, `decisions{silent,notice,alert,critical}`, `tickets_lost`, `door_exits` | Kết quả mong đợi |

Khi có apg-vision, bước kế là ghi track thật đã chiếu ra mét thành cùng định dạng để phát lại dữ liệu quán pilot.
