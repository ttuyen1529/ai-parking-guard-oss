import { useApp } from "../../app-context";
import { Band, ErrorLine } from "../../components/common";
import { Icon, type IconName } from "../../components/Icon";
import { fmtNum } from "../../i18n";
import { ddmm, shadowDay, isShadow, weekdayVi, ymd } from "../../lib/time";
import { useStore } from "../../store/counter";
import { useLoad } from "./useLoad";

/** CQ-01: hệ thống có đang trông không, hôm nay có chuyện gì, có việc gì cần mình làm không. */
export function Today() {
  const { api, store, navigate } = useApp();
  const st = useStore(store);
  const today = ymd(Date.now());
  const m = useLoad(() => api.dailyMetrics(today, today), [today]);
  const open = useLoad(() => api.alerts({ status: "unacknowledged" }));
  const clients = useLoad(() => api.clients());
  const snap = st.snap;
  const d = m.data?.[0];
  const now = Date.now();
  const stale = (clients.data ?? []).filter((c) => c.kind === "phone" && c.last_seen_at && now - new Date(c.last_seen_at).getTime() > 60 * 60_000);
  const day = snap ? shadowDay(snap.site.shadow_started_at, now) : null;
  const down = snap?.system.filter((s) => s.status === "down") ?? [];

  return (
    <>
      <span class="tag">CQ-01</span>
      <h2>Hôm nay, {weekdayVi(now)} {ddmm(now)}</h2>
      {st.conn === "lost" ? <Band tone="red">Không kết nối được tới máy trông xe.</Band>
        : down.length ? <Band tone="red">Có {down.length} thành phần đang lỗi. Xem mục Hệ thống.</Band>
        : <Band tone="green"><Icon name="check" size={18} />Hệ thống đang trông bình thường</Band>}
      {snap && isShadow(snap.site) && day && <Band tone="blue">Đang chạy thử ngày {day}/{snap.site.shadow_target_days}. Cảnh báo chưa gửi tới nhân viên.</Band>}
      <ErrorLine error={m.error} />
      <div class="grid3">
        <Kpi hl icon="car" label="Xe đang trông" value={snap ? String(snap.tickets.length) : "…"} />
        <Kpi icon="pulse" label="Lượt xe hôm nay" value={d ? fmtNum(d.departures) : "…"} />
        <Kpi icon="bell" label="Cảnh báo" value={d ? String(d.alerts + d.notices) : "…"} sub={d ? `${d.alerts} kiểm tra xe, ${d.notices} xem giúp` : ""} />
        <Kpi icon="check" label="Báo nhầm" value={d ? String(d.false_alerts) : "…"} />
        <Kpi icon="clock" label="Mất trông" value={d ? `${d.coverage_minutes_lost} phút` : "…"} />
      </div>
      <div class="card">
        <b>Việc cần làm</b>
        <ul class="todo">
          {(open.data?.items.length ?? 0) > 0 && <li>{open.data!.items.length} cảnh báo chưa ai nhận, cần dán nhãn <button class="link inline" onClick={() => navigate("/owner/events")}>Xem</button></li>}
          {stale.map((c) => <li key={c.id}>{c.name} chưa kết nối hơn 1 giờ <button class="link inline" onClick={() => navigate("/owner/staff")}>Xem</button></li>)}
          {!(open.data?.items.length) && !stale.length && <li class="muted">Không có việc gì cần làm.</li>}
        </ul>
      </div>
    </>
  );
}

function Kpi({ label, value, sub, icon, hl }: { label: string; value: string; sub?: string; icon: IconName; hl?: boolean }) {
  return (
    <div class={`card kcard${hl ? " hl" : ""}`}>
      <div class="kcard-h"><span class="muted small">{label}</span><span class="kcard-ico"><Icon name={icon} size={18} /></span></div>
      <div class="kpi md">{value}</div>{sub ? <div class="muted xs">{sub}</div> : null}
    </div>
  );
}
