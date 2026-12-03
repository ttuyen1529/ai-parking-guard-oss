-- 0001: lược đồ MVP-0, lấy từ docs/tech/06 mục 6.3 kèm phần bổ sung (đánh dấu "bổ sung").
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
  out_direction TEXT,           -- với *_line: 'left' | 'right' so với chiều vẽ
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
  shadow INTEGER NOT NULL,
  rule_id TEXT,                                       -- bổ sung: vùng/vạch trên đầu ghi
  target TEXT NOT NULL DEFAULT 'unknown',             -- bổ sung: human | vehicle | unknown
  close_reason TEXT                                   -- bổ sung: timeout | user_resolved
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
  note TEXT,
  camera_id TEXT,                   -- bổ sung: camera nguồn (null với system)
  shadow INTEGER NOT NULL DEFAULT 0,-- bổ sung: = NOT delivered, giữ riêng cho rõ
  reminders INTEGER NOT NULL DEFAULT 0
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
CREATE INDEX media_owner ON media(owner_type, owner_id);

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

-- Bổ sung ngoài bản rút gọn trong 06:
CREATE TABLE idempotency (                  -- 06 mục 6.1: nhớ khóa 24 giờ
  client_id TEXT NOT NULL, key TEXT NOT NULL,
  status INTEGER NOT NULL, body TEXT, created_at TEXT NOT NULL,
  PRIMARY KEY (client_id, key)
);
CREATE TABLE pairing_code (
  code TEXT PRIMARY KEY, role TEXT NOT NULL, kind TEXT NOT NULL,
  created_by TEXT NOT NULL, expires_at TEXT NOT NULL, used_at TEXT
);
CREATE INDEX alert_source ON alert(source_type, source_id);
CREATE INDEX incident_opened ON incident(opened_at);
