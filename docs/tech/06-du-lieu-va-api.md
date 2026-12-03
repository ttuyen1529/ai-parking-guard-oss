# 06. Lưu trữ, mô hình dữ liệu và API

> Tài liệu này là **hợp đồng giữa edge và giao diện** (màn hình quầy, cài đặt, app chủ quán). Luồng UI/UX dựa vào đây để vẽ màn hình. Mọi thay đổi trường hoặc endpoint phải cập nhật file này trước, rồi sinh lại `contracts/openapi.json` trong repo (từ các record C# của ASP.NET Core). Đổi runtime sang .NET không làm đổi hợp đồng này.

## 6.1 Quy ước chung

| Hạng mục | Quy ước |
|---|---|
| Địa chỉ | `http://<ip-máy-quán>:8640/api/v1`. Tray dùng `127.0.0.1` |
| Định dạng | JSON UTF-8, tên trường `snake_case` (phía C# dùng `JsonNamingPolicy.SnakeCaseLower`, enum ghi dạng chuỗi `snake_case`) |
| Thời gian | ISO 8601 có múi giờ, ví dụ `2026-12-20T23:14:05+07:00`. Múi giờ quán lưu ở `site.timezone` (mặc định `Asia/Ho_Chi_Minh`) |
| ID | ULID có tiền tố: `cam_`, `dev_`, `zone_`, `tkt_`, `dep_`, `inc_`, `alt_`, `med_`, `stf_`, `cli_` |
| Phân trang | `?limit=50&cursor=<opaque>`, trả `{ "items": [...], "next_cursor": "..." | null }` |
| Chống bấm trùng | Mọi `POST` thay đổi dữ liệu nhận header `Idempotency-Key` (UUID do client sinh). Edge nhớ khóa 24 giờ; gửi lại cùng khóa trả về đúng kết quả lần đầu, không tạo bản ghi mới |
| Lỗi | HTTP status + `{ "error": { "code": "camera_not_found", "message": "…", "details": {} } }` |
| Phiên bản | Tiền tố `/api/v1`. Thêm trường là thay đổi tương thích; đổi/xóa trường cần `/api/v2` |
| Ảnh, clip | Không trả nhị phân trong JSON. Trả `MediaRef` có `url` đã ký, hết hạn sau 15 phút, dùng thẳng được trong `<img>` và `<video>` |
| Văn bản hiển thị | API trả mã (`code`) và tham số; giao diện tự dịch. Riêng `alert.title` có sẵn bản tiếng Việt để tray/Telegram dùng |

## 6.2 Xác thực, ghép thiết bị và vai trò

```mermaid
sequenceDiagram
  participant I as Người cài (trên chính PC)
  participant E as apg-edge
  participant P as Điện thoại / tablet
  I->>E: POST /auth/bootstrap (chỉ từ 127.0.0.1, chỉ lần đầu)
  E-->>I: token chủ quán
  I->>E: POST /auth/pairing-codes {role: staff, kind: counter}
  E-->>I: mã 6 số + QR (hết hạn 10 phút)
  P->>E: quét QR → POST /auth/pair {code, device_name, kind}
  E-->>P: token thiết bị (lưu ở localStorage)
  P->>E: mọi request: Authorization: Bearer <token>
```

| Vai trò | Được làm |
|---|---|
| `owner` | Tất cả: cài đặt, lịch, nhân viên, xem và xuất clip, xóa dữ liệu, ghép/thu hồi thiết bị |
| `staff` | Màn hình quầy: xem vé và cảnh báo, phản hồi, bật chế độ xếp xe, bật "quán đang vắng", xem clip của cảnh báo |
| `installer` | Cài đặt thiết bị, vùng, hiệu chỉnh, nghiệm thu. Tự hết hạn 24 giờ sau khi kết thúc nghiệm thu |
| `tray` | Chỉ nhận WebSocket và gọi `ack` |

Token là chuỗi ngẫu nhiên 32 byte; DB chỉ lưu hash SHA-256. WebSocket nhận token qua `?token=` vì trình duyệt không gửi header cho WebSocket.

**Giới hạn đã biết:** MVP chạy HTTP thường trong LAN (không có chứng chỉ hợp lệ cho IP nội bộ), nên PWA không có service worker và không có push khi tắt màn hình. Push nền để cho app Android (P2). Phương án HTTPS nội bộ (chứng chỉ cấp qua cloud cho tên miền riêng mỗi quán) để P3.

## 6.3 Lược đồ dữ liệu (SQLite)

```mermaid
erDiagram
  site ||--o{ schedule_rule : has
  site ||--o{ staff : has
  staff ||--o{ client_device : uses
  device ||--o{ camera : exposes
  device ||--o{ device_capability : has
  camera ||--o{ zone : has
  camera ||--o| calibration : has
  camera ||--o{ ticket : sees
  zone ||--o{ ticket : "slot of"
  ticket ||--o| departure : ends_with
  camera ||--o{ door_exit : counts
  departure ||--o| door_exit : explained_by
  camera ||--o{ incident : raises
  device ||--o{ nvr_event : emits
  incident ||--o{ nvr_event : groups
  alert }o--|| incident : "source (R0)"
  alert }o--|| departure : "source (R1–R8)"
  alert ||--o{ media : shows
  departure ||--o{ review_sample : sampled
```

DDL rút gọn (đầy đủ ở `src/Apg.Edge/Db/Migrations/0001_init.sql`):

```sql
-- Cấu hình quán (1 dòng)
CREATE TABLE site (
  id TEXT PRIMARY KEY,
  name TEXT NOT NULL,
  timezone TEXT NOT NULL DEFAULT 'Asia/Ho_Chi_Minh',
  mode TEXT NOT NULL DEFAULT 'after_hours_only',     -- full | after_hours_only | unsupported
  alert_mode TEXT NOT NULL DEFAULT 'shadow',          -- shadow | live  (luật ban ngày)
  r0_mode TEXT NOT NULL DEFAULT 'shadow',             -- shadow | live  (R0 ngoài giờ)
  monitoring_enabled INTEGER NOT NULL DEFAULT 1,
  pause_until TEXT,                                   -- tạm tắt giám sát
  unattended_until TEXT,                              -- "quán đang vắng"
  retention_hours INTEGER NOT NULL DEFAULT 48,        -- 24..72
  shadow_started_at TEXT,                             -- lần chuyển sang shadow gần nhất (thanh "ngày 5/14")
  shadow_target_days INTEGER NOT NULL DEFAULT 14,
  created_at TEXT NOT NULL
);

CREATE TABLE schedule_rule (       -- giờ mở cửa theo tuần; ngoài khung = ngoài giờ
  id TEXT PRIMARY KEY, weekday INTEGER NOT NULL,      -- 0 = Thứ Hai
  open_time TEXT NOT NULL, close_time TEXT NOT NULL   -- 'HH:MM', close < open nghĩa là qua đêm
);
CREATE TABLE schedule_exception (
  date TEXT PRIMARY KEY, kind TEXT NOT NULL,          -- closed | custom
  open_time TEXT, close_time TEXT, note TEXT
);

CREATE TABLE device (              -- đầu ghi hoặc camera nối trực tiếp
  id TEXT PRIMARY KEY, kind TEXT NOT NULL,            -- nvr | camera
  vendor TEXT NOT NULL,                               -- hikvision | dahua | onvif | other
  host TEXT NOT NULL, http_port INTEGER, rtsp_port INTEGER DEFAULT 554,
  username TEXT NOT NULL, secret BLOB NOT NULL,       -- mật khẩu mã hóa DPAPI, không bao giờ trả qua API
  model TEXT, firmware TEXT, serial TEXT,
  status TEXT NOT NULL DEFAULT 'unknown',             -- online | offline | auth_failed | unknown
  last_seen_at TEXT, created_at TEXT NOT NULL
);
CREATE TABLE device_capability (   -- ma trận tương thích, cả kết quả dò và kết quả nghiệm thu
  device_id TEXT NOT NULL REFERENCES device(id), channel INTEGER NOT NULL DEFAULT 0,
  capability TEXT NOT NULL,                           -- event.intrusion, event.line_cross, event.target_filter, output.siren, output.light, stream.sub ...
  probed INTEGER NOT NULL, verified INTEGER,          -- verified = đã thử bằng xe/người thật
  verified_at TEXT, notes TEXT,
  PRIMARY KEY (device_id, channel, capability)
);

CREATE TABLE camera (
  id TEXT PRIMARY KEY, device_id TEXT NOT NULL REFERENCES device(id), channel INTEGER NOT NULL,
  name TEXT NOT NULL,
  role TEXT NOT NULL DEFAULT 'other',                 -- parking | entrance | door | indoor | other
  enabled INTEGER NOT NULL DEFAULT 1,
  ai_enabled INTEGER NOT NULL DEFAULT 0,              -- MVP-1: chạy pipeline AI
  armed_policy TEXT NOT NULL DEFAULT 'schedule',      -- schedule | always | never
  status TEXT NOT NULL DEFAULT 'unknown',             -- online | offline | unknown
  width INTEGER, height INTEGER, codec TEXT, fps REAL
);

CREATE TABLE zone (
  id TEXT PRIMARY KEY, camera_id TEXT NOT NULL REFERENCES camera(id),
  kind TEXT NOT NULL,     -- parking_area | slot | exit_line | door_line | exclude | privacy_mask | road | staff_door
                          -- exclude: AI bỏ qua vùng này trong logic (vd quán bên cạnh), KHÔNG che ảnh
                          -- privacy_mask: tô đen pixel ngay sau giải mã, trước AI, ảnh chụp, crop và clip
  label TEXT,             -- "A3" cho ô đỗ, "Lối ra chính" cho vạch
  points_img TEXT NOT NULL,     -- JSON [[x,y],...] chuẩn hóa 0..1 theo khung ảnh
  points_ground TEXT,           -- JSON mét, tính từ calibration (null nếu chưa hiệu chỉnh)
  out_direction TEXT,           -- với *_line: 'left' | 'right' so với chiều vẽ điểm 1 → 2; 'right' = pháp tuyến (-dy, dx) trong toạ độ ảnh (y hướng xuống)
  nvr_rule_id TEXT,             -- ánh xạ tới vùng/vạch trên đầu ghi (R0, R8)
  depth_order INTEGER,          -- với slot: 0 = gần camera nhất
  created_at TEXT NOT NULL
);
CREATE TABLE calibration (
  camera_id TEXT PRIMARY KEY REFERENCES camera(id),
  points_img TEXT NOT NULL, distances_m TEXT NOT NULL, -- input người cài
  homography TEXT NOT NULL,                             -- 3x3 JSON
  reproj_error_m REAL NOT NULL, k1 REAL,
  ref_media_id TEXT, created_at TEXT NOT NULL
);

CREATE TABLE staff (
  id TEXT PRIMARY KEY, display_name TEXT NOT NULL,
  role TEXT NOT NULL,                                 -- owner | staff | installer
  active INTEGER NOT NULL DEFAULT 1, created_at TEXT NOT NULL
);
CREATE TABLE client_device (
  id TEXT PRIMARY KEY, staff_id TEXT REFERENCES staff(id),
  name TEXT NOT NULL, kind TEXT NOT NULL,             -- counter | phone | tray | browser
  role TEXT NOT NULL, token_hash TEXT NOT NULL UNIQUE,
  created_at TEXT NOT NULL, last_seen_at TEXT, revoked_at TEXT
);

CREATE TABLE nvr_event (           -- thô, giữ 7 ngày để debug và đo
  id TEXT PRIMARY KEY, device_id TEXT NOT NULL, channel INTEGER NOT NULL,
  kind TEXT NOT NULL, state TEXT NOT NULL, target TEXT NOT NULL,
  rule_id TEXT, direction TEXT, ts_device TEXT, ts_received TEXT NOT NULL,
  incident_id TEXT
);
CREATE INDEX nvr_event_ts ON nvr_event(ts_received);

CREATE TABLE incident (            -- R0 (và R3/R4/R7 về sau)
  id TEXT PRIMARY KEY, rule TEXT NOT NULL, camera_id TEXT NOT NULL,
  severity TEXT NOT NULL,                             -- medium | high
  opened_at TEXT NOT NULL, last_event_at TEXT NOT NULL, closed_at TEXT,
  event_count INTEGER NOT NULL DEFAULT 1,
  shadow INTEGER NOT NULL
);

CREATE TABLE ticket (              -- vé xe ảo (MVP-1)
  id TEXT PRIMARY KEY, camera_id TEXT NOT NULL, slot_id TEXT REFERENCES zone(id),
  display_no INTEGER NOT NULL,      -- 1..999, quay vòng, đặt lại về 1 mỗi ngày (theo giờ quán, lúc 04:00)
  state TEXT NOT NULL,              -- parked | moving | lost | flagged | closed
  owner_status TEXT NOT NULL,       -- known | unknown
  owner_count INTEGER NOT NULL DEFAULT 0,
  opened_at TEXT NOT NULL, closed_at TEXT,
  close_reason TEXT,                -- left_normal | left_flagged | lost_timeout | day_end | manual
  vehicle_media_id TEXT, owner_media_id TEXT,
  position_ground TEXT              -- JSON [x,y] mét, vị trí cuối
);
CREATE INDEX ticket_state ON ticket(state);

CREATE TABLE departure (
  id TEXT PRIMARY KEY, ticket_id TEXT NOT NULL REFERENCES ticket(id),
  t_first_out TEXT NOT NULL, t_crossed TEXT NOT NULL,
  features TEXT NOT NULL,           -- JSON, xem 03 mục 3.6
  score REAL NOT NULL,
  score_breakdown TEXT NOT NULL,    -- JSON [{rule, code, delta, params}]
  decision TEXT NOT NULL,           -- silent | notice | alert | critical
  shadow INTEGER NOT NULL,
  clip_media_id TEXT, taker_media_id TEXT,
  latency_ms INTEGER                -- t_first_out → thẻ hiện trên màn hình quầy (từ POST /alerts/{id}/seen)
);

CREATE TABLE door_exit (
  id TEXT PRIMARY KEY, camera_id TEXT NOT NULL, ts TEXT NOT NULL,
  source TEXT NOT NULL,             -- nvr | tracker
  consumed_by TEXT REFERENCES departure(id)
);

CREATE TABLE alert (
  id TEXT PRIMARY KEY,
  source_type TEXT NOT NULL,        -- incident | departure | system
  source_id TEXT,
  level TEXT NOT NULL,              -- notice | alert | critical | system
  code TEXT NOT NULL,               -- r0_intrusion | departure_suspicious | camera_offline ...
  title TEXT NOT NULL,              -- tiếng Việt, sinh sẵn
  status TEXT NOT NULL,             -- active | acknowledged | unacknowledged | resolved
  delivered INTEGER NOT NULL,       -- 0 nếu shadow
  channels_sent TEXT NOT NULL DEFAULT '[]',
  created_at TEXT NOT NULL, updated_at TEXT NOT NULL,
  first_outward_at TEXT,            -- t_first_out của lượt rời (null với R0/system)
  first_seen_at TEXT,               -- lần đầu một màn hình báo đã hiện thẻ
  acknowledged_at TEXT, acknowledged_by TEXT,
  resolved_at TEXT, resolved_by TEXT,
  resolution TEXT,                  -- normal | owner | acquaintance | staff | false_detection | suspicious_checked | theft | unknown
  note TEXT
);
CREATE INDEX alert_status ON alert(status, created_at);

CREATE TABLE media (
  id TEXT PRIMARY KEY, kind TEXT NOT NULL,   -- snapshot | crop_person | crop_vehicle | clip | ref_image | export
  owner_type TEXT, owner_id TEXT,            -- alert/incident/ticket/departure/calibration
  path TEXT NOT NULL, mime TEXT NOT NULL, bytes INTEGER NOT NULL,
  encrypted INTEGER NOT NULL DEFAULT 1,
  created_at TEXT NOT NULL,
  expires_at TEXT NOT NULL,                  -- created_at + retention_hours
  pinned_until TEXT                          -- giữ lâu hơn khi xác nhận sự cố (tối đa 30 ngày)
);
CREATE INDEX media_expiry ON media(expires_at);

CREATE TABLE alert_seen (          -- mỗi màn hình báo lúc thẻ hiện, để đo độ trễ tới mắt người
  alert_id TEXT NOT NULL REFERENCES alert(id), client_id TEXT NOT NULL,
  shown_at TEXT NOT NULL, received_at TEXT NOT NULL,
  PRIMARY KEY (alert_id, client_id)
);

CREATE TABLE staff_mode_session (            -- chế độ xếp xe
  id TEXT PRIMARY KEY, started_by TEXT NOT NULL, started_at TEXT NOT NULL,
  ends_at TEXT NOT NULL, ended_at TEXT
);

CREATE TABLE rule_config (key TEXT PRIMARY KEY, value TEXT NOT NULL, updated_at TEXT NOT NULL);
CREATE TABLE setting (key TEXT PRIMARY KEY, value TEXT NOT NULL);   -- telegram, âm lượng, ...

CREATE TABLE system_status (                 -- trạng thái hiện tại
  component TEXT PRIMARY KEY,                -- vd 'camera:cam_01', 'device:dev_01', 'inference'
  status TEXT NOT NULL, code TEXT, message TEXT, since TEXT NOT NULL
);
CREATE TABLE health_sample (ts TEXT NOT NULL, metric TEXT NOT NULL, value REAL NOT NULL);  -- 1/phút, giữ 14 ngày

CREATE TABLE review_sample (                 -- shadow mode
  id TEXT PRIMARY KEY, departure_id TEXT REFERENCES departure(id), ticket_id TEXT,
  reason TEXT NOT NULL,                      -- alerted | random_unalerted | lost_ticket | staged
  label TEXT, reviewer TEXT, reviewed_at TEXT, notes TEXT
);

CREATE TABLE audit_log (
  id TEXT PRIMARY KEY, ts TEXT NOT NULL, actor TEXT NOT NULL,
  action TEXT NOT NULL,   -- view_clip | export_clip | change_setting | pause | erase_data | pair_device | revoke_device ...
  target TEXT, details TEXT
);
```

**Không có trong DB:** embedding ReID (chỉ RAM, xóa khi vé đóng), khung video thô, mật khẩu dạng rõ.

**Thư mục dữ liệu:** `%ProgramData%\AIParkingGuard\` gồm `data\apg.db` (WAL), `media\YYYYMMDD\*.bin` (đã mã hóa), `logs\`, `models\`, `config\`.

**Hạn lưu (TUY-127):**

| Dữ liệu | Giữ |
|---|---|
| Ảnh chụp, crop, clip thường | `retention_hours` (24–72, mặc định 48) |
| Media của cảnh báo được xác nhận `theft` hoặc `suspicious_checked` | Tối đa 30 ngày (`pinned_until`), chủ quán có thể xuất |
| Ảnh tham chiếu hiệu chỉnh | Đến khi hiệu chỉnh lại (ảnh nền, đã che người) |
| `nvr_event` | 7 ngày |
| `ticket`, `departure`, `alert` (không media) | 90 ngày, sau đó gộp thành số liệu ngày |
| `door_exit` | 7 ngày |
| `health_sample` | 14 ngày |
| `audit_log` | 1 năm |

Job dọn dẹp chạy mỗi 10 phút, xóa file trước rồi xóa dòng `media`.

## 6.4 Kiểu dữ liệu cho giao diện (TypeScript)

```ts
type ISODate = string;

type SiteMode = "full" | "after_hours_only" | "unsupported";
type AlertMode = "shadow" | "live";
type CameraRole = "parking" | "entrance" | "door" | "indoor" | "other";
type ZoneKind = "parking_area" | "slot" | "exit_line" | "door_line" | "exclude" | "privacy_mask" | "road" | "staff_door";
type TicketState = "parked" | "moving" | "lost" | "flagged" | "closed";
type AlertLevel = "notice" | "alert" | "critical" | "system";
type AlertStatus = "active" | "acknowledged" | "unacknowledged" | "resolved";
type Resolution = "normal" | "owner" | "acquaintance" | "staff" | "false_detection"
                | "suspicious_checked" | "theft" | "unknown";
type SlotState = "occupied" | "empty" | "unknown";
type ComponentStatus = "ok" | "degraded" | "down";

interface MediaRef { id: string; kind: string; url: string; mime: string; expires_at: ISODate; }

interface Site {
  id: string; name: string; timezone: string;
  mode: SiteMode; alert_mode: AlertMode; r0_mode: AlertMode;
  monitoring_enabled: boolean;
  pause_until: ISODate | null; unattended_until: ISODate | null;
  retention_hours: number;
  shadow_started_at: ISODate | null;  // null khi alert_mode = live
  shadow_target_days: number;          // mặc định 14; ngày hiện tại = floor((now - shadow_started_at)/1 ngày) + 1
  now_armed: boolean;            // tính sẵn: đang trong giờ giám sát
  next_change_at: ISODate | null; // lần đổi trạng thái armed kế tiếp (theo lịch)
}

interface Camera {
  id: string; device_id: string; channel: number; name: string; role: CameraRole;
  enabled: boolean; ai_enabled: boolean; armed: boolean;
  status: "online" | "offline" | "unknown";
  snapshot: MediaRef | null;     // ảnh mới nhất, làm mới khi gọi /snapshot
  calibrated: boolean;
}

interface Zone {
  id: string; camera_id: string; kind: ZoneKind; label: string | null;
  points_img: [number, number][];       // 0..1
  points_ground: [number, number][] | null;
  out_direction: "left" | "right" | null;
  nvr_rule_id: string | null;
  depth_order: number | null;
}

interface Ticket {
  id: string; display_no: number;      // hiện "#007": 3 chữ số, quay vòng theo ngày
  camera_id: string; slot_id: string | null; slot_label: string | null;
  state: TicketState; owner_status: "known" | "unknown";
  opened_at: ISODate; closed_at: ISODate | null; close_reason: string | null;
  vehicle_image: MediaRef | null; owner_image: MediaRef | null;
  dwell_minutes: number;
}

interface SlotView {                 // để vẽ sơ đồ bãi ở quầy
  id: string;                        // zone id
  label: string;                     // "A3"
  camera_id: string;
  state: SlotState;
  ticket_id: string | null;          // vé đang chiếm ô (nếu có)
  depth_order: number | null;
  points_img: [number, number][];    // để vẽ chồng lên ảnh camera nếu muốn
  since: ISODate;                    // thời điểm đổi trạng thái gần nhất
}

interface ScoreItem { rule: "R1" | "R2" | "R5" | "R6" | "R8" | "STAFF"; code: string; delta: number;
                      params: Record<string, number | string | null>; }

interface Alert {
  id: string; level: AlertLevel; code: string; title: string;
  status: AlertStatus; shadow: boolean;
  created_at: ISODate; updated_at: ISODate;
  first_outward_at: ISODate | null;  // xe bắt đầu ra ngoài (MVP-1)
  camera: { id: string; name: string } | null;
  source: { type: "incident" | "departure" | "system"; id: string | null };
  ticket_id: string | null;
  images: { arrival_person?: MediaRef; arrival_vehicle?: MediaRef;
            taker?: MediaRef; snapshot?: MediaRef[] };
  clip: MediaRef | null;
  reasons: ScoreItem[];          // rỗng với R0
  score: number | null;
  acknowledged_by: { id: string; name: string } | null;   // tên hiển thị của nhân viên hoặc thiết bị đã ghép
  resolved_by: { id: string; name: string } | null;
  resolution: Resolution | null; note: string | null;
}

interface SystemStatusItem {
  component: string;             // "camera:cam_01" | "device:dev_01" | "inference" | "disk" | "service"
  status: ComponentStatus; code: string | null; message: string | null; since: ISODate;
}

interface StaffMode { active: boolean; started_by: string | null; ends_at: ISODate | null; }

interface CounterSnapshot {
  site: Site;
  tickets: Ticket[];             // state != closed
  slots: SlotView[];             // MVP-0: rỗng
  alerts: Alert[];               // status != resolved, mới nhất trước
  system: SystemStatusItem[];    // chỉ mục khác "ok"
  staff_mode: StaffMode;
  server_time: ISODate;
  stream_seq: number;            // dùng cho since_seq khi mở WebSocket
}
```

## 6.5 REST API

Cột **Vai trò**: O = owner, S = staff, I = installer. **Pha**: 0 = MVP-0, 1 = MVP-1, 2 = P2.

### Xác thực và thiết bị đã ghép

| Method | Đường dẫn | Vai trò | Pha | Mô tả |
|---|---|---|---|---|
| POST | `/auth/bootstrap` | (localhost, lần đầu) | 0 | Tạo chủ quán, trả token |
| POST | `/auth/pairing-codes` | O, I | 0 | `{role, kind}` → `{code, qr_url, expires_at}` |
| POST | `/auth/pair` | (công khai, giới hạn 5 lần/phút) | 0 | `{code, device_name, kind}` → `{token, client}` |
| GET | `/auth/me` | tất cả | 0 | Vai trò, tên, quyền |
| GET | `/clients` | O | 0 | Thiết bị đã ghép |
| DELETE | `/clients/{id}` | O | 0 | Thu hồi |

### Quán, lịch, chế độ

| Method | Đường dẫn | Vai trò | Pha | Mô tả |
|---|---|---|---|---|
| GET / PATCH | `/site` | O (PATCH), S (GET) | 0 | Tên, `alert_mode`, `r0_mode`, `retention_hours`, `monitoring_enabled` |
| GET / PUT | `/schedule` | O | 0 | `{weekly: [{weekday, open_time, close_time}], exceptions: [...]}` |
| POST / DELETE | `/site/pause` | O | 0 | `{minutes}`: tạm tắt giám sát |
| POST / DELETE | `/site/unattended` | O, S | 0 | `{minutes}`: "quán đang vắng", bật R0 dù trong giờ |
| POST / DELETE | `/site/staff-mode` | O, S | 1 | `{minutes: 5..15}`: chế độ xếp xe |

### Đầu ghi, camera, vùng, hiệu chỉnh

| Method | Đường dẫn | Vai trò | Pha | Mô tả |
|---|---|---|---|---|
| POST | `/discovery/scans` | O, I | 0 | Chạy WS-Discovery + quét cổng, trả `job_id` |
| GET | `/discovery/scans/{job_id}` | O, I | 0 | `{status, found: [{host, vendor_guess, model?, onvif: bool}]}` |
| POST | `/devices` | O, I | 0 | `{vendor?, host, http_port?, username, password}` → dò, trả `Device` + kênh. Lỗi: `device_unreachable`, `device_auth_failed`, `vendor_unsupported` |
| GET | `/devices`, `/devices/{id}` | O, I | 0 | Kèm `capabilities[]` |
| PATCH / DELETE | `/devices/{id}` | O, I | 0 | Đổi mật khẩu, xóa |
| POST | `/devices/{id}/event-test` | O, I | 0 | Nghe sự kiện 60 s, trả về danh sách sự kiện đã thấy (dùng ở bước "đi qua vùng để thử") |
| GET | `/cameras` | O, S, I | 0 | |
| PATCH | `/cameras/{id}` | O, I | 0 | `name, role, enabled, ai_enabled, armed_policy` |
| POST | `/cameras/{id}/snapshot` | O, S, I | 0 | Lấy ảnh mới qua đầu ghi, trả `MediaRef` |
| GET | `/cameras/{id}/live.mjpeg` | O, S, I | 1 | Xem trực tiếp 2 fps trong LAN (ghi `audit_log`) |
| GET / PUT | `/cameras/{id}/zones` | O, I | 0 | PUT thay toàn bộ vùng của camera. Kiểm tra: đa giác hợp lệ, vạch có hướng, ô không chồng nhau quá 20% |
| POST | `/cameras/{id}/zones/sync-nvr` | O, I | 0 | Đọc vùng/vạch đã cấu hình trên đầu ghi để ánh xạ `nvr_rule_id` |
| POST | `/cameras/{id}/calibration` | O, I | 1 | `{points_img: 4 điểm, distances_m: [{from, to, meters}]}` → `{reproj_error_m, grid_overlay: MediaRef}` |
| GET / DELETE | `/cameras/{id}/calibration` | O, I | 1 | |

### Nghiệm thu lắp đặt (TUY-125)

| Method | Đường dẫn | Vai trò | Pha | Mô tả |
|---|---|---|---|---|
| POST | `/commissioning/runs` | I | 0 | Bắt đầu phiên nghiệm thu |
| POST | `/commissioning/runs/{id}/walks` | I | 0 | `{exit_zone_id, lighting: day|ir, action: start|stop}`: người cài dắt xe qua lối ra |
| GET | `/commissioning/runs/{id}` | I | 0 | Mỗi lượt: đầu ghi có bắn sự kiện không, AI có thấy lượt rời không, độ trễ, clip |
| POST | `/commissioning/runs/{id}/finish` | I | 0 | `{mode: full|after_hours_only|unsupported, notes}` → ghi `site.mode`, `device_capability.verified` |

### Vận hành (quầy và chủ quán)

| Method | Đường dẫn | Vai trò | Pha | Mô tả |
|---|---|---|---|---|
| GET | `/counter/snapshot` | O, S | 0 | `CounterSnapshot` (MVP-0: `tickets` luôn rỗng) |
| GET | `/alerts` | O, S | 0 | Lọc `status, level, from, to, camera_id, shadow` |
| GET | `/alerts/{id}` | O, S | 0 | `Alert` đầy đủ |
| POST | `/alerts/{id}/ack` | O, S, tray | 0 | Đang kiểm tra |
| POST | `/alerts/{id}/resolve` | O, S | 0 | `{resolution, note?}` |
| POST | `/alerts/{id}/seen` | O, S | 0 | `{shown_at}`: màn hình gọi ngay khi thẻ được vẽ lần đầu (đo độ trễ p95). Gọi lặp từ cùng thiết bị thì bỏ qua |
| GET | `/slots` | O, S | 1 | `SlotView[]`, lọc `camera_id` |
| POST | `/alerts/{id}/silence` | O, S | 2 | Tắt còi camera |
| GET | `/tickets` | O, S | 1 | Lọc `state, from, to` |
| GET | `/tickets/{id}` | O, S | 1 | Kèm `departure` nếu có |
| GET | `/incidents`, `/incidents/{id}` | O, S | 0 | R0 |
| GET | `/timeline` | O | 0 | `?date=YYYY-MM-DD`: gộp cảnh báo, sự cố, lượt rời (để xem lại) |
| GET | `/media/{id}?sig=…&exp=…` | (chữ ký) | 0 | Trả file đã giải mã. Clip ghi `audit_log` |
| POST | `/media/{id}/export` | O | 0 | Đóng gói clip + metadata + SHA-256 thành `.zip`, ghim 30 ngày |

### Shadow mode

| Method | Đường dẫn | Vai trò | Pha | Mô tả |
|---|---|---|---|---|
| GET | `/review/queue` | O, I | 1 | Mẫu cần gán nhãn (cảnh báo + lượt rời lấy ngẫu nhiên + vé `lost`) |
| POST | `/review/{id}` | O, I | 1 | `{label: legit|theft_staged|false_detection|missed_departure|unclear, notes}` |
| GET | `/metrics/daily` | O, I | 0 | `?from&to`: số cảnh báo, lượt rời, báo giả, độ trễ p95, độ phủ |

### Cài đặt, nhân viên, dữ liệu, hệ thống

| Method | Đường dẫn | Vai trò | Pha | Mô tả |
|---|---|---|---|---|
| GET / POST / PATCH / DELETE | `/staff` | O | 0 | Danh sách nhân viên; `on_shift` = đang trong ca (TUY-123) |
| GET / POST / DELETE | `/staff/{id}/appearance` | O | 1 | Ảnh ngoại hình theo ca (JPEG base64, tối đa 5). Xóa khi tắt ca hoặc cho nghỉ, hết hạn sau 16 giờ. apg-vision so người dắt xe với nhân viên đang trong ca → `STAFF.taker_is_staff` |
| GET / PATCH | `/settings/alerts` | O | 0 | `{telegram: {level: off|text_only|with_snapshot, chat_ids}, notice_after_hours, tray_volume_min}` |
| POST | `/settings/alerts/test` | O, I | 0 | Gửi cảnh báo thử tới mọi kênh đang bật |
| GET / PATCH | `/settings/privacy` | O | 0 | `retention_hours`, che mặt trong crop (bật mặc định ở P2) |
| POST | `/data/erase` | O | 0 | `{from, to, camera_id?}`: xóa media trong khoảng (yêu cầu của chủ thể dữ liệu), ghi `audit_log` |
| GET | `/audit-log` | O | 0 | |
| GET | `/health` | O, S, I | 0 | `{status, components: SystemStatusItem[], cpu, ram, disk_free_gb, uptime_s, version}` |
| GET | `/system/info` | O, I | 0 | Phiên bản, mô hình, phần cứng, kết quả đo tải |
| POST | `/system/benchmark` | I | 1 | Đo tải thực tế (TUY-117), trả `job_id` |
| GET / POST | `/system/updates` | O | 3 | Xem và cài bản cập nhật |

## 6.6 WebSocket `/api/v1/stream`

Kết nối: `ws://<ip>:8640/api/v1/stream?token=…&since_seq=…`. Server giữ 500 tin gần nhất; nếu `since_seq` quá cũ thì gửi `resync` và client gọi lại `/counter/snapshot`.

Phong bì mọi tin:

```json
{ "seq": 10452, "type": "alert.created", "ts": "2026-12-20T23:14:05+07:00", "data": { } }
```

| `type` | `data` | Ai nhận |
|---|---|---|
| `hello` | `{server_time, stream_seq, role}` | tất cả |
| `alert.created` | `Alert` | O, S, tray |
| `alert.updated` | `Alert` (nâng mức, ack, resolve bởi thiết bị khác) | O, S, tray |
| `ticket.created` / `ticket.updated` / `ticket.closed` | `Ticket` | O, S |
| `slot.updated` | `SlotView` (chỉ gửi khi `state` hoặc `ticket_id` đổi, đã qua trễ chống nhiễu) | O, S |
| `incident.updated` | `{id, rule, camera_id, event_count, last_event_at}` | O, S |
| `system.status` | `SystemStatusItem` | tất cả |
| `site.updated` | `Site` + `StaffMode` | tất cả |
| `sound.play` | `{sound: "notice" | "alert" | "system_error", alert_id, repeat}` | tray, màn hình quầy |
| `resync` | `{}` | |

Client gửi: `{"type":"ping"}` mỗi 15 s (server trả `pong`). Mất `pong` 2 lần thì client tự kết nối lại và hiện trạng thái "Mất kết nối tới máy trông xe".

## 6.7 API với cloud (tùy chọn, theo gói kinh doanh, không có trong pilot MVP-0)

Edge luôn là bên gọi ra (không mở cổng). Xác thực bằng khóa Ed25519 của thiết bị, sinh lúc cài; cloud lưu khóa công khai khi chủ quán nhập mã nhận thiết bị.

| Method | Đường dẫn cloud | Pha | Nội dung |
|---|---|---|---|
| POST | `/v1/devices/claim` | 0 (tùy chọn) | `{claim_code, public_key, site_name}` |
| POST | `/v1/heartbeat` | 0 (tùy chọn) | Mỗi 60 s: `{version, armed, status_summary: {cameras_ok, cameras_down, events_ok}, alerts_today}`. Không ảnh, không ID người |
| POST | `/v1/push` | 2 | `{recipients, level, title, alert_ref}`. Không ảnh |
| GET | `/v1/updates/manifest?channel=stable` | 3 | Manifest có chữ ký (xem [07](07-van-hanh.md)) |
| POST | `/v1/metrics/daily` | 1 (pilot) | Số liệu shadow mode đã tổng hợp theo ngày, để đội phát triển theo dõi pilot |

Cloud đặt tại Việt Nam. Dead-man switch: trong giờ `armed`, không nhận heartbeat 5 phút thì push "Hệ thống trông xe đã ngừng" tới chủ quán.
