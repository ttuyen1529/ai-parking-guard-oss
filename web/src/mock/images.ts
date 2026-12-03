// Ảnh giả cho mock: dáng người/xe vẽ bằng SVG, không có khuôn mặt (ảnh chỉ để đối chiếu dáng và áo).
export interface Look { shirt: string; pants: string; helmet: string | null; }

const enc = (svg: string) => "data:image/svg+xml;charset=utf-8," + encodeURIComponent(svg);

export function personImage(l: Look, ir = false): string {
  const bg = ir ? "#2b2f33" : "#9aa6ae";
  const ground = ir ? "#3a3f44" : "#b9bfc2";
  const shirt = ir ? "#cfd3d6" : l.shirt;
  const pants = ir ? "#8a8f93" : l.pants;
  return enc(`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 120 160">
<rect width="120" height="160" fill="${bg}"/><rect y="118" width="120" height="42" fill="${ground}"/>
<rect x="44" y="92" width="13" height="52" rx="4" fill="${pants}"/><rect x="63" y="92" width="13" height="52" rx="4" fill="${pants}"/>
<rect x="36" y="44" width="48" height="56" rx="12" fill="${shirt}"/>
<circle cx="60" cy="30" r="15" fill="${ir ? "#9aa0a4" : "#c8a68a"}"/>
<circle cx="60" cy="30" r="17" fill="#6b7780" opacity=".55"/>
${l.helmet ? `<path d="M42 28a18 18 0 0 1 36 0z" fill="${ir ? "#e6e6e6" : l.helmet}"/>` : ""}
</svg>`);
}

export function vehicleImage(color: string): string {
  return enc(`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 160 120">
<rect width="160" height="120" fill="#b9bfc2"/>
<circle cx="40" cy="88" r="18" fill="#222"/><circle cx="122" cy="88" r="18" fill="#222"/>
<circle cx="40" cy="88" r="7" fill="#888"/><circle cx="122" cy="88" r="7" fill="#888"/>
<path d="M36 84 L62 54 L104 54 L126 84 Z" fill="${color}"/><rect x="66" y="44" width="34" height="12" rx="4" fill="#333"/>
<rect x="112" y="40" width="6" height="22" fill="#444"/>
</svg>`);
}

export function sceneImage(opts: { ir?: boolean; highlight?: boolean; label?: string }): string {
  const ir = !!opts.ir;
  return enc(`<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 320 180">
<rect width="320" height="180" fill="${ir ? "#202427" : "#7d878e"}"/>
<polygon points="0,180 320,180 250,70 70,70" fill="${ir ? "#34393d" : "#b9bfc2"}"/>
${[0, 1, 2, 3, 4, 5].map((i) => `<rect x="${78 + i * 29}" y="96" width="22" height="40" fill="${ir ? "#555" : "#5e666c"}" rx="3"/>`).join("")}
${opts.highlight ? `<rect x="130" y="88" width="34" height="56" fill="none" stroke="#FF5A4F" stroke-width="3"/>` : ""}
<text x="8" y="16" font-family="monospace" font-size="11" fill="#fff">${opts.label ?? ""}</text>
</svg>`);
}
