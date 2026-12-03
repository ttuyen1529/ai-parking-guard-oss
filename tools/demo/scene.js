// Cảnh bãi xe MÔ PHỎNG nhìn từ trên xuống cho GIF demo trong README.
// Toàn bộ là hình vẽ: không có ảnh camera thật, khuôn mặt hay biển số.
// Bố cục khớp màn quầy ở chế độ mock (web/src/mock/edge.ts): hàng trên A4 A5 A6, hàng dưới A1 A2 A3,
// đường và vạch ra ở phía trên, cửa quán ở phía dưới. Xe phiếu 047 đỗ ô A1.

export const W = 1280;
export const H = 720;
export const FRAMES = 96; // 10 khung/giây

const SLOT_W = 220, SLOT_H = 150;
const COLS = [210, 530, 850];
const ROWS = { top: 200, bottom: 385 };
const slots = {
  A4: [COLS[0], ROWS.top], A5: [COLS[1], ROWS.top], A6: [COLS[2], ROWS.top],
  A1: [COLS[0], ROWS.bottom], A2: [COLS[1], ROWS.bottom], A3: [COLS[2], ROWS.bottom],
};
const center = (s) => [slots[s][0] + SLOT_W / 2, slots[s][1] + SLOT_H / 2];

const lerp = (a, b, t) => a + (b - a) * Math.min(1, Math.max(0, t));
const seg = (f, f0, f1) => (f - f0) / (f1 - f0);
const path = (f, f0, f1, p0, p1) => [lerp(p0[0], p1[0], seg(f, f0, f1)), lerp(p0[1], p1[1], seg(f, f0, f1))];
// đi theo nhiều điểm, chia đều số khung theo độ dài từng đoạn
function route(f, f0, f1, pts) {
  const lens = pts.slice(1).map((p, i) => Math.hypot(p[0] - pts[i][0], p[1] - pts[i][1]));
  const total = lens.reduce((a, b) => a + b, 0);
  let d = Math.min(1, Math.max(0, (f - f0) / (f1 - f0))) * total;
  for (let i = 0; i < lens.length; i++) {
    if (d <= lens[i]) return path(d, 0, lens[i], pts[i], pts[i + 1]);
    d -= lens[i];
  }
  return pts[pts.length - 1];
}

function bike(x, y, color) {
  // xe máy nhìn từ trên, đầu xe hướng lên đường
  return `<g transform="translate(${x - 24},${y - 62})">
    <rect x="17" y="0" width="14" height="26" rx="6" fill="#1b1f22"/>
    <rect x="17" y="98" width="14" height="26" rx="6" fill="#1b1f22"/>
    <rect x="0" y="14" width="48" height="6" rx="3" fill="#2a2f33"/>
    <rect x="6" y="20" width="36" height="84" rx="16" fill="${color}"/>
    <rect x="13" y="46" width="22" height="40" rx="9" fill="#2a2f33"/>
  </g>`;
}

function person(x, y, shirt, helmet) {
  // người nhìn từ trên: vai và đỉnh đầu, không có mặt
  return `<g transform="translate(${x},${y})">
    <ellipse cx="0" cy="0" rx="30" ry="17" fill="${shirt}"/>
    <circle cx="0" cy="-2" r="13" fill="${helmet ?? "#2b2b2b"}" stroke="${helmet ? "#9aa3a8" : "none"}" stroke-width="2"/>
  </g>`;
}

function box(x, y, w, h, color, label, thick = 3) {
  const tw = label.length * 9.2 + 18;
  return `<g>
    <rect x="${x}" y="${y}" width="${w}" height="${h}" fill="none" stroke="${color}" stroke-width="${thick}" rx="4"/>
    <rect x="${x}" y="${y - 26}" width="${tw}" height="24" rx="4" fill="${color}"/>
    <text x="${x + 9}" y="${y - 9}" font-size="15" font-weight="600" fill="#fff">${label}</text>
  </g>`;
}

const LABELS = {
  vi: { road: "ĐƯỜNG", exit: "VẠCH RA ↑", door: "CỬA QUÁN", bike: "xe", leaving: "đang rời ô", rider: "người gửi 047",
        inside: "Người gửi 047: vẫn trong quán", person: "người", mismatch: "người dắt ≠ người gửi",
        alert: "⚠ KIỂM TRA XE Ô A1 · báo về quầy", sim: "CẢNH MÔ PHỎNG · không phải camera thật" },
  en: { road: "STREET", exit: "EXIT LINE ↑", door: "SHOP DOOR", bike: "bike", leaving: "leaving slot", rider: "rider 047",
        inside: "Rider 047: still inside the shop", person: "person", mismatch: "taker ≠ rider",
        alert: "⚠ CHECK BIKE A1 · sent to counter", sim: "SIMULATED SCENE · not real camera footage" },
};

export function render(f, lang = "vi") {
  const L = LABELS[lang] ?? LABELS.vi;
  const A1 = center("A1");
  const door = [640, 650];
  const parts = [];

  // nền: đường, vạch ra, vỉa hè, các ô, mặt tiền quán
  parts.push(`<rect width="${W}" height="${H}" fill="#c9cfd2"/>`);
  parts.push(`<rect width="${W}" height="150" fill="#3d4449"/>`);
  for (let x = 20; x < W; x += 120) parts.push(`<rect x="${x}" y="72" width="64" height="6" fill="#e9e3c6" opacity=".7"/>`);
  parts.push(`<text x="24" y="40" font-size="16" font-weight="600" fill="#cfd5d8" letter-spacing="2">${L.road}</text>`);
  parts.push(`<line x1="150" y1="168" x2="1130" y2="168" stroke="#1a8f5a" stroke-width="5" stroke-dasharray="18 10"/>`);
  parts.push(`<text x="1140" y="174" font-size="14" font-weight="600" fill="#1a8f5a">${L.exit}</text>`);
  for (const [name, [x, y]] of Object.entries(slots)) {
    parts.push(`<rect x="${x}" y="${y}" width="${SLOT_W}" height="${SLOT_H}" rx="8" fill="none" stroke="#f4f6f7" stroke-width="3" stroke-dasharray="10 8"/>`);
    parts.push(`<text x="${x + 10}" y="${y + 24}" font-size="16" font-weight="800" fill="#5b656b">${name}</text>`);
  }
  parts.push(`<rect y="575" width="${W}" height="145" fill="#8a6a4f"/>`);
  parts.push(`<rect x="560" y="575" width="160" height="145" fill="#d9c7a8"/>`);
  parts.push(`<text x="640" y="700" font-size="16" font-weight="800" fill="#5a4330" text-anchor="middle">${L.door}</text>`);

  // xe đã đỗ sẵn, khớp mock: A3 phiếu 048, A4 049, A6 050
  const parked = [["A3", "#c0392b", "048"], ["A4", "#7f8c8d", "049"], ["A6", "#16a085", "050"]];
  for (const [s, c, t] of parked) {
    const [x, y] = center(s);
    parts.push(bike(x, y, c));
    parts.push(box(x - 40, y - 72, 80, 144, "#1a8f5a", `${L.bike} · ${t}`, 2));
  }

  // Phần 1 (0–34): khách áo xanh, mũ trắng chạy xe vào A1 rồi đi bộ vào quán
  let bikePos = A1;
  const lane = center("A2")[0]; // cột A5/A2 đang trống, xe đi qua đây
  if (f < 18) bikePos = route(f, 0, 18, [[lane, -70], [lane, A1[1]], A1]);
  let bikeColor = "#2c6fbf";
  const ownerInside = f >= 34;
  let ownerPos = null;
  if (f < 20) ownerPos = [bikePos[0], bikePos[1] + 4];
  else if (f < 34) ownerPos = path(f, 20, 34, [A1[0] + 50, A1[1] + 30], door);

  // Phần 2 (38–92): người lạ áo xám đến, dắt xe A1 ngược lên đường
  let takerPos = null;
  if (f >= 38 && f < 56) takerPos = path(f, 38, 56, [1240, 178], [A1[0] + 48, A1[1] - 10]);
  if (f >= 56) {
    const p = route(f, 58, 92, [A1, [lane, A1[1]], [lane, 110]]);
    bikePos = p;
    takerPos = [p[0] + 48, p[1] + 4];
  }

  parts.push(bike(bikePos[0], bikePos[1], bikeColor));
  if (ownerPos) parts.push(person(ownerPos[0], ownerPos[1], "#2e6fb5", "#f4f4f4"));
  if (takerPos) parts.push(person(takerPos[0], takerPos[1], "#3c3f42", null));

  // khung nhận diện và theo dõi
  if (f >= 18) {
    const taken = f >= 60;
    parts.push(box(bikePos[0] - 40, bikePos[1] - 72, 80, 144, taken ? "#d93025" : "#1a8f5a", taken ? `${L.bike} · 047 · ${L.leaving}` : `${L.bike} · 047`, 3));
  }
  if (ownerPos && f >= 20) parts.push(box(ownerPos[0] - 36, ownerPos[1] - 26, 72, 52, "#2563eb", L.rider, 2));
  if (ownerInside && f >= 38) {
    parts.push(`<g><rect x="760" y="590" width="330" height="34" rx="17" fill="#ffffffd0"/>
      <text x="925" y="613" font-size="15" font-weight="600" fill="#2563eb" text-anchor="middle">${L.inside}</text></g>`);
  }
  if (takerPos) {
    const c = f >= 60 ? "#d93025" : "#6b7780";
    parts.push(box(takerPos[0] - 36, takerPos[1] - 26, 72, 52, c, f >= 60 ? L.mismatch : L.person, 2));
  }

  // cảnh báo
  if (f >= 68) {
    const on = f < 80 ? (f % 4 < 2) : true;
    parts.push(`<g opacity="${on ? 1 : 0.55}">
      <rect x="40" y="86" width="490" height="58" rx="14" fill="#d93025"/>
      <text x="285" y="124" font-size="23" font-weight="800" fill="#fff" text-anchor="middle">${L.alert}</text>
    </g>`);
  }

  // nhãn trung thực: đây là cảnh mô phỏng
  parts.push(`<g><rect x="${W - 372}" y="12" width="356" height="30" rx="15" fill="#000000a0"/>
    <text x="${W - 194}" y="33" font-size="14" font-weight="600" fill="#fff" text-anchor="middle">${L.sim}</text></g>`);

  return `<svg xmlns="http://www.w3.org/2000/svg" width="${W}" height="${H}" viewBox="0 0 ${W} ${H}" font-family="Be Vietnam Pro, sans-serif">${parts.join("")}</svg>`;
}
