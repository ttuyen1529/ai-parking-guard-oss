// Âm thanh theo mức (docs/ui-ux mục 7.5). Trình duyệt chặn âm thanh tới khi người dùng chạm một lần,
// nên màn quầy có nút "Bắt đầu trông xe" gọi unlock(). Trên PC, apg-tray mới là nguồn chuông chính.

type Kind = "notice" | "alert" | "system_error";

let ctx: AudioContext | null = null;
const loops = new Map<string, ReturnType<typeof setInterval>>();
let muted = false;

export function soundUnlocked(): boolean { return !!ctx && ctx.state === "running"; }

export async function unlock(): Promise<boolean> {
  try {
    const AC = (window as unknown as { AudioContext?: typeof AudioContext; webkitAudioContext?: typeof AudioContext }).AudioContext
      ?? (window as unknown as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext;
    if (!AC) return false;
    if (!ctx) ctx = new AC();
    if (ctx.state !== "running") await ctx.resume();
    // một tiếng ngắn xác nhận chuông chạy
    tone(1320, 0, 0.12, 0.15);
    return ctx.state === "running";
  } catch { return false; }
}

export function setMuted(m: boolean) { muted = m; }

function tone(freq: number, at: number, dur: number, gain = 0.3, type: OscillatorType = "sine") {
  if (!ctx || muted) return;
  const t0 = ctx.currentTime + at;
  const o = ctx.createOscillator();
  const g = ctx.createGain();
  o.type = type; o.frequency.value = freq;
  g.gain.setValueAtTime(0.0001, t0);
  g.gain.exponentialRampToValueAtTime(gain, t0 + 0.02);
  g.gain.exponentialRampToValueAtTime(0.0001, t0 + dur);
  o.connect(g).connect(ctx.destination);
  o.start(t0); o.stop(t0 + dur + 0.05);
}

function vibrate(p: number | number[]) {
  try { (navigator as Navigator & { vibrate?: (p: number | number[]) => boolean }).vibrate?.(p); } catch { /* không hỗ trợ */ }
}

function once(kind: Kind) {
  if (kind === "notice") { tone(1320, 0, 0.35); vibrate(120); }
  else if (kind === "alert") { tone(660, 0, 0.22, 0.4, "square"); tone(880, 0.25, 0.22, 0.4, "square"); tone(1100, 0.5, 0.35, 0.4, "square"); vibrate([400, 150, 150, 150, 400]); }
  else { tone(330, 0, 0.3, 0.35, "triangle"); tone(247, 0.38, 0.4, 0.35, "triangle"); vibrate([200, 100, 200]); }
}

/**
 * Phát âm. Mức `alert` lặp mỗi 5 s tới khi stop(alertId), tối đa 45 s.
 * `repeat` lấy từ tin sound.play của edge.
 */
export function play(kind: Kind, alertId: string | null = null, repeat = 1) {
  once(kind);
  if (kind !== "alert" || !alertId || repeat <= 1) return;
  stop(alertId);
  let n = 1;
  const max = Math.min(repeat, 9); // 9 × 5 s = 45 s
  const h = setInterval(() => {
    if (++n > max) { stop(alertId); return; }
    once("alert");
  }, 5000);
  loops.set(alertId, h);
}

export function stop(alertId: string) {
  const h = loops.get(alertId);
  if (h) { clearInterval(h); loops.delete(alertId); }
}

export function stopAll() { for (const k of [...loops.keys()]) stop(k); }
