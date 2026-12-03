/**
 * Bộ biểu tượng nét mảnh vẽ tay, nằm luôn trong bundle (không thư viện ngoài, không tải mạng).
 * Mỗi biểu tượng là danh sách path trên lưới 24×24, nét 2 px, đi theo màu chữ (currentColor).
 */
const c = (x: number, y: number, r: number) => `M${x - r} ${y}a${r} ${r} 0 1 0 ${2 * r} 0a${r} ${r} 0 1 0 ${-2 * r} 0`;

const P = {
  home: ["M3 10.5 12 3l9 7.5V20a1 1 0 0 1-1 1h-5v-6H9v6H4a1 1 0 0 1-1-1z"],
  pulse: ["M3 12h4l3-8 4 16 3-8h4"],
  users: [c(9, 8, 3.5), "M2.5 20c.8-3.5 3.4-5.5 6.5-5.5s5.7 2 6.5 5.5", "M16 4.6a3.5 3.5 0 0 1 0 6.8", "M18 14.6c2 .7 3.1 2.6 3.5 5.4"],
  bell: ["M6 16v-5a6 6 0 1 1 12 0v5l1.5 2h-15z", "M10 21h4"],
  shield: ["M12 3 4.5 6v5.5c0 4.6 3.2 8.5 7.5 9.5 4.3-1 7.5-4.9 7.5-9.5V6z"],
  server: ["M5 4h14a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2z", "M5 13h14a2 2 0 0 1 2 2v3a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-3a2 2 0 0 1 2-2z", "M7 7.5h.01M7 16.5h.01"],
  camera: ["M4 8h3l2-3h6l2 3h3a1 1 0 0 1 1 1v10a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V9a1 1 0 0 1 1-1z", c(12, 13.5, 3.5)],
  car: ["M4 17v-4.5l2.3-5.4A1.8 1.8 0 0 1 8 6h8a1.8 1.8 0 0 1 1.7 1.1L20 12.5V17z", "M4 12.5h16", "M6 17v2M18 17v2", "M7.5 15h.01M16.5 15h.01"],
  door: ["M6 21V4a1 1 0 0 1 1-1h10a1 1 0 0 1 1 1v17", "M3 21h18", "M14.5 12h.01"],
  clock: [c(12, 12, 9), "M12 7v5l3 2"],
  check: ["M5 12.5 10 17l9-10"],
  alert: ["M10.3 4 2.6 17.5A2 2 0 0 0 4.3 20.5h15.4a2 2 0 0 0 1.7-3L13.7 4a2 2 0 0 0-3.4 0z", "M12 9.5v4", "M12 17h.01"],
  user: [c(12, 8, 4), "M4 21c1-4 4-6 8-6s7 2 8 6"],
  moon: ["M20 14.5A8 8 0 1 1 9.5 4a6.5 6.5 0 0 0 10.5 10.5z"],
  arrange: ["M7 4v16M4 17l3 3 3-3", "M17 20V4M14 7l3-3 3 3"],
  back: ["M15 5l-7 7 7 7"],
  monitor: ["M4 4h16a1 1 0 0 1 1 1v10a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1z", "M8 20h8M12 16v4"],
  link: ["M10 14a4 4 0 0 0 5.7 0l3-3a4 4 0 0 0-5.7-5.7l-1 1", "M14 10a4 4 0 0 0-5.7 0l-3 3a4 4 0 0 0 5.7 5.7l1-1"],
  wifi: ["M5 12.5a10 10 0 0 1 14 0", "M8.5 16a5 5 0 0 1 7 0", "M12 19.5h.01", "M1.5 9a15 15 0 0 1 21 0"],
} as const;

export type IconName = keyof typeof P;

export function Icon({ name, size = 20, class: cls }: { name: IconName; size?: number; class?: string }) {
  return (
    <svg class={`ico${cls ? " " + cls : ""}`} width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor"
      stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false">
      {P[name].map((d) => <path key={d} d={d} />)}
    </svg>
  );
}

/** Logo: tấm khiên có vé giữ xe màu vàng bên trong. */
export function Logo({ size = 32 }: { size?: number }) {
  return (
    <svg class="logo" width={size} height={size} viewBox="0 0 32 32" aria-hidden="true" focusable="false">
      <path d="M16 2.5 5 6.6v7.6c0 7 4.7 12.7 11 14.8 6.3-2.1 11-7.8 11-14.8V6.6z" fill="var(--logo-bg)" />
      <rect x="10" y="10" width="12" height="11" rx="2" fill="var(--ticket)" />
      <path d="M13.5 18.5v-6h2.6a2 2 0 0 1 0 4h-2.6" fill="none" stroke="var(--ticket-ink)" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" />
    </svg>
  );
}
