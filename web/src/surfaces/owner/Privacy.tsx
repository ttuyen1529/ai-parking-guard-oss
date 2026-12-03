import { useApp } from "../../app-context";
import { useState } from "preact/hooks";
import { Btn, ErrorLine, useAction } from "../../components/common";
import { useLoad } from "./useLoad";

/** CQ-07: thời gian lưu, biển thông báo. Zalo/Telegram ẩn trong pilot. */
export function Privacy() {
  const { api } = useApp();
  const p = useLoad(() => api.privacy());
  const set = useAction(async (h: number) => p.setData(await api.patchPrivacy({ retention_hours: h })));
  const hours = p.data?.retention_hours ?? 48;
  return (
    <>
      <span class="tag">CQ-07</span>
      <h2>Dữ liệu và quyền riêng tư</h2>
      <ErrorLine error={p.error} />
      <section class="card form">
        <b>Thời gian lưu ảnh và clip bình thường</b>
        <div class="chips" role="radiogroup" aria-label="Thời gian lưu">
          {[24, 48, 72].map((h) => (
            <button key={h} role="radio" aria-checked={hours === h} class={`chip ${hours === h ? "on" : ""}`} disabled={set.pending} onClick={() => set.run(h)}>{h} giờ</button>
          ))}
        </div>
        <p class="muted small">Clip của cảnh báo được xác nhận "Mất xe" hoặc "Đáng ngờ" được giữ tối đa 30 ngày để trình báo. Ảnh so sánh người bị xóa khi phiếu xe đóng.</p>
        <ErrorLine error={set.error} />
      </section>
      <section class="card form">
        <b>Vì sao nên che vỉa hè đối diện</b>
        <p class="muted small">Không quay vỉa hè đối diện và cửa nhà hàng xóm để không thu hình người đi đường. Vùng che được tô đen ngay khi nhận hình, trước khi AI, ảnh chụp và clip thấy. Người lắp đặt vẽ vùng che ở bước lắp đặt.</p>
      </section>
      <section class="card row wrap gap14">
        <div class="sign">
          <b>Khu vực có camera hỗ trợ trông xe</b><br />
          Hình ảnh chỉ dùng cho an ninh và tự xóa sau {hours} giờ. Không nhận diện khuôn mặt.
        </div>
        <div class="grow">
          <b>Biển thông báo</b>
          <p class="muted small">In khổ A5, dán ở lối vào và khu để xe.</p>
          <button class="link inline" onClick={() => window.open("/setup/sign", "_blank")}>In biển thông báo</button>
        </div>
      </section>
      <EraseData />
      <AuditLog />
      <p class="muted xs">Theo Nghị định 13/2023 và Luật Bảo vệ dữ liệu cá nhân 2025: chủ quán là bên kiểm soát dữ liệu. Đây không phải tư vấn pháp lý.</p>
    </>
  );
}

const ACTION_VI: Record<string, string> = {
  pair_device: "Ghép thiết bị", revoke_device: "Thu hồi thiết bị", add_staff: "Thêm nhân viên", update_staff: "Sửa nhân viên",
  change_setting: "Đổi cài đặt", change_schedule: "Đổi giờ mở cửa", pause: "Tạm tắt giám sát", unpause: "Bật lại giám sát",
  unattended_on: "Bật \"Quán đang vắng\"", unattended_off: "Tắt \"Quán đang vắng\"", staff_mode_on: "Bật xếp xe", staff_mode_off: "Tắt xếp xe",
  add_device: "Thêm đầu ghi", delete_device: "Gỡ đầu ghi", change_camera: "Sửa camera", change_zones: "Sửa vùng/vạch",
  commissioning_start: "Bắt đầu nghiệm thu", commissioning_finish: "Kết luận nghiệm thu", erase_data: "Xóa dữ liệu", view_clip: "Xem clip",
};

/** Xóa ảnh/clip trong một khoảng theo yêu cầu của người bị quay (POST /data/erase), có ghi nhật ký. */
function EraseData() {
  const { api } = useApp();
  const today = new Date().toISOString().slice(0, 10);
  const [from, setFrom] = useState(today);
  const [to, setTo] = useState(today);
  const [done, setDone] = useState<string | null>(null);
  const erase = useAction(async () => {
    const f = new Date(from + "T00:00:00+07:00").toISOString();
    const t = new Date(new Date(to + "T00:00:00+07:00").getTime() + 86_400_000).toISOString();
    const r = await api.eraseData(f, t);
    setDone(`Đã xóa ${r.deleted_media} ảnh/clip (${Math.round(r.deleted_bytes / 1024)} KB).`);
  });
  return (
    <section class="card form">
      <b>Xóa ảnh theo yêu cầu</b>
      <p class="muted small">Khi một người yêu cầu xóa hình của họ, chọn khoảng ngày rồi xóa. Việc xóa được ghi vào nhật ký bên dưới.</p>
      <div class="row wrap gap8">
        <label class="small">Từ ngày <input type="date" value={from} onInput={(e) => setFrom((e.target as HTMLInputElement).value)} /></label>
        <label class="small">Đến hết ngày <input type="date" value={to} onInput={(e) => setTo((e.target as HTMLInputElement).value)} /></label>
        <Btn tone="red" sm pending={erase.pending} onClick={() => erase.run()}>Xóa ảnh trong khoảng này</Btn>
      </div>
      <ErrorLine error={erase.error} />
      {done && <p class="ok-text">{done}</p>}
    </section>
  );
}

/** Nhật ký thao tác (GET /audit-log): ai đổi cài đặt, ghép thiết bị, xóa dữ liệu. */
function AuditLog() {
  const { api } = useApp();
  const log = useLoad(() => api.auditLog(100));
  return (
    <section class="card form">
      <b>Nhật ký thao tác</b>
      <ErrorLine error={log.error} />
      {log.data && log.data.length === 0 && <p class="muted small">Chưa có thao tác nào.</p>}
      {log.data && log.data.length > 0 && <div class="tw"><table>
        <thead><tr><th>Lúc</th><th>Ai</th><th>Việc</th><th>Chi tiết</th></tr></thead>
        <tbody>{log.data.map((a) => (
          <tr key={a.id}>
            <td class="mono small">{new Date(a.ts).toLocaleString("vi-VN", { hour: "2-digit", minute: "2-digit", day: "2-digit", month: "2-digit" })}</td>
            <td class="small">{a.actor.replace(/ \(.*\)$/, "")}</td>
            <td>{ACTION_VI[a.action] ?? a.action}</td>
            <td class="small muted break">{a.details ?? a.target ?? ""}</td>
          </tr>
        ))}</tbody>
      </table></div>}
    </section>
  );
}
