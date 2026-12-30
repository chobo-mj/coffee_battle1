// 도형 그리기. 10초 안에 한 번에 그려서 낸다. 채점은 서버가 하고 점수는 결과에서 공개한다.
import { paintScale, paintSegment, distanceLabel } from "./vsem.js";
import { face } from "./art.js";
import { play, bgm } from "./sound.js";

const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
export const SHAPE = { Circle: "원", Square: "네모", Line: "직선", Angle: "각도기", Vsem: "VSEM" };
const OBJECT = { Circle: "원을", Square: "네모를", Line: "직선을" };
const SIZE = 1000, MAX_POINTS = 200, ARM = 400;
const around = (a, r) => [500 + r * Math.cos(a), 500 + r * Math.sin(a)];

/** @param auto 내가 자동 플레이 중인지 알려주는 함수 */
export function showShape(root, m, { myId, auto, net, calm, tools }) {
  const zero = performance.now() + m.startIn, { shape, hideLine, moveCanvas } = m.config, dial = shape === "Angle";
  const q = m.vsem;
  const iPlay = m.actors.some(a => a.id === myId);
  let turned = 0, grab = 0;   // 각도기: 지금까지 돌린 각도, 잡은 곳의 각도
  let stroke = null, wentOut = false, sent = m.actors.some(a => a.id === myId && a.drawn), over = false, beeped = 99;

  const box = el("div", "shapegame" + (calm ? " calm" : "")), side = el("div", "shapeside"), right = el("div", "shapeside");
  const canvas = el("canvas", "paper"), count = el("div", "shapecount"), hint = el("p", "shapehint"), big = el("div", "bigtext"), stage = el("div", "shapestage"), mine = el("div", "mypoints");
  const list = el("ul", "drawers"), rows = new Map(m.actors.map((a, i) => { const li = el("li", (a.drawn ? "done" : "") + (a.id === myId ? " self" : "")); li.append(face(a.look), el("span", "", a.name)); return [a.id, li]; }));
  list.append(...rows.values());
  if (iPlay) list.prepend(rows.get(myId));   // 사람이 많아도 나는 항상 보이게
  const twist = [hideLine && "선이 안 보여요", moveCanvas && "종이가 움직여요"].filter(Boolean).join(" · ");
  side.append(el("h2", "", dial ? "각도를 맞추세요" : `${OBJECT[shape]} 그리세요`), ...(dial ? [el("div", "target", `${m.target}°`)] : []), el("p", "", m.config.rounds === 3 ? `세 판 합계 하위 ${m.config.penaltyCount}명이 커피 담당!` : `가장 ${dial ? "많이 어긋난" : "비뚤어진"} ${m.config.penaltyCount}명이 커피 담당!`), count, hint);
  if (q) {
    box.classList.add("vsem");
    side.replaceChildren(el("span", "measure-label", "VSEM  ·  목표 길이"), el("h2", "measure-target", distanceLabel(q.targetNm)),
      el("p", "measure-rule", "기준 막대를 보고 위쪽에 선을 그리세요."),
      el("p", "measure-limit", "오차 " + q.zeroErrorNm + " nm 이상은 0점"), count, hint);
    canvas.ariaLabel = "VSEM 그리기 · 목표 " + distanceLabel(q.targetNm) + " · 기준 " + distanceLabel(q.scaleNm);
  }
  if (twist) side.append(el("p", "twist", twist));
  right.append(el("h4", "", "그리는 중"), list, ...tools);
  mine.hidden = true;
  stage.append(canvas, big, mine);
  box.append(side, stage, right);
  root.append(box);

  const g = canvas.getContext("2d");
  // 종이의 위치. 시각만으로 정해져 모두에게 똑같이 움직인다.
  const shift = t => moveCanvas && t > 0 ? [75 * (Math.sin(t / 420 + m.phase) - Math.sin(m.phase)), 75 * (Math.cos(t / 530 + m.phase) - Math.cos(m.phase))] : [0, 0];

  // 종이 무늬. 원은 모눈, 따라 그을 수 있는 네모와 직선은 구불구불한 선. 모양은 모두에게 똑같다.
  const lines = new Path2D();
  if (shape === "Circle") for (let i = 100; i < SIZE; i += 100) { lines.moveTo(i, 0); lines.lineTo(i, SIZE); lines.moveTo(0, i); lines.lineTo(SIZE, i); }
  else if (!q) for (let i = 0; i < 12; i++) {
    const a = m.phase + i * 2.4, wave = x => 45 * Math.sin(x / 70 + i * 1.7) + 30 * Math.sin(x / 41 + a);
    for (let x = -750; x <= 750; x += 10) {
      const y = (i - 5.5) * 95 + wave(x), at = [500 + x * Math.cos(a) - y * Math.sin(a), 500 + x * Math.sin(a) + y * Math.cos(a)];
      if (x === -750) lines.moveTo(...at); else lines.lineTo(...at);
    }
  }

  function add(e) {
    for (const p of e.getCoalescedEvents?.().length ? e.getCoalescedEvents() : [e]) {
      const r = canvas.getBoundingClientRect(), [dx, dy] = shift(p.timeStamp - zero);
      if (q) {
        // 테두리 두께를 제외한 실제 캔버스 폭으로 환산해야 막대와 선의 배율이 같다.
        const x = Math.round((p.clientX - r.left - canvas.clientLeft) * SIZE / canvas.clientWidth);
        const y = Math.round((p.clientY - r.top - canvas.clientTop) * SIZE / canvas.clientHeight);
        if (x < 0 || x > SIZE || y < 0 || y >= q.drawHeight) {
          if (!stroke.length) stroke = null;
          else { wentOut = true; submit(); }
          return;
        }
        stroke[stroke.length ? 1 : 0] = [x, y];
        continue;
      }
      const at = [(p.clientX - r.left) / r.width * SIZE - dx, (p.clientY - r.top) / r.height * SIZE - dy].map(Math.round);
      // 종이 끝을 자처럼 쓰지 못하게, 나가는 순간까지 그린 것을 낸다.
      if (!dial && at.some(v => v < 0 || v > SIZE)) { wentOut = true; submit(); return; }
      if (dial) {
        if (Math.hypot(at[0] - 500, at[1] - 500) < 50) continue;   // 가운데에서는 각도가 마구 바뀐다
        const a = Math.atan2(at[1] - 500, at[0] - 500);
        if (!stroke.length) { grab = a; turned = 0; }
        const d = a - grab - turned;
        turned += d - Math.round(d / (2 * Math.PI)) * 2 * Math.PI;
        at.splice(0, 2, ...around(turned, ARM).map(Math.round));
      }
      const last = stroke.at(-1);
      if (!last || Math.hypot(at[0] - last[0], at[1] - last[1]) >= 3) stroke.push(at);
    }
  }
  function submit() {
    if (!stroke || sent) return;
    const length = stroke.slice(1).reduce((sum, p, i) => sum + Math.hypot(p[0] - stroke[i][0], p[1] - stroke[i][1]), 0);
    if (length < m.minLength || stroke.length < (q ? 2 : 3)) { stroke = null; return; }
    const step = Math.max(1, (stroke.length - 1) / (MAX_POINTS - 1)), points = [];
    for (let i = 0; i < stroke.length - .5; i += step) points.push(...stroke[Math.round(i)]);
    sent = true;
    net.send({ type: "draw", points });
    play("smack");
  }
  canvas.addEventListener("pointerdown", e => {
    const t = e.timeStamp - zero;
    if (e.button || !e.isPrimary || !iPlay || auto() || sent || t < 0 || t >= m.drawMs) return;
    if (dial) {
      const r = canvas.getBoundingClientRect(), [x, y] = around(0, ARM);
      if (Math.hypot((e.clientX - r.left) / r.width * SIZE - x, (e.clientY - r.top) / r.height * SIZE - y) > 90) return;
    }
    e.preventDefault();
    canvas.setPointerCapture(e.pointerId);
    stroke = [];
    wentOut = false;
    add(e);
  });
  canvas.addEventListener("pointermove", e => { if (e.isPrimary && stroke && !sent) add(e); });
  canvas.addEventListener("pointerup", e => {
    if (!e.isPrimary) return;
    if (q && stroke && !sent) add(e);
    submit();
  });
  canvas.addEventListener("pointercancel", e => { if (e.isPrimary) submit(); });
  // 내가 아직 화면 앞에 있다고 알린다. 끊기면 AI가 대신 그린다.
  const alive = setInterval(() => iPlay && net.send({ type: "input", x: 0, y: 0, dash: false }), 100);

  // 각도기: 처음 선은 가늘게, 돌린 선은 굵게, 돌린 만큼은 감기는 호로 보여준다.
  function paintDial() {
    const a = stroke ? turned : 0, end = around(a, ARM);
    g.lineCap = g.lineJoin = "round";
    g.strokeStyle = "#c9a27e"; g.lineWidth = 5; g.beginPath(); g.moveTo(500, 500); g.lineTo(...around(0, ARM)); g.stroke();
    if (!hideLine || sent || !stroke) {
      g.strokeStyle = "#3f9c78"; g.lineWidth = 7; g.beginPath();
      for (let i = 0; i <= 90; i++) g.lineTo(...around(a * i / 90, 100 + 12 * Math.abs(a * i / 90)));
      g.stroke();
      g.strokeStyle = "#4a2c20"; g.lineWidth = 12; g.beginPath(); g.moveTo(500, 500); g.lineTo(...end); g.stroke();
      g.fillStyle = "#f2644b"; g.beginPath(); g.arc(...end, 26, 0, 7); g.fill(); g.lineWidth = 5; g.stroke();
    }
    g.fillStyle = "#4a2c20"; g.beginPath(); g.arc(500, 500, 13, 0, 7); g.fill();
  }

  function paint(t) {
    const side = Math.round(canvas.clientWidth * devicePixelRatio), k = side / SIZE;
    if (canvas.width !== side) canvas.width = canvas.height = side;
    g.setTransform(1, 0, 0, 1, 0, 0);
    g.fillStyle = "#c9a27e"; g.fillRect(0, 0, side, side);
    const [dx, dy] = shift(Math.min(t, m.drawMs));
    g.setTransform(k, 0, 0, k, dx * k, dy * k);
    g.fillStyle = "#fffdf8"; g.fillRect(0, 0, SIZE, SIZE);
    if (q) {
      g.save();
      g.beginPath(); g.rect(0, 0, SIZE, q.drawHeight); g.clip();
      paintSegment(g, stroke, hideLine && !sent);
      g.restore();
      paintScale(g, q, m.config.hideTicks);
      return;
    }
    g.strokeStyle = "#f0e2cf"; g.lineWidth = 3;
    g.save(); g.beginPath(); g.rect(0, 0, SIZE, SIZE); g.clip(); g.stroke(lines); g.restore();
    if (dial) return paintDial();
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
    hint.textContent = !iPlay ? "모두 그리고 있어요" : auto() ? "자동 플레이라 AI가 대신 그려요" : sent ? wentOut ? "종이 밖으로 나가서 제출!" : "제출했어요! 다른 사람을 기다리는 중…"
      : t < 0 ? dial ? "빨간 끝을 끌어서 돌려요. 떼면 바로 제출!" : "마우스를 누른 채 한 번에 그려요. 떼거나 종이 밖으로 나가면 바로 제출!" : left <= 0 ? "시간 끝!" : stroke ? "떼면 바로 제출!" : dial ? "빨간 끝을 잡고 돌리세요!" : "지금 그리세요!";
    if (q && iPlay && !auto() && !sent)
      hint.textContent = t < 0 ? "시작 후 드래그하세요." : stroke ? "떼면 바로 제출!" : "시작점에서 끝점까지 한 번에!";
  })();

  return {
    drawn(x) {
      rows.get(x.id)?.classList.add("done");
      if (x.id !== myId) return;
      sent = true;
      if (dial && !stroke) { stroke = []; turned = -x.angle * Math.PI / 180; }   // AI가 대신 돌렸거나 새로고침했을 때
      if (q) {
        stroke = [x.stroke.slice(0, 2), x.stroke.slice(2)];
        mine.replaceChildren(el("b", "", points(x)), el("span", "", "그린 길이 " + distanceLabel(x.lengthNm)));
        mine.hidden = false;
        return;
      }
      const off = Math.round((x.angle - m.target) * 10) / 10;
      mine.replaceChildren(...(dial ? [el("b", "", `${x.angle}°`), el("span", "", `제시한 ${m.target}°${off ? `보다 ${Math.abs(off)}° ${off > 0 ? "더" : "덜"} 돌렸어요` : "에 딱 맞아요!"} · ${points(x)}`)] : [el("b", "", points(x))]));
      mine.classList.toggle("top", dial && Math.sin(turned) > 0);   // 아래를 향한 선 끝을 가리지 않게
      mine.hidden = false;
    },
    close() { over = true; clearInterval(alive); box.remove(); bgm(null); },
  };
}

/** 그린 선과, 거기에 가장 잘 맞는 반듯한 도형을 겹쳐 보여준다. */
export function drawing(x) {
  const ns = "http://www.w3.org/2000/svg", svg = document.createElementNS(ns, "svg");
  svg.setAttribute("class", "drawing");
  // 길이 비교에서는 두 선을 나란히 놓아 목표 점선이 그린 선에 가리지 않게 한다.
  let ideal = x.ideal;
  if (x.lengthNm != null && ideal?.length === 4) {
    const [x0, y0, x1, y1] = ideal;
    const [a, b, c, d] = x.stroke;
    const gap = .09 * Math.max(1, Math.hypot(c - a, d - b) / Math.hypot(x1 - x0, y1 - y0));
    ideal = ideal.map((v, i) => v + gap * (i % 2 ? x0 - x1 : y1 - y0));
  }
  const all = [...x.stroke ?? [], ...ideal ?? []], xs = all.filter((_, i) => i % 2 === 0), ys = all.filter((_, i) => i % 2);
  if (!all.length) { svg.setAttribute("viewBox", "0 0 100 100"); const t = document.createElementNS(ns, "text"); t.setAttribute("x", 50); t.setAttribute("y", 58); t.setAttribute("text-anchor", "middle"); t.setAttribute("font-size", 22); t.textContent = "안 그림"; svg.append(t); return svg; }
  const size = Math.max(Math.max(...xs) - Math.min(...xs), Math.max(...ys) - Math.min(...ys)) * 1.16;
  svg.setAttribute("viewBox", `${(Math.max(...xs) + Math.min(...xs) - size) / 2} ${(Math.max(...ys) + Math.min(...ys) - size) / 2} ${size} ${size}`);
  for (const [points, cls] of [[ideal, "ideal"], [x.stroke, "stroke"]]) {
    const line = document.createElementNS(ns, "polyline");
    line.setAttribute("points", points.join(" ")); line.setAttribute("class", cls);
    svg.append(line);
  }
  return svg;
}
export const points = x => `${(x.score / 100).toFixed(2)}점`;
