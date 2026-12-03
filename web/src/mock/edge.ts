// Mock apg-edge chạy trong trình duyệt, theo hợp đồng docs/tech/06 (REST 6.5, WebSocket 6.6).
// Dùng khi chưa có edge thật: `npm run dev`, hoặc thêm ?mock=1 vào URL bản build.
// Giữ đúng tên trường, mã lỗi, Idempotency-Key và seq để giao diện không phải sửa khi nối edge thật.

import type {
  Alert, AlertLevel, AlertSettings, Camera, ClientDevice, CounterSnapshot, DailyMetrics, Health, MediaRef,
  PrivacySettings, Resolution, Schedule, ScoreItem, Site, SlotView, Staff, StaffMode, StreamEnvelope, StreamType,
  SystemStatusItem, Ticket,
} from "../api/types";
import type { Request, Response, StreamSocket, Transport } from "../api/transport";
import { isoWithOffset } from "../lib/time";
import { personImage, sceneImage, vehicleImage, type Look } from "./images";

const MIN = 60_000;
const SLOT_LABELS = ["A1", "A2", "A3", "A4", "A5", "A6"];
const LOOKS: Look[] = [
  { shirt: "#2F6FB3", pants: "#2b2b2b", helmet: "#ffffff" },
  { shirt: "#B33A3A", pants: "#222222", helmet: "#ffffff" },
  { shirt: "#F2C230", pants: "#555555", helmet: "#333333" },
  { shirt: "#2E8B57", pants: "#3a3a3a", helmet: null },
  { shirt: "#7A4BB0", pants: "#1f1f1f", helmet: "#d33" },
  { shirt: "#E0E0E0", pants: "#4a3b2a", helmet: "#2463C9" },
];
const BIKE_COLORS = ["#c0392b", "#1f1f1f", "#2463C9", "#e5e5e5", "#8e44ad", "#16a085"];

let idn = 0;
const id = (p: string) => `${p}_${Date.now().toString(36)}${(idn++).toString(36).padStart(3, "0")}`;

interface Sock extends StreamSocket { _role: string; }

export interface MockOptions { now?: () => number; autoTimers?: boolean; }

export class MockEdge implements Transport {
  private now: () => number;
  private auto: boolean;
  seq = 1000;
  private history: StreamEnvelope[] = [];
  private socks = new Set<Sock>();
  private idem = new Map<string, Response>();
  // OB-5: máy demo giả vờ mạng Wi-Fi đang ở Công cộng để thấy cảnh báo ở /setup.
  private net = { interface_alias: "Wi-Fi", category: "Public", connectivity: "Internet", active: true, blocks_phones: true };
  private timers = new Set<ReturnType<typeof setTimeout>>();
  private pairCodes = new Map<string, { role: ClientDevice["role"]; kind: ClientDevice["kind"]; exp: number }>();

  site!: Site;
  staffMode!: StaffMode;
  cameras!: Camera[];
  zonesByCam = new Map<string, never[]>();
  run: unknown = null;
  slots!: SlotView[];
  tickets!: Ticket[];
  alerts!: Alert[];
  system!: SystemStatusItem[];
  staff!: Staff[];
  staffPhotos: Record<string, MediaRef[]> = {};
  clients!: ClientDevice[];
  schedule!: Schedule;
  alertSettings!: AlertSettings;
  privacy!: PrivacySettings;
  ticketNo = 46;
  /** Tên hiển thị của thiết bị mock đang dùng giao diện */
  me = { id: "stf_hoa", name: "Hoa", role: "owner" as ClientDevice["role"] };

  constructor(opts: MockOptions = {}) {
    this.now = opts.now ?? (() => Date.now());
    this.auto = opts.autoTimers ?? true;
    this.reset();
  }

  private iso(ms = this.now()) { return isoWithOffset(ms); }

  private media(kind: string, url: string, ttlMin = 15): MediaRef {
    return { id: id("med"), kind, url, mime: url.startsWith("data:image/svg") ? "image/svg+xml" : "image/jpeg", expires_at: this.iso(this.now() + ttlMin * MIN) };
  }

  reset() {
    for (const h of this.timers) clearTimeout(h);
    this.timers.clear();
    const n = this.now();
    this.site = {
      id: "site_01", name: "Quán cơm Cô Ba", timezone: "Asia/Ho_Chi_Minh",
      mode: "full", alert_mode: "live", r0_mode: "live", monitoring_enabled: true,
      pause_until: null, unattended_until: null, retention_hours: 48,
      shadow_started_at: null, shadow_target_days: 14, now_armed: false, next_change_at: this.iso(n + 3 * 60 * MIN),
    };
    this.staffMode = { active: false, started_by: null, ends_at: null };
    this.cameras = [
      { id: "cam_01", device_id: "dev_01", channel: 1, name: "Bãi xe", role: "parking", role_source: "guess", enabled: true, ai_enabled: true, armed: false, status: "online", snapshot: this.media("snapshot", sceneImage({ label: "CAM 01" })), calibrated: true },
      { id: "cam_02", device_id: "dev_01", channel: 2, name: "Cửa quán", role: "door", role_source: "guess", enabled: true, ai_enabled: true, armed: false, status: "online", snapshot: this.media("snapshot", sceneImage({ label: "CAM 02" })), calibrated: false },
    ];
    this.tickets = [];
    this.slots = SLOT_LABELS.map((label, i) => ({
      id: "zone_" + label.toLowerCase(), label, camera_id: "cam_01", state: "empty", ticket_id: null,
      depth_order: i < 3 ? 0 : 1, points_img: [], since: this.iso(n - 90 * MIN),
    }));
    // 4 xe đang đỗ
    [[0, 52], [2, 47], [3, 18], [5, 6]].forEach(([i, ago]) => this.park(i, n - ago * MIN, false));
    this.alerts = [];
    this.system = [];
    this.staff = [
      { id: "stf_coba", display_name: "Cô Ba", role: "owner", active: true, created_at: this.iso(n - 30 * 24 * 60 * MIN) },
      { id: "stf_hoa", display_name: "Hoa", role: "staff", active: true, created_at: this.iso(n - 20 * 24 * 60 * MIN) },
      { id: "stf_minh", display_name: "Minh", role: "staff", active: true, created_at: this.iso(n - 10 * 24 * 60 * MIN) },
    ];
    this.clients = [
      { id: "cli_01", staff_id: "stf_coba", name: "iPhone Cô Ba", kind: "browser", role: "owner", created_at: this.iso(n - 30 * 24 * 60 * MIN), last_seen_at: this.iso(n - 2 * MIN), revoked_at: null },
      { id: "cli_02", staff_id: "stf_hoa", name: "Samsung A12 của Hoa", kind: "phone", role: "staff", created_at: this.iso(n - 20 * 24 * 60 * MIN), last_seen_at: this.iso(n - 10_000), revoked_at: null },
      { id: "cli_03", staff_id: "stf_minh", name: "Oppo A5s của Minh", kind: "phone", role: "staff", created_at: this.iso(n - 10 * 24 * 60 * MIN), last_seen_at: this.iso(n - 3 * 60 * MIN), revoked_at: null },
      { id: "cli_04", staff_id: null, name: "PC quầy", kind: "counter", role: "staff", created_at: this.iso(n - 30 * 24 * 60 * MIN), last_seen_at: this.iso(n - 5000), revoked_at: null },
    ];
    this.schedule = {
      weekly: [0, 1, 2, 3, 4, 5, 6].map((weekday) => ({ weekday, open_time: "06:00", close_time: "22:00" })),
      exceptions: [],
    };
    this.alertSettings = { telegram: { level: "off", chat_ids: [] }, notice_after_hours: false, tray_volume_min: 70 };
    this.privacy = { retention_hours: 48, blur_faces_in_crops: false };
    this.ticketNo = 46;
    this.emit("resync", {});
  }

  // ---------------- kịch bản cho thanh mô phỏng ----------------

  private park(slotIdx: number, at: number, emit = true) {
    const slot = this.slots[slotIdx];
    if (slot.state === "occupied") return;
    const look = LOOKS[slotIdx % LOOKS.length];
    const t: Ticket = {
      id: id("tkt"), display_no: ++this.ticketNo, camera_id: "cam_01", slot_id: slot.id, slot_label: slot.label,
      state: "parked", owner_status: "known", opened_at: this.iso(at), closed_at: null, close_reason: null,
      vehicle_image: this.media("crop_vehicle", vehicleImage(BIKE_COLORS[slotIdx % BIKE_COLORS.length])),
      owner_image: this.media("crop_person", personImage(look)),
      dwell_minutes: Math.round((this.now() - at) / MIN),
    };
    this.tickets.push(t);
    Object.assign(slot, { state: "occupied", ticket_id: t.id, since: this.iso(at) });
    if (emit) { this.emit("ticket.created", t); this.emit("slot.updated", { ...slot }); }
  }

  newCar() {
    const i = this.slots.findIndex((s) => s.state === "empty");
    if (i >= 0) this.park(i, this.now());
  }

  private ticketAt(label: string): { t: Ticket | undefined; i: number } {
    const i = this.slots.findIndex((s) => s.label === label);
    const t = this.tickets.find((x) => x.id === this.slots[i]?.ticket_id);
    return { t, i };
  }

  departure(label: string, level: "alert" | "notice") {
    const { t, i } = this.ticketAt(label);
    if (!t) return;
    const n = this.now();
    const reasons: ScoreItem[] = level === "alert"
      ? [
        { rule: "R1", code: "taker_mismatch", delta: 0.45, params: { owner_sim: 0.21 } },
        { rule: "R8", code: "no_door_exit", delta: 0.4, params: { window_s: 90 } },
        { rule: "R6", code: "walked_out", delta: 0.15, params: { walked_distance_m: 7.5 } },
      ]
      : [{ rule: "R1", code: "taker_uncertain", delta: 0.2, params: { owner_sim: 0.48 } },
        { rule: "R8", code: "no_door_exit", delta: 0.4, params: { window_s: 90 } }];
    const takerLook = level === "alert" ? { shirt: "#444444", pants: "#555555", helmet: null } : LOOKS[i % LOOKS.length];
    t.state = "flagged";
    const a = this.makeAlert(level, {
      code: "departure_suspicious",
      title: level === "alert" ? `Xe ở ô ${label} vừa bị dắt ra, không thấy ai ra khỏi quán` : `Xe ô ${label} vừa rời, chưa chắc là chủ xe`,
      source: { type: "departure", id: id("dep") }, ticket_id: t.id, first_outward_at: this.iso(n - 2600),
      camera: { id: "cam_01", name: "Bãi xe" },
      images: {
        arrival_person: t.owner_image ?? undefined,
        arrival_vehicle: t.vehicle_image ?? undefined,
        taker: this.media("crop_person", personImage(takerLook)),
        snapshot: [this.media("snapshot", sceneImage({ highlight: true, label: "CAM 01 · " + label }))],
      },
      reasons, score: level === "alert" ? 0.92 : 0.6,
    });
    this.emit("ticket.updated", { ...t });
    this.raise(a);
  }

  nightIntrusion() {
    const a = this.makeAlert("alert", {
      code: "r0_intrusion", title: "Có người vào khu để xe lúc ngoài giờ, camera Bãi xe",
      source: { type: "incident", id: id("inc") }, ticket_id: null, first_outward_at: null,
      camera: { id: "cam_01", name: "Bãi xe" },
      images: { snapshot: [this.media("snapshot", sceneImage({ ir: true, highlight: true, label: "CAM 01 · IR" }))] },
      reasons: [], score: null,
    });
    this.site.now_armed = true;
    this.emitSite();
    this.raise(a);
  }

  toggleCameraLost() {
    const cam = this.cameras[0];
    const n = this.iso();
    if (cam.status === "online") {
      cam.status = "offline";
      const s: SystemStatusItem = { component: "camera:cam_01", status: "down", code: "camera_offline", message: null, since: n };
      this.system = [...this.system.filter((x) => x.component !== s.component), s];
      this.emit("system.status", s);
      for (const sl of this.slots) { sl.state = "unknown"; sl.since = n; this.emit("slot.updated", { ...sl }); }
      this.emit("sound.play", { sound: "system_error", alert_id: null, repeat: 1 });
    } else {
      cam.status = "online";
      this.system = this.system.filter((x) => x.component !== "camera:cam_01");
      this.emit("system.status", { component: "camera:cam_01", status: "ok", code: null, message: null, since: n });
      for (const sl of this.slots) {
        sl.state = sl.ticket_id ? "occupied" : "empty"; sl.since = n; this.emit("slot.updated", { ...sl });
      }
    }
  }

  toggleNvrDown() {
    const has = this.system.some((x) => x.code === "nvr_events_down");
    const n = this.iso();
    const s: SystemStatusItem = has
      ? { component: "device:dev_01", status: "ok", code: null, message: null, since: n }
      : { component: "device:dev_01", status: "down", code: "nvr_events_down", message: null, since: n };
    this.system = has ? this.system.filter((x) => x.component !== s.component) : [...this.system, s];
    this.emit("system.status", s);
  }

  setShadow(on: boolean) {
    this.site.alert_mode = on ? "shadow" : "live";
    this.site.shadow_started_at = on ? this.iso(this.now() - 4 * 24 * 60 * MIN - 3 * 60 * MIN) : null;
    this.emitSite();
  }

  /** Người khác (Minh) bấm "Tôi ra xem" trên máy của họ. */
  otherAck() {
    const a = this.alerts.find((x) => x.status === "active" || x.status === "unacknowledged");
    if (!a) return;
    a.status = "acknowledged"; a.acknowledged_by = { id: "stf_minh", name: "Minh" };
    a.updated_at = this.iso();
    this.emit("alert.updated", { ...a });
  }

  /** Mất kết nối tới máy trông xe: đóng mọi WebSocket. */
  dropStreams() { for (const s of [...this.socks]) { this.socks.delete(s); s.onclose?.(); } }

  // ---------------- nội bộ ----------------

  private makeAlert(level: AlertLevel, p: Pick<Alert, "code" | "title" | "source" | "ticket_id" | "first_outward_at" | "camera" | "images" | "reasons" | "score">): Alert {
    const now = this.iso();
    return {
      id: id("alt"), level, status: "active", shadow: this.site.alert_mode === "shadow",
      created_at: now, updated_at: now, clip: null, acknowledged_by: null, resolved_by: null, resolution: null, note: null,
      ...p,
    };
  }

  private raise(a: Alert) {
    this.alerts.unshift(a);
    if (a.shadow) return; // shadow mode: không gửi kênh nào (05 mục 5.2)
    this.emit("alert.created", { ...a });
    this.emit("sound.play", { sound: a.level === "notice" ? "notice" : "alert", alert_id: a.id, repeat: a.level === "notice" ? 1 : 9 });
    if (!this.auto) return;
    const after = (ms: number, f: () => void) => { const h = setTimeout(() => { this.timers.delete(h); f(); }, ms); this.timers.add(h); };
    if (a.level === "notice") {
      // 2 phút không bấm: vào "Đã bỏ qua" (docs/ui-ux 3.2)
      after(2 * MIN, () => { if (a.status === "active") this.setStatus(a, "unacknowledged"); });
    } else {
      // 30 giây chưa ai nhận: nhắc chuông lần 2, chuyển unacknowledged (04 mục 4.6)
      after(30_000, () => {
        if (a.status !== "active") return;
        this.setStatus(a, "unacknowledged");
        this.emit("sound.play", { sound: "alert", alert_id: a.id, repeat: 1 });
      });
    }
  }

  private setStatus(a: Alert, s: Alert["status"]) {
    a.status = s; a.updated_at = this.iso();
    this.emit("alert.updated", { ...a });
  }

  private emitSite() { this.emit("site.updated", { ...this.site, staff_mode: { ...this.staffMode } }); }

  private emit(type: StreamType, data: unknown) {
    const env: StreamEnvelope = { seq: ++this.seq, type, ts: this.iso(), data };
    if (type !== "sound.play" && type !== "resync") {
      this.history.push(env);
      if (this.history.length > 500) this.history.shift();
    }
    const text = JSON.stringify(env);
    // gửi bất đồng bộ như mạng thật
    for (const s of this.socks) setTimeout(() => s.onmessage?.(text), 0);
  }

  snapshot(): CounterSnapshot {
    const n = this.now();
    for (const t of this.tickets) t.dwell_minutes = Math.round((n - new Date(t.opened_at).getTime()) / MIN);
    return {
      site: { ...this.site }, tickets: this.tickets.map((t) => ({ ...t })), slots: this.slots.map((s) => ({ ...s })),
      alerts: this.alerts.filter((a) => a.status !== "resolved" && !a.shadow).map((a) => ({ ...a })),
      system: this.system.map((s) => ({ ...s })), staff_mode: { ...this.staffMode }, server_time: this.iso(n), stream_seq: this.seq,
    };
  }

  // ---------------- Transport ----------------

  openStream(token: string, sinceSeq: number | null): StreamSocket {
    const sock: Sock = {
      _role: token ? "owner" : "",
      send: (text: string) => {
        try {
          if (JSON.parse(text).type === "ping") setTimeout(() => sock.onmessage?.(JSON.stringify({ seq: this.seq, type: "pong", ts: this.iso(), data: {} })), 0);
        } catch { /* bỏ qua */ }
      },
      close: () => { this.socks.delete(sock); },
      onopen: null, onmessage: null, onclose: null,
    };
    setTimeout(() => {
      this.socks.add(sock);
      sock.onopen?.();
      sock.onmessage?.(JSON.stringify({ seq: this.seq, type: "hello", ts: this.iso(), data: { server_time: this.iso(), stream_seq: this.seq, role: this.me.role } }));
      if (sinceSeq != null && sinceSeq < this.seq) {
        const oldest = this.history[0]?.seq ?? this.seq + 1;
        if (sinceSeq + 1 < oldest) sock.onmessage?.(JSON.stringify({ seq: this.seq, type: "resync", ts: this.iso(), data: {} }));
        else for (const e of this.history) if (e.seq > sinceSeq) sock.onmessage?.(JSON.stringify(e));
      }
    }, 30);
    return sock;
  }

  async request(req: Request): Promise<Response> {
    await new Promise((r) => setTimeout(r, 40)); // độ trễ LAN
    const key = req.headers["Idempotency-Key"];
    if (req.method !== "GET" && key) {
      const hit = this.idem.get(key);
      if (hit) return hit;
    }
    const auth = req.headers.Authorization;
    if (!auth && !req.path.startsWith("/auth/pair") && !req.path.startsWith("/auth/bootstrap") && !req.path.startsWith("/setup/status")) {
      return err(401, "unauthorized", "Thiếu token");
    }
    let res: Response;
    try { res = this.route(req); } catch (e) { res = err(500, "internal", (e as Error).message); }
    if (req.method !== "GET" && key && res.status < 500) this.idem.set(key, res);
    return res;
  }

  private route(req: Request): Response {
    const [path, qs] = req.path.split("?");
    const q = new URLSearchParams(qs ?? "");
    const b = (req.body ?? {}) as Record<string, unknown>;
    const m = req.method;
    const seg = path.split("/").filter(Boolean);
    const n = this.now();

    // ---- xác thực ----
    if (path === "/setup/status" && m === "GET") return ok({ has_owner: true, local: true, network: [this.net], phones_blocked: this.net.blocks_phones });
    if (path === "/setup/events" && m === "POST") return ok({}, 204);
    if (path === "/setup/report" && m === "GET") return ok({
      started_at: this.iso(this.now() - 25 * MIN), shadow_started_at: this.site.shadow_started_at, total_minutes: 17, active_minutes: 15,
      steps: [{ step: "welcome", seconds: 40, visits: 1 }, { step: "cameras", seconds: 420, visits: 2 }, { step: "zones", seconds: 300, visits: 1 }, { step: "finish", seconds: 150, visits: 1 }],
      suggestions_confirmed: 3, suggestions_changed: 1, help_requests: 0, met_target: true,
    });
    if (path === "/setup/network/private" && m === "POST") {
      this.net = { ...this.net, category: "Private", blocks_phones: false };
      return ok({ has_owner: true, local: true, network: [this.net], phones_blocked: false });
    }
    if (path === "/auth/me" && m === "GET") return ok({ role: this.me.role, name: this.me.name, client_id: "cli_01", staff_id: this.me.id, permissions: [] });
    if (path === "/auth/pairing-codes" && m === "POST") {
      const code = String(Math.floor(100000 + Math.random() * 900000));
      const exp = n + 10 * MIN;
      this.pairCodes.set(code, { role: (b.role as ClientDevice["role"]) ?? "staff", kind: (b.kind as ClientDevice["kind"]) ?? "phone", exp });
      return ok({ code, qr_url: `${globalThis.location?.origin ?? "http://127.0.0.1:8640"}/pair?code=${code}`, expires_at: this.iso(exp) }, 201);
    }
    if (path === "/auth/pair" && m === "POST") {
      const code = String(b.code ?? "");
      const pc = this.pairCodes.get(code);
      if (code !== "123456" && (!pc || pc.exp < n)) return err(400, "pair_code_invalid", "Mã không đúng hoặc đã hết hạn");
      this.pairCodes.delete(code);
      const client: ClientDevice = { id: id("cli"), staff_id: null, name: String(b.device_name ?? "Thiết bị mới"), kind: (b.kind as ClientDevice["kind"]) ?? pc?.kind ?? "phone", role: pc?.role ?? "staff", created_at: this.iso(), last_seen_at: this.iso(), revoked_at: null };
      this.clients.push(client);
      return ok({ token: "mock-" + client.id, client }, 201);
    }
    if (path === "/clients" && m === "GET") return ok(this.clients.filter((c) => !c.revoked_at));
    if (seg[0] === "clients" && seg[1] && m === "DELETE") {
      const c = this.clients.find((x) => x.id === seg[1]);
      if (!c) return err(404, "client_not_found", "Không thấy thiết bị");
      c.revoked_at = this.iso();
      return ok(null, 204);
    }

    // ---- quầy ----
    if (path === "/counter/snapshot" && m === "GET") return ok(this.snapshot());
    if (path === "/slots" && m === "GET") return ok(this.slots);
    if (path === "/tickets" && m === "GET") return ok({ items: this.tickets, next_cursor: null });
    if (path === "/cameras" && m === "GET") return ok(this.cameras);
    if (seg[0] === "cameras" && seg.length === 2 && m === "PATCH") {
      const c = this.cameras.find((x) => x.id === seg[1]);
      if (!c) return err(404, "camera_not_found", "Không có camera này.");
      Object.assign(c, b, b.role ? { role_source: "owner" } : {});
      return ok(c);
    }
    // ---- lắp đặt (mock tối thiểu: đầu ghi giả lấy từ camera mẫu, vùng giữ trong RAM) ----
    if (path === "/audit-log" && m === "GET") return ok([{ id: "aud_1", ts: this.iso(n - 5 * MIN), actor: "Cô Ba (owner, cli_01)", action: "change_schedule", target: null, details: null }]);
    if (path === "/data/erase" && m === "POST") return ok({ deleted_media: 3, deleted_bytes: 180_000 });
    if (path === "/commissioning/runs/latest" && m === "GET") return this.run ? ok(this.run) : err(404, "run_not_found", "Chưa có phiên nghiệm thu");
    if (path === "/commissioning/runs" && m === "POST") {
      this.run = { id: "run_mock", started_at: this.iso(), finished_at: null, mode: null, notes: null, walks: [], suggested_mode: "unsupported", suggestion_reason: "Chưa có lượt thử lối ra nào." };
      return ok(this.run, 201);
    }
    if (seg[0] === "commissioning" && this.run) {
      const r = this.run as { walks: Record<string, unknown>[]; suggested_mode: string; suggestion_reason: string; finished_at: string | null; mode: string | null };
      if (seg[3] === "walks" && b.action === "start") {
        const w = { id: id("walk"), kind: b.kind ?? "exit", camera_id: b.camera_id, camera_name: this.cameras.find((c) => c.id === b.camera_id)?.name ?? null, exit_zone_id: null, lighting: b.lighting ?? "day", started_at: this.iso(), stopped_at: null, passed: null, nvr_event_seen: null, smart_event: null, latency_ms: null, events: [] };
        r.walks.push(w); return ok(w, 201);
      }
      if (seg[3] === "walks" && b.action === "stop") {
        const w = r.walks.find((x) => x.id === b.walk_id);
        if (w) Object.assign(w, { stopped_at: this.iso(), passed: true, nvr_event_seen: true, smart_event: w.kind !== "unplug", latency_ms: 1400 });
        r.suggested_mode = "after_hours_only"; r.suggestion_reason = "Mọi lối ra đều có sự kiện đầu ghi.";
        return ok(w);
      }
      if (seg[3] === "finish") { r.finished_at = this.iso(); r.mode = String(b.mode); return ok(r); }
      return ok(r);
    }
    if (path === "/devices" && m === "GET") return ok([{ id: "dev_01", kind: "nvr", vendor: "hikvision", host: "192.168.1.64", http_port: 80, username: "apg", model: "DS-7604NI (mock)", firmware: "V4.x", serial: null, status: "online", last_seen_at: this.iso(), cameras: this.cameras.map((c) => ({ ...c, armed_policy: "schedule" })) }]);
    if (path === "/discovery/scans" && m === "POST") return ok({ job_id: "scan_mock", status: "done", started_at: this.iso(), finished_at: this.iso(), scanned: ["192.168.1.0/24"], found: [{ host: "192.168.1.64", vendor_guess: "hikvision", model: null, onvif: true, open_ports: [80, 554, 8000] }] }, 202);
    if (seg[0] === "cameras" && seg[2] === "zones" && seg[3] === "sync-nvr" && m === "POST") return ok({ source: "hikvision", zones: [{ kind: "parking_area", label: "Vùng đầu ghi 1", points_img: [[0.08, 0.45], [0.92, 0.42], [0.95, 0.9], [0.05, 0.92]], out_direction: null, nvr_rule_id: "1", depth_order: null }] });
    if (seg[0] === "cameras" && seg[2] === "zones") {
      if (m === "GET") return ok(this.zonesByCam.get(seg[1]) ?? []);
      if (m === "PUT") {
        const zs = ((b.zones as Record<string, unknown>[]) ?? []).map((z, i) => ({ ...z, id: (z.id as string) ?? id("zone"), camera_id: seg[1], points_ground: null, depth_order: z.depth_order ?? null, label: z.label ?? null, out_direction: z.out_direction ?? null, nvr_rule_id: z.nvr_rule_id ?? null, _i: i }));
        this.zonesByCam.set(seg[1], zs as unknown as never[]);
        return ok(zs);
      }
    }
    if (seg[0] === "cameras" && seg[2] === "snapshot" && m === "POST") {
      const c = this.cameras.find((x) => x.id === seg[1]);
      return c?.snapshot ? ok(c.snapshot) : err(404, "camera_not_found", "Không thấy camera");
    }
    if (seg[0] === "devices" && seg[2] === "event-test" && m === "POST") return ok({ seconds: Number(b.seconds ?? 30), heartbeats: 6, verdict: "smart", events: [{ ts: this.iso(), channel: 1, camera_id: "cam_01", camera_name: "Bãi xe", kind: "intrusion", state: "start", target: "human", rule_id: "1", direction: null }] });
    if (path === "/alerts" && m === "GET") {
      let items = this.alerts.slice();
      const st = q.get("status"); if (st) items = items.filter((a) => st.split(",").includes(a.status));
      const lv = q.get("level"); if (lv) items = items.filter((a) => lv.split(",").includes(a.level));
      const sh = q.get("shadow"); if (sh) items = items.filter((a) => String(a.shadow) === sh);
      return ok({ items, next_cursor: null });
    }
    if (seg[0] === "alerts" && seg[1]) {
      const a = this.alerts.find((x) => x.id === seg[1]);
      if (!a) return err(404, "alert_not_found", "Không thấy cảnh báo");
      if (!seg[2] && m === "GET") return ok(a);
      if (seg[2] === "ack" && m === "POST") {
        if (a.status === "resolved") return err(409, "alert_resolved", "Cảnh báo đã đóng");
        if (a.status !== "acknowledged") {
          a.status = "acknowledged"; a.acknowledged_by = { id: this.me.id, name: this.me.name }; a.updated_at = this.iso();
          this.emit("alert.updated", { ...a });
        }
        return ok({ ...a });
      }
      if (seg[2] === "resolve" && m === "POST") {
        const r = b.resolution as Resolution;
        const valid: Resolution[] = ["normal", "owner", "acquaintance", "staff", "false_detection", "suspicious_checked", "theft", "unknown"];
        if (!valid.includes(r)) return err(422, "invalid_resolution", "resolution không hợp lệ");
        if (a.status === "resolved") return err(409, "alert_resolved", "Cảnh báo đã đóng");
        a.status = "resolved"; a.resolution = r; a.note = (b.note as string) ?? null;
        a.resolved_by = { id: this.me.id, name: this.me.name }; a.updated_at = this.iso();
        if (a.ticket_id) {
          const t = this.tickets.find((x) => x.id === a.ticket_id);
          if (t) {
            this.tickets = this.tickets.filter((x) => x !== t);
            t.state = "closed"; t.closed_at = this.iso(); t.close_reason = "left_flagged";
            this.emit("ticket.closed", t);
            const sl = this.slots.find((s) => s.ticket_id === t.id);
            if (sl) { sl.state = "empty"; sl.ticket_id = null; sl.since = this.iso(); this.emit("slot.updated", { ...sl }); }
          }
        }
        this.emit("alert.updated", { ...a });
        return ok({ ...a });
      }
      if (seg[2] === "seen" && m === "POST") return ok(null, 204);
    }

    // ---- quán ----
    if (path === "/site") {
      if (m === "GET") return ok(this.site);
      if (m === "PATCH") {
        for (const k of ["name", "alert_mode", "r0_mode", "retention_hours", "monitoring_enabled"] as const) {
          if (k in b) (this.site as unknown as Record<string, unknown>)[k] = b[k];
        }
        if ("alert_mode" in b) this.site.shadow_started_at = b.alert_mode === "shadow" ? this.iso() : null;
        this.emitSite();
        return ok(this.site);
      }
    }
    if (path === "/site/staff-mode") {
      if (m === "POST") {
        const minutes = Number(b.minutes);
        if (!(minutes >= 5 && minutes <= 15)) return err(422, "invalid_minutes", "minutes phải từ 5 đến 15");
        this.staffMode = { active: true, started_by: this.me.name, ends_at: this.iso(n + minutes * MIN) };
        if (this.auto) {
          const h = setTimeout(() => { this.timers.delete(h); this.staffMode = { active: false, started_by: null, ends_at: null }; this.emitSite(); }, minutes * MIN);
          this.timers.add(h);
        }
      } else if (m === "DELETE") this.staffMode = { active: false, started_by: null, ends_at: null };
      this.emitSite();
      return ok(this.staffMode);
    }
    if (path === "/site/unattended") {
      this.site.unattended_until = m === "POST" ? this.iso(n + Number(b.minutes ?? 60) * MIN) : null;
      this.emitSite();
      return ok(this.site);
    }
    if (path === "/site/pause") {
      this.site.pause_until = m === "POST" ? this.iso(n + Number(b.minutes ?? 30) * MIN) : null;
      this.emitSite();
      return ok(this.site);
    }
    if (path === "/schedule") {
      if (m === "GET") return ok(this.schedule);
      if (m === "PUT") {
        const s = b as unknown as Schedule;
        const bad = (s.weekly ?? []).find((w) => !/^\d\d:\d\d$/.test(w.open_time) || !/^\d\d:\d\d$/.test(w.close_time) || w.weekday < 0 || w.weekday > 6);
        if (bad) return err(422, "invalid_schedule", "Giờ phải dạng HH:MM, weekday 0..6");
        this.schedule = { weekly: s.weekly ?? [], exceptions: s.exceptions ?? [] };
        return ok(this.schedule);
      }
    }
    if (path === "/settings/alerts") {
      if (m === "GET") return ok(this.alertSettings);
      if (m === "PATCH") { this.alertSettings = { ...this.alertSettings, ...(b as Partial<AlertSettings>) }; return ok(this.alertSettings); }
    }
    if (path === "/settings/alerts/test" && m === "POST") {
      this.emit("sound.play", { sound: "notice", alert_id: null, repeat: 1 });
      return ok(null, 204);
    }
    if (path === "/settings/privacy") {
      if (m === "GET") return ok(this.privacy);
      if (m === "PATCH") {
        const r = b.retention_hours as number | undefined;
        if (r !== undefined && (r < 24 || r > 72)) return err(422, "invalid_retention", "retention_hours phải từ 24 đến 72");
        this.privacy = { ...this.privacy, ...(b as Partial<PrivacySettings>) };
        this.site.retention_hours = this.privacy.retention_hours;
        return ok(this.privacy);
      }
    }
    if (seg[0] === "staff") {
      if (!seg[1] && m === "GET") return ok(this.staff);
      if (!seg[1] && m === "POST") {
        const name = String(b.display_name ?? "").trim();
        if (!name) return err(422, "invalid_name", "Cần tên nhân viên");
        const s: Staff = { id: id("stf"), display_name: name, role: (b.role as Staff["role"]) ?? "staff", active: true, created_at: this.iso() };
        this.staff.push(s);
        return ok(s, 201);
      }
      const s = this.staff.find((x) => x.id === seg[1]);
      if (!s) return err(404, "staff_not_found", "Không thấy nhân viên");
      if (seg[2] === "appearance") {
        const photos = (this.staffPhotos[s.id] ??= []);
        if (m === "GET") return ok(photos);
        if (m === "POST") {
          if (photos.length >= 5) return err(409, "too_many_photos", "Tối đa 5 ảnh mỗi nhân viên; xóa bớt trước.");
          const p = this.media("ref_image", "data:image/jpeg;base64," + String(b.image_base64 ?? ""));
          photos.push(p);
          s.appearance_photos = photos.length;
          return ok(p, 201);
        }
        if (m === "DELETE") { this.staffPhotos[s.id] = []; s.appearance_photos = 0; return ok(null, 204); }
      }
      if (m === "PATCH") {
        Object.assign(s, b);
        if (b.on_shift === false || b.active === false) { this.staffPhotos[s.id] = []; s.appearance_photos = 0; }
        return ok(s);
      }
      if (m === "DELETE") { s.active = false; return ok(null, 204); }
    }
    if (path === "/health" && m === "GET") {
      const h: Health = { status: this.system.some((s) => s.status === "down") ? "down" : this.system.length ? "degraded" : "ok", components: this.system, cpu: 34, ram: 61, disk_free_gb: 182, uptime_s: 3 * 86400 + 4200, version: "0.1.0-mock" };
      return ok(h);
    }
    if (path === "/metrics/daily" && m === "GET") {
      const today = this.alerts;
      const d: DailyMetrics = {
        date: (q.get("to") ?? "").slice(0, 10), departures: 86 + this.tickets.length,
        alerts: today.filter((a) => a.level === "alert" || a.level === "critical").length + 1,
        notices: today.filter((a) => a.level === "notice").length + 1,
        false_alerts: today.filter((a) => a.resolution === "false_detection").length + 1,
        latency_p95_ms: 3100, coverage_minutes_lost: 7,
      };
      return ok([d]);
    }
    return err(404, "not_found", `${m} ${path} chưa có trong mock`);
  }
}

function ok(body: unknown, status = 200): Response { return { status, body }; }
function err(status: number, code: string, message: string): Response { return { status, body: { error: { code, message } } }; }
