import { useApp } from "../../app-context";
import { ErrorLine, Pill } from "../../components/common";
import { fmtNum } from "../../i18n";
import type { OnboardingStep } from "../../api/types";
import { useLoad } from "./useLoad";

const STEP_VI: Record<OnboardingStep, string> = { welcome: "Màn chào", cameras: "Xác nhận camera", zones: "Vẽ vùng", finish: "Giờ mở cửa và điện thoại" };

/** OB-11: lần cài đầu mất bao lâu, mỗi màn bao lâu, sửa đề xuất mấy lần, bấm "Cần giúp" mấy lần (mục tiêu ≤ 20 phút). */
function OnboardingReportCard() {
  const { api } = useApp();
  const r = useLoad(() => api.setupReport());
  if (!r.data || !r.data.started_at) return null;
  const d = r.data;
  const min = (s: number) => (s < 60 ? `${s} giây` : `${Math.round(s / 60)} phút`);
  return (
    <section class="card">
      <b>Lần cài đặt đầu tiên</b>
      <p class="small muted">
        {d.total_minutes == null ? "Chưa bắt đầu chạy thử." : `Từ lúc mở trang cài đặt tới lúc chạy thử: ${d.total_minutes} phút`}
        {d.total_minutes != null && <> · <Pill tone={d.met_target ? "ok" : "amb"}>{d.met_target ? "Đạt mục tiêu 20 phút" : "Quá 20 phút"}</Pill></>}
      </p>
      <div class="tw"><table><tbody>
        {d.steps.filter((s) => s.visits > 0).map((s) => <tr key={s.step}><td>{STEP_VI[s.step]}</td><td>{min(s.seconds)}</td><td class="muted small">{s.visits} lần mở</td></tr>)}
        <tr><td>Vai trò camera đoán sẵn</td><td>{d.suggestions_confirmed} giữ nguyên · {d.suggestions_changed} sửa</td><td /></tr>
        <tr><td>Bấm "Cần giúp"</td><td>{d.help_requests} lần</td><td /></tr>
      </tbody></table></div>
    </section>
  );
}

/** CQ-08: máy chạy, camera, phiên bản (GET /health, /cameras). */
export function SystemPane() {
  const { api } = useApp();
  const h = useLoad(() => api.health());
  const cams = useLoad(() => api.cameras());
  const up = h.data ? Math.floor(h.data.uptime_s / 3600) : 0;
  return (
    <>
      <span class="tag">CQ-08</span>
      <h2>Hệ thống</h2>
      <ErrorLine error={h.error ?? cams.error} />
      <div class="tw"><table><tbody>
        {h.data && <>
          <tr><td>Máy chạy</td><td>CPU {h.data.cpu}% · RAM {h.data.ram}% · trống {fmtNum(h.data.disk_free_gb)} GB</td>
            <td><Pill tone={h.data.status === "ok" ? "ok" : h.data.status === "degraded" ? "amb" : "red"}>{h.data.status === "ok" ? "Tốt" : h.data.status === "degraded" ? "Chậm" : "Lỗi"}</Pill></td></tr>
          <tr><td>Đã chạy</td><td>{up >= 24 ? `${Math.floor(up / 24)} ngày ${up % 24} giờ` : `${up} giờ`}</td><td /></tr>
        </>}
        {(cams.data ?? []).map((c) => (
          <tr key={c.id}><td>{c.name}</td><td class="muted">{c.role === "parking" ? "Bãi xe" : c.role === "door" ? "Cửa quán" : c.role} · kênh {c.channel}{c.calibrated ? " · đã hiệu chỉnh" : ""}</td>
            <td><Pill tone={c.status === "online" ? "ok" : c.status === "offline" ? "red" : "grey"}>{c.status === "online" ? "Tốt" : c.status === "offline" ? "Mất hình" : "Chưa rõ"}</Pill></td></tr>
        ))}
        {h.data && <tr><td>Phiên bản</td><td class="mono">{h.data.version}</td><td /></tr>}
      </tbody></table></div>
      <OnboardingReportCard />
    </>
  );
}
