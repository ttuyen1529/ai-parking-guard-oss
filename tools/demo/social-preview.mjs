// Ảnh social preview 1280×640 cho GitHub (Settings → General → Social preview).
//   node tools/demo/social-preview.mjs   → docs/media/social-preview.png
import { chromium } from "playwright";
import { readFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { render } from "./scene.js";

const repo = resolve(dirname(fileURLToPath(import.meta.url)), "../..");
const font = (w, s) => readFileSync(join(repo, `web/public/fonts/bvp-${w}-${s}.woff2`)).toString("base64");
const css = [400, 600, 800].flatMap((w) => ["latin", "vietnamese"].map((s) =>
  `@font-face{font-family:"Be Vietnam Pro";font-weight:${w};src:url(data:font/woff2;base64,${font(w, s)}) format("woff2");}`)).join("");

const html = `<html><head><style>${css}
body{margin:0;width:1280px;height:640px;background:#0f1a22;color:#fff;font-family:"Be Vietnam Pro",sans-serif;display:flex;align-items:center;overflow:hidden}
.l{width:560px;padding:0 0 0 64px;display:flex;flex-direction:column;gap:18px}
.b{width:56px;height:56px;border-radius:14px;background:#f5c400;color:#0f1a22;font-weight:800;font-size:34px;display:flex;align-items:center;justify-content:center}
h1{font-size:60px;line-height:1.05;margin:0;font-weight:800}
p{margin:0;font-size:25px;line-height:1.35;color:#d6dde2;font-weight:600}
.s{font-size:19px;color:#9fb0bb;font-weight:400}
.chips{display:flex;gap:8px;flex-wrap:wrap}.chips span{background:#1f2d37;border-radius:999px;padding:5px 12px;font-size:15px;color:#cfe3ef}
.r{position:absolute;right:36px;top:130px;width:620px;height:349px;border-radius:18px;overflow:hidden;box-shadow:0 20px 60px #0008;transform:rotate(-2deg)}
.r svg{width:100%;height:100%}
</style></head><body>
<div class="l"><div class="b">P</div><h1>AI Parking Guard</h1>
<p>Trông xe cho quán nhỏ bằng camera đã có. Người lạ dắt xe là quầy reo chuông.</p>
<p class="s">Edge AI for small shops: on-site, no cloud, no face recognition.</p>
<div class="chips"><span>.NET 10</span><span>OpenVINO</span><span>YOLOX + ByteTrack</span><span>RTSP / NVR</span><span>Apache-2.0</span></div></div>
<div class="r">${render(88)}</div></body></html>`;

const b = await chromium.launch();
const p = await b.newPage({ viewport: { width: 1280, height: 640 } });
await p.setContent(html);
await p.evaluate(() => document.fonts.ready);
const out = join(repo, "docs/media/social-preview.png");
await p.screenshot({ path: out });
await b.close();
console.log(`Đã ghi ${out}`);
