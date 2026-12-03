import vi from "./vi.json";
import type { ScoreItem } from "../api/types";

// Chuỗi hiển thị nằm ở vi.json; en.json thêm sau theo cùng khóa (docs/ui-ux mục 8.5).
type Dict = Record<string, string>;
const dict: Dict = vi as Dict;

export function t(key: string, params: Record<string, string | number | null | undefined> = {}): string {
  const s = dict[key];
  if (s === undefined) return key;
  return s.replace(/\{(\w+)\}/g, (_, k: string) => {
    const v = params[k];
    return v === undefined || v === null ? "" : String(v);
  });
}

export function has(key: string): boolean { return key in dict; }

/** Dịch một dòng lý do (ScoreItem) sang lời thường. Mã lạ không làm vỡ giao diện. */
export function reasonText(r: ScoreItem): string {
  const key = `reason.${r.rule}.${r.code}`;
  if (has(key)) {
    const p: Record<string, string | number | null> = { window_s: 90, ...r.params };
    if (typeof p.walked_distance_m === "number") p.walked_distance_m = fmtNum(p.walked_distance_m, 1);
    return t(key, p);
  }
  return t("reason.unknown", { code: r.code });
}

export function fmtNum(n: number, digits = 0): string {
  return n.toLocaleString("vi-VN", { maximumFractionDigits: digits });
}
