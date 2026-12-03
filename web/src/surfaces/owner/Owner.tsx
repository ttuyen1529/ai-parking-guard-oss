import { useApp } from "../../app-context";
import { Icon, Logo, type IconName } from "../../components/Icon";
import { t } from "../../i18n";
import { Today } from "./Today";
import { Events } from "./Events";
import { StaffDevices } from "./StaffDevices";
import { AlertsSchedule } from "./AlertsSchedule";
import { Privacy } from "./Privacy";
import { SystemPane } from "./SystemPane";
import { Setup } from "./Setup";
import { Acceptance } from "./Acceptance";

const SECTIONS: readonly (readonly [string, string, string, IconName, string])[] = [
  ["", "Hôm nay", "CQ-01", "home", "Vận hành"],
  ["events", "Sự kiện", "CQ-02", "pulse", "Vận hành"],
  ["staff", "Nhân viên và thiết bị", "CQ-04", "users", "Cài đặt"],
  ["alerts", "Cảnh báo và lịch", "CQ-06", "bell", "Cài đặt"],
  ["privacy", "Dữ liệu và quyền riêng tư", "CQ-07", "shield", "Cài đặt"],
  ["system", "Hệ thống", "CQ-08", "server", "Kỹ thuật"],
  ["setup", "Lắp đặt", "LD", "camera", "Kỹ thuật"],
  ["acceptance", "Nghiệm thu", "LD-08", "check", "Kỹ thuật"],
];

/** Route /owner/*: trang chủ quán (docs/ui-ux mục 4, 5.6). */
export function Owner({ section }: { section: string }) {
  const { navigate } = useApp();
  const cur = SECTIONS.find((s) => s[0] === section) ?? SECTIONS[0];
  const nav = [];
  let group = "";
  for (const [k, label, , icon, g] of SECTIONS) {
    if (g !== group) { group = g; nav.push(<div class="side-h" key={"h" + g}>{g}</div>); }
    nav.push(
      <button key={k} class={k === cur[0] ? "on" : ""} aria-current={k === cur[0] ? "page" : undefined}
        onClick={() => navigate("/owner" + (k ? "/" + k : ""))}><Icon name={icon} />{label}</button>,
    );
  }
  return (
    <div class="owner">
      <header class="o-top">
        <div class="brand"><Logo /> <span>{t("app.name")}<small>Trang chủ quán</small></span></div>
        <button class="link" onClick={() => navigate("/counter")}><Icon name="monitor" size={18} />Mở màn quầy</button>
      </header>
      <div class="o-app">
        <nav class="side" aria-label="Mục chủ quán">{nav}</nav>
        <main class="pane">
          {cur[0] === "" && <Today />}
          {cur[0] === "events" && <Events />}
          {cur[0] === "staff" && <StaffDevices />}
          {cur[0] === "alerts" && <AlertsSchedule />}
          {cur[0] === "privacy" && <Privacy />}
          {cur[0] === "system" && <SystemPane />}
          {cur[0] === "setup" && <Setup />}
          {cur[0] === "acceptance" && <Acceptance />}
        </main>
      </div>
    </div>
  );
}
