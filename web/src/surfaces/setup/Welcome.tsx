import { useEffect, useState } from "preact/hooks";
import { saveToken } from "../../api/client";
import type { SetupStatus } from "../../api/types";
import { useApp } from "../../app-context";
import { Btn, ErrorLine } from "../../components/common";
import { Logo } from "../../components/Icon";
import { useStepTimer } from "./onboarding";

type Phase = { k: "checking" } | { k: "ready"; status?: SetupStatus } | { k: "owned" } | { k: "remote" } | { k: "error"; msg: string };

/**
 * OB-4 (docs/tech/10 mục 10.3, màn 0): trang chào lần đầu ở /setup. Mở từ chính máy quầy (127.0.0.1) và máy chưa có chủ quán
 * thì tự tạo tài khoản chủ quán (POST /auth/bootstrap), không hỏi gì; tên quán hỏi ở bước sau. Đã có token thì đi thẳng tới
 * trang cài đặt. Khay tự mở trang này sau khi cài MSI; shortcut "Cài đặt AI Parking Guard" trên Desktop cũng mở trang này.
 */
export function Welcome({ authed, onAuthed }: { authed: boolean; onAuthed: () => void }) {
  const { api, navigate } = useApp();
  const [phase, setPhase] = useState<Phase>({ k: "checking" });
  useStepTimer("welcome", phase.k === "ready");

  const run = async () => {
    setPhase({ k: "checking" });
    try {
      const s: SetupStatus = await api.setupStatus();
      if (authed) { setPhase({ k: "ready", status: s }); return; }
      if (s.has_owner) { setPhase({ k: "owned" }); return; }
      if (!s.local) { setPhase({ k: "remote" }); return; }
      const r = await api.bootstrap();
      api.token = r.token;
      saveToken(r.token);
      onAuthed();
      setPhase({ k: "ready", status: s });
    } catch (e) {
      setPhase({ k: "error", msg: (e as Error).message || "Máy trông xe chưa chạy" });
    }
  };
  useEffect(() => { void run(); }, []);

  return (
    <div class="center-page">
      <div class="card form narrow pair-card">
        <span class="gate-logo"><Logo size={56} /></span>
        {phase.k === "checking" && <><h1>Đang chuẩn bị…</h1><p class="muted">Đang kiểm tra máy trông xe trên máy tính này.</p></>}
        {phase.k === "ready" && (
          <>
            <h1>Xin chào! Bắt đầu cài đặt nhé</h1>
            <p class="muted">Máy tính quầy này đã sẵn sàng. Bước tiếp theo: tìm đầu ghi camera của quán. Chỉ mất khoảng 15 phút.</p>
            {phase.status?.phones_blocked && <NetworkWarning status={phase.status} onFixed={(st) => setPhase({ k: "ready", status: st })} />}
            <Btn tone="ink" big onClick={() => navigate("/owner/setup")}>Tìm đầu ghi</Btn>
          </>
        )}
        {phase.k === "owned" && (
          <>
            <h1>Máy này đã được cài</h1>
            <p class="muted">Quán đã có tài khoản chủ quán. Mở trang chủ quán trên điện thoại đã ghép, hoặc tạo mã ghép từ điện thoại đó để thêm máy này.</p>
            <Btn tone="ghost" onClick={() => navigate("/pair")}>Nhập mã ghép</Btn>
          </>
        )}
        {phase.k === "remote" && (
          <>
            <h1>Mở trang này trên máy tính quầy</h1>
            <p class="muted">Lần cài đầu tiên phải làm trên chính máy tính đã cài AI Parking Guard (bấm biểu tượng "Cài đặt AI Parking Guard" trên màn hình của máy đó).</p>
          </>
        )}
        {phase.k === "error" && (
          <>
            <h1>Chưa kết nối được máy trông xe</h1>
            <ErrorLine error={phase.msg} />
            <p class="muted">Dịch vụ có thể đang khởi động. Đợi khoảng 30 giây rồi thử lại.</p>
            <Btn tone="ink" onClick={() => void run()}>Thử lại</Btn>
          </>
        )}
      </div>
    </div>
  );
}

/**
 * OB-5: Windows đặt mạng ở "Công cộng" thì tường lửa chặn điện thoại trong quán (cổng 8640 chỉ mở cho mạng Riêng tư).
 * Hỏi chủ quán một lần rồi đổi sang "Riêng tư"; gỡ cài đặt sẽ trả lại như cũ.
 */
function NetworkWarning({ status, onFixed }: { status: SetupStatus; onFixed: (s: SetupStatus) => void }) {
  const { api } = useApp();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const names = (status.network ?? []).filter((n) => n.blocks_phones).map((n) => n.interface_alias).join(", ");
  const fix = async () => {
    setBusy(true);
    setError(null);
    try { onFixed(await api.makeNetworkPrivate()); } catch (e) { setError((e as Error).message); } finally { setBusy(false); }
  };
  return (
    <div class="band amb network-warn" role="alert">
      <strong>Điện thoại trong quán chưa vào được máy này</strong>
      <p class="muted">Mạng "{names}" đang ở chế độ Công cộng nên Windows chặn kết nối từ điện thoại. Đổi sang Riêng tư (chỉ dùng cho mạng của quán; gỡ phần mềm sẽ trả lại như cũ).</p>
      {error && <ErrorLine error={error} />}
      <Btn tone="amb" pending={busy} onClick={() => void fix()}>Cho phép điện thoại kết nối</Btn>
    </div>
  );
}
