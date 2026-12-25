// 동점자끼리 하는 7초 맞추기. 화면을 누르거나 Space/Enter로 내 타이머를 멈춘다. 판정은 서버가 한다.
import { face } from "./art.js";
import { play, bgm } from "./sound.js";

const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
const clock = ms => `${String(Math.floor(ms / 1000)).padStart(2, "0")}.${String(Math.floor(ms % 1000)).padStart(3, "0")}`;
export const seconds = ms => (ms / 1000).toFixed(3);

/** @param auto 내가 자동 플레이 중인지 알려주는 함수 */
export function showTiebreak(root, m, { actors, myId, auto, net }) {
  const zero = performance.now() + m.startIn;
  const iPlay = m.players.some(p => p.id === myId);
  let mine = null, over = false, beeped = 4;

  const box = el("div", "result tiebreak"), time = el("div", "clock"), hint = el("p", "tiehint"), list = el("div", "contenders");
  // 글자마다 칸을 고정해 숫자가 바뀌어도 흔들리지 않게 한다.
  time.append(...[...clock(0)].map(c => el("span", c === "." ? "dot" : "", c)));
  const setClock = ms => [...clock(ms)].forEach((c, i) => { time.children[i].textContent = c; });
  const cards = new Map(m.players.map(p => {
    const i = actors.findIndex(a => a.id === p.id), card = el("div", "contender" + (p.id === myId ? " self" : "")), state = el("small", "", "도전 중");
    card.append(face(actors[i].look), el("span", "", actors[i].name), state);
    return [p.id, { card, state }];
  }));
  list.classList.toggle("many", cards.size > 6);
  list.append(...[...cards.values()].map(c => c.card));
  if (iPlay) list.prepend(cards.get(myId).card);   // 사람이 많아도 나는 항상 보이게
  box.append(el("h2", "", `동점! ${cards.size}명이 7초 맞추기`), el("p", "", `7.000초에서 가장 먼 ${m.penalty}명이 커피 담당이에요.`), time, hint, list);
  root.append(box);

  function stopped({ id, ms }) {
    const c = cards.get(id);
    c.card.classList.add("done");
    c.state.textContent = "멈춤!";
    if (id === myId && ms != null) { mine = ms; setClock(ms); }
  }
  for (const p of m.players) if (p.stopped) stopped(p);

  function press(e) {
    if (e.type === "keydown" && (e.repeat || !["Space", "Enter"].includes(e.code))) return;
    e.preventDefault();
    // 화면이 그려진 때가 아니라 실제로 누른 순간을 쓴다.
    const ms = Math.floor(e.timeStamp - zero);
    if (!iPlay || auto() || mine != null || ms < m.ignore || ms >= m.limit) return;
    mine = ms;
    setClock(ms);
    net.send({ type: "stop", ms });
    play("smack");
  }
  addEventListener("keydown", press);
  box.addEventListener("pointerdown", press);
  // 내가 아직 화면 앞에 있다고 알린다. 끊기면 AI가 대신 누른다.
  const alive = setInterval(() => iPlay && net.send({ type: "input", x: 0, y: 0, dash: false }), 100);

  (function draw() {
    if (over) return;
    requestAnimationFrame(draw);
    const t = performance.now() - zero, count = Math.ceil(-t / 1000);
    if (count > 0 && count < beeped) { beeped = count; play("beep"); }
    if (t >= 0 && beeped > 0) { beeped = 0; play("go"); bgm("final"); }
    if (mine == null) setClock(Math.min(Math.max(t, 0), m.limit));
    time.classList.toggle("stopped", mine != null);
    hint.textContent = mine != null ? `7초와 ${seconds(Math.abs(mine - m.target))}초 차이! 다른 사람을 기다리는 중…`
      : t < 0 ? (count <= 3 ? `${count}초 뒤 시작` : iPlay && !auto() ? "타이머가 7초가 되는 순간 멈추세요" : "잠시 후 시작해요")
      : !iPlay ? "동점자들이 타이머를 멈추고 있어요" : auto() ? "자동 플레이라 AI가 대신 눌러요" : "화면을 누르거나 Space!";
  })();

  return {
    stopped,
    close() { over = true; clearInterval(alive); removeEventListener("keydown", press); box.remove(); bgm(null); },
  };
}
