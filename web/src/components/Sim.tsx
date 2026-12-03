import { useState } from "preact/hooks";
import { useApp } from "../app-context";

/** Thanh mô phỏng, chỉ hiện khi chạy mock. Bấm để tạo tình huống như ở prototype. */
export function SimPanel() {
  const { mock, navigate } = useApp();
  const [open, setOpenRaw] = useState(() => { try { return sessionStorage.getItem("apg.sim") !== "0"; } catch { return true; } });
  const setOpen = (v: boolean) => { setOpenRaw(v); try { sessionStorage.setItem("apg.sim", v ? "1" : "0"); } catch { /* */ } };
  const [shadow, setShadow] = useState(false);
  if (!mock) return null;
  const slotWithCar = () => mock.slots.find((s) => s.state === "occupied" && !mock.alerts.some((a) => a.ticket_id === s.ticket_id && a.status !== "resolved"))?.label;
  return (
    <div class={`sim ${open ? "" : "closed"}`} role="region" aria-label="Mô phỏng">
      <button class="sim-toggle" onClick={() => setOpen(!open)} aria-expanded={open}>{open ? "Ẩn mô phỏng" : "Mô phỏng"}</button>
      {open && (
        <div class="sim-body">
          <b>Mô phỏng (mock API)</b>
          <button class="chip red" onClick={() => { const s = slotWithCar(); if (s) mock.departure(s, "alert"); }}>Cảnh báo cứng</button>
          <button class="chip amb" onClick={() => { const s = slotWithCar(); if (s) mock.departure(s, "notice"); }}>Thông báo mềm</button>
          <button class="chip" onClick={() => mock.nightIntrusion()}>Ngoài giờ</button>
          <button class="chip blu" onClick={() => mock.otherAck()}>Minh nhận</button>
          <button class="chip" onClick={() => mock.newCar()}>Xe vào</button>
          <button class="chip" onClick={() => mock.toggleCameraLost()}>Rút/cắm camera</button>
          <button class="chip" onClick={() => mock.toggleNvrDown()}>Đầu ghi mất sự kiện</button>
          <button class="chip" onClick={() => mock.dropStreams()}>Ngắt WebSocket</button>
          <label class="switch"><input type="checkbox" checked={shadow} onChange={(e) => { const v = (e.target as HTMLInputElement).checked; setShadow(v); mock.setShadow(v); }} /> Chạy thử</label>
          <button class="chip" onClick={() => { mock.reset(); setShadow(false); }}>Đặt lại</button>
          <span class="sim-sep" />
          <button class="chip" onClick={() => navigate("/counter")}>Quầy</button>
          <button class="chip" onClick={() => navigate("/owner")}>Chủ quán</button>
          <button class="chip" onClick={() => navigate("/pair")}>Ghép (mã 123456)</button>
        </div>
      )}
    </div>
  );
}
