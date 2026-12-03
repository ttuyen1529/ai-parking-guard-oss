import { useEffect, useMemo, useRef, useState } from "preact/hooks";
import type { Alert, CounterSnapshot, Resolution } from "../../api/types";
import { useApp } from "../../app-context";
import { AlertCard, alertKind } from "../../components/AlertCard";
import { Btn, ErrorLine, MediaImg, Pill, useAction, useMedia } from "../../components/common";
import { OutcomeDone, OutcomePicker } from "../../components/Outcome";
import { Icon, Logo } from "../../components/Icon";
import { SlotMap, TicketRow } from "../../components/Slots";
import { StatusBands } from "../../components/StatusBands";
import { t } from "../../i18n";
import * as sound from "../../lib/sound";
import { durText, hhmm, shadowDay, isShadow, sinceMinutes, ticketNo } from "../../lib/time";
import { alertWhere } from "../../store/feed";
import { useStore, useTick } from "../../store/counter";

type View = { k: "home" } | { k: "ticket"; id: string } | { k: "today" } | { k: "me" };

/**
 * Route /counter: màn quầy (Q-01/Q-02, khổ ngang ≥ 900 px) và trang nhân viên trên điện thoại
 * (NV-01…NV-06, khổ dọc). Cùng một dữ liệu CounterSnapshot + WebSocket.
 */
export function Counter() {
  const { api, store } = useApp();
  const st = useStore(store);
  const tick = useTick();
  const now = store.now();
  void tick;
  const wide = useMedia("(min-width: 900px)");
  const [started, setStarted] = useState(sound.soundUnlocked());
  const [view, setView] = useState<View>({ k: "home" });
  const [mine, setMine] = useState<Set<string>>(new Set()); // cảnh báo tôi đã bấm "Tôi ra xem"
  const [dismissed, setDismissed] = useState<Set<string>>(new Set());
  const [done, setDone] = useState<Resolution | null>(null);
  const [me, setMe] = useState<string>("Bạn");
  const [meIds, setMeIds] = useState<string[]>([]);
  const seen = useRef(new Set<string>());

  useEffect(() => {
    api.me().then((m) => { setMe(m.name); setMeIds([m.staff_id, m.client_id].filter((x): x is string => !!x)); }).catch(() => {});
  }, [api]);

  // Chuông theo tin sound.play của edge; dừng khi cảnh báo được nhận/đóng.
  useEffect(() => store.onSound((s) => { if (started) sound.play(s.sound, s.alert_id, s.repeat); }), [store, started]);
  const snap = st.snap;
  useEffect(() => {
    if (!snap) return;
    const open = new Set(snap.alerts.filter((a) => a.status === "active").map((a) => a.id));
    for (const id of seen.current) if (!open.has(id)) sound.stop(id);
  }, [snap]);
  // Mất kết nối: 2 tiếng trầm một lần
  const prevConn = useRef(st.conn);
  useEffect(() => {
    if (started && st.conn === "lost" && prevConn.current !== "lost") sound.play("system_error");
    prevConn.current = st.conn;
  }, [st.conn, started]);

  const ack = useAction(async (a: Alert) => {
    const r = await api.ack(a.id);
    sound.stop(a.id);
    setMine((s) => new Set(s).add(a.id));
    store.patchSnap((sn) => ({ ...sn, alerts: sn.alerts.map((x) => (x.id === r.id ? r : x)) }));
  });
  const resolve = useAction(async (a: Alert, r: Resolution) => {
    await api.resolve(a.id, r);
    sound.stop(a.id);
    store.patchSnap((sn) => ({ ...sn, alerts: sn.alerts.filter((x) => x.id !== a.id) }));
    if (r !== "normal") setDone(r);
  });
  const staffMode = useAction(async (m: number | null) => {
    const sm = m ? await api.startStaffMode(m) : await api.stopStaffMode();
    store.patchSnap((sn) => ({ ...sn, staff_mode: sm }));
  });
  const unattended = useAction(async (on: boolean) => {
    const s = on ? await api.startUnattended(60) : await api.stopUnattended();
    store.patchSnap((sn) => ({ ...sn, site: s }));
  });

  const markSeen = (a: Alert) => {
    if (seen.current.has(a.id)) return;
    seen.current.add(a.id);
    api.seen(a.id, new Date().toISOString()).catch(() => { seen.current.delete(a.id); });
  };

  if (!snap) {
    return <div class="center-page"><p class="muted">{st.conn === "lost" ? t("band.conn_lost") : "Đang tải…"}</p><ErrorLine error={st.error} /></div>;
  }

  // "Của tôi": tôi vừa bấm trên máy này, hoặc edge ghi người nhận là tôi (sau khi tải lại trang giữa chừng)
  const isMine = (a: Alert) => mine.has(a.id) || (!!a.acknowledged_by && meIds.includes(a.acknowledged_by.id));
  const visible = snap.alerts.filter((a) => !a.shadow && a.level !== "system" && a.status !== "resolved");
  const myOpen = visible.find((a) => isMine(a) && a.status === "acknowledged");
  const urgent = visible.filter((a) => a.level !== "notice" && (a.status === "active" || a.status === "unacknowledged") && !dismissed.has(a.id));
  const soft = visible.filter((a) => a.level === "notice" && a.status === "active" && !dismissed.has(a.id));
  const otherAck = visible.filter((a) => a.status === "acknowledged" && !isMine(a));
  const unknownCams = new Set(snap.system.filter((s) => s.code === "camera_offline").map((s) => s.component.slice(7)));
  const whereOf = (a: Alert) => alertWhere(a, snap.slots, snap.tickets);
  const ticketOf = (a: Alert) => snap.tickets.find((x) => x.id === a.ticket_id);
  const refresh = () => { void store.resync(); };

  // Lớp phủ: kết quả đã chọn → chọn kết quả → cảnh báo cứng → (điện thoại) thông báo mềm
  let overlay = null;
  if (done) {
    overlay = <OutcomeDone resolution={done} onHome={() => setDone(null)} />;
  } else if (myOpen) {
    overlay = <OutcomePicker where={whereOf(myOpen) ? `Ô ${whereOf(myOpen)}` : "Bãi xe"} me={me}
      onPick={(r) => resolve.run(myOpen, r)} pending={resolve.pending} error={resolve.error} />;
  } else if (urgent.length) {
    const a = urgent[0];
    overlay = <AlertCard alert={a} where={whereOf(a)} ticket={ticketOf(a)} big={wide} more={urgent.length - 1 + soft.length}
      onGo={() => ack.run(a)} onSeen={() => markSeen(a)} onRefresh={refresh} pending={ack.pending} error={ack.error}
      onDismiss={alertKind(a) === "hard" ? () => { sound.stop(a.id); setDismissed((s) => new Set(s).add(a.id)); } : undefined} />;
  } else if (soft.length && !wide) {
    const a = soft[0];
    overlay = <AlertCard alert={a} where={whereOf(a)} ticket={ticketOf(a)} more={soft.length - 1}
      onGo={() => ack.run(a)} onNormal={() => resolve.run(a, "normal")} onSeen={() => markSeen(a)} onRefresh={refresh}
      pending={ack.pending || resolve.pending} error={ack.error ?? resolve.error} />;
  }
  const night = overlay && urgent.length && !myOpen && !done && alertKind(urgent[0]) === "night";

  const bands = (
    <StatusBands snap={snap} conn={st.conn} now={now}
      onStopStaffMode={() => staffMode.run(null)} onStopUnattended={() => unattended.run(false)} />
  );

  const startGate = !started && (
    <div class="overlay gate">
      <div class="box">
        <span class="gate-logo"><Logo size={56} /></span>
        <h2>{t("counter.start.title")}</h2>
        <p class="muted">{t("counter.start.body")}</p>
        <Btn tone="ink" big onClick={async () => { await sound.unlock(); setStarted(true); }}>{t("counter.start.button")}</Btn>
      </div>
    </div>
  );

  const flashing = !!(overlay && urgent.length && !myOpen && !done);
  if (wide) {
    return (
      <div class={`counter ${flashing ? "flash" : ""} ${night ? "is-night" : ""}`}>
        <CounterTop snap={snap} now={now} />
        {bands}
        <div class="c-body">
          <div class="c-map">
            {snap.slots.length ? <SlotMap slots={snap.slots} tickets={snap.tickets} alerts={visible} now={now} onPick={(id) => setView({ k: "ticket", id })} />
              : <div class="card muted">{t("counter.mvp0_no_tickets")}</div>}
          </div>
          <aside class="feed">
            <div class="two c-actions">
              {snap.staff_mode.active ? <span /> : <Btn tone="blue" sm onClick={() => staffMode.run(10)} pending={staffMode.pending}><Icon name="arrange" />{t("staff_mode.button", { n: 10 })}</Btn>}
              <Btn tone="ghost" sm onClick={() => unattended.run(!snap.site.unattended_until)} pending={unattended.pending}>
                <Icon name="moon" />{snap.site.unattended_until ? t("unattended.off") : t("unattended.on")}
              </Btn>
            </div>
            <ErrorLine error={staffMode.error ?? unattended.error} />
            {soft.map((a) => (
              <div class="ev amb" key={a.id} ref={() => markSeen(a)}>
                <span class="mono">{hhmm(a.created_at)}</span>
                <span><b>Xem giúp ô {whereOf(a) ?? "?"}</b><br />Chưa chắc là chủ xe ·{" "}
                  <button class="link inline" onClick={() => ack.run(a)}>{t("alert.btn.go_soft")}</button> ·{" "}
                  <button class="link inline" onClick={() => resolve.run(a, "normal")}>{t("alert.btn.normal")}</button></span>
              </div>
            ))}
            {otherAck.map((a) => (
              <div class="ev blue" key={a.id}><span class="mono">{hhmm(a.created_at)}</span>
                <span><b>{t("alert.other_acked", { name: a.acknowledged_by?.name ?? "?", where: whereOf(a) ? "ô " + whereOf(a) : "bãi xe" })}</b></span></div>
            ))}
            <div class="feed-h">{t("counter.events")}</div>
            {st.feed.slice(0, 8).map((e) => (
              <div class={`ev ${e.tone}`} key={e.id}><span class="mono muted">{hhmm(e.ts)}</span><span>{e.text}</span></div>
            ))}
            {!st.feed.length && <div class="feed-empty"><Icon name="check" size={28} />Chưa có sự kiện mới trong ca.</div>}
          </aside>
        </div>
        {view.k === "ticket" && !overlay && <div class="overlay" onClick={() => setView({ k: "home" })}><div class="box" onClick={(e) => e.stopPropagation()}><TicketDetail snap={snap} id={view.id} now={now} onBack={() => setView({ k: "home" })} /></div></div>}
        {overlay && <div class={`overlay ${night ? "night-ov" : ""}`}><div class="box">{overlay}</div></div>}
        {startGate}
      </div>
    );
  }

  // Điện thoại nhân viên
  const n = snap.tickets.length;
  const needCheck = visible.filter((a) => a.status !== "acknowledged").length;
  return (
    <div class={`phone-app ${night ? "night" : ""}`}>
      {overlay ? <div class="phone-ov">{overlay}</div> : (
        <>
          <div class="scroll">
            {view.k === "home" && (
              <div class="p-pad">
                <div class="p-head">
                  <Logo size={36} />
                  <div class="grow"><div class="muted small">Xin chào, {me}</div><h1 class="h-site">{snap.site.name}</h1></div>
                  <Pill tone={unknownCams.size || st.conn === "lost" ? "red" : "ok"}>{unknownCams.size || st.conn === "lost" ? t("health.bad") : t("health.ok")}</Pill>
                </div>
                {bands}
                {otherAck.map((a) => <div class="band blue" key={a.id}>{t("alert.other_acked", { name: a.acknowledged_by?.name ?? "?", where: whereOf(a) ? "ô " + whereOf(a) : "bãi xe" })}</div>)}
                <div class="p-hero">
                  <div><div class="kpi">{n}</div><div class="muted small">{t("counter.watching")}</div></div>
                  <div class="right"><div class={`kpi sm${needCheck ? "" : " zero"}`}>{needCheck}</div><div class="muted small">{t("counter.need_check")}</div></div>
                </div>
                {!snap.staff_mode.active && (
                  <div class="card">
                    <div class="row gap8"><Icon name="arrange" /><b>{t("staff_mode.title")}</b></div>
                    <div class="muted small mb8">{t("staff_mode.body")}</div>
                    <div class="three">
                      {[5, 10, 15].map((m) => <Btn key={m} tone="blue" sm onClick={() => staffMode.run(m)} pending={staffMode.pending}>{t("staff_mode.minutes", { n: m })}</Btn>)}
                    </div>
                    <ErrorLine error={staffMode.error} />
                  </div>
                )}
                <div class="sec-h"><b>{t("counter.tickets")}</b><span class="muted small">Camera bãi xe</span></div>
                <div class="list">
                  {snap.tickets.length ? snap.tickets.slice().sort((a, b) => (a.slot_label ?? "").localeCompare(b.slot_label ?? "")).map((tk) => (
                    <TicketRow key={tk.id} tk={tk} now={now} unknown={unknownCams.has(tk.camera_id)}
                      flagged={visible.some((a) => a.ticket_id === tk.id)} onClick={() => setView({ k: "ticket", id: tk.id })} />
                  )) : <div class="muted small">{snap.slots.length ? t("counter.no_tickets") : t("counter.mvp0_no_tickets")}</div>}
                </div>
                <Btn tone="ghost" sm onClick={() => unattended.run(!snap.site.unattended_until)} pending={unattended.pending}>
                  <Icon name="moon" />{snap.site.unattended_until ? t("unattended.off") : t("unattended.on")}
                </Btn>
              </div>
            )}
            {view.k === "ticket" && <div class="p-pad"><TicketDetail snap={snap} id={view.id} now={now} onBack={() => setView({ k: "home" })} /></div>}
            {view.k === "today" && (
              <div class="p-pad">
                <h1 class="h-site">{t("nav.today")}</h1>
                {bands}
                {st.feed.length ? st.feed.map((e) => <div class={`ev ${e.tone}`} key={e.id}><span class="mono muted">{hhmm(e.ts)}</span><span>{e.text}</span></div>)
                  : <div class="feed-empty"><Icon name="check" size={28} />Chưa có sự kiện mới trong ca.</div>}
              </div>
            )}
            {view.k === "me" && <MePane name={me} conn={st.conn} snap={snap} now={now} />}
          </div>
          <nav class="navbar" aria-label="Điều hướng">
            {(["home", "today", "me"] as const).map((k) => (
              <button key={k} class={view.k === k || (k === "home" && view.k === "ticket") ? "on" : ""} aria-current={view.k === k ? "page" : undefined}
                onClick={() => setView({ k } as View)}><Icon name={k === "home" ? "home" : k === "today" ? "pulse" : "user"} />{t("nav." + k)}</button>
            ))}
          </nav>
        </>
      )}
      {startGate}
    </div>
  );
}

function CounterTop({ snap, now }: { snap: CounterSnapshot; now: number }) {
  const { navigate } = useApp();
  const day = shadowDay(snap.site.shadow_started_at, now);
  const mode = !snap.site.monitoring_enabled ? <Pill tone="grey">{t("mode.off")}</Pill>
    : snap.site.pause_until && new Date(snap.site.pause_until).getTime() > now ? <Pill tone="amb">{t("mode.paused", { time: hhmm(snap.site.pause_until) })}</Pill>
    : isShadow(snap.site) && day ? <Pill tone="blue">{t("mode.shadow", { day, total: snap.site.shadow_target_days })}</Pill>
    : snap.site.now_armed ? <Pill tone="amb">{t("mode.after_hours")}</Pill>
    : snap.site.mode === "full" ? <Pill tone="ok">{t("mode.day")}</Pill>
    : <Pill tone="grey">{t("mode.not_armed")}</Pill>;
  const down = new Map(snap.system.map((s) => [s.component, s]));
  return (
    <header class="c-top">
      <div class="c-site"><Logo size={40} /><div><small>Màn quầy</small><h1>{snap.site.name}</h1></div></div>{mode}
      <div class="health">
        <HealthDots snap={snap} down={down} />
        <span class="mono clock">{hhmm(now)}</span>
        <button class="link" onClick={() => navigate("/owner")}><Icon name="user" size={18} />Chủ quán</button>
      </div>
    </header>
  );
}

function HealthDots({ snap, down }: { snap: CounterSnapshot; down: Map<string, { status: string }> }) {
  const [cams, setCams] = useState<{ id: string; name: string }[]>([]);
  const { api } = useApp();
  useEffect(() => { api.cameras().then((c) => setCams(c.map((x) => ({ id: x.id, name: x.name })))).catch(() => {}); }, [api]);
  void snap;
  return (
    <>
      {cams.map((c) => {
        const bad = down.get("camera:" + c.id);
        return <span key={c.id}><i class={`dot ${bad ? "red" : "ok"}`} />{bad ? t("health.camera_bad", { name: c.name }) : t("health.camera_ok", { name: c.name })}</span>;
      })}
      {[...down.keys()].some((k) => k.startsWith("device:")) ? <span><i class="dot red" />Đầu ghi lỗi</span> : <span><i class="dot ok" />Đầu ghi tốt</span>}
    </>
  );
}

function TicketDetail({ snap, id, now, onBack }: { snap: CounterSnapshot; id: string; now: number; onBack: () => void }) {
  const tk = snap.tickets.find((x) => x.id === id);
  if (!tk) return <div><button class="link back" onClick={onBack}>{t("ticket.back")}</button><p class="muted">Phiếu này đã đóng.</p></div>;
  return (
    <div class="ticket-detail">
      <button class="link back" onClick={onBack}><Icon name="back" size={18} />{t("ticket.back")}</button>
      <div class="row gap14">
        <span class="tno xl">{ticketNo(tk.display_no)}</span>
        <div><h2>Ô {tk.slot_label ?? "?"}</h2><div class="muted small">{t("ticket.arrived", { time: hhmm(tk.opened_at), dur: durText(sinceMinutes(tk.opened_at, now)) })}</div></div>
      </div>
      <MediaImg media={tk.vehicle_image} alt={`Xe ở ô ${tk.slot_label}`} ratio="4 / 3" />
      <dl class="kv">
        <dt>Chủ xe</dt><dd>{tk.owner_status === "known" ? t("ticket.owner_known") : t("ticket.owner_unknown")}</dd>
        <dt>Ảnh lưu tới</dt><dd>Khi phiếu đóng</dd>
      </dl>
      <p class="muted small">{t("ticket.photo_policy")}</p>
    </div>
  );
}

function MePane({ name, conn, snap, now }: { name: string; conn: string; snap: CounterSnapshot; now: number }) {
  const { navigate, api } = useApp();
  const test = useAction(async () => { sound.play("alert"); });
  const role = useMemo(() => api.me().then((m) => m.role), [api]);
  const [isOwner, setIsOwner] = useState(false);
  useEffect(() => { role.then((r) => setIsOwner(r === "owner")).catch(() => {}); }, [role]);
  return (
    <div class="p-pad">
      <h1 class="h-site">{name}</h1>
      <dl class="kv">
        <dt>Máy trông xe</dt><dd>{conn === "online" ? "Kết nối tốt" : conn === "lost" ? "Mất kết nối" : "Đang kết nối"}</dd>
        <dt>Giờ máy quán</dt><dd class="mono">{hhmm(now)}</dd>
        <dt>Quán</dt><dd>{snap.site.name}</dd>
      </dl>
      <Btn tone="ghost" sm onClick={() => test.run()}>Thử chuông trên máy này</Btn>
      <p class="muted small">Điện thoại chỉ reo khi màn hình đang bật và trang này đang mở. Để máy cắm sạc, không khóa màn hình trong ca.</p>
      {isOwner && <Btn tone="ink" sm onClick={() => navigate("/owner")}>Mở trang chủ quán</Btn>}
    </div>
  );
}
