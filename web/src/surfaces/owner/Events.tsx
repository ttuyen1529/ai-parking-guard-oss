import { useState } from "preact/hooks";
import type { Alert, Resolution } from "../../api/types";
import { useApp } from "../../app-context";
import { Btn, ErrorLine, MediaImg, Pill, useAction } from "../../components/common";
import { reasonText, t } from "../../i18n";
import { ddmm, hhmm } from "../../lib/time";
import { useLoad } from "./useLoad";

const FILTERS: [string, string, Record<string, string>][] = [
  ["all", "Tất cả", {}],
  ["alert", "Kiểm tra xe", { level: "alert,critical" }],
  ["notice", "Xem giúp", { level: "notice" }],
  ["unack", "Chưa ai nhận", { status: "unacknowledged" }],
  ["system", "Hệ thống", { level: "system" }],
];

/** CQ-02: lịch sử cảnh báo, lọc, xem ảnh/clip, sửa nhãn. */
export function Events() {
  const { api } = useApp();
  const [f, setF] = useState("all");
  const [sel, setSel] = useState<string | null>(null);
  const q = FILTERS.find((x) => x[0] === f)![2];
  const list = useLoad(() => api.alerts(q), [f]);
  const items = list.data?.items ?? [];
  const cur = items.find((a) => a.id === sel) ?? items[0];
  return (
    <>
      <span class="tag">CQ-02</span>
      <h2>Sự kiện</h2>
      <div class="chips" role="tablist">
        {FILTERS.map(([k, label]) => <button key={k} role="tab" aria-selected={k === f} class={`chip ${k === f ? "on" : ""}`} onClick={() => { setF(k); setSel(null); }}>{label}</button>)}
      </div>
      <ErrorLine error={list.error} />
      {!items.length && list.data && <p class="muted">Chưa có sự kiện nào. Dùng thanh mô phỏng (bản mock) để tạo cảnh báo.</p>}
      {items.length > 0 && (
        <div class="split">
          <div class="list">
            {items.map((a) => (
              <button key={a.id} class={`ticket ${cur?.id === a.id ? "sel" : ""}`} onClick={() => setSel(a.id)}>
                <span class="mono">{hhmm(a.created_at)}</span>
                <div><b>{a.code.startsWith("r0") ? "Ngoài giờ" : t("level." + a.level)}{a.shadow ? " · chạy thử" : ""}</b><div class="meta">{a.title}</div></div>
                <StatusPill a={a} />
              </button>
            ))}
          </div>
          {cur && <Detail a={cur} onChanged={list.reload} />}
        </div>
      )}
    </>
  );
}

function StatusPill({ a }: { a: Alert }) {
  if (a.status === "resolved") return <Pill tone={a.resolution === "theft" ? "red" : "ok"}>{t("resolution." + (a.resolution ?? "unknown"))}</Pill>;
  if (a.status === "unacknowledged") return <Pill tone="amb">{t("status.unacknowledged")}</Pill>;
  return <Pill tone={a.status === "acknowledged" ? "blue" : "red"}>{t("status." + a.status)}</Pill>;
}

function Detail({ a, onChanged }: { a: Alert; onChanged: () => void }) {
  const { api } = useApp();
  const [edit, setEdit] = useState(false);
  const label = useAction(async (r: Resolution) => { await api.resolve(a.id, r); setEdit(false); onChanged(); });
  const opts: Resolution[] = a.level === "notice"
    ? ["normal", "owner", "acquaintance", "staff", "false_detection", "suspicious_checked", "theft", "unknown"]
    : ["owner", "acquaintance", "staff", "false_detection", "suspicious_checked", "theft", "unknown"];
  return (
    <div class="card detail">
      <div class="row between wrap"><b>{a.title}</b><StatusPill a={a} /></div>
      {(a.images.arrival_person || a.images.taker) && (
        <div class="pair">
          <figure><figcaption>{t("alert.arrival")}</figcaption><MediaImg media={a.images.arrival_person} alt={t("alert.arrival")} /></figure>
          <figure><figcaption>{t("alert.taker")}</figcaption><MediaImg media={a.images.taker} alt={t("alert.taker")} /></figure>
        </div>
      )}
      {!a.images.taker && a.images.snapshot?.[0] && <MediaImg media={a.images.snapshot[0]} alt="Ảnh toàn cảnh" ratio="16 / 9" />}
      {a.reasons.length > 0 && <ul class="reasons">{a.reasons.filter((r) => r.delta > 0).map((r) => <li key={r.code}><span class="dot" /><span>{reasonText(r)}</span><span class="r">{r.rule}</span></li>)}</ul>}
      <dl class="kv">
        <dt>Lúc</dt><dd>{hhmm(a.created_at)} {ddmm(a.created_at)}</dd>
        <dt>Camera</dt><dd>{a.camera?.name ?? "—"}</dd>
        <dt>Người nhận</dt><dd>{a.acknowledged_by?.name ?? "—"}</dd>
        <dt>Người đóng</dt><dd>{a.resolved_by?.name ?? "—"}</dd>
        <dt>Clip</dt><dd>{a.clip ? <a href={a.clip.url}>Xem clip</a> : "Chưa có clip"}</dd>
      </dl>
      <div class="row wrap gap8">
        <Btn tone="ghost" sm disabled={!a.clip} title={a.clip ? "" : "Chưa có clip"}>Xuất clip để trình báo</Btn>
        {a.status !== "resolved" || edit ? null : <Btn tone="ghost" sm onClick={() => setEdit(true)}>Sửa nhãn</Btn>}
        {a.status !== "resolved" && <Btn tone="ghost" sm onClick={() => setEdit(true)}>Dán nhãn</Btn>}
      </div>
      {edit && (
        <div class="chips">
          {opts.map((r) => <button key={r} class={`chip ${a.resolution === r ? "on" : ""}`} disabled={label.pending} onClick={() => label.run(r)}>{t("resolution." + r)}</button>)}
        </div>
      )}
      <ErrorLine error={label.error} />
      <span class="muted xs">Mỗi lần xem và xuất clip được ghi lại: ai, lúc nào.</span>
    </div>
  );
}
