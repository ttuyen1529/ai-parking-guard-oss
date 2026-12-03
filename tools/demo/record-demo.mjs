// Quay GIF/MP4 demo cho README: cảnh bãi xe mô phỏng (scene.js) + màn quầy thật ở chế độ mock.
//
// Cần: Node 22, Playwright có Chromium, ffmpeg.
//   cd web && npm ci && npm run dev            # cửa sổ 1, http://localhost:5173
//   node tools/demo/record-demo.mjs            # cửa sổ 2, ra docs/media/demo.gif và demo.mp4
//
// Không dùng dữ liệu thật: cảnh là hình vẽ, màn quầy chạy mock API với ảnh SVG không mặt.
import { chromium } from "playwright";
import { execFileSync } from "node:child_process";
import { mkdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { render, FRAMES, W, H } from "./scene.js";

const here = dirname(fileURLToPath(import.meta.url));
const repo = resolve(here, "../..");
const web = process.env.APG_WEB ?? "http://localhost:5173";
const outDir = join(repo, "docs/media");
const tmp = join(repo, "artifacts/demo-frames");
const CAP = 72; // chiều cao thanh chú thích
const FPS = 10;

const lang = process.argv.includes("--en") ? "en" : "vi";
const T = {
  vi: {
    s1: "1. Khách đỗ xe ô A1. Camera có sẵn của quán gắn phiếu 047 cho xe và người gửi.",
    s2: "2. Một người khác dắt xe A1 ra đường, trong khi người gửi vẫn ở trong quán.",
    u0: "3. Cùng lúc đó, màn hình ở quầy đang trông 4 xe…",
    u1: "…reo chuông ngay: so dáng người gửi với người đang dắt, kèm lý do cảnh báo.",
    u2: "4. Nhân viên ra xem rồi bấm kết quả. Phản hồi giúp hệ thống bớt báo nhầm ở quán mình.",
    tagUi: "GIAO DIỆN THẬT · dữ liệu mock",
    end1: "AI Parking Guard",
    end2: "Trông xe bằng camera quán đã có · chạy tại quán, không cloud, không nhận diện khuôn mặt",
    end3: "Mã nguồn mở Apache-2.0 · .NET + OpenVINO",
  },
  en: {
    s1: "1. A customer parks in slot A1. The shop's existing camera tags bike and rider as ticket 047.",
    s2: "2. Someone else walks bike A1 out to the street while its rider is still inside.",
    u0: "3. Meanwhile, the counter screen is watching 4 bikes…",
    u1: "…and rings at once: rider vs. person taking it, side by side, with the reasons.",
    u2: "4. Staff check and tap what happened. The answer tunes alerts for this shop.",
    tagUi: "REAL UI (Vietnamese) · mock data",
    end1: "AI Parking Guard",
    end2: "Bike-watching for small shops on cameras they already have · on-site, no cloud, no face recognition",
    end3: "Open source, Apache-2.0 · .NET + OpenVINO",
  },
}[lang];

const font = (w, sub) => readFileSync(join(repo, `web/public/fonts/bvp-${w}-${sub}.woff2`)).toString("base64");
const fontCss = [400, 600, 800].flatMap((w) => ["latin", "vietnamese"].map((s) =>
  `@font-face{font-family:"Be Vietnam Pro";font-weight:${w};src:url(data:font/woff2;base64,${font(w, s)}) format("woff2");}`)).join("");
const capCss = `#cap{position:fixed;left:0;right:0;bottom:0;height:${CAP}px;background:#0f1a22;color:#fff;
  font:600 22px "Be Vietnam Pro",sans-serif;display:flex;align-items:center;padding:0 28px;z-index:99999;box-sizing:border-box}
  #tag{position:fixed;top:12px;right:16px;background:#000a;color:#fff;font:600 14px "Be Vietnam Pro",sans-serif;
  padding:6px 14px;border-radius:15px;z-index:99999}`;

rmSync(tmp, { recursive: true, force: true });
mkdirSync(tmp, { recursive: true });
mkdirSync(outDir, { recursive: true });
let n = 0;
const shot = async (page, times = 1) => {
  const buf = await page.screenshot({ type: "png" });
  for (let i = 0; i < times; i++) writeFileSync(join(tmp, `f${String(n++).padStart(4, "0")}.png`), buf);
};

const browser = await chromium.launch();
const vp = { width: W, height: H + CAP };

// Phần 1–2: cảnh mô phỏng
const scene = await browser.newPage({ viewport: vp });
await scene.setContent(`<html><head><style>${fontCss}${capCss}body{margin:0;background:#c9cfd2}</style></head>
  <body><div id="s"></div><div id="cap"></div></body></html>`);
await scene.evaluate(() => document.fonts.ready);
for (let f = 0; f < FRAMES; f++) {
  await scene.evaluate(([svg, cap]) => { document.getElementById("s").innerHTML = svg; document.getElementById("cap").textContent = cap; },
    [render(f, lang), f < 38 ? T.s1 : T.s2]);
  await shot(scene, f === FRAMES - 1 ? 8 : 1);
}

// Phần 3–4: màn quầy thật, mock API
const ui = await browser.newPage({ viewport: vp });
await ui.goto(`${web}/counter?mock=1`);
await ui.getByRole("button", { name: /Bắt đầu trông xe/ }).click();
await ui.addStyleTag({ content: `${capCss} .sim{display:none!important}` });
const cap = (text) => ui.evaluate(([t, tag]) => {
  let c = document.getElementById("cap"); if (!c) { c = document.createElement("div"); c.id = "cap"; document.body.append(c); }
  let g = document.getElementById("tag"); if (!g) { g = document.createElement("div"); g.id = "tag"; document.body.append(g); }
  c.textContent = t; g.textContent = tag;
}, [text, T.tagUi]);
const sim = (label) => ui.evaluate((l) => [...document.querySelectorAll(".sim button")].find((b) => b.textContent === l).click(), label);
await cap(T.u0);
await ui.waitForTimeout(400);
await shot(ui, 18);
await sim("Cảnh báo cứng");
await cap(T.u1);
await ui.waitForTimeout(700);
await shot(ui, 38);
await ui.getByRole("button", { name: "Tôi ra xem" }).click();
await cap(T.u2);
await ui.waitForTimeout(500);
await shot(ui, 22);
await ui.getByRole("button", { name: /Mất xe/ }).hover();
await shot(ui, 10);

// Kết
const end = await browser.newPage({ viewport: vp });
await end.setContent(`<html><head><style>${fontCss}body{margin:0;height:100vh;display:flex;flex-direction:column;align-items:center;
  justify-content:center;background:#0f1a22;color:#fff;font-family:"Be Vietnam Pro",sans-serif;text-align:center;gap:18px}
  h1{font-weight:800;font-size:64px;margin:0}p{margin:0;font-size:24px;font-weight:600;max-width:1000px;color:#d6dde2}
  .b{display:inline-block;background:#f5c400;color:#0f1a22;border-radius:12px;padding:6px 16px;font-weight:800}</style></head>
  <body><div class="b">P</div><h1>${T.end1}</h1><p>${T.end2}</p><p style="color:#9fb0bb">${T.end3}</p></body></html>`);
await end.evaluate(() => document.fonts.ready);
await shot(end, 30);
await browser.close();

const suffix = lang === "en" ? "-en" : "";
const gif = join(outDir, `demo${suffix}.gif`);
const mp4 = join(outDir, `demo${suffix}.mp4`);
const input = ["-y", "-loglevel", "error", "-framerate", String(FPS), "-i", join(tmp, "f%04d.png")];
execFileSync("ffmpeg", [...input, "-vf",
  "scale=880:-1:flags=lanczos,split[a][b];[a]palettegen=max_colors=128:stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle",
  "-loop", "0", gif]);
execFileSync("ffmpeg", [...input, "-vf", "scale=1280:-2", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-crf", "24", "-movflags", "+faststart", mp4]);
console.log(`Đã ghi ${gif} và ${mp4} (${n} khung, ${(n / FPS).toFixed(1)} s)`);
