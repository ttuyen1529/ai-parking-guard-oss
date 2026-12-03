import { useState } from "preact/hooks";
import type { Resolution } from "../api/types";
import { t } from "../i18n";
import { Btn, ErrorLine } from "./common";

/**
 * NV-03: 7 kết quả khớp 7 giá trị `resolution` (06 mục 6.4). "Mất xe" là nút đỏ duy nhất, phải bấm 2 lần.
 */
export function OutcomePicker({ where, me, onPick, pending, error }: {
  where: string; me: string; onPick: (r: Resolution) => void; pending: boolean; error: string | null;
}) {
  const [confirmTheft, setConfirmTheft] = useState(false);
  const opt = (r: Resolution, dot: string) => (
    <Btn tone="ghost" class="outcome" onClick={() => onPick(r)} pending={pending}>
      <span><span class="odot" style={{ color: dot }} aria-hidden="true">●</span> {t("outcome." + r)}<small>{t("outcome." + r + ".sub")}</small></span>
    </Btn>
  );
  return (
    <section class="acard outcome-card" aria-labelledby="oc-h">
      <header class="acard-head ink">
        <div class="mono kicker">{t("outcome.kicker", { name: me })}</div>
        <h2 id="oc-h">{t("outcome.title", { where })}</h2>
        <div class="acard-sub">{t("outcome.sub")}</div>
      </header>
      <div class="acard-body outcomes">
        {opt("owner", "var(--ok)")}
        {opt("acquaintance", "var(--ok)")}
        {opt("staff", "var(--info)")}
        {opt("false_detection", "var(--muted)")}
        <div class="two">
          <Btn tone="ghost" sm onClick={() => onPick("suspicious_checked")} pending={pending}>{t("outcome.suspicious_checked")}</Btn>
          <Btn tone="ghost" sm onClick={() => onPick("unknown")} pending={pending}>{t("outcome.unknown")}</Btn>
        </div>
        {confirmTheft ? (
          <Btn tone="red" class="outcome" onClick={() => onPick("theft")} pending={pending}>
            <span>{t("outcome.theft.confirm")}<small class="on-red">{t("outcome.theft.confirm_sub")}</small></span>
          </Btn>
        ) : (
          <Btn tone="red" class="outcome" onClick={() => setConfirmTheft(true)} pending={pending}>
            <span>{t("outcome.theft")}<small class="on-red">{t("outcome.theft.sub")}</small></span>
          </Btn>
        )}
        <ErrorLine error={error} />
        <p class="muted small">{t("outcome.footer")}</p>
      </div>
    </section>
  );
}

export function OutcomeDone({ resolution, onHome }: { resolution: Resolution; onHome: () => void }) {
  const bad = resolution === "theft";
  return (
    <section class="done" aria-live="polite">
      <div class={`done-ico ${bad ? "bad" : ""}`} aria-hidden="true">{bad ? "!" : "✓"}</div>
      <h2>{bad ? t("outcome.done_theft") : t("outcome.done")}</h2>
      <p class="muted">{bad ? t("outcome.done_theft_body") : t("outcome.done_body", { result: t("resolution." + resolution) })}</p>
      <Btn tone="ink" onClick={onHome}>{t("outcome.home")}</Btn>
    </section>
  );
}
