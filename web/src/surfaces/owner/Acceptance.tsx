import { useEffect, useState } from "preact/hooks";
import { useApp } from "../../app-context";
import { ApiError } from "../../api/client";
import type { CommissioningRun, Device, Walk } from "../../api/types";
import { Band, Btn, ErrorLine, Pill, useAction } from "../../components/common";
import { useLoad } from "./useLoad";

const MODE_VI: Record<string, string> = {
  full: "Đầy đủ (ban ngày + ngoài giờ)",
  after_hours_only: "Chỉ trông ngoài giờ",
  unsupported: "Không hỗ trợ",
};

/**
 * LD-08 nghiệm thu, bản MVP-0 (docs/ui-ux 5.5): đi/dắt xe qua từng lối ra (ngày và hồng ngoại), thử rút dây camera,
 * hệ thống tự chấm theo sự kiện đầu ghi rồi đề xuất xếp loại. Người lắp đặt chỉ được hạ mức, không được nâng.
 */
export function Acceptance() {
  const { api } = useApp();
  const devs = useLoad(() => api.devices());
  const [run, setRun] = useState<CommissioningRun | null>(null);
  const [mode, setMode] = useState<string>("");
  const [notes, setNotes] = useState("");
  const [light, setLight] = useState<"day" | "ir">("day");

  useEffect(() => {
    api.latestRun().then((r) => setRun(r.finished_at ? null : r)).catch(() => setRun(null));
  }, []);
  const refresh = async (id: string) => setRun(await api.getRun(id));

  const start = useAction(async () => setRun(await api.startRun()));
  const walk = useAction(async (kind: "exit" | "unplug", camera_id: string) => {
    if (!run) return;
    await api.startWalk(run.id, { kind, camera_id, lighting: light });
    await refresh(run.id);
  });
  const stop = useAction(async (w: Walk) => { if (run) { await api.stopWalk(run.id, w.id); await refresh(run.id); } });
  const finish = useAction(async () => {
    if (!run) return;
    try { setRun(await api.finishRun(run.id, mode || run.suggested_mode, notes)); }
    catch (e) { if (e instanceof ApiError && e.code === "mode_above_suggestion") throw new Error(e.message); throw e; }
  });

  const cams = (devs.data ?? []).flatMap((d: Device) => d.cameras).filter((c) => c.role === "parking" || c.role === "entrance");
  const running = run?.walks.filter((w) => !w.stopped_at) ?? [];

  return (
    <>
      <span class="tag">LD-08</span>
      <h2>Nghiệm thu</h2>
      <p class="muted">Bản này kiểm phần ngoài giờ (R0): đầu ghi có báo đúng khi có người hoặc xe đi qua từng lối ra không, và có phát hiện khi camera bị rút dây không. Phần AI ban ngày nghiệm thu ở MVP-1.</p>
      <ErrorLine error={devs.error ?? start.error} />

      {run?.finished_at && (
        <Band tone="green">Đã nghiệm thu: {MODE_VI[run.mode ?? ""] ?? run.mode}. Quán bắt đầu chạy thử 14 ngày, cảnh báo chưa gửi tới nhân viên.</Band>
      )}

      {!run && <section class="card setup">
        <p>Chuẩn bị: vẽ vùng bãi xe và lối ra ở mục Lắp đặt, bật sự kiện "Xâm nhập vùng" hoặc "Vượt vạch" trên đầu ghi, và có một người đi thử.</p>
        <Btn tone="ink" sm pending={start.pending} disabled={cams.length === 0} onClick={() => start.run()}>Bắt đầu phiên nghiệm thu</Btn>
        {cams.length === 0 && <p class="small muted">Chưa có camera nào ở vai trò "Bãi xe" hoặc "Lối vào".</p>}
      </section>}

      {run && !run.finished_at && <>
        <section class="card setup">
          <div class="row between wrap">
            <h3>Thử từng lối ra</h3>
            <div class="chips" role="radiogroup" aria-label="Ánh sáng">
              <button role="radio" aria-checked={light === "day"} class={`chip ${light === "day" ? "on" : ""}`} onClick={() => setLight("day")}>Ban ngày</button>
              <button role="radio" aria-checked={light === "ir"} class={`chip ${light === "ir" ? "on" : ""}`} onClick={() => setLight("ir")}>Hồng ngoại (tối)</button>
            </div>
          </div>
          <p class="small muted">Bấm "Bắt đầu", đi bộ hoặc dắt xe qua lối ra của camera đó, rồi bấm "Xong". Thử rút dây: bấm bắt đầu, rút dây mạng camera 15 giây, cắm lại rồi bấm "Xong".</p>
          <div class="tw"><table>
            <thead><tr><th>Camera</th><th /><th /></tr></thead>
            <tbody>{cams.map((c) => {
              const active = running.find((w) => w.camera_id === c.id);
              return (
                <tr key={c.id}>
                  <td><b>{c.name}</b> <span class="muted small">kênh {c.channel}</span></td>
                  <td>{active
                    ? <Btn tone="ok" sm pending={stop.pending} onClick={() => stop.run(active)}>Xong ({active.kind === "unplug" ? "rút dây" : "lối ra"})</Btn>
                    : <Btn tone="blue" sm pending={walk.pending} onClick={() => walk.run("exit", c.id)}>Bắt đầu thử lối ra</Btn>}</td>
                  <td>{!active && <button class="link inline" onClick={() => walk.run("unplug", c.id)}>Thử rút dây</button>}</td>
                </tr>
              );
            })}</tbody>
          </table></div>
          <ErrorLine error={walk.error ?? stop.error} />
        </section>

        {run.walks.length > 0 && <section class="card setup">
          <h3>Kết quả</h3>
          <div class="tw"><table>
            <thead><tr><th>Camera</th><th>Loại</th><th>Ánh sáng</th><th>Sự kiện đầu ghi</th><th>Độ trễ</th><th>Kết quả</th></tr></thead>
            <tbody>{run.walks.map((w) => (
              <tr key={w.id}>
                <td>{w.camera_name ?? w.camera_id}</td>
                <td>{w.kind === "unplug" ? "Rút dây" : "Lối ra"}</td>
                <td>{w.lighting === "ir" ? "Hồng ngoại" : "Ngày"}</td>
                <td>{w.stopped_at == null ? "đang thử…" : w.kind === "unplug" ? (w.nvr_event_seen ? "báo mất hình" : "không báo") : !w.nvr_event_seen ? "không có" : w.smart_event ? "có, lọc người/xe" : "chỉ chuyển động thô"}</td>
                <td class="mono">{w.latency_ms != null ? (w.latency_ms / 1000).toFixed(1) + " s" : ""}</td>
                <td>{w.passed == null ? <Pill tone="grey">Đang thử</Pill> : w.passed ? <Pill tone="ok">Đạt</Pill> : <Pill tone="red">Trượt</Pill>}</td>
              </tr>
            ))}</tbody>
          </table></div>
        </section>}

        <section class="card setup">
          <h3>Xếp loại quán</h3>
          <Band tone={run.suggested_mode === "unsupported" ? "amb" : "green"}>Đề xuất: {MODE_VI[run.suggested_mode]}. {run.suggestion_reason}</Band>
          <div class="chips" role="radiogroup" aria-label="Xếp loại">
            {(["after_hours_only", "unsupported"] as const).map((m) => {
              const on = (mode || run.suggested_mode) === m;
              const above = run.suggested_mode === "unsupported" && m !== "unsupported";
              return <button key={m} role="radio" aria-checked={on} disabled={above} class={`chip ${on ? "on" : ""}`} onClick={() => setMode(m)}>{MODE_VI[m]}</button>;
            })}
          </div>
          <label class="form-grid"><span>Ghi chú cho chủ quán<input value={notes} onInput={(e) => setNotes((e.target as HTMLInputElement).value)} placeholder="Ví dụ: lối ra phụ bên hông chưa có camera" /></span></label>
          <Btn tone="ink" sm pending={finish.pending} disabled={running.length > 0} onClick={() => finish.run()}>Ghi kết luận và bắt đầu chạy thử</Btn>
          {running.length > 0 && <p class="small muted">Còn lượt thử đang chạy; bấm "Xong" trước.</p>}
          <ErrorLine error={finish.error} />
        </section>
      </>}
    </>
  );
}
