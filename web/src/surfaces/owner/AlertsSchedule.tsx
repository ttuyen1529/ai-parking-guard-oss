import { useEffect, useState } from "preact/hooks";
import type { Schedule, WeeklyRule } from "../../api/types";
import { useApp } from "../../app-context";
import { Band, Btn, ErrorLine, useAction } from "../../components/common";
import { hhmm } from "../../lib/time";
import { useStore } from "../../store/counter";
import { useLoad } from "./useLoad";

const WD = ["Thứ Hai", "Thứ Ba", "Thứ Tư", "Thứ Năm", "Thứ Sáu", "Thứ Bảy", "Chủ nhật"];

// Luật bằng lời thường (docs/ui-ux CQ-06). Bật/tắt từng luật chưa có trong hợp đồng 06, nên ở đây chỉ hiển thị.
const RULES = [
  ["Có người vào khu để xe ngoài giờ", "R0 · từ đầu ghi, chạy cả bản MVP-0"],
  ["Người lấy xe không giống người đã đến", "R1 · ban ngày"],
  ["Xe rời đi mà không ai đi ra từ cửa quán", "R8 · cần camera cửa"],
  ["Xe bị dắt bộ ra xa", "R6 · chỉ cộng điểm, không tự báo"],
];

/** CQ-06: giờ mở cửa (/schedule), cài đặt cảnh báo (/settings/alerts), tạm tắt giám sát (/site/pause). */
export function AlertsSchedule() {
  const { api, store } = useApp();
  const st = useStore(store);
  const sched = useLoad(() => api.schedule());
  const settings = useLoad(() => api.alertSettings());
  const [draft, setDraft] = useState<Schedule | null>(null);
  const [same, setSame] = useState(true);
  const [saved, setSaved] = useState(false);
  useEffect(() => {
    if (!sched.data) return;
    setDraft(sched.data);
    const w = sched.data.weekly;
    setSame(w.length === 7 && w.every((x) => x.open_time === w[0].open_time && x.close_time === w[0].close_time));
  }, [sched.data]);

  const save = useAction(async () => {
    if (!draft) return;
    const r = await api.putSchedule(draft);
    sched.setData(r); setSaved(true); setTimeout(() => setSaved(false), 2500);
  });
  const patch = useAction(async (p: Parameters<typeof api.patchAlertSettings>[0]) => settings.setData(await api.patchAlertSettings(p)));
  const test = useAction(() => api.testAlert());
  const pause = useAction(async (m: number | null) => {
    const s = m ? await api.pause(m) : await api.unpause();
    store.patchSnap((sn) => ({ ...sn, site: s }));
  });

  const setDay = (wd: number, k: "open_time" | "close_time", v: string) => {
    if (!draft) return;
    const weekly: WeeklyRule[] = (same ? [0, 1, 2, 3, 4, 5, 6] : [wd]).reduce((acc, d) => {
      const i = acc.findIndex((x) => x.weekday === d);
      const base = acc[i] ?? { weekday: d, open_time: "06:00", close_time: "22:00" };
      const next = { ...base, [k]: v };
      return i >= 0 ? acc.map((x, j) => (j === i ? next : x)) : [...acc, next];
    }, draft.weekly.slice());
    setDraft({ ...draft, weekly });
  };
  const closedDay = (wd: number, closed: boolean) => {
    if (!draft) return;
    const weekly = closed ? draft.weekly.filter((x) => x.weekday !== wd)
      : [...draft.weekly, { weekday: wd, open_time: draft.weekly[0]?.open_time ?? "06:00", close_time: draft.weekly[0]?.close_time ?? "22:00" }];
    setDraft({ ...draft, weekly: weekly.sort((a, b) => a.weekday - b.weekday) });
  };
  const site = st.snap?.site;
  const paused = site?.pause_until && new Date(site.pause_until).getTime() > Date.now();

  return (
    <>
      <span class="tag">CQ-06</span>
      <h2>Cảnh báo và lịch</h2>
      <ErrorLine error={sched.error ?? settings.error} />

      <section class="card form">
        <b>Giờ mở cửa</b>
        <p class="muted small">Ngoài giờ mở cửa, hệ thống báo khi có người vào khu để xe. Giờ đóng nhỏ hơn giờ mở nghĩa là mở qua đêm.</p>
        <label class="radio"><input type="checkbox" checked={same} onChange={(e) => setSame((e.target as HTMLInputElement).checked)} /> Ngày nào cũng giống nhau</label>
        {draft && (same ? (
          <div class="grid2 narrow">
            <label class="f">Mở cửa<input type="time" value={draft.weekly[0]?.open_time ?? "06:00"} onInput={(e) => setDay(0, "open_time", (e.target as HTMLInputElement).value)} /></label>
            <label class="f">Đóng cửa<input type="time" value={draft.weekly[0]?.close_time ?? "22:00"} onInput={(e) => setDay(0, "close_time", (e.target as HTMLInputElement).value)} /></label>
          </div>
        ) : (
          <div class="days">
            {WD.map((name, wd) => {
              const r = draft.weekly.find((x) => x.weekday === wd);
              return (
                <div class="day" key={wd}>
                  <b>{name}</b>
                  <label class="radio"><input type="checkbox" checked={!r} onChange={(e) => closedDay(wd, (e.target as HTMLInputElement).checked)} /> Nghỉ</label>
                  {r && <><input type="time" aria-label={`${name} mở`} value={r.open_time} onInput={(e) => setDay(wd, "open_time", (e.target as HTMLInputElement).value)} />
                    <input type="time" aria-label={`${name} đóng`} value={r.close_time} onInput={(e) => setDay(wd, "close_time", (e.target as HTMLInputElement).value)} /></>}
                </div>
              );
            })}
          </div>
        ))}
        <div class="row gap8"><Btn tone="ink" sm onClick={() => save.run()} pending={save.pending}>Lưu giờ mở cửa</Btn>{saved && <span class="ok-text">Đã lưu</span>}</div>
        <ErrorLine error={save.error} />
      </section>

      <section class="card form">
        <b>Tạm tắt giám sát</b>
        <p class="muted small">Dùng khi sửa bãi xe hoặc có sự kiện đông người. Tự bật lại khi hết giờ.</p>
        {paused ? (
          <Band tone="amb"><span>Đang tạm tắt đến {hhmm(site!.pause_until!)}</span><button class="band-act" onClick={() => pause.run(null)}>Bật lại ngay</button></Band>
        ) : (
          <div class="three">{[30, 60, 120].map((m) => <Btn key={m} tone="ghost" sm onClick={() => pause.run(m)} pending={pause.pending}>{m < 60 ? `${m} phút` : `${m / 60} giờ`}</Btn>)}</div>
        )}
        <ErrorLine error={pause.error} />
      </section>

      <section class="card form">
        <b>Luật cảnh báo</b>
        {RULES.map(([a, b]) => <div class="tog" key={a}><span class="tick" aria-hidden="true">✓</span><div><b>{a}</b><span>{b}</span></div></div>)}
        <p class="muted xs">Bật/tắt từng luật và độ nhạy sẽ có khi hợp đồng API bổ sung (hiện do người lắp đặt chỉnh). Ban ngày hệ thống không bao giờ tự bật loa ngoài.</p>
      </section>

      {settings.data && (
        <section class="card form">
          <b>Chuông và thông báo</b>
          <label class="tog">
            <input type="checkbox" checked={settings.data.notice_after_hours} onChange={(e) => patch.run({ notice_after_hours: (e.target as HTMLInputElement).checked })} />
            <div><b>Báo cả thông báo nhẹ khi ngoài giờ</b><span>Mặc định tắt: ngoài giờ chỉ báo khi cần ra xem ngay.</span></div>
          </label>
          <label class="f">Âm lượng chuông PC tối thiểu: {settings.data.tray_volume_min}%
            <input type="range" min={0} max={100} step={10} value={settings.data.tray_volume_min}
              onChange={(e) => patch.run({ tray_volume_min: Number((e.target as HTMLInputElement).value) })} />
          </label>
          <ErrorLine error={patch.error} />
          <div class="row gap8"><Btn tone="ghost" sm onClick={() => test.run()} pending={test.pending}>Gửi cảnh báo thử tới mọi máy</Btn></div>
          <ErrorLine error={test.error} />
          {/* Telegram/Zalo: chưa có trong pilot MVP-0 (05 mục 5.1), cố ý ẩn. */}
        </section>
      )}
    </>
  );
}
