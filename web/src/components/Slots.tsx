import type { Alert, SlotView, Ticket } from "../api/types";
import { t } from "../i18n";
import { durText, hhmm, sinceMinutes, ticketNo } from "../lib/time";
import { Pill } from "./common";
import { Icon } from "./Icon";

/**
 * Sơ đồ bãi ở quầy (Q-01): mỗi ô một thẻ, xếp theo hàng sâu (depth_order, 0 = gần camera).
 * SlotView chưa có tọa độ mét nên vẽ dạng lưới; khi 06 bổ sung points_ground sẽ vẽ theo mặt bằng.
 */
export function SlotMap({ slots, tickets, alerts, now, onPick }: {
  slots: SlotView[]; tickets: Ticket[]; alerts: Alert[]; now: number; onPick?: (ticketId: string) => void;
}) {
  if (!slots.length) return null;
  const flagged = new Set(alerts.filter((a) => a.level !== "system" && a.ticket_id).map((a) => a.ticket_id));
  const rows = new Map<number, SlotView[]>();
  for (const s of slots) {
    const k = s.depth_order ?? 0;
    rows.set(k, [...(rows.get(k) ?? []), s]);
  }
  const ordered = [...rows.entries()].sort((a, b) => b[0] - a[0]); // xa camera ở trên, gần ở dưới
  return (
    <div class="slotmap" role="list" aria-label="Sơ đồ bãi xe">
      <div class="slotmap-street">Đường · vạch ra ↑</div>
      {ordered.map(([k, row]) => (
        <div class="slotrow" key={k}>
          {row.sort((a, b) => a.label.localeCompare(b.label)).map((s) => {
            const tk = tickets.find((x) => x.id === s.ticket_id);
            const alert = tk && flagged.has(tk.id);
            const st = alert ? "alert" : s.state;
            return (
              <button role="listitem" key={s.id} class={`slot ${st}`} disabled={!tk || !onPick}
                onClick={() => tk && onPick?.(tk.id)}
                aria-label={`Ô ${s.label}: ${st === "occupied" ? "có xe, phiếu " + (tk ? ticketNo(tk.display_no) : "") : st === "alert" ? t("slot.check") : st === "unknown" ? t("slot.unknown") : t("slot.empty")}`}>
                <span class="slot-label mono">{s.label}</span>
                {(st === "occupied" || st === "alert") && tk ? (
                  <>
                    <span class="tno">{ticketNo(tk.display_no)}</span>
                    <span class="slot-sub">{st === "alert" ? t("slot.check") : durText(sinceMinutes(tk.opened_at, now))}</span>
                  </>
                ) : (
                  <span class="slot-sub">{st === "unknown" ? t("slot.unknown") : t("slot.empty")}</span>
                )}
              </button>
            );
          })}
        </div>
      ))}
      <div class="slotmap-door"><Icon name="door" size={18} />Cửa quán</div>
    </div>
  );
}

export function TicketRow({ tk, now, flagged, unknown, onClick }: { tk: Ticket; now: number; flagged: boolean; unknown: boolean; onClick?: () => void }) {
  if (unknown) {
    return (
      <div class="ticket unk">
        <span class="tno">???</span>
        <div><b>Ô {tk.slot_label ?? "?"}</b><div class="meta">{t("slot.unknown")} · camera mất hình</div></div>
        <Pill tone="grey">{t("slot.unknown")}</Pill>
      </div>
    );
  }
  return (
    <button class="ticket" onClick={onClick}>
      <span class="tno">{ticketNo(tk.display_no)}</span>
      <div><b>Ô {tk.slot_label ?? "?"}</b><div class="meta">{t("ticket.arrived", { time: hhmm(tk.opened_at), dur: durText(sinceMinutes(tk.opened_at, now)) })}</div></div>
      {flagged ? <Pill tone="red">{t("ticket.flagged")}</Pill>
        : tk.state === "moving" ? <Pill tone="amb">{t("ticket.moving")}</Pill>
        : tk.state === "lost" ? <Pill tone="grey">{t("ticket.lost")}</Pill>
        : <Pill tone="ok">{t("ticket.watching")}</Pill>}
    </button>
  );
}
