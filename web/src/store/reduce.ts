import type {
  Alert, CounterSnapshot, Site, SiteUpdated, SlotView, StaffMode, StreamEnvelope, SystemStatusItem, Ticket,
} from "../api/types";

export type ReduceResult = { snap: CounterSnapshot } | { resync: true };

function upsert<T extends { id: string }>(list: T[], item: T, front = false): T[] {
  const i = list.findIndex((x) => x.id === item.id);
  if (i < 0) return front ? [item, ...list] : [...list, item];
  const copy = list.slice();
  copy[i] = item;
  return copy;
}

const levelRank = { critical: 0, alert: 1, system: 2, notice: 3 } as const;

/** Cảnh báo đang mở, xếp theo mức rồi mới nhất trước. */
export function sortAlerts(a: Alert[]): Alert[] {
  return a.slice().sort((x, y) =>
    levelRank[x.level] - levelRank[y.level] || (y.created_at < x.created_at ? -1 : y.created_at > x.created_at ? 1 : 0));
}

/**
 * Áp một tin WebSocket (06 mục 6.6) lên snapshot quầy. Thuần, không I/O, để test được.
 * Tin có seq cũ hơn snapshot thì bỏ qua; hở seq thì yêu cầu resync.
 */
export function applyEvent(snap: CounterSnapshot, env: StreamEnvelope): ReduceResult {
  if (env.type === "resync") return { resync: true };
  if (env.type === "hello" || env.type === "pong" || env.type === "sound.play") return { snap };
  if (env.seq <= snap.stream_seq) return { snap };
  if (env.seq > snap.stream_seq + 1) return { resync: true };

  const next: CounterSnapshot = { ...snap, stream_seq: env.seq };
  switch (env.type) {
    case "alert.created":
    case "alert.updated": {
      const a = env.data as Alert;
      next.alerts = a.status === "resolved"
        ? snap.alerts.filter((x) => x.id !== a.id)
        : sortAlerts(upsert(snap.alerts, a, true));
      break;
    }
    case "ticket.created":
    case "ticket.updated": {
      const t = env.data as Ticket;
      next.tickets = t.state === "closed" ? snap.tickets.filter((x) => x.id !== t.id) : upsert(snap.tickets, t);
      break;
    }
    case "ticket.closed": {
      const t = env.data as Ticket;
      next.tickets = snap.tickets.filter((x) => x.id !== t.id);
      break;
    }
    case "slot.updated": {
      next.slots = upsert(snap.slots, env.data as SlotView);
      break;
    }
    case "system.status": {
      const s = env.data as SystemStatusItem;
      const rest = snap.system.filter((x) => x.component !== s.component);
      // snapshot chỉ giữ mục khác "ok"
      next.system = s.status === "ok" ? rest : [...rest, s];
      break;
    }
    case "site.updated": {
      // 06 ghi "Site + StaffMode": nhận cả dạng phẳng {…site, staff_mode} lẫn {site, staff_mode}.
      const d = env.data as SiteUpdated | { site: Site; staff_mode: StaffMode };
      if ("site" in d && d.site) {
        next.site = d.site;
        next.staff_mode = d.staff_mode ?? snap.staff_mode;
      } else {
        const { staff_mode, ...site } = d as SiteUpdated;
        next.site = site as Site;
        if (staff_mode) next.staff_mode = staff_mode;
      }
      break;
    }
    default:
      break;
  }
  return { snap: next };
}
