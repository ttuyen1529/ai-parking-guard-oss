import type { Alert, CounterSnapshot, SlotView, StreamEnvelope, SystemStatusItem, Ticket } from "../api/types";
import { has, t } from "../i18n";
import { ticketNo } from "../lib/time";

export interface FeedItem { id: string; ts: string; tone: "" | "red" | "amb" | "blue" | "green"; text: string; }

export function alertWhere(a: Alert, slots: SlotView[], tickets: Ticket[]): string | null {
  const tk = tickets.find((x) => x.id === a.ticket_id);
  if (tk?.slot_label) return tk.slot_label;
  const m = /ô ([A-Z]\d+)/.exec(a.title);
  if (m) return m[1];
  void slots;
  return null;
}

/** Một dòng "Sự kiện" ở quầy cho tin WebSocket, hoặc null nếu không cần hiện. */
export function describe(env: StreamEnvelope, before: CounterSnapshot): FeedItem | null {
  const base = { id: `${env.seq}`, ts: env.ts };
  switch (env.type) {
    case "alert.created": {
      const a = env.data as Alert;
      if (a.shadow) return null;
      const where = alertWhere(a, before.slots, before.tickets);
      if (a.level === "notice") return { ...base, tone: "amb", text: `Xem giúp ô ${where ?? "?"}: chưa chắc là chủ xe` };
      if (a.code.startsWith("r0")) return { ...base, tone: "red", text: "Có người vào khu để xe ngoài giờ" };
      if (a.level === "system") return { ...base, tone: "red", text: a.title };
      return { ...base, tone: "red", text: where ? `Kiểm tra xe ô ${where}` : a.title };
    }
    case "alert.updated": {
      const a = env.data as Alert;
      const prev = before.alerts.find((x) => x.id === a.id);
      const where = alertWhere(a, before.slots, before.tickets) ?? "bãi xe";
      if (a.status === "acknowledged" && prev?.status !== "acknowledged" && a.acknowledged_by)
        return { ...base, tone: "blue", text: `${a.acknowledged_by.name} đang ra xem ô ${where}` };
      if (a.status === "unacknowledged" && prev?.status !== "unacknowledged")
        return { ...base, tone: a.level === "notice" ? "" : "red", text: a.level === "notice" ? `Đã bỏ qua thông báo ô ${where}` : `Chưa ai nhận cảnh báo ô ${where}` };
      if (a.status === "resolved" && a.resolution)
        return { ...base, tone: a.resolution === "theft" ? "red" : "green", text: `Ô ${where}: ${t("resolution." + a.resolution)}${a.resolved_by ? ` (${a.resolved_by.name})` : ""}` };
      return null;
    }
    case "ticket.created": {
      const tk = env.data as Ticket;
      return { ...base, tone: "", text: `Xe vào ô ${tk.slot_label ?? "?"} · phiếu ${ticketNo(tk.display_no)}` };
    }
    case "ticket.closed": {
      const tk = env.data as Ticket;
      if (tk.close_reason === "left_flagged") return null;
      return { ...base, tone: "", text: `Xe ô ${tk.slot_label ?? "?"} đã rời · phiếu ${ticketNo(tk.display_no)}` };
    }
    case "system.status": {
      const s = env.data as SystemStatusItem;
      const was = before.system.find((x) => x.component === s.component);
      if (s.status === "ok") return was ? { ...base, tone: "green", text: `Đã trông lại: ${componentName(s.component, before)}` } : null;
      if (was && was.code === s.code) return null;
      return { ...base, tone: s.status === "down" ? "red" : "amb", text: `${componentName(s.component, before)}: ${has("sysshort." + s.code) ? t("sysshort." + s.code) : "đang gặp sự cố"}` };
    }
    case "site.updated": {
      const d = env.data as { staff_mode?: CounterSnapshot["staff_mode"] };
      if (d.staff_mode && d.staff_mode.active !== before.staff_mode.active)
        return { ...base, tone: "blue", text: d.staff_mode.active ? `${d.staff_mode.started_by ?? "Ai đó"} bật xếp xe` : "Hết giờ xếp xe" };
      return null;
    }
    default:
      return null;
  }
}

export function componentName(component: string, snap: Pick<CounterSnapshot, "slots">): string {
  void snap;
  if (component.startsWith("camera:")) return "Camera " + (cameraNames[component.slice(7)] ?? component.slice(7));
  if (component.startsWith("device:")) return "Đầu ghi";
  if (component === "inference") return "Máy xử lý AI";
  if (component === "disk") return "Ổ đĩa";
  return component;
}

/** Tên camera để dịch component "camera:cam_01"; nạp từ /cameras khi có. */
export const cameraNames: Record<string, string> = {};
