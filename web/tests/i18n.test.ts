import { describe, expect, it } from "vitest";
import { reasonText, t } from "../src/i18n";
import vi from "../src/i18n/vi.json";

describe("i18n", () => {
  it("thay tham số", () => {
    expect(t("alert.hard.title", { slot: "A3" })).toBe("KIỂM TRA XE Ô A3");
  });
  it("dịch lý do và không vỡ với mã lạ", () => {
    expect(reasonText({ rule: "R6", code: "walked_out", delta: 0.15, params: { walked_distance_m: 7.5 } })).toBe("Xe bị dắt bộ 7,5 m, chưa nổ máy");
    expect(reasonText({ rule: "R8", code: "no_door_exit", delta: 0.4, params: {} })).toContain("90 giây");
    expect(reasonText({ rule: "R1", code: "khong_co", delta: 0.1, params: {} })).toBe("Lý do khác (khong_co)");
  });
  it("không dùng từ buộc tội (docs/ui-ux mục 6)", () => {
    const all = Object.values(vi as Record<string, string>).join("\n").toLowerCase();
    expect(all).not.toMatch(/trộm|kẻ gian|đối tượng/);
  });
  it("đủ nhãn cho mọi Resolution", () => {
    for (const r of ["normal", "owner", "acquaintance", "staff", "false_detection", "suspicious_checked", "theft", "unknown"])
      expect(t("resolution." + r)).not.toBe("resolution." + r);
  });
});
