import { render } from "preact";
import { App, wantMock } from "./app";
import "./styles.css";

// Mock chỉ được tải khi cần (dev hoặc ?mock=1), để bản build cho máy quán nhẹ.
async function boot() {
  const mock = wantMock() ? new (await import("./mock/edge")).MockEdge() : null;
  render(<App mock={mock} />, document.getElementById("app")!);
}
void boot();
