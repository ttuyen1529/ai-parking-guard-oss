import type {
  Alert, AlertSettings, ArmedPolicy, CalibrationResult, AuditEntry, CommissioningRun, EraseResult, Walk, Camera, ClientDevice, Device, DeviceCreate, DiscoveryJob, EventTestResult, MediaRef, Zone, ZoneIn, CounterSnapshot, DailyMetrics, Health, Me, Page,
  PairResult, PairingCode, PrivacySettings, SetupStatus, Resolution, Schedule, Site, Staff, StaffMode, ApiErrorBody, OnboardingReport, OnboardingStep } from "./types";
import type { Request, Transport } from "./transport";
import { uuid } from "../lib/uuid";

export class ApiError extends Error {
  constructor(public status: number, public code: string, message: string) { super(message); }
}

const TOKEN_KEY = "apg.token";

export function loadToken(): string | null {
  try { return localStorage.getItem(TOKEN_KEY); } catch { return null; }
}
export function saveToken(t: string | null) {
  try { t ? localStorage.setItem(TOKEN_KEY, t) : localStorage.removeItem(TOKEN_KEY); } catch { /* chế độ riêng tư */ }
}

/**
 * Client REST theo 06 mục 6.5.
 * Mọi POST/PUT/PATCH/DELETE gửi Idempotency-Key. Khóa gắn với "hành động" (vd `resolve:alt_1`),
 * nên bấm 2 lần hoặc gửi lại khi mạng chập chờn dùng cùng một khóa và edge trả đúng kết quả lần đầu.
 */
export class ApiClient {
  private inflight = new Map<string, string>();
  token: string | null;

  constructor(public transport: Transport, token: string | null = loadToken()) { this.token = token; }

  /** Khóa chống bấm trùng cho một hành động; giữ tới khi hành động thành công. */
  keyFor(action: string): string {
    let k = this.inflight.get(action);
    if (!k) { k = uuid(); this.inflight.set(action, k); }
    return k;
  }

  async call<T>(method: Request["method"], path: string, body?: unknown, action?: string): Promise<T> {
    const headers: Record<string, string> = { Accept: "application/json" };
    if (this.token) headers.Authorization = `Bearer ${this.token}`;
    const mutating = method !== "GET";
    const act = action ?? `${method} ${path} ${body === undefined ? "" : JSON.stringify(body)}`;
    if (mutating) headers["Idempotency-Key"] = this.keyFor(act);
    let res;
    try {
      res = await this.transport.request({ method, path, body, headers });
    } catch {
      throw new ApiError(0, "network", "Không kết nối được tới máy trông xe");
    }
    if (res.status >= 200 && res.status < 300) {
      if (mutating) this.inflight.delete(act);
      return res.body as T;
    }
    if (mutating && res.status >= 400 && res.status < 500) this.inflight.delete(act);
    const e = (res.body as ApiErrorBody | null)?.error;
    if (!e && res.status >= 500) throw new ApiError(res.status, "server_unavailable", "Máy trông xe không phản hồi");
    throw new ApiError(res.status, e?.code ?? "http_" + res.status, e?.message ?? "Lỗi " + res.status);
  }

  // Xác thực
  pair(code: string, device_name: string, kind: ClientDevice["kind"]) {
    return this.call<PairResult>("POST", "/auth/pair", { code, device_name, kind }, "pair:" + code);
  }
  me() { return this.call<Me>("GET", "/auth/me"); }
  setupStatus() { return this.call<SetupStatus>("GET", "/setup/status"); }
  setupEvent(step: OnboardingStep, kind: "enter" | "leave" | "help") { return this.call<void>("POST", "/setup/events", { step, kind }, "setup-event:" + uuid()); }
  setupReport() { return this.call<OnboardingReport>("GET", "/setup/report"); }
  makeNetworkPrivate() { return this.call<SetupStatus>("POST", "/setup/network/private", {}, "network-private:" + uuid()); }
  bootstrap(site_name?: string) { return this.call<PairResult>("POST", "/auth/bootstrap", { site_name }, "bootstrap"); }
  createPairingCode(role: "staff" | "owner" | "installer", kind: ClientDevice["kind"]) {
    return this.call<PairingCode>("POST", "/auth/pairing-codes", { role, kind }, "pairing:" + uuid());
  }
  clients() { return this.call<ClientDevice[]>("GET", "/clients"); }
  revokeClient(id: string) { return this.call<void>("DELETE", `/clients/${id}`, undefined, "revoke:" + id); }

  // Quầy
  counterSnapshot() { return this.call<CounterSnapshot>("GET", "/counter/snapshot"); }
  alerts(q: Record<string, string> = {}) {
    const s = new URLSearchParams(q).toString();
    return this.call<Page<Alert>>("GET", "/alerts" + (s ? "?" + s : ""));
  }
  alert(id: string) { return this.call<Alert>("GET", `/alerts/${id}`); }
  ack(id: string) { return this.call<Alert>("POST", `/alerts/${id}/ack`, {}, "ack:" + id); }
  resolve(id: string, resolution: Resolution, note?: string) {
    return this.call<Alert>("POST", `/alerts/${id}/resolve`, note ? { resolution, note } : { resolution }, "resolve:" + id);
  }
  seen(id: string, shown_at: string) {
    return this.call<void>("POST", `/alerts/${id}/seen`, { shown_at }, "seen:" + id);
  }
  startStaffMode(minutes: number) {
    return this.call<StaffMode>("POST", "/site/staff-mode", { minutes }, "staff-mode:start");
  }
  stopStaffMode() { return this.call<StaffMode>("DELETE", "/site/staff-mode", undefined, "staff-mode:stop"); }
  startUnattended(minutes: number) {
    return this.call<Site>("POST", "/site/unattended", { minutes }, "unattended:start");
  }
  stopUnattended() { return this.call<Site>("DELETE", "/site/unattended", undefined, "unattended:stop"); }

  // Chủ quán
  site() { return this.call<Site>("GET", "/site"); }
  patchSite(p: Partial<Pick<Site, "name" | "alert_mode" | "r0_mode" | "retention_hours" | "monitoring_enabled">>) {
    return this.call<Site>("PATCH", "/site", p);
  }
  pause(minutes: number) { return this.call<Site>("POST", "/site/pause", { minutes }, "pause:start"); }
  unpause() { return this.call<Site>("DELETE", "/site/pause", undefined, "pause:stop"); }
  schedule() { return this.call<Schedule>("GET", "/schedule"); }
  putSchedule(s: Schedule) { return this.call<Schedule>("PUT", "/schedule", s); }
  alertSettings() { return this.call<AlertSettings>("GET", "/settings/alerts"); }
  patchAlertSettings(p: Partial<AlertSettings>) { return this.call<AlertSettings>("PATCH", "/settings/alerts", p); }
  testAlert() { return this.call<void>("POST", "/settings/alerts/test", {}, "alert-test:" + uuid()); }
  privacy() { return this.call<PrivacySettings>("GET", "/settings/privacy"); }
  patchPrivacy(p: Partial<PrivacySettings>) { return this.call<PrivacySettings>("PATCH", "/settings/privacy", p); }
  staff() { return this.call<Staff[]>("GET", "/staff"); }
  addStaff(display_name: string, role: Staff["role"]) {
    return this.call<Staff>("POST", "/staff", { display_name, role }, "staff-add:" + display_name);
  }
  patchStaff(id: string, p: Partial<Pick<Staff, "display_name" | "active" | "on_shift">>) {
    return this.call<Staff>("PATCH", `/staff/${id}`, p);
  }
  staffPhotos(id: string) { return this.call<MediaRef[]>("GET", `/staff/${id}/appearance`); }
  addStaffPhoto(id: string, imageBase64: string) {
    return this.call<MediaRef>("POST", `/staff/${id}/appearance`, { image_base64: imageBase64 }, "staff-photo:" + uuid());
  }
  deleteStaffPhotos(id: string) { return this.call<void>("DELETE", `/staff/${id}/appearance`); }
  cameras() { return this.call<Camera[]>("GET", "/cameras"); }

  // Lắp đặt
  devices() { return this.call<Device[]>("GET", "/devices"); }
  addDevice(d: DeviceCreate) { return this.call<Device>("POST", "/devices", d, "device-add:" + d.host + ":" + (d.http_port ?? 80)); }
  deleteDevice(id: string) { return this.call<void>("DELETE", `/devices/${id}`, undefined, "device-del:" + id); }
  eventTest(id: string, seconds: number) { return this.call<EventTestResult>("POST", `/devices/${id}/event-test`, { seconds }, "event-test:" + id + ":" + uuid()); }
  patchCamera(id: string, p: Partial<{ name: string; role: Camera["role"]; enabled: boolean; armed_policy: ArmedPolicy }>) {
    return this.call<Camera>("PATCH", `/cameras/${id}`, p, "camera:" + id + ":" + uuid());
  }
  snapshot(cameraId: string) { return this.call<MediaRef>("POST", `/cameras/${cameraId}/snapshot`, {}, "snapshot:" + cameraId + ":" + uuid()); }
  zones(cameraId: string) { return this.call<Zone[]>("GET", `/cameras/${cameraId}/zones`); }
  putZones(cameraId: string, zones: ZoneIn[]) { return this.call<Zone[]>("PUT", `/cameras/${cameraId}/zones`, { zones }, "zones:" + cameraId + ":" + uuid()); }
  calibration(cameraId: string) { return this.call<CalibrationResult>("GET", `/cameras/${cameraId}/calibration`); }
  calibrate(cameraId: string, points_img: [number, number][], width: number, depth: number) {
    return this.call<CalibrationResult>("POST", `/cameras/${cameraId}/calibration`,
      { points_img, distances_m: [{ from: 1, to: 2, meters: width }, { from: 2, to: 3, meters: depth }] }, "calibrate:" + cameraId + ":" + uuid());
  }
  latestRun() { return this.call<CommissioningRun>("GET", "/commissioning/runs/latest"); }
  startRun() { return this.call<CommissioningRun>("POST", "/commissioning/runs", {}, "run:" + uuid()); }
  getRun(id: string) { return this.call<CommissioningRun>("GET", `/commissioning/runs/${id}`); }
  startWalk(runId: string, w: { kind: "exit" | "unplug"; camera_id: string; lighting: "day" | "ir"; exit_zone_id?: string | null }) {
    return this.call<Walk>("POST", `/commissioning/runs/${runId}/walks`, { action: "start", ...w }, "walk-start:" + uuid());
  }
  stopWalk(runId: string, walkId: string) { return this.call<Walk>("POST", `/commissioning/runs/${runId}/walks`, { action: "stop", walk_id: walkId }, "walk-stop:" + walkId); }
  finishRun(runId: string, mode: string, notes: string) { return this.call<CommissioningRun>("POST", `/commissioning/runs/${runId}/finish`, { mode, notes }, "run-finish:" + runId); }
  auditLog(limit = 100) { return this.call<AuditEntry[]>("GET", `/audit-log?limit=${limit}`); }
  eraseData(from: string, to: string, camera_id?: string | null) {
    return this.call<EraseResult>("POST", "/data/erase", camera_id ? { from, to, camera_id } : { from, to }, "erase:" + uuid());
  }
  syncNvrZones(cameraId: string) { return this.call<{ zones: ZoneIn[]; source: string }>("POST", `/cameras/${cameraId}/zones/sync-nvr`, {}, "sync-nvr:" + cameraId + ":" + uuid()); }
  startScan(subnets?: string[]) { return this.call<DiscoveryJob>("POST", "/discovery/scans", subnets ? { subnets } : {}, "scan:" + uuid()); }
  scan(id: string) { return this.call<DiscoveryJob>("GET", `/discovery/scans/${id}`); }
  health() { return this.call<Health>("GET", "/health"); }
  dailyMetrics(from: string, to: string) {
    return this.call<DailyMetrics[]>("GET", `/metrics/daily?from=${from}&to=${to}`);
  }
}
