import { describe, expect, it } from "vitest";
import { ApiClient } from "../src/api/client";
import type { Request, Response, StreamSocket, Transport } from "../src/api/transport";
import { MockEdge } from "../src/mock/edge";
import { uuid } from "../src/lib/uuid";

class Spy implements Transport {
  reqs: Request[] = [];
  constructor(private inner: Transport) {}
  request(r: Request): Promise<Response> { this.reqs.push(r); return this.inner.request(r); }
  openStream(t: string, s: number | null): StreamSocket { return this.inner.openStream(t, s); }
}

describe("ApiClient", () => {
  it("gửi Bearer token và Idempotency-Key cho POST", async () => {
    const spy = new Spy(new MockEdge({ autoTimers: false }));
    const api = new ApiClient(spy, "tok");
    await api.startStaffMode(10);
    const r = spy.reqs[0];
    expect(r.headers.Authorization).toBe("Bearer tok");
    expect(r.headers["Idempotency-Key"]).toMatch(/^[0-9a-f-]{36}$/);
    await api.counterSnapshot();
    expect(spy.reqs[1].headers["Idempotency-Key"]).toBeUndefined();
  });

  it("bấm 2 lần trong lúc chờ dùng cùng một khóa, edge chỉ ghi 1 lần", async () => {
    const edge = new MockEdge({ autoTimers: false });
    edge.departure("A1", "alert");
    const id = edge.alerts[0].id;
    const spy = new Spy(edge);
    const api = new ApiClient(spy, "tok");
    const [a, b] = await Promise.all([api.resolve(id, "owner"), api.resolve(id, "owner")]);
    expect(spy.reqs[0].headers["Idempotency-Key"]).toBe(spy.reqs[1].headers["Idempotency-Key"]);
    expect(a.status).toBe("resolved");
    expect(b).toEqual(a);
  });

  it("lỗi theo dạng {error:{code}} thành ApiError", async () => {
    const api = new ApiClient(new MockEdge({ autoTimers: false }), "tok");
    await expect(api.startStaffMode(30)).rejects.toMatchObject({ status: 422, code: "invalid_minutes" });
    await expect(api.pair("000000", "x", "phone")).rejects.toMatchObject({ code: "pair_code_invalid" });
  });

  it("ghép bằng mã vừa tạo trả token", async () => {
    const api = new ApiClient(new MockEdge({ autoTimers: false }), "tok");
    const pc = await api.createPairingCode("staff", "phone");
    expect(pc.code).toMatch(/^\d{6}$/);
    const r = await api.pair(pc.code, "Điện thoại Hoa", "phone");
    expect(r.token).toBeTruthy();
    expect(r.client.kind).toBe("phone");
  });
});

describe("uuid", () => {
  it("sinh UUID v4 cả khi không có randomUUID (HTTP trong LAN)", () => {
    const u = uuid();
    expect(u).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/);
    expect(uuid()).not.toBe(u);
  });
});
