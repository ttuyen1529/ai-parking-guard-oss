import { useState } from "preact/hooks";
import type { ClientDevice } from "../../api/types";
import { saveToken } from "../../api/client";
import { useApp } from "../../app-context";
import { Btn, ErrorLine, useAction } from "../../components/common";
import { Logo } from "../../components/Icon";
import { t } from "../../i18n";

/** NV-07: ghép thiết bị bằng mã 6 số (QR mở /pair?code=…). Token lưu ở localStorage (06 mục 6.2). */
export function Pair({ onPaired }: { onPaired: () => void }) {
  const { api } = useApp();
  const q = new URLSearchParams(location.search);
  const [code, setCode] = useState((q.get("code") ?? "").replace(/\D/g, "").slice(0, 6));
  const [name, setName] = useState("");
  const [kind, setKind] = useState<ClientDevice["kind"]>(matchMedia?.("(min-width: 900px)").matches ? "counter" : "phone");
  const pair = useAction(async () => {
    const r = await api.pair(code, name.trim() || defaultName(kind), kind);
    api.token = r.token;
    saveToken(r.token);
    onPaired();
  });
  return (
    <div class="center-page">
      <form class="card form narrow pair-card" onSubmit={(e) => { e.preventDefault(); void pair.run(); }}>
        <span class="gate-logo"><Logo size={56} /></span>
        <h1>{t("pair.title")}</h1>
        <p class="muted">{t("pair.body")}</p>
        <label class="f">{t("pair.code")}
          <input inputMode="numeric" autoComplete="one-time-code" pattern="\d{6}" maxLength={6} class="mono code-input"
            value={code} onInput={(e) => setCode((e.target as HTMLInputElement).value.replace(/\D/g, "").slice(0, 6))} required />
        </label>
        <label class="f">{t("pair.name")}
          <input type="text" placeholder={t("pair.name_ph")} value={name} onInput={(e) => setName((e.target as HTMLInputElement).value)} maxLength={40} />
        </label>
        <fieldset class="f">
          <legend>{t("pair.kind")}</legend>
          {(["phone", "counter", "browser"] as const).map((k) => (
            <label class="radio" key={k}><input type="radio" name="kind" checked={kind === k} onChange={() => setKind(k)} /> {t("pair.kind." + k)}</label>
          ))}
        </fieldset>
        <ErrorLine error={pair.error} />
        <Btn tone="ink" type="submit" pending={pair.pending} disabled={code.length !== 6}>{t("pair.submit")}</Btn>
      </form>
    </div>
  );
}

const defaultName = (k: ClientDevice["kind"]) => (k === "counter" ? "Màn quầy" : k === "phone" ? "Điện thoại" : "Trình duyệt");
