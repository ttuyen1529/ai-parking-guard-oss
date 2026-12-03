import { useEffect, useState } from "preact/hooks";
import type { PairingCode, Schedule } from "../../api/types";
import { useApp } from "../../app-context";
import { Btn, ErrorLine, useAction } from "../../components/common";
import { PairCode } from "../owner/StaffDevices";
import { HelpButton, useStepTimer } from "./onboarding";

type Preset = "6-22" | "24h" | "custom";

const PRESETS: [Preset, string][] = [["6-22", "Sáng 6h – tối 22h"], ["24h", "Cả ngày 24h"], ["custom", "Tự chọn"]];

/** Lịch mẫu: mọi ngày trong tuần cùng một khung. 00:00–00:00 nghĩa là mở cả ngày (ShopSchedule coi close ≤ open là qua đêm). */
function presetSchedule(p: Exclude<Preset, "custom">): Schedule {
  const [open, close] = p === "6-22" ? ["06:00", "22:00"] : ["00:00", "00:00"];
  return { weekly: Array.from({ length: 7 }, (_, weekday) => ({ weekday, open_time: open, close_time: close })), exceptions: [] };
}

function presetOf(s: Schedule | null): Preset | null {
  if (!s || s.weekly.length !== 7 || s.exceptions.length > 0) return s && s.weekly.length > 0 ? "custom" : null;
  const all = (o: string, c: string) => s.weekly.every((w) => w.open_time === o && w.close_time === c);
  return all("06:00", "22:00") ? "6-22" : all("00:00", "00:00") ? "24h" : "custom";
}

/**
 * OB-10 (docs/tech/10 mục 10.3, màn 4): giờ mở cửa bằng 3 nút mẫu, tên quán, ghép điện thoại của chủ quán bằng QR,
 * in biển thông báo, rồi "Bắt đầu chạy thử" (shadow mode 14 ngày như cũ).
 */
export function Finish() {
  const { api, navigate } = useApp();
  const [sched, setSched] = useState<Schedule | null>(null);
  const [name, setName] = useState("");
  const [savedName, setSavedName] = useState("");
  const [code, setCode] = useState<PairingCode | null>(null);
  const [paired, setPaired] = useState(false);
  useStepTimer("finish");

  useEffect(() => {
    void api.schedule().then(setSched, () => null);
    void api.site().then((s) => { setName(s.name || "Quán của tôi"); setSavedName(s.name); }, () => setName("Quán của tôi"));
  }, []);

  const pick = useAction(async (p: Preset) => {
    if (p === "custom") { navigate("/owner/alerts"); return; }
    setSched(await api.putSchedule(presetSchedule(p)));
  });
  const saveName = useAction(async () => { const s = await api.patchSite({ name: name.trim() || "Quán của tôi" }); setSavedName(s.name); });
  const mkCode = useAction(async () => { setPaired(false); setCode(await api.createPairingCode("owner", "phone")); });

  // Điện thoại quét xong thì có thêm một thiết bị chủ quán: hỏi 3 giây một lần trong lúc mã còn hiện.
  useEffect(() => {
    if (!code || paired) return;
    const since = Date.now() - 5_000;
    const id = setInterval(() => {
      void api.clients().then((cs) => {
        if (cs.some((c) => c.role === "owner" && c.kind === "phone" && !c.revoked_at && new Date(c.created_at).getTime() >= since)) setPaired(true);
      }, () => null);
    }, 3000);
    return () => clearInterval(id);
  }, [code, paired]);

  const start = useAction(async () => {
    if (name.trim() && name.trim() !== savedName) await api.patchSite({ name: name.trim() });
    await api.patchSite({ alert_mode: "shadow" });
    navigate("/owner");
  });

  const cur = presetOf(sched);
  return (
    <div class="center-page">
      <div class="card form finish">
        <h1>Sắp xong rồi</h1>
        <p class="muted">Ba việc nhỏ nữa là bắt đầu chạy thử.</p>

        <section>
          <b>1. Giờ mở cửa</b>
          <p class="muted small">Ngoài giờ này, có người dắt xe là báo ngay.</p>
          <div class="chips" role="radiogroup" aria-label="Giờ mở cửa">
            {PRESETS.map(([p, l]) => (
              <button key={p} role="radio" aria-checked={cur === p} class={`chip${cur === p ? " on" : ""}`} disabled={pick.pending} onClick={() => void pick.run(p)}>{l}</button>
            ))}
          </div>
          <ErrorLine error={pick.error} />
        </section>

        <section>
          <b>2. Tên quán</b>
          <div class="row gap8">
            <input value={name} onInput={(e) => setName((e.target as HTMLInputElement).value)} onBlur={() => { if (name.trim() !== savedName) void saveName.run(); }} aria-label="Tên quán" />
          </div>
          <ErrorLine error={saveName.error} />
        </section>

        <section>
          <b>3. Điện thoại của bạn</b>
          {paired ? (
            <p class="ok-text">Đã ghép điện thoại của bạn. Cảnh báo sẽ hiện trên điện thoại này.</p>
          ) : code ? (
            <>
              <p class="muted small">Mở camera điện thoại, quét mã này.</p>
              <PairCode code={code} onExpired={() => setCode(null)} />
            </>
          ) : (
            <Btn tone="ink" pending={mkCode.pending} onClick={() => void mkCode.run()}>Hiện mã QR</Btn>
          )}
          <p class="muted small">Ghép điện thoại nhân viên để sau, ở mục Nhân viên và thiết bị.</p>
          <ErrorLine error={mkCode.error} />
        </section>

        <section>
          <b>Biển thông báo camera</b>
          <p class="muted small">Luật yêu cầu báo cho khách biết khu vực có camera. In ra và dán ở lối vào bãi xe.</p>
          <Btn tone="ghost" onClick={() => window.open("/setup/sign", "_blank")}>In biển thông báo</Btn>
        </section>

        <HelpButton step="finish" />
        <Btn tone="ink" big pending={start.pending} disabled={!cur} onClick={() => void start.run()}>Bắt đầu chạy thử</Btn>
        {!cur && <p class="muted small">Chọn giờ mở cửa trước.</p>}
        <ErrorLine error={start.error} />
      </div>
    </div>
  );
}

/** Biển A5 in được (07 mục 7.6). Mở ở tab riêng, tự mở hộp thoại in. */
export function Sign() {
  const { api } = useApp();
  const [hours, setHours] = useState<number | null>(null);
  const [shop, setShop] = useState("");
  useEffect(() => {
    void Promise.all([api.privacy().catch(() => null), api.site().catch(() => null)]).then(([p, s]) => {
      setHours(p?.retention_hours ?? 48);
      setShop(s?.name ?? "");
      setTimeout(() => window.print(), 300);
    });
  }, []);
  return (
    <div class="print-sign">
      <div class="print-sign-icon" aria-hidden="true">●</div>
      <h1>Khu vực có camera hỗ trợ trông xe</h1>
      <p>Hình ảnh chỉ dùng để giữ an toàn cho xe của quý khách và tự xóa sau {hours ?? 48} giờ.</p>
      <p>Không nhận diện khuôn mặt. Không quay vỉa hè đối diện.</p>
      {shop && <p class="print-sign-shop">{shop}</p>}
      <button class="no-print link" onClick={() => window.print()}>In lại</button>
    </div>
  );
}
