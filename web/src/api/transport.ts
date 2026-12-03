// Lớp vận chuyển: HTTP + WebSocket thật tới apg-edge, hoặc mock chạy ngay trong trình duyệt.
// Client (client.ts) chỉ gọi qua interface này nên dùng chung đường dẫn và header với edge thật.

export interface Request {
  method: "GET" | "POST" | "PUT" | "PATCH" | "DELETE";
  path: string;               // sau /api/v1, có thể kèm query
  body?: unknown;
  headers: Record<string, string>;
}

export interface Response { status: number; body: unknown; }

export interface StreamSocket {
  send(text: string): void;
  close(): void;
  onopen: (() => void) | null;
  onmessage: ((text: string) => void) | null;
  onclose: (() => void) | null;
}

export interface Transport {
  request(req: Request): Promise<Response>;
  openStream(token: string, sinceSeq: number | null): StreamSocket;
}

export const API_BASE = "/api/v1";

export function httpTransport(base = API_BASE): Transport {
  return {
    async request(req) {
      const init: RequestInit = { method: req.method, headers: { ...req.headers } };
      if (req.body !== undefined) {
        (init.headers as Record<string, string>)["Content-Type"] = "application/json";
        init.body = JSON.stringify(req.body);
      }
      const res = await fetch(base + req.path, init);
      const text = await res.text();
      let body: unknown = null;
      if (text) {
        try { body = JSON.parse(text); } catch { body = res.status >= 500 ? null : { error: { code: "bad_json", message: text.slice(0, 200) } }; }
      }
      return { status: res.status, body };
    },
    openStream(token, sinceSeq) {
      const proto = location.protocol === "https:" ? "wss:" : "ws:";
      const q = new URLSearchParams({ token });
      if (sinceSeq != null) q.set("since_seq", String(sinceSeq));
      const ws = new WebSocket(`${proto}//${location.host}${base}/stream?${q}`);
      const sock: StreamSocket = {
        send: (t) => { if (ws.readyState === WebSocket.OPEN) ws.send(t); },
        close: () => ws.close(),
        onopen: null, onmessage: null, onclose: null,
      };
      ws.onopen = () => sock.onopen?.();
      ws.onmessage = (e) => sock.onmessage?.(typeof e.data === "string" ? e.data : "");
      ws.onclose = () => sock.onclose?.();
      ws.onerror = () => { /* onclose sẽ chạy sau */ };
      return sock;
    },
  };
}
