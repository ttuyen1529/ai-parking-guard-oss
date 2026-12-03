import { t } from "../i18n";

// Hiển thị theo giờ quán. Mặc định Asia/Ho_Chi_Minh (06 mục 6.1); trình duyệt cũ không có Intl tz thì dùng giờ máy.
let tz = "Asia/Ho_Chi_Minh";
export function setTimezone(z: string) { tz = z; }

function parts(d: Date) {
  try {
    const f = new Intl.DateTimeFormat("en-GB", {
      timeZone: tz, hour: "2-digit", minute: "2-digit", second: "2-digit", day: "2-digit", month: "2-digit",
      year: "numeric", weekday: "short", hour12: false,
    });
    const o: Record<string, string> = {};
    for (const p of f.formatToParts(d)) o[p.type] = p.value;
    if (o.hour === "24") o.hour = "00";
    return o;
  } catch {
    const p = (n: number) => String(n).padStart(2, "0");
    return { hour: p(d.getHours()), minute: p(d.getMinutes()), second: p(d.getSeconds()),
      day: p(d.getDate()), month: p(d.getMonth() + 1), year: String(d.getFullYear()), weekday: "" };
  }
}

const toDate = (x: string | number | Date) => (x instanceof Date ? x : new Date(x));

export const hhmm = (x: string | number | Date) => { const p = parts(toDate(x)); return `${p.hour}:${p.minute}`; };
export const hhmmss = (x: string | number | Date) => { const p = parts(toDate(x)); return `${p.hour}:${p.minute}:${p.second}`; };
export const ddmm = (x: string | number | Date) => { const p = parts(toDate(x)); return `${p.day}/${p.month}`; };
export const ymd = (x: string | number | Date) => { const p = parts(toDate(x)); return `${p.year}-${p.month}-${p.day}`; };

const WD: Record<string, string> = { Mon: "thứ Hai", Tue: "thứ Ba", Wed: "thứ Tư", Thu: "thứ Năm", Fri: "thứ Sáu", Sat: "thứ Bảy", Sun: "Chủ nhật" };
export const weekdayVi = (x: string | number | Date) => WD[parts(toDate(x)).weekday] ?? "";

export function durText(minutes: number): string {
  const m = Math.max(0, Math.floor(minutes));
  if (m < 60) return t("dur.min", { m });
  return t("dur.hm", { h: Math.floor(m / 60), m: m % 60 });
}

export function sinceMinutes(iso: string, nowMs: number): number {
  return (nowMs - new Date(iso).getTime()) / 60000;
}

export function countdown(endIso: string, nowMs: number): string {
  const s = Math.max(0, Math.round((new Date(endIso).getTime() - nowMs) / 1000));
  return `${String(Math.floor(s / 60)).padStart(2, "0")}:${String(s % 60).padStart(2, "0")}`;
}

/** "Phiếu 047": 3 chữ số trên nền vàng (docs/ui-ux mục 8.4). */
export const ticketNo = (n: number) => String(n).padStart(3, "0");

/**
 * Quán đang chạy thử? Quán chỉ trông ngoài giờ (MVP-0) theo `r0_mode`, quán đủ AI theo `alert_mode`.
 * Cùng quy tắc với GuardEngine.EffectiveShadow ở edge.
 */
export function isShadow(site: { mode: string; alert_mode: string; r0_mode: string }): boolean {
  return site.mode === "full" ? site.alert_mode === "shadow" : site.r0_mode === "shadow";
}

/** Ngày chạy thử hiện tại theo công thức ở 06 mục 6.4. */
export function shadowDay(startIso: string | null, nowMs: number): number | null {
  if (!startIso) return null;
  return Math.floor((nowMs - new Date(startIso).getTime()) / 86_400_000) + 1;
}

export function isoWithOffset(ms: number, offsetMin = 420): string {
  const d = new Date(ms + offsetMin * 60000);
  const p = (n: number) => String(n).padStart(2, "0");
  const sign = offsetMin >= 0 ? "+" : "-";
  const o = Math.abs(offsetMin);
  return `${d.getUTCFullYear()}-${p(d.getUTCMonth() + 1)}-${p(d.getUTCDate())}T${p(d.getUTCHours())}:${p(d.getUTCMinutes())}:${p(d.getUTCSeconds())}${sign}${p(Math.floor(o / 60))}:${p(o % 60)}`;
}
