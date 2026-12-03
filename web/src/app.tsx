import { useEffect, useMemo, useState } from "preact/hooks";
import { ApiClient, loadToken, saveToken } from "./api/client";
import { httpTransport } from "./api/transport";
import { Ctx, type AppCtx } from "./app-context";
import { SimPanel } from "./components/Sim";
import type { MockEdge } from "./mock/edge";
import { CounterStore } from "./store/counter";
import { cameraNames } from "./store/feed";
import { setTimezone } from "./lib/time";
import { Counter } from "./surfaces/counter/Counter";
import { Owner } from "./surfaces/owner/Owner";
import { Pair } from "./surfaces/pair/Pair";
import { Finish, Sign } from "./surfaces/setup/Finish";
import { Welcome } from "./surfaces/setup/Welcome";

/** Mock khi chạy `npm run dev`, hoặc khi URL có ?mock=1 (để demo bản build không cần edge). */
export function wantMock(): boolean {
  const q = new URLSearchParams(location.search);
  if (q.get("mock") === "1") { try { sessionStorage.setItem("apg.mock", "1"); } catch { /* */ } return true; }
  if (q.get("mock") === "0") { try { sessionStorage.removeItem("apg.mock"); } catch { /* */ } return false; }
  try { if (sessionStorage.getItem("apg.mock") === "1") return true; } catch { /* */ }
  return import.meta.env.DEV && import.meta.env.VITE_API_MODE !== "http";
}

function usePath(): [string, (p: string) => void] {
  const [path, setPath] = useState(location.pathname);
  useEffect(() => {
    const f = () => setPath(location.pathname);
    addEventListener("popstate", f);
    return () => removeEventListener("popstate", f);
  }, []);
  const navigate = (p: string) => {
    if (p === location.pathname) return;
    history.pushState(null, "", p + (location.search.includes("mock=1") ? "?mock=1" : ""));
    setPath(p);
    scrollTo(0, 0);
  };
  return [path, navigate];
}

export function App({ mock }: { mock: MockEdge | null }) {
  const mockOn = !!mock;
  const [path, navigate] = usePath();
  const [authed, setAuthed] = useState<boolean>(() => mockOn || !!loadToken());
  const ctx = useMemo<AppCtx>(() => {
    const api = new ApiClient(mock ?? httpTransport(), mock ? "mock-owner" : loadToken());
    return { api, store: new CounterStore(api), mock, navigate };
  }, []);
  ctx.navigate = navigate;

  useEffect(() => {
    if (!authed) return;
    void ctx.store.start();
    ctx.api.cameras().then((cs) => cs.forEach((c) => (cameraNames[c.id] = c.name))).catch(() => {});
    const un = ctx.store.subscribe(() => {
      const s = ctx.store.state.snap;
      if (s) setTimezone(s.site.timezone);
      if (ctx.store.state.errorStatus === 401 && !mockOn) { saveToken(null); ctx.api.token = null; setAuthed(false); }
    });
    return () => { un(); ctx.store.stop(); };
  }, [authed]);

  let body;
  if (path === "/setup") {
    body = <Welcome authed={authed} onAuthed={() => setAuthed(true)} />;
  } else if (path === "/setup/finish" && authed) {
    body = <Finish />;
  } else if (path === "/setup/sign" && authed) {
    body = <Sign />;
  } else if (path.startsWith("/pair") || !authed) {
    body = <Pair onPaired={() => { setAuthed(true); navigate("/counter"); }} />;
  } else if (path.startsWith("/owner")) {
    body = <Owner section={path.split("/")[2] ?? ""} />;
  } else {
    if (path !== "/counter") history.replaceState(null, "", "/counter" + location.search);
    body = <Counter />;
  }
  return (
    <Ctx.Provider value={ctx}>
      {body}
      <SimPanel />
    </Ctx.Provider>
  );
}
