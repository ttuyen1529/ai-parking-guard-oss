import type { CounterSnapshot } from "../api/types";
import type { Conn } from "../store/counter";
import { Band } from "./common";
import { t } from "../i18n";
import { componentName } from "../store/feed";
import { countdown, hhmm, shadowDay, isShadow } from "../lib/time";

/** Dải trạng thái đầu màn hình (docs/ui-ux 7.4). Không có nút đóng. Lỗi to hơn bình thường. */
export function StatusBands({ snap, conn, now, onStopStaffMode, onStopUnattended, staffView = true }: {
  snap: CounterSnapshot | null; conn: Conn; now: number;
  onStopStaffMode?: () => void; onStopUnattended?: () => void; staffView?: boolean;
}) {
  const out = [];
  if (conn === "lost") out.push(<Band key="conn" tone="red" role="alert">● {t("band.conn_lost")}</Band>);
  if (snap) {
    for (const s of snap.system) {
      const name = componentName(s.component, snap);
      let text: string;
      if (s.code === "camera_offline") {
        const camId = s.component.slice(7);
        const labels = snap.slots.filter((x) => x.camera_id === camId).map((x) => x.label);
        const slots = labels.length ? `ô ${labels.length > 2 ? labels[0] + "–" + labels[labels.length - 1] : labels.join(", ")}` : "";
        text = slots
          ? t("sys.camera_offline", { camera: name.replace(/^Camera /, ""), since: hhmm(s.since), slots })
          : t("sys.camera_offline.noslots", { camera: name.replace(/^Camera /, ""), since: hhmm(s.since) });
      } else if (s.code && t("sys." + s.code) !== "sys." + s.code) {
        text = t("sys." + s.code, { since: hhmm(s.since) });
      } else text = t("sys.unknown", { component: name });
      out.push(<Band key={s.component} tone={s.status === "down" ? "red" : "amb"} role={s.status === "down" ? "alert" : undefined}>● {text}</Band>);
    }
    const day = shadowDay(snap.site.shadow_started_at, now);
    if (isShadow(snap.site) && day && staffView)
      out.push(<Band key="shadow" tone="blue">{t("band.shadow", { day, total: snap.site.shadow_target_days })}</Band>);
    if (snap.staff_mode.active && snap.staff_mode.ends_at)
      out.push(
        <Band key="sm" tone="blue">
          <span>{t("band.staff_mode", { remain: countdown(snap.staff_mode.ends_at, now), by: snap.staff_mode.started_by ?? "" })}</span>
          {onStopStaffMode && <button class="band-act" onClick={onStopStaffMode}>{t("staff_mode.stop")}</button>}
        </Band>,
      );
    if (snap.site.unattended_until && new Date(snap.site.unattended_until).getTime() > now)
      out.push(
        <Band key="un" tone="amb">
          <span>{t("band.unattended", { time: hhmm(snap.site.unattended_until) })}</span>
          {onStopUnattended && <button class="band-act" onClick={onStopUnattended}>{t("unattended.off")}</button>}
        </Band>,
      );
  }
  return out.length ? <div class="bands">{out}</div> : null;
}
