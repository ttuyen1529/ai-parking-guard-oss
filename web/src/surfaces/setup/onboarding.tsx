import { useEffect, useState } from "preact/hooks";
import type { OnboardingStep } from "../../api/types";
import { useApp } from "../../app-context";

/**
 * OB-11: ghi lúc vào và rời một màn cài đặt (POST /setup/events), chỉ trong lần cài đầu (chưa bắt đầu chạy thử).
 * Lỗi mạng thì bỏ qua: số đo không được làm hỏng màn cài.
 */
export function useStepTimer(step: OnboardingStep, enabled = true) {
  const { api } = useApp();
  useEffect(() => {
    if (!enabled) return;
    let live = true;
    let entered = false;
    void api.setupReport().then((r) => {
      if (!live || r.shadow_started_at) return;
      entered = true;
      void api.setupEvent(step, "enter").catch(() => null);
    }, () => null);
    return () => {
      live = false;
      if (entered) void api.setupEvent(step, "leave").catch(() => null);
    };
  }, [step, enabled]);
}

/** OB-11: "Cần giúp?" ghi lại một lần nhờ hỗ trợ (đếm trong báo cáo) và chỉ chỗ tìm người giúp. */
export function HelpButton({ step }: { step: OnboardingStep }) {
  const { api } = useApp();
  const [asked, setAsked] = useState(false);
  if (asked) return <p class="small muted">Đã ghi nhận. Gọi người đã lắp hoặc bán máy cho bạn; họ xem được bước bạn đang làm ở trang Hệ thống.</p>;
  return (
    <button class="link inline" onClick={() => { setAsked(true); void api.setupEvent(step, "help").catch(() => null); }}>Cần giúp?</button>
  );
}
