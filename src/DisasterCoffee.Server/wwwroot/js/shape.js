// 도형 그리기. 10초 안에 한 번에 그려서 낸다. 채점은 서버가 하고 점수는 결과에서 공개한다.
import { face } from "./art.js";
import { play, bgm } from "./sound.js";

const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
export const SHAPE = { Circle: "동그라미", Square: "정사각형", Line: "직선" };
const OBJECT = { Circle: "동그라미를", Square: "정사각형을", Line: "직선을" };
const SIZE = 1000, MAX_POINTS = 200;

/** @param auto 내가 자동 플레이 중인지 알려주는 함수 */
export function showShape(root, m, { myId, auto, net, calm, tools }) {
  const zero = performance.now() + m.startIn, { shape, hideLine, moveCanvas } = m.config;
  const iPlay = m.actors.some(a => a.id === myId);
  let stroke = null, sent = m.actors.some(a => a.id === myId && a.drawn), over = false, beeped = 99;

  const box = el("div", "shapegame" + (calm ? " calm" : "")), side = el("div", "shapeside"), right = el("div", "shapeside");
  const canvas = el("canvas", "paper"), count = el("div", "shapecount"), hint = el("p", "shapehint"), big = el("div", "bigtext"), stage = el("div", "shapestage");
  const list = el("ul", "drawers"), rows = new Map(m.actors.map((a, i) => { const li = el("li", (a.drawn ? "done" : "") + (a.id === myId ? " self" : "")); li.append(face(i), el("span", "", a.name)); return [a.id, li]; }));
  if (iPlay) list.append(rows.get(myId));   // 나는 항상 맨 앞에
  list.append(...rows.values());
  const twist = [hideLine && "선이 안 보여요", moveCanvas && "종이가 움직여요"].filter(Boolean).join(" · ");
  side.append(el("h2", "", `${OBJECT[shape]} 그리세요`), el("p", "", `가장 비뚤어진 ${m.config.penaltyCount}명이 커피 담당!`), count, hint);
  if (twist) side.append(el("p", "twist", twist));
  right.append(el("h4", "", "그리는 중"), list, ...tools);
  stage.append(canvas, big);
  box.append(side, stage, right);
  root.append(box);

  const g = canvas.getContext("2d");
  // 종이의 위치. 시각만으로 정해져 모두에게 똑같이 움직인다.
  const shift = t => moveCanvas && t > 0 ? [75 * (Math.sin(t / 420 + m.phase) - Math.sin(m.phase)), 75 * (Math.cos(t / 530 + m.phase) - Math.cos(m.phase))] : [0, 0];

  // 종이 무늬. 동그라미는 모눈, 따라 그을 수 있는 정사각형과 직선은 구불구불한 선. 모양은 모두에게 똑같다.
  const lines = new Path2D();
  if (shape === "Circle") for (let i = 100; i < SIZE; i += 100) { lines.moveTo(i, 0); lines.lineTo(i, SIZE); lines.moveTo(0, i); lines.lineTo(SIZE, i); }
  else for (let i = 0; i < 12; i++) {
    const a = m.phase + i * 2.4, wave = x => 45 * Math.sin(x / 70 + i * 1.7) + 30 * Math.sin(x / 41 + a);
    for (let x = -750; x <= 750; x += 10) {
      const y = (i - 5.5) * 95 + wave(x), at = [500 + x * Math.cos(a) - y * Math.sin(a), 500 + x * Math.sin(a) + y * Math.cos(a)];
      if (x === -750) lines.moveTo(...at); else lines.lineTo(...at);
    }
  }

  function add(e) {
    for (const p of e.getCoalescedEvents?.().length ? e.getCoalescedEvents() : [e]) {
      const r = canvas.getBoundingClientRect(), [dx, dy] = shift(p.timeStamp - zero);
      const at = [(p.clientX - r.left) / r.width * SIZE - dx, (p.clientY - r.top) / r.height * SIZE - dy].map(v => Math.min(SIZE, Math.max(0, Math.round(v))));
      const last = stroke.at(-1);
      if (!last || Math.hypot(at[0] - last[0], at[1] - last[1]) >= 3) stroke.push(at);
    }
  }
  function submit() {
    if (!stroke || sent) return;
    const length = stroke.slice(1).reduce((sum, p, i) => sum + Math.hypot(p[0] - stroke[i][0], p[1] - stroke[i][1]), 0);
    if (length < m.minLength) { stroke = null; return; }
    const step = Math.max(1, (stroke.length - 1) / (MAX_POINTS - 1)), points = [];
    for (let i = 0; i < stroke.length - .5; i += step) points.push(...stroke[Math.round(i)]);
    sent = true;
    net.send({ type: "draw", points });
    play("smack");
  }
  canvas.addEventListener("pointerdown", e => {
    const t = e.timeStamp - zero;
    if (e.button || !iPlay || auto() || sent || t < 0 || t >= m.drawMs) return;
    e.preventDefault();
    canvas.setPointerCapture(e.pointerId);
    stroke = [];
    add(e);
  });
  canvas.addEventListener("pointermove", e => { if (stroke && !sent) add(e); });
  for (const type of ["pointerup", "pointercancel"]) canvas.addEventListener(type, submit);
  // 내가 아직 화면 앞에 있다고 알린다. 끊기면 AI가 대신 그린다.
  const alive = setInterval(() => iPlay && net.send({ type: "input", x: 0, y: 0, dash: false }), 100);

  function paint(t) {
    const side = Math.round(canvas.clientWidth * devicePixelRatio), k = side / SIZE;
    if (canvas.width !== side) canvas.width = canvas.height = side;
    g.setTransform(1, 0, 0, 1, 0, 0);
    g.fillStyle = "#c9a27e"; g.fillRect(0, 0, side, side);
    const [dx, dy] = shift(Math.min(t, m.drawMs));
    g.setTransform(k, 0, 0, k, dx * k, dy * k);
    g.fillStyle = "#fffdf8"; g.fillRect(0, 0, SIZE, SIZE);
    g.strokeStyle = "#f0e2cf"; g.lineWidth = 3;
    g.save(); g.beginPath(); g.rect(0, 0, SIZE, SIZE); g.clip(); g.stroke(lines); g.restore();
    if (!stroke?.length) return;
    if (!hideLine || sent) {
      g.strokeStyle = "#4a2c20"; g.lineWidth = 12; g.lineCap = g.lineJoin = "round";
      g.beginPath(); stroke.forEach(p => g.lineTo(...p)); g.stroke();
    }
    g.fillStyle = "#f2644b"; g.beginPath(); g.arc(...stroke[0], 13, 0, 7); g.fill();
  }

  (function draw() {
    if (over) return;
    requestAnimationFrame(draw);
    const t = performance.now() - zero, left = Math.max(0, m.drawMs - Math.max(t, 0)), n = Math.ceil(left / 1000);
    if (t >= m.drawMs) submit();
    paint(t);
    const ready = Math.ceil(-t / 1000), shown = t < 0 ? (ready <= 3 ? String(ready) : "") : t < 700 ? "시작!" : n <= 3 && n > 0 && !sent ? String(n) : "";
    if (big.textContent !== shown) {
      big.textContent = shown;
      big.classList.toggle("faint", t >= 0);     // 그리는 손을 가리지 않게 흐리게
      big.classList.remove("pop"); void big.offsetWidth; big.classList.add("pop");
    }
    count.textContent = n;
    count.classList.toggle("hurry", t >= 0 && n <= 5);
    box.classList.toggle("hurry", t >= 0 && n <= 5 && n > 0);
    const tick = t < 0 ? 100 + ready : n;
    if (tick !== beeped) {
      beeped = tick;
      if (t >= 0 && n === m.drawMs / 1000) { play("go"); bgm("final"); }
      else if (t < 0 ? ready <= 3 : n <= 5 && n > 0) play("beep");
    }
    hint.textContent = !iPlay ? "모두 그리고 있어요" : auto() ? "자동 플레이라 AI가 대신 그려요" : sent ? "제출했어요! 다른 사람을 기다리는 중…"
      : t < 0 ? "마우스를 누른 채 한 번에 그려요. 떼면 바로 제출!" : left <= 0 ? "시간 끝!" : stroke ? "떼면 바로 제출!" : "지금 그리세요!";
  })();

  return {
    drawn(id) { rows.get(id)?.classList.add("done"); if (id === myId) sent = true; },
    close() { over = true; clearInterval(alive); box.remove(); bgm(null); },
  };
}

/** 그린 선과, 거기에 가장 잘 맞는 반듯한 도형을 겹쳐 보여준다. */
export function drawing(x) {
  const ns = "http://www.w3.org/2000/svg", svg = document.createElementNS(ns, "svg");
  svg.setAttribute("class", "drawing");
  const all = [...x.stroke ?? [], ...x.ideal ?? []], xs = all.filter((_, i) => i % 2 === 0), ys = all.filter((_, i) => i % 2);
  if (!all.length) { svg.setAttribute("viewBox", "0 0 100 100"); const t = document.createElementNS(ns, "text"); t.setAttribute("x", 50); t.setAttribute("y", 58); t.setAttribute("text-anchor", "middle"); t.setAttribute("font-size", 22); t.textContent = "안 그림"; svg.append(t); return svg; }
  const size = Math.max(Math.max(...xs) - Math.min(...xs), Math.max(...ys) - Math.min(...ys)) * 1.16;
  svg.setAttribute("viewBox", `${(Math.max(...xs) + Math.min(...xs) - size) / 2} ${(Math.max(...ys) + Math.min(...ys) - size) / 2} ${size} ${size}`);
  for (const [points, cls] of [[x.ideal, "ideal"], [x.stroke, "stroke"]]) {
    const line = document.createElementNS(ns, "polyline");
    line.setAttribute("points", points.join(" ")); line.setAttribute("class", cls);
    svg.append(line);
  }
  return svg;
}
export const points = x => `${(x.score / 100).toFixed(2)}점`;
