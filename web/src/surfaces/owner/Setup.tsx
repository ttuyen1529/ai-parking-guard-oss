import { useEffect, useRef, useState } from "preact/hooks";
import { useApp } from "../../app-context";
import { ApiError } from "../../api/client";
import type { CalibrationResult, Camera, Device, DiscoveryJob, EventTestResult, MediaRef, ZoneIn, ZoneKind } from "../../api/types";
import { Band, Btn, ErrorLine, Pill, useAction } from "../../components/common";
import { useLoad } from "./useLoad";
import { HelpButton, useStepTimer } from "../setup/onboarding";

/**
 * LD-02, LD-03, LD-04, LD-06 (docs/ui-ux 3.5, 5.4): thêm đầu ghi (có dò trong mạng), gán vai trò camera,
 * nghe thử sự kiện đầu ghi, vẽ vùng/vạch trên ảnh chụp. Bước hiệu chỉnh mặt đất (LD-05) và ô đỗ thuộc MVP-1.
 */
export function Setup() {
  const { api, navigate } = useApp();
  const devs = useLoad(() => api.devices());
  const [cam, setCam] = useState<string | null>(null);
  const cams = (devs.data ?? []).flatMap((d) => d.cameras);
  useStepTimer("cameras");
  return (
    <>
      <span class="tag">LD-02…06</span>
      <h2>Lắp đặt</h2>
      <p class="muted">Các bước cho người lắp đặt: thêm đầu ghi, gán vai trò camera, đi qua vùng để thử sự kiện, rồi vẽ vùng bãi xe và vạch lối ra.</p>
      <ErrorLine error={devs.error} />
      <AddDevice onAdded={devs.reload} />
      {cams.length > 0 && <CameraConfirm cams={cams} onChange={devs.reload} onDraw={setCam} />}
      {cams.length > 0 && (
        <section class="card setup row between wrap">
          <div><b>Xong phần camera?</b><p class="small muted">Bước cuối: giờ mở cửa, tên quán, ghép điện thoại của bạn và in biển thông báo.</p></div>
          <Btn tone="ink" onClick={() => navigate("/setup/finish")}>Tiếp tục</Btn>
        </section>
      )}
      {(devs.data ?? []).map((d) => <DeviceCard key={d.id} d={d} onChange={devs.reload} onDraw={setCam} />)}
      {cams.length > 0 && (
        <section class="card setup">
          <h3>Vẽ vùng và vạch (LD-06)</h3>
          <div class="chips">
            {cams.map((c) => <button key={c.id} class={`chip${cam === c.id ? " on" : ""}`} onClick={() => setCam(c.id)}>{c.name}</button>)}
          </div>
          {cam && <ZoneEditor key={cam} camera={cams.find((c) => c.id === cam)!} vendor={(devs.data ?? []).find((d) => d.cameras.some((c) => c.id === cam))?.vendor} />}
        </section>
      )}
      {cam && (
        <section class="card setup">
          <h3>Hiệu chỉnh mặt đất (LD-05)</h3>
          <CalibrationEditor key={cam} camera={cams.find((c) => c.id === cam)!} />
        </section>
      )}
    </>
  );
}

function AddDevice({ onAdded }: { onAdded: () => void }) {
  const { api } = useApp();
  const [f, setF] = useState({ host: "", port: "80", user: "admin", pass: "", vendor: "" });
  const [job, setJob] = useState<DiscoveryJob | null>(null);
  const add = useAction(async () => {
    await api.addDevice({ host: f.host.trim(), http_port: Number(f.port) || 80, username: f.user, password: f.pass, vendor: f.vendor || null });
    setF({ ...f, host: "", pass: "" });
    onAdded();
  });
  const scan = useAction(async () => {
    let j = await api.startScan();
    setJob(j);
    while (j.status === "running") {
      await new Promise((r) => setTimeout(r, 1000));
      j = await api.scan(j.job_id);
      setJob(j);
    }
  });
  const set = (k: keyof typeof f) => (e: Event) => setF({ ...f, [k]: (e.target as HTMLInputElement).value });
  return (
    <section class="card setup">
      <h3>Thêm đầu ghi hoặc camera (LD-02)</h3>
      <p class="small muted">Nên tạo tài khoản riêng "apg" trên đầu ghi, chỉ có quyền xem và nhận sự kiện. Mật khẩu được mã hóa trên máy này, không hiện lại.</p>
      <div class="form-grid">
        <label>Địa chỉ IP<input value={f.host} onInput={set("host")} placeholder="192.168.1.64" inputMode="decimal" /></label>
        <label>Cổng HTTP<input value={f.port} onInput={set("port")} inputMode="numeric" /></label>
        <label>Tài khoản<input value={f.user} onInput={set("user")} autoComplete="off" /></label>
        <label>Mật khẩu<input type="password" value={f.pass} onInput={set("pass")} autoComplete="new-password" /></label>
        <label>Hãng
          <select value={f.vendor} onChange={set("vendor")}>
            <option value="">Tự nhận</option><option value="hikvision">Hikvision / HiLook / Ezviz</option><option value="dahua">Dahua / KBVision / Imou</option><option value="onvif">Hãng khác (ONVIF, thường chỉ có motion)</option>
          </select>
        </label>
      </div>
      <div class="row wrap gap8">
        <Btn tone="ink" sm pending={add.pending} disabled={!f.host || !f.pass} onClick={() => add.run()}>Kiểm tra và thêm</Btn>
        <Btn tone="ghost" sm pending={scan.pending} onClick={() => scan.run()}>Dò thiết bị trong mạng</Btn>
      </div>
      <ErrorLine error={add.error ?? scan.error} />
      {job && (
        <div class="list">
          <p class="small muted">{job.status === "running" ? "Đang dò " : "Đã dò "}{job.scanned.join(", ")}{job.status === "running" ? "…" : `: thấy ${job.found.length} thiết bị.`}</p>
          {job.found.map((h) => (
            <div key={h.host} class="row between found">
              <div><b class="mono">{h.host}</b> <span class="muted small">{[h.vendor_guess ?? "chưa rõ hãng", h.model, h.onvif ? "ONVIF" : null, "cổng " + h.open_ports.join(", ")].filter(Boolean).join(" · ")}</span></div>
              <button class="link inline" onClick={() => setF({ ...f, host: h.host, vendor: h.vendor_guess === "dahua" ? "dahua" : h.vendor_guess === "hikvision" || h.vendor_guess === "ezviz" ? "hikvision" : h.onvif ? "onvif" : "" })}>Dùng địa chỉ này</button>
            </div>
          ))}
        </div>
      )}
    </section>
  );
}

const ROLES: [Camera["role"], string][] = [["parking", "Bãi xe"], ["entrance", "Lối vào"], ["door", "Cửa quán"], ["indoor", "Trong quán"], ["other", "Khác"]];

/**
 * OB-9 (docs/tech/10 mục 10.3, màn 3): lưới ảnh chụp mọi kênh, vai trò đã đoán sẵn từ tên kênh trên đầu ghi.
 * Người cài chỉ chạm "Đúng" hoặc chọn vai trò khác; chỉ Bãi xe và Lối vào được giám sát.
 */
function CameraConfirm({ cams, onChange, onDraw }: { cams: Camera[]; onChange: () => void; onDraw: (id: string) => void }) {
  const left = cams.filter((c) => c.role_source !== "owner").length;
  return (
    <section class="card setup">
      <h3>Xác nhận camera</h3>
      <p class="small muted">{left > 0 ? `Còn ${left} camera chờ bạn xác nhận. ` : "Đã xác nhận hết. "}Camera "Trong quán" và "Khác" không được giám sát.</p>
      <div class="cam-grid">
        {cams.map((c) => <CameraTile key={c.id} c={c} onChange={onChange} onDraw={onDraw} />)}
      </div>
      <HelpButton step="cameras" />
    </section>
  );
}

function CameraTile({ c, onChange, onDraw }: { c: Camera; onChange: () => void; onDraw: (id: string) => void }) {
  const { api } = useApp();
  const [img, setImg] = useState<MediaRef | null>(c.snapshot);
  useEffect(() => { if (!img) void api.snapshot(c.id).then(setImg, () => null); }, [c.id]);
  const set = useAction(async (role: Camera["role"]) => { await api.patchCamera(c.id, { role }); onChange(); });
  const label = ROLES.find(([v]) => v === c.role)?.[1] ?? c.role;
  const hint = c.role_source === "guess" ? `Đoán từ tên kênh "${c.name}"` : c.role_source === "default" ? "Chưa đoán được từ tên kênh" : "Đã xác nhận";
  return (
    <div class={`cam-tile${c.role_source === "owner" ? " done" : ""}`}>
      <div class="cam-shot">{img ? <img src={img.url} alt={c.name} /> : <span class="muted small">Đang lấy ảnh…</span>}</div>
      <div class="row between"><b>{c.name}</b><span class="muted small mono">K{c.channel}</span></div>
      <p class="small muted">{hint}: <b>{label}</b></p>
      <div class="chips">
        {ROLES.map(([v, l]) => (
          <button key={v} class={`chip${c.role === v ? " on" : ""}`} disabled={set.pending} onClick={() => void set.run(v)}>
            {c.role === v && c.role_source !== "owner" ? "Đúng: " + l : l}
          </button>
        ))}
      </div>
      {(c.role === "parking" || c.role === "door") && <button class="link inline" onClick={() => onDraw(c.id)}>Vẽ vùng</button>}
      <ErrorLine error={set.error} />
    </div>
  );
}

function DeviceCard({ d, onChange, onDraw }: { d: Device; onChange: () => void; onDraw: (id: string) => void }) {
  const { api } = useApp();
  const [test, setTest] = useState<EventTestResult | null>(null);
  const [left, setLeft] = useState(0);
  const run = useAction(async () => {
    setTest(null);
    const secs = 30;
    setLeft(secs);
    const tick = setInterval(() => setLeft((x) => Math.max(0, x - 1)), 1000);
    try { setTest(await api.eventTest(d.id, secs)); } finally { clearInterval(tick); setLeft(0); }
  });
  const patch = useAction(async (id: string, p: Parameters<typeof api.patchCamera>[1]) => { await api.patchCamera(id, p); onChange(); });
  const del = useAction(async () => { if (confirmDelete()) { await api.deleteDevice(d.id); onChange(); } });
  return (
    <section class="card setup">
      <div class="row between wrap">
        <h3>{d.model ?? d.vendor} <span class="muted small mono">{d.host}{d.http_port && d.http_port !== 80 ? ":" + d.http_port : ""}</span></h3>
        <Pill tone={d.status === "online" ? "ok" : d.status === "auth_failed" || d.status === "offline" ? "red" : "grey"}>
          {d.status === "online" ? "Đang nhận sự kiện" : d.status === "auth_failed" ? "Sai mật khẩu" : d.status === "offline" ? "Mất kết nối" : "Chưa rõ"}
        </Pill>
      </div>
      <p class="small muted">{d.vendor} · firmware {d.firmware ?? "?"} · {d.cameras.length} kênh</p>
      <div class="tw"><table>
        <thead><tr><th>Kênh</th><th>Tên</th><th>Vai trò (LD-03)</th><th>Giám sát</th><th /></tr></thead>
        <tbody>
          {d.cameras.map((c) => (
            <tr key={c.id}>
              <td class="mono">{c.channel}</td>
              <td><input class="cell" defaultValue={c.name} onChange={(e) => patch.run(c.id, { name: (e.target as HTMLInputElement).value })} /></td>
              <td><select value={c.role} onChange={(e) => patch.run(c.id, { role: (e.target as HTMLSelectElement).value as Camera["role"] })}>
                {ROLES.map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select></td>
              <td><select value={c.armed_policy} onChange={(e) => patch.run(c.id, { armed_policy: (e.target as HTMLSelectElement).value as "schedule" })}>
                <option value="schedule">Theo giờ mở cửa</option><option value="always">Luôn luôn</option><option value="never">Không</option></select></td>
              <td><button class="link inline" onClick={() => onDraw(c.id)}>Vẽ vùng</button></td>
            </tr>
          ))}
        </tbody>
      </table></div>
      <ErrorLine error={patch.error ?? del.error} />
      <h3>Thử sự kiện đầu ghi (LD-04)</h3>
      <p class="small muted">Bấm thử rồi đi bộ qua vùng bãi xe. Hệ thống ghi lại đầu ghi có báo "xâm nhập / vượt vạch" lọc người-xe, hay chỉ có chuyển động thô.</p>
      <div class="row wrap gap8">
        <Btn tone="blue" sm pending={run.pending} onClick={() => run.run()}>{run.pending ? `Đang nghe… còn ${left} giây` : "Bắt đầu thử 30 giây"}</Btn>
        <button class="link danger" onClick={() => del.run()}>Gỡ thiết bị</button>
      </div>
      <ErrorLine error={run.error} />
      {test && <EventTestView r={test} />}
    </section>
  );
}

function confirmDelete(): boolean {
  // Không dùng window.confirm ở màn quầy; ở trang lắp đặt chấp nhận được.
  return typeof confirm !== "function" || confirm("Gỡ thiết bị này cùng các camera và vùng đã vẽ?");
}

const KIND_VI: Record<string, string> = {
  motion: "Chuyển động", line_cross: "Vượt vạch", intrusion: "Xâm nhập vùng", region_enter: "Vào vùng", region_exit: "Ra khỏi vùng",
  video_loss: "Mất hình", tamper: "Che camera", io_alarm: "Báo động IO",
};

function EventTestView({ r }: { r: EventTestResult }) {
  return (
    <div class="list">
      {r.verdict === "smart" && <Band tone="green">Đầu ghi có sự kiện phân tích. R0 dùng sự kiện đầu ghi được.</Band>}
      {r.verdict === "motion_only" && <Band tone="amb">Đầu ghi chỉ báo chuyển động thô. R0 vẫn chạy nhưng dễ báo nhầm; nên bật "Xâm nhập vùng" có lọc người/xe trên đầu ghi.</Band>}
      {r.verdict === "none" && <Band tone="red">Không nhận được sự kiện nào trong {r.seconds} giây ({r.heartbeats} tín hiệu sống). Kiểm tra cấu hình sự kiện trên đầu ghi.</Band>}
      {r.events.length > 0 && <div class="tw"><table>
        <thead><tr><th>Giờ</th><th>Camera</th><th>Sự kiện</th><th>Đối tượng</th><th>Vùng</th></tr></thead>
        <tbody>{r.events.slice(0, 30).map((e, i) => (
          <tr key={i}><td class="mono">{new Date(e.ts).toLocaleTimeString("vi-VN")}</td><td>{e.camera_name ?? "kênh " + e.channel}</td>
            <td>{KIND_VI[e.kind] ?? e.kind}{e.state === "stop" ? " (kết thúc)" : ""}</td>
            <td>{e.target === "human" ? "Người" : e.target === "vehicle" ? "Xe" : "Không rõ"}</td><td class="mono">{e.rule_id ?? ""}</td></tr>
        ))}</tbody>
      </table></div>}
    </div>
  );
}

type Tool = "parking_area" | "exit_line" | "door_line" | "exclude" | "privacy_mask";
const TOOLS: [Tool, string, string][] = [
  ["parking_area", "Vùng bãi xe", "Chạm các góc của khu để xe, xong bấm Đóng vùng"],
  ["exit_line", "Vạch lối ra", "Chạm 2 điểm của vạch, rồi chạm mũi tên để đổi phía \"ra ngoài\""],
  ["door_line", "Vạch cửa quán", "Camera thấy cửa: chạm 2 điểm ở ngưỡng cửa, mũi tên chỉ phía ngoài quán. Dùng để đếm người đi ra (R8)"],
  ["exclude", "Vùng bỏ qua", "Khu không tính (cửa nhà bên, lòng đường): AI bỏ qua, ảnh vẫn giữ"],
  ["privacy_mask", "Vùng che", "Vỉa hè đối diện, bàn khách: tô đen trước khi lưu hoặc phân tích"],
];
const COLORS: Record<string, string> = { parking_area: "#1f8a5b", exit_line: "#d23a2a", door_line: "#0891b2", exclude: "#c77d12", privacy_mask: "#111827", slot: "#2563eb", road: "#6b7280", staff_door: "#7c3aed" };
const KIND_LABEL: Record<string, string> = Object.fromEntries(TOOLS.map(([k, l]) => [k, l]));

/** LD-06: vẽ đa giác và vạch có hướng trên ảnh chụp mới nhất, lưu bằng PUT /cameras/{id}/zones. */
function ZoneEditor({ camera, vendor }: { camera: Camera; vendor?: string }) {
  const { api } = useApp();
  const [img, setImg] = useState<MediaRef | null>(null);
  const [zones, setZones] = useState<ZoneIn[]>([]);
  const [tool, setTool] = useState<Tool>("parking_area");
  const [draft, setDraft] = useState<[number, number][]>([]);
  const [msg, setMsg] = useState<string | null>(null);
  const svg = useRef<SVGSVGElement>(null);
  useStepTimer("zones");

  // Vùng đã lưu tải riêng và nhanh; ảnh chụp qua đầu ghi có thể mất vài giây. Nếu người dùng đã bắt đầu vẽ
  // thì không ghi đè bằng dữ liệu tải về muộn.
  const dirty = useRef(false);
  const loadZones = useAction(async () => {
    const z = await api.zones(camera.id);
    // OB-9: camera chưa có vùng mà đầu ghi Hikvision đã cài vùng/vạch thì lấy sẵn (kèm nvr_rule_id), người cài chỉ chọn hướng rồi lưu.
    if (z.length === 0 && vendor === "hikvision" && !dirty.current) { void sync.run(); return; }
    if (!dirty.current) setZones(z.map((x) => ({ id: x.id, kind: x.kind, label: x.label, points_img: x.points_img, out_direction: x.out_direction, nvr_rule_id: x.nvr_rule_id, depth_order: x.depth_order, nvr_out_direction: x.nvr_out_direction ?? null })));
  });
  const load = useAction(async () => { setImg(await api.snapshot(camera.id).catch(() => null)); });
  useEffect(() => { void loadZones.run(); void load.run(); }, [camera.id]);
  const edit = (z: ZoneIn[]) => { dirty.current = true; setZones(z); };

  const save = useAction(async () => {
    setMsg(null);
    try {
      const z = await api.putZones(camera.id, zones);
      setZones(z.map((x) => ({ id: x.id, kind: x.kind, label: x.label, points_img: x.points_img, out_direction: x.out_direction, nvr_rule_id: x.nvr_rule_id, depth_order: x.depth_order, nvr_out_direction: x.nvr_out_direction ?? null })));
      dirty.current = false;
      setMsg("Đã lưu " + z.length + " vùng.");
    } catch (e) {
      // zones_invalid: hiện đúng câu kiểm tra của edge (cạnh cắt nhau, vạch thiếu hướng...).
      if (e instanceof ApiError && e.code === "zones_invalid") throw new Error(e.message);
      throw e;
    }
  });

  // Lấy vùng/vạch đã cài trên đầu ghi (Hikvision), thêm những mã vùng chưa có trong bản vẽ.
  const sync = useAction(async () => {
    const r = await api.syncNvrZones(camera.id);
    const have = new Set(zones.map((z) => z.nvr_rule_id + ":" + z.kind));
    const add = r.zones.filter((z) => !have.has(z.nvr_rule_id + ":" + z.kind));
    edit([...zones, ...add]);
    setMsg(add.length ? `Đã thêm ${add.length} vùng/vạch từ đầu ghi. Vạch lấy từ đầu ghi cần chạm mũi tên để chọn phía "ra ngoài" trước khi lưu.` : "Đầu ghi không có vùng/vạch mới.");
  });

  const click = (ev: MouseEvent) => {
    const r = svg.current!.getBoundingClientRect();
    const p: [number, number] = [round((ev.clientX - r.left) / r.width), round((ev.clientY - r.top) / r.height)];
    const next = [...draft, p];
    if ((tool === "exit_line" || tool === "door_line") && next.length === 2) {
      const n = zones.filter((z) => z.kind === tool).length + 1;
      edit([...zones, { kind: tool, label: (tool === "door_line" ? "Cửa " : "Lối ra ") + n, points_img: next, out_direction: "right" }]);
      setDraft([]);
    } else setDraft(next);
  };
  const close = () => {
    if (draft.length < 3) return;
    const n = zones.filter((z) => z.kind === tool).length + 1;
    edit([...zones, { kind: tool as ZoneKind, label: KIND_LABEL[tool] + " " + n, points_img: draft }]);
    setDraft([]);
  };
  const update = (i: number, p: Partial<ZoneIn>) => edit(zones.map((z, k) => (k === i ? { ...z, ...p } : z)));

  return (
    <div class="zone-editor">
      <div class="chips">
        {TOOLS.map(([k, l]) => <button key={k} class={`chip${tool === k ? " on" : ""}`} onClick={() => { setTool(k); setDraft([]); }}>{l}</button>)}
      </div>
      <p class="small muted">{TOOLS.find((t) => t[0] === tool)![2]}</p>
      <div class="canvas">
        {img ? <img src={img.url} alt={"Ảnh chụp " + camera.name} /> : <div class="img-ph"><span>{load.pending ? "Đang lấy ảnh…" : "Chưa lấy được ảnh từ đầu ghi; vẫn vẽ được trên nền trống."}</span></div>}
        <svg ref={svg} viewBox="0 0 1000 1000" preserveAspectRatio="none" onClick={click}>
          {zones.map((z, i) => z.kind === "exit_line" || z.kind === "door_line"
            ? <Line key={i} z={z} onFlip={() => update(i, { out_direction: z.out_direction === "left" ? "right" : "left" })} />
            : <polygon key={i} points={pts(z.points_img)} fill={COLORS[z.kind]} fill-opacity={z.kind === "privacy_mask" ? 0.75 : 0.25} stroke={COLORS[z.kind]} stroke-width="4" />)}
          {draft.length > 0 && <polyline points={pts(draft)} fill="none" stroke={COLORS[tool]} stroke-width="4" stroke-dasharray="12 8" />}
          {draft.map((p, i) => <circle key={i} cx={p[0] * 1000} cy={p[1] * 1000} r="10" fill={COLORS[tool]} />)}
        </svg>
      </div>
      <div class="row wrap gap8">
        {tool !== "exit_line" && tool !== "door_line" && <Btn tone="ink" sm disabled={draft.length < 3} onClick={close}>Đóng vùng ({draft.length} điểm)</Btn>}
        {draft.length > 0 && <Btn tone="ghost" sm onClick={() => setDraft([])}>Bỏ nét đang vẽ</Btn>}
        <Btn tone="ghost" sm pending={load.pending} onClick={() => load.run()}>Chụp lại ảnh</Btn>
        <Btn tone="ghost" sm pending={sync.pending} onClick={() => sync.run()}>Đọc vùng từ đầu ghi</Btn>
      </div>
      {zones.length > 0 && <div class="tw"><table>
        <thead><tr><th>Loại</th><th>Tên</th><th>Mã vùng trên đầu ghi</th><th /></tr></thead>
        <tbody>{zones.map((z, i) => (
          <tr key={i}>
            <td><span class="swatch" style={{ background: COLORS[z.kind] }} /> {KIND_LABEL[z.kind] ?? z.kind}{z.out_direction ? ` · ra phía ${z.out_direction === "left" ? "trái" : "phải"}` : z.kind === "exit_line" || z.kind === "door_line" ? " · chưa chọn hướng" : ""}
              {z.kind === "door_line" && z.nvr_rule_id && (
                <select class="cell" value={z.nvr_out_direction ?? "both"} aria-label="Chiều ra theo đầu ghi"
                  onChange={(e) => update(i, { nvr_out_direction: (e.target as HTMLSelectElement).value as "a_to_b" })}>
                  <option value="a_to_b">Đầu ghi: A→B là ra</option><option value="b_to_a">Đầu ghi: B→A là ra</option><option value="both">Đầu ghi không phân hướng</option>
                </select>
              )}</td>
            <td><input class="cell" value={z.label ?? ""} onInput={(e) => update(i, { label: (e.target as HTMLInputElement).value })} /></td>
            <td><input class="cell mono" value={z.nvr_rule_id ?? ""} placeholder="vd 1" onInput={(e) => update(i, { nvr_rule_id: (e.target as HTMLInputElement).value || null })} /></td>
            <td><button class="link danger inline" onClick={() => edit(zones.filter((_, k) => k !== i))}>Xóa</button></td>
          </tr>
        ))}</tbody>
      </table></div>}
      <p class="small muted">"Mã vùng trên đầu ghi" nối vùng này với số vùng/vạch đã cài trên đầu ghi, để cảnh báo R0 ghi đúng chỗ. Với vạch cửa, chọn thêm chiều nào của đầu ghi là "ra" để đếm người rời quán.</p>
      <Btn tone="ok" sm pending={save.pending} onClick={() => save.run()}>Lưu vùng cho {camera.name}</Btn>
      <ErrorLine error={save.error ?? loadZones.error ?? sync.error} />
      {msg && <p class="ok-text">{msg}</p>}
    </div>
  );
}

/** Vạch có mũi tên chỉ phía "ra ngoài" (left/right so với chiều vẽ từ điểm 1 sang điểm 2). */
function Line({ z, onFlip }: { z: ZoneIn; onFlip: () => void }) {
  const [a, b] = z.points_img;
  const mx = (a[0] + b[0]) * 500, my = (a[1] + b[1]) * 500;
  const dx = b[0] - a[0], dy = b[1] - a[1];
  const len = Math.hypot(dx, dy) || 1;
  // Toạ độ ảnh có y hướng xuống, nên pháp tuyến bên phải chiều vẽ là (-dy, dx). "left" là phía ngược lại.
  const s = z.out_direction === "left" ? -1 : 1;
  const nx = (-dy / len) * s * 70, ny = (dx / len) * s * 70;
  return (
    <g onClick={(e) => { e.stopPropagation(); onFlip(); }} style={{ cursor: "pointer" }}>
      <line x1={a[0] * 1000} y1={a[1] * 1000} x2={b[0] * 1000} y2={b[1] * 1000} stroke={COLORS[z.kind]} stroke-width="8" />
      <line x1={mx} y1={my} x2={mx + nx} y2={my + ny} stroke={COLORS[z.kind]} stroke-width="6" />
      <circle cx={mx + nx} cy={my + ny} r="14" fill={COLORS[z.kind]} />
    </g>
  );
}

const round = (v: number) => Math.min(1, Math.max(0, Math.round(v * 1000) / 1000));
const pts = (p: [number, number][]) => p.map(([x, y]) => `${x * 1000},${y * 1000}`).join(" ");

const CORNER_VI = ["1. Gần, bên trái", "2. Gần, bên phải", "3. Xa, bên phải", "4. Xa, bên trái"];

/**
 * LD-05 (docs/ui-ux 5.3): chạm 4 điểm trên mặt đất theo thứ tự gần-trái, gần-phải, xa-phải, xa-trái, nhập 2 khoảng cách thật,
 * rồi "Kiểm tra lưới": edge dựng homography và trả lưới 1 m để so với vạch sơn, viên gạch, chiều dài xe máy (~1,9 m).
 */
function CalibrationEditor({ camera }: { camera: Camera }) {
  const { api } = useApp();
  const [img, setImg] = useState<MediaRef | null>(null);
  const [pts, setPts] = useState<[number, number][]>([]);
  const [w, setW] = useState("2");
  const [d, setD] = useState("4");
  const [res, setRes] = useState<CalibrationResult | null>(null);
  const svg = useRef<SVGSVGElement>(null);

  useEffect(() => {
    api.snapshot(camera.id).then(setImg).catch(() => setImg(null));
    api.calibration(camera.id).then((r) => {
      setRes(r); setPts(r.points_img);
      const dist = (a: number, b: number) => r.distances_m.find((x) => (x.from === a && x.to === b) || (x.from === b && x.to === a))?.meters;
      setW(String(dist(1, 2) ?? 2)); setD(String(dist(2, 3) ?? 4));
    }).catch(() => {});
  }, [camera.id]);

  const check = useAction(async () => {
    try { setRes(await api.calibrate(camera.id, pts, Number(w.replace(",", ".")), Number(d.replace(",", ".")))); }
    catch (e) { if (e instanceof ApiError && e.code === "calibration_invalid") throw new Error(e.message); throw e; }
  });

  const click = (ev: MouseEvent) => {
    if (pts.length >= 4) return;
    const r = svg.current!.getBoundingClientRect();
    setPts([...pts, [round((ev.clientX - r.left) / r.width), round((ev.clientY - r.top) / r.height)]]);
    setRes(null);
  };

  return (
    <div class="zone-editor">
      <p class="small muted">Chạm lần lượt 4 điểm trên mặt đất: {CORNER_VI.join(", ")}. Nên chọn góc viên gạch, vạch sơn hoặc chân cột, càng xa nhau càng tốt. Gạch vỉa hè thường 40×40 hoặc 50×50 cm: đếm số viên để ra khoảng cách.</p>
      <div class="canvas">
        {img ? <img src={img.url} alt={"Ảnh chụp " + camera.name} /> : <div class="img-ph"><span>Đang lấy ảnh…</span></div>}
        <svg ref={svg} viewBox="0 0 1000 1000" preserveAspectRatio="none" onClick={click}>
          {res?.grid_img.map((l, i) => <polyline key={i} points={pts2(l)} fill="none" stroke="#facc15" stroke-width="2" stroke-opacity="0.9" />)}
          {pts.length >= 2 && <polyline points={pts2(pts.length === 4 ? [...pts, pts[0]] : pts)} fill="none" stroke="#2563eb" stroke-width="4" />}
          {pts.map((p, i) => (
            <g key={i}>
              <circle cx={p[0] * 1000} cy={p[1] * 1000} r="14" fill="#2563eb" />
              <text x={p[0] * 1000} y={p[1] * 1000 + 6} text-anchor="middle" font-size="18" font-weight="700" fill="#fff">{i + 1}</text>
            </g>
          ))}
        </svg>
      </div>
      <div class="row wrap gap8">
        <label class="small">Cạnh 1→2 (ngang, mét) <input class="cell" inputMode="decimal" value={w} onInput={(e) => { setW((e.target as HTMLInputElement).value); setRes(null); }} /></label>
        <label class="small">Cạnh 2→3 (sâu, mét) <input class="cell" inputMode="decimal" value={d} onInput={(e) => { setD((e.target as HTMLInputElement).value); setRes(null); }} /></label>
        <Btn tone="ink" sm disabled={pts.length !== 4} pending={check.pending} onClick={() => check.run()}>Kiểm tra lưới</Btn>
        {pts.length > 0 && <Btn tone="ghost" sm onClick={() => { setPts([]); setRes(null); }}>Chấm lại</Btn>}
      </div>
      <ErrorLine error={check.error} />
      {res && (
        <div class="list">
          <div class="row gap8">
            <Pill tone={res.quality === "good" ? "ok" : res.quality === "fair" ? "amb" : "red"}>
              Độ chính xác: {res.quality === "good" ? "tốt" : res.quality === "fair" ? "tạm" : "kém"}
            </Pill>
            <span class="small muted">Đã lưu. Lưới vàng là ô 1 m trên mặt đất: một xe máy phải dài khoảng 2 ô.</span>
          </div>
          {res.warnings.map((x) => <Band key={x} tone="amb">{x}</Band>)}
        </div>
      )}
    </div>
  );
}

const pts2 = (p: [number, number][]) => p.map(([x, y]) => `${x * 1000},${y * 1000}`).join(" ");
