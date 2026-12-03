import type { ComponentChildren, JSX } from "preact";
import { useEffect, useState } from "preact/hooks";
import type { MediaRef } from "../api/types";
import { ApiError } from "../api/client";
import { has, t } from "../i18n";

export function errorText(e: unknown): string {
  if (e instanceof ApiError) {
    if (e.status === 0) return t("err.network");
    if (e.status === 401) return t("err.unauthorized");
    if (e.status === 403) return t("err.forbidden");
    if (e.status === 429) return t("err.rate_limited");
    if (has("err." + e.code)) return t("err." + e.code);
    return t("err.generic", { code: e.code });
  }
  return t("err.generic", { code: (e as Error)?.message ?? "?" });
}

/** Chạy một hành động async, khóa nút trong lúc chờ, giữ lỗi để hiện. */
export function useAction<A extends unknown[]>(f: (...a: A) => Promise<unknown>) {
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const run = async (...a: A) => {
    if (pending) return;
    setPending(true); setError(null);
    try { await f(...a); } catch (e) { setError(errorText(e)); } finally { setPending(false); }
  };
  return { run, pending, error, setError };
}

type BtnProps = JSX.HTMLAttributes<HTMLButtonElement> & { tone?: "red" | "ink" | "ghost" | "amb" | "blue" | "ok" | "night"; sm?: boolean; big?: boolean; pending?: boolean; disabled?: boolean; type?: "button" | "submit" };
export function Btn({ tone = "ink", sm, big, pending, class: cls, children, disabled, type = "button", ...rest }: BtnProps) {
  return (
    <button type={type} {...rest} disabled={disabled || pending} aria-busy={pending ? "true" : undefined}
      class={`btn ${tone}${sm ? " sm" : ""}${big ? " big" : ""}${cls ? " " + cls : ""}`}>
      {children}
    </button>
  );
}

export function Pill({ tone, children }: { tone: "ok" | "red" | "amb" | "blue" | "grey"; children: ComponentChildren }) {
  return <span class={`pill ${tone}`}>{children}</span>;
}

export function Band({ tone, children, role }: { tone: "red" | "blue" | "green" | "amb"; children: ComponentChildren; role?: "alert" | "status" }) {
  return <div class={`band ${tone}`} role={role}>{children}</div>;
}

export function ErrorLine({ error }: { error: string | null }) {
  return error ? <p class="err" role="alert">{error}</p> : null;
}

/**
 * Ảnh từ MediaRef: URL ký hết hạn sau 15 phút (06 mục 6.1). Ảnh hỏng thì gọi refresh() một lần
 * để lấy URL mới; vẫn hỏng thì hiện "Ảnh đã hết hạn lưu", không hiện lỗi.
 */
export function MediaImg({ media, alt, ratio = "3 / 4", refresh }: { media: MediaRef | null | undefined; alt: string; ratio?: string; refresh?: () => void }) {
  const [failed, setFailed] = useState<string | null>(null);
  const [retried, setRetried] = useState(false);
  if (!media) return <div class="img-ph" style={{ aspectRatio: ratio }}><span>{t("alert.image_missing")}</span></div>;
  if (failed === media.url) {
    return <div class="img-ph" style={{ aspectRatio: ratio }}><span>{t("alert.image_expired")}</span></div>;
  }
  return (
    <img class="media" src={media.url} alt={alt} style={{ aspectRatio: ratio }} loading="lazy" decoding="async"
      onError={() => { if (!retried && refresh) { setRetried(true); refresh(); } else setFailed(media.url); }} />
  );
}

export function useMedia(q: string): boolean {
  const get = () => (typeof matchMedia === "function" ? matchMedia(q).matches : false);
  const [m, setM] = useState(get);
  useEffect(() => {
    if (typeof matchMedia !== "function") return;
    const mq = matchMedia(q);
    const f = () => setM(mq.matches);
    f();
    // Safari/Chrome cũ chỉ có addListener
    if (mq.addEventListener) { mq.addEventListener("change", f); return () => mq.removeEventListener("change", f); }
    mq.addListener(f); return () => mq.removeListener(f);
  }, [q]);
  return m;
}
