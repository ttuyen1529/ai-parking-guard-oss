import { useEffect } from "preact/hooks";
import type { Alert, Ticket } from "../api/types";
import { reasonText, t } from "../i18n";
import { hhmm, hhmmss, ticketNo } from "../lib/time";
import { Btn, ErrorLine, MediaImg } from "./common";

export type AlertKind = "hard" | "soft" | "night";

export function alertKind(a: Alert): AlertKind {
  if (a.level === "notice") return "soft";
  if (a.level === "critical" || a.code.startsWith("r0") || a.source.type === "incident") return "night";
  return "hard";
}

/**
 * Thẻ cảnh báo NV-02 / Q-02 (cứng), NV-04 (mềm), NV-05 (ngoài giờ). Đọc được trong 2 giây:
 * ô nào, hai ảnh đối chiếu, lý do bằng lời thường, một nút lớn dưới ngón cái.
 * Gọi onSeen một lần khi thẻ được vẽ lần đầu (POST /alerts/{id}/seen, đo p95 độ trễ).
 */
export function AlertCard({ alert, where, ticket, big, onGo, onNormal, onDismiss, onSeen, onRefresh, pending, error, more }: {
  alert: Alert; where: string | null; ticket: Ticket | undefined; big?: boolean;
  onGo: () => void; onNormal?: () => void; onDismiss?: () => void; onSeen?: () => void; onRefresh?: () => void;
  pending?: boolean; error?: string | null; more?: number;
}) {
  const kind = alertKind(alert);
  useEffect(() => { onSeen?.(); }, [alert.id]);
  const soft = kind === "soft";
  const night = kind === "night";
  const title = night ? t("alert.night.title")
    : soft ? t("alert.soft.title", { slot: where ?? "?" })
    : where ? t("alert.hard.title", { slot: where }) : t("alert.hard.title_noslot");
  const kicker = night ? t("alert.night.kicker") : soft ? t("alert.soft.kicker") : t("alert.hard.kicker");
  const snap = alert.images.snapshot?.[0];

  return (
    <section class={`acard ${kind}${big ? " big" : ""}`} role="alertdialog" aria-labelledby={`at-${alert.id}`} aria-live="assertive">
      <header class="acard-head">
        <div class="mono kicker">{kicker} · {hhmmss(alert.created_at)}</div>
        <h2 id={`at-${alert.id}`}>{title}</h2>
        {ticket && <div class="acard-sub">{t("alert.ticket", { no: ticketNo(ticket.display_no), time: hhmm(ticket.opened_at) })}</div>}
        {night && <div class="acard-sub">{t("alert.closed_since")}</div>}
      </header>
      <div class="acard-body">
        {alert.status === "unacknowledged" && !soft && <div class="band red">{t("alert.unack")}</div>}
        {!night && (
          <div class="pair">
            <figure>
              <figcaption>{t("alert.arrival")}<br /><span class="mono muted">{ticket ? hhmm(ticket.opened_at) : ""}</span></figcaption>
              <MediaImg media={alert.images.arrival_person} alt={t("alert.arrival")} refresh={onRefresh} />
            </figure>
            <figure>
              <figcaption>{soft ? t("alert.taker_soft") : t("alert.taker")}<br /><span class="mono muted">{t("alert.now")}</span></figcaption>
              <MediaImg media={alert.images.taker} alt={t("alert.taker")} refresh={onRefresh} />
            </figure>
          </div>
        )}
        {alert.reasons.length > 0 && (
          <ul class="reasons">
            {alert.reasons.filter((r) => r.delta > 0).map((r) => (
              <li key={r.rule + r.code}><span class="dot" aria-hidden="true" /><span>{reasonText(r)}</span><span class="r">{r.rule}</span></li>
            ))}
          </ul>
        )}
        {night && snap && <MediaImg media={snap} alt="Ảnh toàn cảnh" ratio="16 / 9" refresh={onRefresh} />}
        {!night && snap && !big && <MediaImg media={snap} alt="Ảnh toàn cảnh, khung xe được tô viền" ratio="16 / 9" refresh={onRefresh} />}
        {night && <div class="card call">{t("alert.call_113")}</div>}
        {more ? <div class="muted small">{t("alert.more", { n: more })}</div> : null}
      </div>
      <footer class="acard-foot">
        <ErrorLine error={error ?? null} />
        {soft ? (
          <div class="two">
            <Btn tone="ghost" onClick={onNormal} pending={pending}>{t("alert.btn.normal")}</Btn>
            <Btn tone="amb" onClick={onGo} pending={pending}>{t("alert.btn.go_soft")}</Btn>
          </div>
        ) : night ? (
          <Btn tone="red" big onClick={onGo} pending={pending}>{t("alert.btn.checking")}</Btn>
        ) : (
          <>
            <Btn tone="red" big onClick={onGo} pending={pending}>{t("alert.btn.go")}</Btn>
            {onDismiss && <button class="link" onClick={onDismiss}>{t("alert.btn.other")}</button>}
          </>
        )}
      </footer>
    </section>
  );
}
