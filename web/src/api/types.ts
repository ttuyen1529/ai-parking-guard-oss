// Kiểu dữ liệu theo hợp đồng docs/tech/06-du-lieu-va-api.md mục 6.4 (nguồn chuẩn).
// Khi có contracts/openapi.json, phần này sẽ được sinh lại bằng `npm run gen:api`.
// Các kiểu đánh dấu "GIẢ ĐỊNH" chưa có hình dạng cụ thể trong 06; cần bổ sung vào hợp đồng.

export type ISODate = string;

export type SiteMode = "full" | "after_hours_only" | "unsupported";
export type AlertMode = "shadow" | "live";
export type CameraRole = "parking" | "entrance" | "door" | "indoor" | "other";
export type ZoneKind =
  | "parking_area" | "slot" | "exit_line" | "door_line" | "exclude" | "privacy_mask" | "road" | "staff_door";
export type TicketState = "parked" | "moving" | "lost" | "flagged" | "closed";
export type AlertLevel = "notice" | "alert" | "critical" | "system";
export type AlertStatus = "active" | "acknowledged" | "unacknowledged" | "resolved";
export type Resolution =
  | "normal" | "owner" | "acquaintance" | "staff" | "false_detection"
  | "suspicious_checked" | "theft" | "unknown";
export type SlotState = "occupied" | "empty" | "unknown";
export type ComponentStatus = "ok" | "degraded" | "down";
export type ReviewLabel = "legit" | "false_detection" | "theft_staged" | "missed_departure" | "unclear";
export type Role = "owner" | "staff" | "installer" | "tray";

export interface MediaRef { id: string; kind: string; url: string; mime: string; expires_at: ISODate; }

export interface Site {
  id: string; name: string; timezone: string;
  mode: SiteMode; alert_mode: AlertMode; r0_mode: AlertMode;
  monitoring_enabled: boolean;
  pause_until: ISODate | null; unattended_until: ISODate | null;
  retention_hours: number;
  shadow_started_at: ISODate | null;
  shadow_target_days: number;
  now_armed: boolean;
  next_change_at: ISODate | null;
}

export interface Camera {
  id: string; device_id: string; channel: number; name: string; role: CameraRole;
  enabled: boolean; ai_enabled: boolean; armed: boolean;
  status: "online" | "offline" | "unknown";
  snapshot: MediaRef | null;
  calibrated: boolean;
  /** OB-9: guess = đoán từ tên kênh, default = chưa đoán được (để bãi xe), owner = người cài đã xác nhận. */
  role_source?: "guess" | "default" | "owner";
}

export interface Zone {
  id: string; camera_id: string; kind: ZoneKind; label: string | null;
  points_img: [number, number][];
  points_ground: [number, number][] | null;
  out_direction: "left" | "right" | null;
  nvr_rule_id: string | null;
  depth_order: number | null;
  nvr_out_direction?: "a_to_b" | "b_to_a" | "both" | null;
}

export interface Ticket {
  id: string; display_no: number;
  camera_id: string; slot_id: string | null; slot_label: string | null;
  state: TicketState; owner_status: "known" | "unknown";
  opened_at: ISODate; closed_at: ISODate | null; close_reason: string | null;
  vehicle_image: MediaRef | null; owner_image: MediaRef | null;
  dwell_minutes: number;
}

export interface SlotView {
  id: string; label: string; camera_id: string; state: SlotState;
  ticket_id: string | null; depth_order: number | null;
  points_img: [number, number][]; since: ISODate;
}

export interface ScoreItem {
  rule: "R1" | "R2" | "R5" | "R6" | "R8" | "STAFF"; code: string; delta: number;
  params: Record<string, number | string | null>;
}

export interface PersonRef { id: string; name: string; }

export interface Alert {
  id: string; level: AlertLevel; code: string; title: string;
  status: AlertStatus; shadow: boolean;
  created_at: ISODate; updated_at: ISODate;
  first_outward_at: ISODate | null;
  camera: { id: string; name: string } | null;
  source: { type: "incident" | "departure" | "system"; id: string | null };
  ticket_id: string | null;
  images: { arrival_person?: MediaRef; arrival_vehicle?: MediaRef; taker?: MediaRef; snapshot?: MediaRef[] };
  clip: MediaRef | null;
  reasons: ScoreItem[];
  score: number | null;
  acknowledged_by: PersonRef | null;
  resolved_by: PersonRef | null;
  resolution: Resolution | null; note: string | null;
}

export interface SystemStatusItem {
  component: string; status: ComponentStatus; code: string | null; message: string | null; since: ISODate;
}

export interface StaffMode { active: boolean; started_by: string | null; ends_at: ISODate | null; }

export interface CounterSnapshot {
  site: Site; tickets: Ticket[]; slots: SlotView[]; alerts: Alert[];
  system: SystemStatusItem[]; staff_mode: StaffMode; server_time: ISODate; stream_seq: number;
}

export interface Page<T> { items: T[]; next_cursor: string | null; }

export interface ApiErrorBody { error: { code: string; message: string; details?: Record<string, unknown> } }

// ---- Xác thực (06 mục 6.2, 6.5) ----
export type ClientKind = "counter" | "phone" | "tray" | "browser";
export interface ClientDevice {
  id: string; staff_id: string | null; name: string; kind: ClientKind; role: Role;
  created_at: ISODate; last_seen_at: ISODate | null; revoked_at: ISODate | null;
}
export interface Me { role: Role; name: string; client_id: string; staff_id: string | null; permissions: string[]; }
export interface PairingCode { code: string; qr_url: string; expires_at: ISODate; }
export interface PairResult { token: string; client: ClientDevice; }

// ---- Lịch (06 mục 6.5 `/schedule`) ----
export interface WeeklyRule { weekday: number; open_time: string; close_time: string; } // 0 = Thứ Hai
export interface ScheduleException { date: string; kind: "closed" | "custom"; open_time: string | null; close_time: string | null; note: string | null; }
export interface Schedule { weekly: WeeklyRule[]; exceptions: ScheduleException[]; }

// ---- Cài đặt ----
export interface AlertSettings {
  telegram: { level: "off" | "text_only" | "with_snapshot"; chat_ids: string[] };
  notice_after_hours: boolean;
  tray_volume_min: number;
}
// GIẢ ĐỊNH: 06 chỉ ghi "retention_hours, che mặt trong crop".
export interface PrivacySettings { retention_hours: number; blur_faces_in_crops: boolean; }

/** on_shift + appearance_photos: ảnh ngoại hình theo ca (TUY-123), tự xóa khi hết ca, tối đa 16 giờ. */
export interface Staff { id: string; display_name: string; role: "owner" | "staff" | "installer"; active: boolean; created_at: ISODate; on_shift?: boolean; appearance_photos?: number; }

export interface Health {
  status: ComponentStatus; components: SystemStatusItem[];
  cpu: number; ram: number; disk_free_gb: number; uptime_s: number; version: string;
}

// GIẢ ĐỊNH: 06 chỉ liệt kê nội dung của /metrics/daily.
export interface DailyMetrics {
  date: string; departures: number; alerts: number; notices: number;
  false_alerts: number; latency_p95_ms: number | null; coverage_minutes_lost: number;
}

// ---- WebSocket (06 mục 6.6) ----
export type StreamType =
  | "hello" | "alert.created" | "alert.updated" | "ticket.created" | "ticket.updated" | "ticket.closed"
  | "slot.updated" | "incident.updated" | "system.status" | "site.updated" | "sound.play" | "resync" | "pong";

export interface StreamEnvelope<T = unknown> { seq: number; type: StreamType; ts: ISODate; data: T; }
export interface SoundPlay { sound: "notice" | "alert" | "system_error"; alert_id: string | null; repeat: number; }
export type SiteUpdated = Site & { staff_mode: StaffMode };

// ---- Lắp đặt (06 mục 6.5: devices, cameras, zones, discovery, event-test) ----
export type ArmedPolicy = "schedule" | "always" | "never";
export interface Device {
  id: string; kind: "nvr" | "camera"; vendor: string; host: string; http_port: number | null; username: string;
  model: string | null; firmware: string | null; serial: string | null; status: string; last_seen_at: ISODate | null;
  cameras: (Camera & { armed_policy: ArmedPolicy })[];
}
export interface DeviceCreate { vendor?: string | null; host: string; http_port?: number | null; username: string; password: string; }
export interface DiscoveredHost { host: string; vendor_guess: string | null; model: string | null; onvif: boolean; open_ports: number[]; }
export interface DiscoveryJob { job_id: string; status: "running" | "done"; started_at: ISODate; finished_at: ISODate | null; scanned: string[]; found: DiscoveredHost[]; }
export interface EventTestItem { ts: ISODate; channel: number; camera_id: string | null; camera_name: string | null; kind: string; state: string; target: string; rule_id: string | null; direction: string | null; }
export interface EventTestResult { seconds: number; heartbeats: number; verdict: "smart" | "motion_only" | "none"; events: EventTestItem[]; }
export interface ZoneIn {
  id?: string | null; kind: ZoneKind; label: string | null; points_img: [number, number][];
  out_direction?: "left" | "right" | null; nvr_rule_id?: string | null; depth_order?: number | null;
  /** Với door_line ánh xạ tới vạch trên đầu ghi: chiều sự kiện tính là "ra". */
  nvr_out_direction?: "a_to_b" | "b_to_a" | "both" | null;
}

// ---- Nghiệm thu (LD-08), nhật ký, xóa dữ liệu ----
export interface Walk {
  id: string; kind: "exit" | "unplug"; camera_id: string; camera_name: string | null; exit_zone_id: string | null;
  lighting: "day" | "ir"; started_at: ISODate; stopped_at: ISODate | null; passed: boolean | null;
  nvr_event_seen: boolean | null; smart_event: boolean | null; latency_ms: number | null; events: EventTestItem[];
}
export interface CommissioningRun {
  id: string; started_at: ISODate; finished_at: ISODate | null; mode: SiteMode | null; notes: string | null;
  walks: Walk[]; suggested_mode: SiteMode; suggestion_reason: string;
}
export interface AuditEntry { id: string; ts: ISODate; actor: string; action: string; target: string | null; details: string | null; }
export interface EraseResult { deleted_media: number; deleted_bytes: number; }

// ---- Hiệu chỉnh 4 điểm (LD-05) ----
export interface CalibrationResult {
  camera_id: string; points_img: [number, number][]; distances_m: { from: number; to: number; meters: number }[];
  homography: number[]; reproj_error_m: number; quality: "good" | "fair" | "poor"; warnings: string[];
  grid_img: [number, number][][]; created_at: ISODate;
}

/** GET /setup/status (OB-4): máy đã có chủ quán chưa; trang đang mở từ chính máy quầy không. */
export type OnboardingStep = "welcome" | "cameras" | "zones" | "finish";
export interface OnboardingReport {
  started_at: ISODate | null; shadow_started_at: ISODate | null; total_minutes: number | null; active_minutes: number;
  steps: { step: OnboardingStep; seconds: number; visits: number }[];
  suggestions_confirmed: number; suggestions_changed: number; help_requests: number; met_target: boolean;
}
export interface NetProfile { interface_alias: string; category: string; connectivity: string; active: boolean; blocks_phones: boolean; }
export interface SetupStatus { has_owner: boolean; local: boolean; network?: NetProfile[] | null; phones_blocked?: boolean; }
