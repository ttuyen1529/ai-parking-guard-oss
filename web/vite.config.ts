import { defineConfig } from "vitest/config";
import preact from "@preact/preset-vite";

// Máy quán phục vụ web app và API cùng cổng 8640 (docs/tech/06 mục 6.1).
// `npm run dev` chạy với mock API trong trình duyệt; `npm run dev:edge` chuyển tiếp /api tới apg-edge thật.
declare const process: { env: Record<string, string | undefined> };
const edge = process.env.APG_EDGE ?? "http://127.0.0.1:8640";

export default defineConfig({
  plugins: [preact()],
  build: {
    // Màn quầy chạy trên tablet/điện thoại Android cũ (docs/tech/07 mục 7.1): Chrome 61+.
    target: "es2017",
    cssTarget: "chrome61",
    sourcemap: true,
  },
  server: {
    host: true,
    proxy: {
      "/api": { target: edge, changeOrigin: false, ws: true },
    },
  },
  test: {
    environment: "node",
    include: ["tests/**/*.test.ts"],
  },
});
