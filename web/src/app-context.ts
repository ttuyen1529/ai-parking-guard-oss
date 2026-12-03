import { createContext } from "preact";
import { useContext } from "preact/hooks";
import type { ApiClient } from "./api/client";
import type { MockEdge } from "./mock/edge";
import type { CounterStore } from "./store/counter";

export interface AppCtx {
  api: ApiClient;
  store: CounterStore;
  mock: MockEdge | null;
  navigate: (path: string) => void;
}

export const Ctx = createContext<AppCtx>(null as unknown as AppCtx);
export const useApp = () => useContext(Ctx);
