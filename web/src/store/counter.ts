import { useEffect, useState } from "preact/hooks";
import type { ApiClient } from "../api/client";
import type { CounterSnapshot, SoundPlay, StreamEnvelope } from "../api/types";
import { applyEvent } from "./reduce";
import { describe, type FeedItem } from "./feed";

export type Conn = "connecting" | "online" | "lost";

export interface CounterState {
  snap: CounterSnapshot | null;
  conn: Conn;
  /** chênh lệch đồng hồ máy quán − máy này (ms), để đếm ngược đúng */
  skewMs: number;
  error: string | null;
  /** HTTP status của lỗi gần nhất (401 = thiết bị bị thu hồi → ghép lại) */
  errorStatus: number | null;
  /** Dòng "Sự kiện" ở quầy, mới nhất trước, tối đa 30 */
  feed: FeedItem[];
}

type Listener = () => void;

const PING_MS = 15_000;

/**
 * Giữ CounterSnapshot đồng bộ: GET /counter/snapshot rồi WebSocket /stream (06 mục 6.6).
 * Ping mỗi 15 s; mất pong 2 lần thì báo "lost" và kết nối lại.
 */
export class CounterStore {
  state: CounterState = { snap: null, conn: "connecting", skewMs: 0, error: null, errorStatus: null, feed: [] };
  private listeners = new Set<Listener>();
  private soundListeners = new Set<(s: SoundPlay) => void>();
  private sock: ReturnType<ApiClient["transport"]["openStream"]> | null = null;
  private pingTimer: ReturnType<typeof setInterval> | undefined;
  private retryTimer: ReturnType<typeof setTimeout> | undefined;
  private missedPongs = 0;
  private stopped = false;
  private backoff = 1000;

  constructor(private api: ApiClient) {}

  subscribe(l: Listener) { this.listeners.add(l); return () => this.listeners.delete(l); }
  onSound(l: (s: SoundPlay) => void) { this.soundListeners.add(l); return () => this.soundListeners.delete(l); }
  private set(p: Partial<CounterState>) { this.state = { ...this.state, ...p }; this.listeners.forEach((l) => l()); }

  now(): number { return Date.now() + this.state.skewMs; }

  async start() {
    this.stopped = false;
    await this.resync();
  }

  stop() {
    this.stopped = true;
    clearInterval(this.pingTimer);
    clearTimeout(this.retryTimer);
    this.sock?.close();
    this.sock = null;
  }

  async resync() {
    this.sock?.close();
    this.sock = null;
    try {
      const snap = await this.api.counterSnapshot();
      this.set({ snap, error: null, errorStatus: null, skewMs: new Date(snap.server_time).getTime() - Date.now() });
      this.backoff = 1000;
      this.openStream(snap.stream_seq);
    } catch (e) {
      this.set({ conn: "lost", error: (e as Error).message, errorStatus: (e as { status?: number }).status ?? null });
      if ((e as { status?: number }).status === 401) return;
      this.scheduleRetry();
    }
  }

  private scheduleRetry() {
    if (this.stopped) return;
    clearTimeout(this.retryTimer);
    this.retryTimer = setTimeout(() => this.resync(), this.backoff);
    this.backoff = Math.min(this.backoff * 2, 30_000);
  }

  private openStream(sinceSeq: number) {
    if (this.stopped || !this.api.token) return;
    const sock = this.api.transport.openStream(this.api.token, sinceSeq);
    this.sock = sock;
    this.missedPongs = 0;
    sock.onopen = () => {
      this.set({ conn: "online" });
      clearInterval(this.pingTimer);
      this.pingTimer = setInterval(() => {
        if (this.missedPongs >= 2) {
          this.set({ conn: "lost" });
          clearInterval(this.pingTimer);
          sock.close();
          return;
        }
        this.missedPongs++;
        sock.send(JSON.stringify({ type: "ping" }));
      }, PING_MS);
    };
    sock.onmessage = (text) => this.handle(text);
    sock.onclose = () => {
      if (this.sock !== sock) return;
      clearInterval(this.pingTimer);
      this.set({ conn: "lost" });
      this.scheduleRetry();
    };
  }

  private handle(text: string) {
    let env: StreamEnvelope;
    try { env = JSON.parse(text); } catch { return; }
    this.missedPongs = 0;
    if (env.type === "sound.play") { this.soundListeners.forEach((l) => l(env.data as SoundPlay)); return; }
    if (env.type === "hello" && this.state.conn !== "online") this.set({ conn: "online" });
    const snap = this.state.snap;
    if (!snap) return;
    const r = applyEvent(snap, env);
    if ("resync" in r) { void this.resync(); return; }
    if (r.snap === snap) return;
    const item = describe(env, snap);
    this.set(item ? { snap: r.snap, feed: [item, ...this.state.feed].slice(0, 30) } : { snap: r.snap });
  }

  /** Cập nhật lạc quan sau khi POST thành công (WebSocket sẽ gửi bản chuẩn sau). */
  patchSnap(f: (s: CounterSnapshot) => CounterSnapshot) {
    if (this.state.snap) this.set({ snap: f(this.state.snap) });
  }
}

export function useStore(store: CounterStore): CounterState {
  const [, force] = useState(0);
  useEffect(() => store.subscribe(() => force((n) => n + 1)), [store]);
  return store.state;
}

/** Đồng hồ chạy mỗi giây, cho đếm ngược và "đỗ bao lâu". */
export function useTick(ms = 1000): number {
  const [t, setT] = useState(Date.now());
  useEffect(() => { const h = setInterval(() => setT(Date.now()), ms); return () => clearInterval(h); }, [ms]);
  return t;
}
