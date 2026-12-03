import { useEffect, useState } from "preact/hooks";
import { errorText } from "../../components/common";

/** Tải dữ liệu một lần (và khi gọi reload). */
export function useLoad<T>(f: () => Promise<T>, deps: unknown[] = []) {
  const [data, setData] = useState<T | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [n, setN] = useState(0);
  useEffect(() => {
    let live = true;
    f().then((d) => { if (live) { setData(d); setError(null); } }).catch((e) => live && setError(errorText(e)));
    return () => { live = false; };
  }, [...deps, n]);
  return { data, error, reload: () => setN((x) => x + 1), setData };
}
