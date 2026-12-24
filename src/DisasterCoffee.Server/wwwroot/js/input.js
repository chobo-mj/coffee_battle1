// 키 입력: 바뀌면 즉시, 그대로면 0.1초마다 보낸다. active()가 참일 때만 동작한다.
import { play } from "./sound.js";

const MOVE = { KeyW: [0, -1], ArrowUp: [0, -1], KeyS: [0, 1], ArrowDown: [0, 1], KeyA: [-1, 0], ArrowLeft: [-1, 0], KeyD: [1, 0], ArrowRight: [1, 0] };

export function captureKeys(net, active) {
  const keys = new Set();
  const send = (dash = false) => {
    if (!active()) return;
    let x = 0, y = 0;
    for (const k of keys) { x += MOVE[k][0]; y += MOVE[k][1]; }
    net.send({ type: "input", x: Math.sign(x), y: Math.sign(y), dash });
  };
  addEventListener("keydown", e => {
    if (!active() || e.ctrlKey || e.altKey || e.metaKey) return;
    if (e.code === "Space") { e.preventDefault(); if (!e.repeat) { send(true); play("dash"); } }
    else if (MOVE[e.code]) { e.preventDefault(); if (!e.repeat) { keys.add(e.code); send(); } }
  });
  addEventListener("keyup", e => { if (keys.delete(e.code)) send(); });
  const release = () => { keys.clear(); send(); };
  addEventListener("blur", release);
  addEventListener("pagehide", release);
  document.addEventListener("visibilitychange", () => { if (document.hidden) release(); });
  setInterval(send, 100, false);
  return release;
}
