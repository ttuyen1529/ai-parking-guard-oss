import { describe, expect, it } from "vitest";
import { applyEvent } from "../src/store/reduce";
import { MockEdge } from "../src/mock/edge";
import type { Alert, CounterSnapshot, StreamEnvelope } from "../src/api/types";

const env = (seq: number, type: StreamEnvelope["type"], data: unknown): StreamEnvelope => ({ seq, type, ts: "2026-11-21T20:00:00+07:00", data });

function base(): CounterSnapshot {
  return new MockEdge({ autoTimers: false }).snapshot();
}

describe("applyEvent", () => {
  it("bỏ qua tin cũ hơn snapshot", () => {
    const s = base();
    const r = applyEvent(s, env(s.stream_seq, "ticket.closed", s.tickets[0]));
    expect("snap" in r && r.snap).toBe(s);
  });

  it("yêu cầu resync khi hở seq", () => {
    const s = base();
    expect(applyEvent(s, env(s.stream_seq + 2, "ticket.closed", s.tickets[0]))).toEqual({ resync: true });
  });

  it("alert.updated resolved thì gỡ khỏi danh sách", () => {
    const s = base();
    const a = { id: "alt_1", level: "alert", status: "active", created_at: "2026-11-21T20:00:00+07:00" } as Alert;
    const r1 = applyEvent(s, env(s.stream_seq + 1, "alert.created", a));
    if (!("snap" in r1)) throw new Error("resync");
    expect(r1.snap.alerts.map((x) => x.id)).toEqual(["alt_1"]);
    const r2 = applyEvent(r1.snap, env(s.stream_seq + 2, "alert.updated", { ...a, status: "resolved" }));
    if (!("snap" in r2)) throw new Error("resync");
    expect(r2.snap.alerts).toEqual([]);
  });

  it("xếp critical/alert trước notice", () => {
    const s = base();
    const n = { id: "n", level: "notice", status: "active", created_at: "2026-11-21T20:00:05+07:00" } as Alert;
    const a = { id: "a", level: "alert", status: "active", created_at: "2026-11-21T20:00:00+07:00" } as Alert;
    let snap = s;
    for (const [i, x] of [n, a].entries()) {
      const r = applyEvent(snap, env(s.stream_seq + 1 + i, "alert.created", x));
      if (!("snap" in r)) throw new Error("resync");
      snap = r.snap;
    }
    expect(snap.alerts.map((x) => x.id)).toEqual(["a", "n"]);
  });

  it("system.status ok thì xóa mục, khác ok thì giữ", () => {
    const s = base();
    const down = { component: "camera:cam_01", status: "down", code: "camera_offline", message: null, since: "x" };
    const r1 = applyEvent(s, env(s.stream_seq + 1, "system.status", down));
    if (!("snap" in r1)) throw new Error();
    expect(r1.snap.system).toHaveLength(1);
    const r2 = applyEvent(r1.snap, env(s.stream_seq + 2, "system.status", { ...down, status: "ok", code: null }));
    if (!("snap" in r2)) throw new Error();
    expect(r2.snap.system).toHaveLength(0);
  });

  it("site.updated nhận cả dạng phẳng và dạng {site, staff_mode}", () => {
    const s = base();
    const sm = { active: true, started_by: "Minh", ends_at: "2026-11-21T20:10:00+07:00" };
    const r1 = applyEvent(s, env(s.stream_seq + 1, "site.updated", { ...s.site, name: "A", staff_mode: sm }));
    if (!("snap" in r1)) throw new Error();
    expect(r1.snap.site.name).toBe("A");
    expect(r1.snap.staff_mode.started_by).toBe("Minh");
    expect("staff_mode" in r1.snap.site).toBe(false);
    const r2 = applyEvent(r1.snap, env(s.stream_seq + 2, "site.updated", { site: { ...s.site, name: "B" }, staff_mode: { active: false, started_by: null, ends_at: null } }));
    if (!("snap" in r2)) throw new Error();
    expect(r2.snap.site.name).toBe("B");
    expect(r2.snap.staff_mode.active).toBe(false);
  });
});
