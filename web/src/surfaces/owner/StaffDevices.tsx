import { useEffect, useRef, useState } from "preact/hooks";
import type { PairingCode, Staff } from "../../api/types";
import { useApp } from "../../app-context";
import { Btn, ErrorLine, Pill, useAction } from "../../components/common";
import { t } from "../../i18n";
import { countdown, hhmm, ddmm } from "../../lib/time";
import { useTick } from "../../store/counter";
import { useLoad } from "./useLoad";

/**
 * CQ-04: nhân viên, thiết bị đã ghép, ghép QR, thu hồi. Không có ảnh khuôn mặt cận. Ảnh ngoại hình toàn thân chỉ cho ca hiện tại
 * (TUY-123): bật "Trong ca" và chụp 1–5 ảnh để hệ thống không báo khi nhân viên dắt xe; hết ca thì ảnh tự xóa (tối đa 16 giờ).
 */
export function StaffDevices() {
  const { api } = useApp();
  const staff = useLoad(() => api.staff());
  const clients = useLoad(() => api.clients());
  const [name, setName] = useState("");
  const [code, setCode] = useState<PairingCode | null>(null);
  const [kind, setKind] = useState<"phone" | "counter">("phone");
  const [revoking, setRevoking] = useState<string | null>(null);
  const add = useAction(async () => { await api.addStaff(name.trim(), "staff"); setName(""); staff.reload(); });
  const toggle = useAction(async (s: Staff) => { await api.patchStaff(s.id, { active: !s.active }); staff.reload(); });
  const shift = useAction(async (s: Staff) => { await api.patchStaff(s.id, { on_shift: !s.on_shift }); staff.reload(); });
  const photo = useAction(async (s: Staff, f: File) => { await api.addStaffPhoto(s.id, await jpegBase64(f)); staff.reload(); });
  const mk = useAction(async () => setCode(await api.createPairingCode("staff", kind)));
  const revoke = useAction(async (id: string) => { await api.revokeClient(id); setRevoking(null); clients.reload(); });
  const now = Date.now();
  return (
    <>
      <span class="tag">CQ-04</span>
      <h2>Nhân viên và thiết bị</h2>
      <ErrorLine error={staff.error ?? clients.error} />
      <div class="tw"><table>
        <thead><tr><th>Tên</th><th>Vai trò</th><th>Tình trạng</th><th>Ca trực</th><th /></tr></thead>
        <tbody>{(staff.data ?? []).map((s) => (
          <tr key={s.id}><td><b>{s.display_name}</b></td><td>{t("role." + s.role)}</td>
            <td>{s.active ? <Pill tone="ok">Đang làm</Pill> : <Pill tone="grey">Đã nghỉ</Pill>}</td>
            <td>{s.role === "staff" && s.active && (
              <span class="row wrap gap8">
                <label class="radio"><input type="checkbox" checked={!!s.on_shift} onChange={() => shift.run(s)} /> Trong ca</label>
                {s.on_shift && (
                  <label class="link">
                    {(s.appearance_photos ?? 0) > 0 ? `${s.appearance_photos} ảnh · thêm` : "Chụp ảnh đồng phục"}
                    <input type="file" accept="image/*" capture="environment" hidden
                      onChange={(e) => { const f = (e.target as HTMLInputElement).files?.[0]; if (f) void photo.run(s, f); (e.target as HTMLInputElement).value = ""; }} />
                  </label>
                )}
              </span>
            )}</td>
            <td>{s.role !== "owner" && <button class="link" onClick={() => toggle.run(s)}>{s.active ? "Cho nghỉ" : "Đi làm lại"}</button>}</td></tr>
        ))}</tbody>
      </table></div>
      <form class="row wrap gap8" onSubmit={(e) => { e.preventDefault(); if (name.trim()) void add.run(); }}>
        <input type="text" placeholder="Tên nhân viên mới" value={name} onInput={(e) => setName((e.target as HTMLInputElement).value)} maxLength={40} class="grow" />
        <Btn tone="ink" sm type="submit" pending={add.pending} disabled={!name.trim()}>Thêm nhân viên</Btn>
      </form>
      <ErrorLine error={add.error ?? toggle.error ?? shift.error ?? photo.error} />
      <p class="muted small">Ảnh ca trực chụp toàn thân, đứng ở bãi xe, mặc đồng phục nếu có. Chỉ dùng để không báo khi nhân viên dắt xe; tự xóa khi hết ca hoặc sau 16 giờ. Cần nhân viên đồng ý.</p>

      <h3>Thiết bị đã ghép</h3>
      <div class="tw"><table>
        <thead><tr><th>Thiết bị</th><th>Loại</th><th>Lần cuối</th><th /></tr></thead>
        <tbody>{(clients.data ?? []).map((c) => {
          const ago = c.last_seen_at ? now - new Date(c.last_seen_at).getTime() : Infinity;
          return (
            <tr key={c.id}><td><b>{c.name}</b><div class="muted xs">{t("role." + c.role)}</div></td><td>{t("kind." + c.kind)}</td>
              <td>{ago < 2 * 60_000 ? <Pill tone="ok">Đang kết nối</Pill> : c.last_seen_at ? <span class="muted">{hhmm(c.last_seen_at)} {ddmm(c.last_seen_at)}</span> : "—"}</td>
              <td>{revoking === c.id
                ? <span class="row gap8"><button class="link danger" onClick={() => revoke.run(c.id)}>Bấm lần nữa để thu hồi</button><button class="link" onClick={() => setRevoking(null)}>Thôi</button></span>
                : <button class="link" onClick={() => setRevoking(c.id)}>Thu hồi</button>}</td></tr>
          );
        })}</tbody>
      </table></div>
      <ErrorLine error={revoke.error} />

      <div class="card">
        <b>Ghép thiết bị mới</b>
        <p class="muted small">Mở camera điện thoại quét mã QR, hoặc vào trang ghép và nhập mã 6 số. Mã hết hạn sau 10 phút.</p>
        <div class="row wrap gap8">
          <label class="radio"><input type="radio" checked={kind === "phone"} onChange={() => setKind("phone")} /> Điện thoại nhân viên</label>
          <label class="radio"><input type="radio" checked={kind === "counter"} onChange={() => setKind("counter")} /> Màn quầy</label>
          <Btn tone="ink" sm onClick={() => mk.run()} pending={mk.pending}>Tạo mã ghép</Btn>
        </div>
        <ErrorLine error={mk.error} />
        {code && <PairCode code={code} onExpired={() => setCode(null)} />}
      </div>
    </>
  );
}

/** Ảnh chụp từ điện thoại → JPEG ≤ 800 px (vừa giới hạn 2 MB của apg-edge, bỏ EXIF/vị trí) → base64. */
async function jpegBase64(f: File): Promise<string> {
  const bmp = await createImageBitmap(f);
  const k = Math.min(1, 800 / Math.max(bmp.width, bmp.height));
  const c = document.createElement("canvas");
  c.width = Math.round(bmp.width * k);
  c.height = Math.round(bmp.height * k);
  c.getContext("2d")!.drawImage(bmp, 0, 0, c.width, c.height);
  return c.toDataURL("image/jpeg", 0.85).split(",")[1];
}

export function PairCode({ code, onExpired }: { code: PairingCode; onExpired: () => void }) {
  const now = useTick();
  const ref = useRef<HTMLDivElement>(null);
  const left = new Date(code.expires_at).getTime() - now;
  useEffect(() => { if (left <= 0) onExpired(); }, [left <= 0]);
  useEffect(() => {
    let live = true;
    // qrcode-generator chỉ tải khi cần, để màn quầy nhẹ
    import("qrcode-generator").then(({ default: qrcode }) => {
      if (!live || !ref.current) return;
      const qr = qrcode(0, "M");
      qr.addData(code.qr_url);
      qr.make();
      ref.current.innerHTML = qr.createSvgTag({ cellSize: 5, margin: 2, scalable: true });
    }).catch(() => {});
    return () => { live = false; };
  }, [code.qr_url]);
  return (
    <div class="paircode">
      <div class="qr" ref={ref} role="img" aria-label="Mã QR ghép thiết bị" />
      <div>
        <div class="muted small">Mã ghép</div>
        <div class="mono code-big">{code.code.slice(0, 3)} {code.code.slice(3)}</div>
        <div class="muted small">Còn {countdown(code.expires_at, now)}</div>
        <div class="muted xs break">{code.qr_url}</div>
      </div>
    </div>
  );
}
