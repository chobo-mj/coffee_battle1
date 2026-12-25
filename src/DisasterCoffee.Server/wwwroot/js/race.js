// 경마. 서버가 보낸 위치를 부드럽게 이어 그리고, 조작은 누른 사실만 보낸다. 판정은 하지 않는다.
import { art, ready, draw, drawLook } from "./art.js";
import { play, bgm } from "./sound.js";
import { lateNotice } from "./late.js";

const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
const HZ = 30, DELAY = 2, VIEW = 88;   // 2틱 뒤를 그려 네트워크 흔들림을 흡수하고, 화면 너비에 트랙 88칸을 담는다.
const STATS = ["속도", "가속", "안정", "부스터", "아이템", "똘끼"];
const FATE = ["Run", "Antic", "Slip", "Crash", "Meeting", "Backward", "Ufo", "Spin", "Done"];
const ITEMS = [null, ["espresso", "에스프레소", "짧고 강한 가속"], ["coldbrew", "콜드브루", "오래가는 가속"], ["umbrella", "우산", "나쁜 일을 한 번 막아요"], ["teleport", "수상한 커피", "앞으로 순간이동! 가끔 뒤로…"],
  ["ice", "얼음 커피", "뒤에 쏟아요"], ["meeting", "긴급 회의", "나만 빼고 모두 멈춤"], ["fog", "안개", "나만 빼고 모두 앞이 안 보임"], ["swap", "자리 바꾸기", "아무나 한 명과 위치 교환"]];
const ITEM_ID = { Espresso: 1, ColdBrew: 2, Umbrella: 3, Teleport: 4, Ice: 5, Meeting: 6, Fog: 7, Swap: 8 };
// 타는 자리: [가로, 엉덩이 높이] (탈것 그림 크기 기준, 가운데 아래가 0), 앞에 그릴지
const SEAT = {
  chair: [.02, .42], snail: [-.05, .78], robot: [0, .8], duck: [-.12, .62], banana: [0, .5], horse: [-.08, .62], cart: [0, .3, true], toilet: [.05, .48],
  carpet: [0, .5], dog: [-.08, .7], washer: [0, .93], bed: [.05, .5], stroller: [0, .35, true], rocket: [0, .68], fish: [0, .75], ostrich: [-.12, .55],
};

const loaded = async () => {
  const image = src => new Promise((ok, no) => { const i = new Image(); i.onload = () => ok(i); i.onerror = no; i.src = src; });
  const [sheet, bg, map] = await Promise.all([image("/assets/race.webp"), image("/assets/race-bg.webp"), fetch("/assets/race.json").then(r => r.json()), ready]);
  return { sheet, bg, map };
};
let assets, loading;
/** 경마를 처음 할 때만 그림을 받는다. 받다가 끊겼으면 다음에 다시 받는다. */
const load = () => loading ??= loaded().then(a => assets = a, e => { loading = null; throw e; });

/** 높이나 너비 중 큰 쪽이 size가 되게, (x, y)를 가운데 아래로 해서 그린다. */
function stamp(g, name, x, y, size) {
  const [sx, sy, w, h] = assets.map[name], k = size / Math.max(w, h);
  g.drawImage(assets.sheet, sx, sy, w, h, x - w * k / 2, y - h * k, w * k, h * k);
  return [w * k, h * k];
}
export function raceIcon(name, size = 160) {
  const c = el("canvas", "raceicon");
  c.width = c.height = size;
  load().then(() => { const [, , w, h] = assets.map[name]; stamp(c.getContext("2d"), name, size / 2, size / 2 + size * h / Math.max(w, h) / 2, size); });
  return c;
}

/** 능력치 육각형 */
function radar(stats) {
  const ns = "http://www.w3.org/2000/svg", svg = document.createElementNS(ns, "svg");
  const at = (i, r) => [130 + r * Math.sin(i * Math.PI / 3), 112 - r * Math.cos(i * Math.PI / 3)];
  const add = (tag, attrs, text) => { const e = document.createElementNS(ns, tag); for (const k in attrs) e.setAttribute(k, attrs[k]); if (text != null) e.textContent = text; svg.append(e); };
  svg.setAttribute("viewBox", "0 0 260 232"); svg.setAttribute("class", "radar"); svg.setAttribute("role", "img");
  svg.setAttribute("aria-label", STATS.map((s, i) => `${s} ${stats[i]}`).join(", "));
  for (let n = 1; n <= 5; n++) add("polygon", { class: "web", points: STATS.map((_, i) => at(i, n * 15).join()).join(" ") });
  add("polygon", { class: "area", points: stats.map((v, i) => at(i, v * 15).join()).join(" ") });
  STATS.forEach((s, i) => { const [x, y] = at(i, 97); add("text", { x, y: y + 5, "text-anchor": "middle" }, `${s} ${stats[i]}`); });
  return svg;
}

/** @param auto 내가 자동 플레이 중인지 알려주는 함수 */
export function showRace(root, m, { myId, auto, net, calm, tools }) {
  const n = m.actors.length, me = m.actors.findIndex(a => a.id === myId), losers = m.config.penaltyCount;
  const rides = m.actors.map(a => a.ride), box = el("div", "racegame");
  let zero = m.startIn == null ? null : performance.now() + m.startIn, over = false;
  root.append(box);
  load();
  // 내가 아직 화면 앞에 있다고 알린다. 끊기면 AI가 대신 달린다.
  const alive = setInterval(() => me >= 0 && net.send({ type: "input", x: 0, y: 0, dash: false }), 100);

  // ───────── 탈것 고르기 ─────────
  const pickEnd = performance.now() + m.pickIn, garage = el("div", "garage"), left = el("b", "pickleft"), cards = el("div", "rides"), info = el("div", "rideinfo"), who = el("p", "pickwho");
  let shown = -1;
  function inspect(i) {
    if (i === shown) return;
    shown = i;
    const v = m.vehicles[i];
    info.replaceChildren(raceIcon(`v_${v.key}`, 220), el("h3", "", v.name), el("p", "", v.about), radar(v.stats));
  }
  function choose(i) {
    if (me < 0 || auto() || zero != null) return;
    inspect(i);
    net.send({ type: "pick", value: i });
    play("smack");
  }
  function pickState() {
    [...cards.children].forEach((c, i) => { c.ariaPressed = String(rides[me] === i); const k = rides.filter(r => r === i).length; c.querySelector("small").textContent = k ? `${k}명 선택` : ""; });
    who.textContent = me < 0 ? `${rides.filter(r => r >= 0).length}명이 골랐어요` : auto() ? "자동 플레이라 AI가 무작위로 골라요" : rides[me] >= 0 ? `${m.vehicles[rides[me]].name}(으)로 출발! 시작 전까지 바꿀 수 있어요` : "안 고르면 무작위로 정해져요";
  }
  if (zero == null) {
    cards.append(...m.vehicles.map((v, i) => {
      const b = el("button", "ride");
      b.append(raceIcon(`v_${v.key}`, 140), el("span", "", v.name), el("small"));
      b.onclick = () => { choose(i); b.blur(); };
      b.onpointerenter = () => inspect(i);
      return b;
    }));
    const random = el("button", "", "아무거나!");
    random.onclick = () => { choose(Math.floor(Math.random() * m.vehicles.length)); random.blur(); };
    const head = el("div", "pickhead"), foot = el("div", "pickfoot");
    head.append(el("h2", "", "탈것을 고르세요"), left);
    foot.append(random, who, el("span", "", "앞의 다섯 능력치는 합이 모두 15점. 똘끼가 높을수록 황당한 일이 자주 생겨요."));
    const main = el("div", "pickmain");
    main.append(cards, info);
    garage.append(head, main, foot);
    box.append(garage);
    inspect(0);
    pickState();
    bgm("lobby");
  }

  // ───────── 달리기 화면 ─────────
  const canvas = el("canvas", "track"), g = canvas.getContext("2d", { alpha: false }), big = el("div", "bigtext"), alert = el("div", "racealert");
  const placeBox = el("div", "raceplace"), placeText = el("b"), risk = el("span"), hint = el("p", "racehint");
  const itemButton = el("button", "itembox"), itemName = el("span"), cheerButton = el("button", "cheerbox"), bar = el("div", "racebar"), side = el("div", "racetools");
  placeBox.append(placeText, risk);
  itemButton.append(el("i"), itemName, el("kbd", "", "Space"));
  cheerButton.append(raceIcon("i_cheer", 100), el("span", "", "응원 한 방"), el("kbd", "", "Enter"));
  bar.append(itemButton, cheerButton);
  bar.hidden = placeBox.hidden = me < 0;
  side.append(...tools);
  alert.hidden = true;
  if (!calm) canvas.classList.add("lively");
  const late = lateNotice(box);

  const now = m.actors.map(() => ({ x: 0, y: 0, place: 1, fate: "Run", antic: 0, item: 0, count: 0 })), marks = m.actors.map(() => ({ from: 0, fate: "Run", seen: 0, turn: 0 }));
  let snaps = [], head = null, finish = m.finish, line = m.finish, slow = false, decided = false, ices = [...m.ices], bits = [], words = [], camera = 0, zoom = 1, ufo = null, beam = null, boosted = false, lastItem = -1, alertTimer, beeped = 9, last = performance.now(), mood = "";

  function begin() {
    garage.remove();
    box.append(canvas, big, alert, placeBox, hint, bar, side);
    now.forEach((r, i) => { r.y = 2; r.ride = rides[i]; });
  }
  function shout(text, ms = 2200) { alert.textContent = text; alert.hidden = false; alert.classList.remove("pop"); void alert.offsetWidth; alert.classList.add("pop"); clearTimeout(alertTimer); alertTimer = setTimeout(() => { alert.hidden = true; }, ms); }
  const near = i => i === me || me < 0 || n <= 12 || Math.abs(now[i].x - now[me].x) < 30;
  function say(i, text, color = "#fff") { if (near(i)) words.push({ i, text, color, at: performance.now() }); }
  function puff(i, name = "star", count = 8) { if (!calm && near(i)) for (let k = 0; k < count; k++) { const a = Math.random() * 6.3; bits.push({ name, x: now[i].x, y: now[i].y, dx: Math.cos(a) * 160, dy: Math.sin(a) * 120 - 90, at: performance.now(), size: 14 + Math.random() * 14 }); } }

  const act = {
    steer(d) { if (me >= 0 && !auto() && zero != null) net.send({ type: "steer", value: d }); },
    // 출발 신호 앞뒤로는 시작 부스터, 그 뒤로는 아이템
    space(stamp) {
      if (me < 0 || auto() || zero == null) return;
      const ms = Math.round(stamp - zero);
      if (!boosted && ms <= 450) { if (ms > -3000) { boosted = true; net.send({ type: "boost", value: ms }); } return; }
      if (now[me].item) net.send({ type: "use" });
    },
    cheer() { if (me >= 0 && !auto() && zero != null && !now[me].cheered) net.send({ type: "cheer" }); },
  };
  function key(e) {
    if (e.ctrlKey || e.altKey || e.metaKey) return;
    if (zero == null) {
      const step = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: -8, ArrowDown: 8 }[e.code];
      if (step && me >= 0) { e.preventDefault(); const next = (shown + step + 16) % 16; choose(next); }
      return;
    }
    if (!["ArrowUp", "KeyW", "ArrowDown", "KeyS", "Space", "Enter"].includes(e.code)) return;
    e.preventDefault();
    if (e.repeat) return;
    if (e.code === "Space") act.space(e.timeStamp);
    else if (e.code === "Enter") act.cheer();
    else act.steer(e.code === "ArrowUp" || e.code === "KeyW" ? -1 : 1);
  }
  addEventListener("keydown", key);
  itemButton.onpointerdown = e => { e.preventDefault(); act.space(e.timeStamp); };
  cheerButton.onpointerdown = e => { e.preventDefault(); act.cheer(); };
  canvas.onpointerdown = e => { if (me >= 0) act.steer(e.clientY < roadY(now[me].y) ? -1 : 1); };

  let W = 0, H = 0, unit = 1, laneH = 1, top = 0;
  const roadY = y => top + (y + .82) * laneH;   // 길 y에 선 탈것의 바닥
  const screenX = x => (x - camera) * unit;

  function follow() {
    // 관전이거나 이미 들어왔으면 커피 담당이 갈리는 자리를 비춘다.
    const edge = now.reduce((a, r) => Math.abs(r.place - (n - losers + .4)) < Math.abs(a.place - (n - losers + .4)) ? r : a);
    const mine = me >= 0 && now[me].fate !== "Done" && !(slow && Math.abs(now[me].x - edge.x) < 45);
    return mine ? now[me] : edge;
  }

  function racer(i, t) {
    const r = now[i], v = m.vehicles[rides[i]].key, mark = marks[i], size = laneH * (i === me ? 1.75 : 1.5), x = screenX(r.x);
    if (x < -size || x > W + size) return;
    const since = (t - mark.from) / 1000, moving = r.fate === "Done" || r.v > 2 || r.v < -2, bob = calm ? 0 : moving ? Math.sin(t / 70 + i * 2) * size * .025 : 0;
    let y = roadY(r.y), lift = r.fly ? size * (.3 + .06 * Math.sin(t / 200)) : v === "carpet" ? size * .1 : 0, turn = 0, flip = r.fate === "Backward" || r.v < -1 ? -1 : 1, shake = 0, pose = r.boost ? "r1" : "a";
    if (r.fate === "Crash") { turn = -.35 * Math.max(0, 1 - since * 1.2); pose = "h"; }
    if (r.fate === "Slip") { flip = calm ? 1 : Math.cos(since * 11); pose = "h"; }
    if (r.fate === "Spin") { shake = calm ? 0 : Math.sin(t / 18) * 3; pose = "h"; }
    if (r.fate === "Ufo") { lift = size * 1.6 * Math.sin(Math.min(1, since / 1.3) * Math.PI); turn = calm ? 0 : since * 4; pose = "h"; }
    if (r.fate === "Antic") {
      if (v === "chair" && r.v < 14) flip = calm ? 1 : Math.cos(since * 16);
      if (v === "washer") shake = calm ? 0 : Math.sin(t / 15) * 4;
      if (v === "ostrich") turn = Math.min(.7, since * 4);
      if (v === "duck" && !calm) lift = Math.abs(Math.sin(since * 9)) * size * .5;
    }
    g.fillStyle = "rgba(60,30,20,.22)"; g.beginPath(); g.ellipse(x, y, size * .4, size * .08, 0, 0, 7); g.fill();
    if (i === me) { g.strokeStyle = "#ffc83d"; g.lineWidth = 4; g.beginPath(); g.ellipse(x, y, size * .46, size * .12, 0, 0, 7); g.stroke(); }
    if (r.boost) { g.save(); g.translate(x - size * .72, y - size * .4 - lift); g.globalAlpha = .75; draw(g, "wind", calm ? 0 : Math.sin(t / 40) * 5, 0, size * .55); g.restore(); }
    g.save();
    g.translate(x + shake, y - lift + bob - size * .35);
    g.scale(flip || .05, 1); g.rotate(turn); g.translate(0, size * .35);
    const [sx, sy, front] = SEAT[v], [, , w, h] = assets.map[`v_${v}`], k = size / Math.max(w, h), rw = size * .62;
    const rider = () => { drawLook(g, m.actors[i].look, pose, sx * size, -sy * h * k - rw * .38, rw); };
    if (front) rider();
    stamp(g, `v_${v}`, 0, 0, size);
    if (!front) rider();
    g.restore();
    const above = y - lift - size * 1.12;
    if (r.shield) stamp(g, "i_umbrella", x + size * .3, above + size * .3, size * .42);
    if (r.fate === "Meeting") stamp(g, "i_meeting", x, above + size * .22, size * .42);
    if (r.fate === "Crash" && since < .35) draw(g, "pow", x + size * .4, y - size * .4, size * .9);
    if (i === me || n <= 14 || r.place > n - losers) {
      g.font = `${i === me ? 20 : 15}px Jua`; g.textAlign = "center"; g.lineWidth = 5; g.strokeStyle = "#4a2c20"; g.lineJoin = "round";
      const name = (r.place > n - losers && r.x > 40 ? "커피! " : "") + m.actors[i].name;
      g.fillStyle = r.place > n - losers && r.x > 40 ? "#ff9d85" : i === me ? "#ffe08a" : "#fff";
      g.strokeText(name, x, y + 16); g.fillText(name, x, y + 16);
    }
  }

  function paint(t, dt) {
    const dpr = Math.min(devicePixelRatio, 2);
    if (W !== canvas.clientWidth || H !== canvas.clientHeight || canvas.width !== Math.round(W * dpr)) { W = canvas.clientWidth; H = canvas.clientHeight; canvas.width = Math.round(W * dpr); canvas.height = Math.round(H * dpr); }
    const focus = follow(), want = slow && !calm ? 1.35 : 1;
    zoom += (want - zoom) * Math.min(1, dt * 4);
    unit = W / VIEW * zoom; top = H * .335; laneH = H * .096;
    const aim = clamp(focus.x - VIEW / zoom * (focus.fate === "Done" || slow ? .6 : .3), -14, line + 24 - VIEW / zoom);
    camera = Math.abs(aim - camera) > 160 ? aim : camera + (aim - camera) * Math.min(1, dt * 7);
    line += (finish - line) * Math.min(1, dt * 2);
    g.setTransform(dpr, 0, 0, dpr, 0, 0);
    // 배경은 거울처럼 이어 붙여 이음매를 없앤다.
    const { bg } = assets, bw = bg.width * (top + 8) / bg.height, off = camera * unit * .25;
    for (let k = Math.floor(off / bw); k * bw - off < W; k++) { g.save(); g.translate(k * bw - off + (k & 1 ? bw : 0), 0); g.scale(k & 1 ? -1 : 1, 1); g.drawImage(bg, 0, 0, bw + 1, top + 8); g.restore(); }
    for (let l = 0; l < m.lanes; l++) { g.fillStyle = l % 2 ? "#e9c99b" : "#f0d5ab"; g.fillRect(0, top + l * laneH, W, laneH); }
    g.fillStyle = "#8fc47a"; g.fillRect(0, top + m.lanes * laneH, W, H);
    g.fillStyle = "#4a2c20"; g.fillRect(0, top - 4, W, 6); g.fillRect(0, top + m.lanes * laneH - 2, W, 6);
    g.fillStyle = "rgba(255,255,255,.6)";
    for (let x = Math.floor(camera / 8) * 8; screenX(x) < W; x += 8) for (let l = 1; l < m.lanes; l++) g.fillRect(screenX(x), top + l * laneH - 2, 4 * unit, 4);
    g.fillStyle = "#74ad61"; for (let x = Math.floor(camera / 5) * 5; screenX(x) < W; x += 5) g.fillRect(screenX(x), top + m.lanes * laneH + 14 + (x * 37 % 50), 2.4 * unit, 6);
    const flag = (x, a, b) => { const s = laneH / 4; for (let i = 0; i < 3; i++) for (let j = 0; j < m.lanes * 4; j++) { g.fillStyle = (i + j) % 2 ? a : b; g.fillRect(screenX(x) + i * s, top + j * s, s + .5, s + .5); } };
    flag(0, "#fff", "#e3b98a"); flag(line, "#fff", "#4a2c20");
    if (Math.abs(finish - line) > 3) { g.font = "44px Jua"; g.textAlign = "center"; g.fillStyle = "#f2644b"; g.fillText("도망가자!", screenX(line), top - 14); }
    if (ufo) { g.fillStyle = `rgba(150,90,220,${calm ? .35 : .28 + .14 * Math.sin(t / 90)})`; g.fillRect(0, top + ufo.lane * laneH, W, laneH); }

    for (const b of m.boxes) if (Math.abs(b.x - camera - VIEW / 2) < VIEW) for (const l of b.lanes) stamp(g, "i_box", screenX(b.x), roadY(l) - (calm ? 6 : 6 + 4 * Math.sin(t / 250 + l)), laneH * .72);
    for (const c of m.cones) if (Math.abs(c.x - camera - VIEW / 2) < VIEW) stamp(g, "i_cone", screenX(c.x), roadY(c.lane), laneH * .78);
    for (const c of ices) if (Math.abs(c.x - camera - VIEW / 2) < VIEW) stamp(g, "i_ice", screenX(c.x), roadY(c.lane) + 4, laneH * .8);
    const order = now.map((_, i) => i).sort((a, b) => (a === me) - (b === me) || now[a].y - now[b].y);
    for (const i of order) racer(i, t);

    bits = bits.filter(b => t - b.at < 600);
    for (const b of bits) { const s = (t - b.at) / 1000; g.globalAlpha = 1 - s / .6; draw(g, b.name, screenX(b.x) + b.dx * s, roadY(b.y) - laneH * .6 + b.dy * s + 260 * s * s, b.size); g.globalAlpha = 1; }
    if (ufo || beam) {
      const l = (ufo ?? beam).lane, x = W * .55 + (calm ? 0 : Math.sin(t / 300) * W * .12), y = top - laneH * .2;
      if (beam) { g.fillStyle = `rgba(220,190,255,${.5 * (1 - (t - beam.at) / 900)})`; g.beginPath(); g.moveTo(x - 60, y - 30); g.lineTo(x + 60, y - 30); g.lineTo(W, top + (l + 1) * laneH); g.lineTo(0, top + (l + 1) * laneH); g.fill(); if (t - beam.at > 900) beam = null; }
      stamp(g, "i_ufo", x, y, laneH * 2);
    }
    words = words.filter(w => t - w.at < 1300);
    for (const w of words) {
      if (w.i !== me && (screenX(now[w.i].x) < 0 || screenX(now[w.i].x) > W)) continue;
      const s = (t - w.at) / 1300, r = now[w.i], size = w.i === me ? 30 : 19;
      g.font = `${size}px Jua`; g.textAlign = "center"; g.lineWidth = 6; g.lineJoin = "round"; g.strokeStyle = "#4a2c20"; g.fillStyle = w.color; g.globalAlpha = Math.min(1, 3 - 3 * s);
      const y = roadY(r.y) - laneH * 1.55 - s * 30, x = clamp(screenX(r.x), 90, W - 90);
      g.strokeText(w.text, x, y); g.fillText(w.text, x, y); g.globalAlpha = 1;
    }
    if (me >= 0 && now[me].fog) {
      const x = screenX(now[me].x) + laneH, fog = g.createLinearGradient(x - 60, 0, x + 120, 0);
      fog.addColorStop(0, "rgba(236,236,240,0)"); fog.addColorStop(1, "rgba(236,236,240,.97)");
      g.fillStyle = fog; g.fillRect(0, 0, W, H); stamp(g, "i_fog", x + W * .25, top + laneH * 3.6, laneH * 2.4);
    }
    // 맨 위 진행 상황. 얼굴이 결승선까지 간다.
    const a = W * .22, b = W * .74, bar = 34;
    g.fillStyle = "rgba(74,44,32,.75)"; g.beginPath(); g.roundRect(a - 26, bar - 24, b - a + 52, 48, 24); g.fill();
    g.fillStyle = "#ffc83d"; g.fillRect(a, bar + 12, b - a, 4);
    for (const i of order) {
      const r = now[i], x = a + (b - a) * clamp(r.x / line, 0, 1), s = i === me ? 40 : n > 20 ? 22 : 28;
      if (r.place > n - losers) { g.fillStyle = "#f2644b"; g.beginPath(); g.arc(x, bar, s * .58, 0, 7); g.fill(); }
      else if (i === me) { g.fillStyle = "#ffc83d"; g.beginPath(); g.arc(x, bar, s * .58, 0, 7); g.fill(); }
      drawLook(g, m.actors[i].look, "a", x, bar, s);
    }
  }

  /** 서버 틱을 따라 재생 위치를 옮긴다. 느린 화면에서는 재생도 느려진다. */
  function advance(dt) {
    const latest = snaps.at(-1);
    if (!latest) return;
    if (head === null || Math.abs(latest.tick - DELAY - head) > 15) head = latest.tick - DELAY;
    head += dt * HZ * (slow ? .35 : 1);
    head += (latest.tick - DELAY - head) * Math.min(1, dt * 5);
    head = Math.min(head, latest.tick);
    while (snaps.length > 2 && snaps[1].tick <= head) snaps.shift();
    const [a, b = a] = snaps, k = b === a ? 0 : clamp((head - a.tick) / (b.tick - a.tick), 0, 1);
    now.forEach((r, i) => {
      const p = a.racers[i], q = b.racers[i], jump = Math.abs(q.x - p.x) > 6;
      const x = jump ? q.x : p.x + (q.x - p.x) * k;
      r.v = jump || b === a ? r.v ?? 0 : (q.x - p.x) * HZ / (b.tick - a.tick);
      if (jump && !marks[i].jumped) puff(i, "star", 10);
      marks[i].jumped = jump;
      Object.assign(r, q, { x, y: p.y + (q.y - p.y) * k });
      const mark = marks[i];
      if (mark.fate !== r.fate) {
        mark.fate = r.fate; mark.from = performance.now();
        if (r.fate === "Antic") say(i, m.vehicles[rides[i]].antics[r.antic]);
        if (r.fate === "Crash") { say(i, "쾅!", "#ff9d85"); puff(i, "star", i === me ? 12 : 5); if (i === me) play("hit"); }
        if (r.fate === "Slip") { say(i, "미끌!", "#9fd8ff"); if (i === me) play("slip"); }
        if (r.fate === "Meeting" && i === me) { say(i, "네, 회의 중입니다…", "#ffe08a"); }
        if (r.fate === "Ufo") { say(i, "으아아!", "#dcbfff"); if (i === me) play("ko"); }
        if (r.fate === "Done" && !decided) { say(i, `${r.place}등 도착!`, "#ffe08a"); if (i === me) { shout(`${r.place}등으로 도착! 커피는 안 사도 돼요`, 4000); play("win"); } }
      }
      if (mark.item !== r.item && r.item && i === me) { play("getitem"); puff(i, "star", 6); }
      mark.item = r.item;
    });
  }

  function hud(t) {
    const ms = t - zero, count = Math.ceil(-ms / 1000), text = decided ? "" : ms < 0 ? (count <= 3 ? String(count) : "") : ms < 800 ? "출발!" : "";
    if (big.textContent !== text) { big.textContent = text; big.classList.remove("pop"); void big.offsetWidth; big.classList.add("pop"); }
    if (count > 0 && count <= 3 && count < beeped) { beeped = count; play("beep"); }
    if (ms >= 0 && beeped > 0) { beeped = 0; play("go"); play("neigh"); }
    const tune = slow || now.some(r => r.x > line - 220) ? "final" : "race";
    if (ms >= 0 && mood !== tune) { mood = tune; bgm(tune); }
    if (me < 0) { hint.textContent = "커피 담당이 갈리는 자리를 비추고 있어요"; return; }
    const r = now[me], danger = r.place > n - losers, done = r.fate === "Done";
    placeText.textContent = `${r.place}등`;
    risk.textContent = done ? "도착!" : danger ? "커피 위험!" : `${n}명 중`;
    placeBox.classList.toggle("danger", danger);
    hint.textContent = auto() ? "자동 플레이라 AI가 대신 달려요" : ms < 0 ? "출발! 하는 순간 Space (너무 빠르면 헛바퀴)" : ms < 9000 ? "↑↓ 길 바꾸기 · 상자를 먹고 콘은 피하세요" : "";
    const code = r.item * 10 + r.count;
    if (code !== lastItem) {
      lastItem = code;
      const it = ITEMS[r.item];
      itemButton.classList.toggle("full", !!it);
      itemButton.querySelector("i").replaceChildren(...(it ? [raceIcon(`i_${it[0]}`, 120)] : []));
      itemName.replaceChildren(it ? it[1] + (r.count > 1 ? ` x${r.count}` : "") : "아이템 없음", el("small", "", it ? it[2] : "상자를 먹어요"));
    }
    cheerButton.disabled = !!r.cheered || done;
  }

  (function frame() {
    if (over) return;
    requestAnimationFrame(frame);
    const t = performance.now(), dt = Math.min(.1, (t - last) / 1000);
    last = t;
    if (zero == null) { left.textContent = `${Math.max(0, Math.ceil((pickEnd - t) / 1000))}초`; return; }
    if (!assets || !box.contains(canvas)) return;
    advance(dt);
    paint(t, dt);
    hud(t);
    late.update(snaps.length > 0 && !decided);
  })();
  if (zero != null) begin();

  return {
    picked(x) { const i = m.actors.findIndex(a => a.id === x.id); rides[i] = x.ride; if (i === me) inspect(x.ride); pickState(); },
    rides(x) { x.rides.forEach((r, i) => { rides[i] = r; }); zero = performance.now() + x.startIn; begin(); },
    snapshot(v) {
      if (v.getUint8(0) !== 2) return;
      late.arrived();
      const tick = v.getInt16(1, true), racers = [];
      for (let i = 0, o = 7; i < v.getUint8(3); i++, o += 8) {
        const f = v.getUint8(o + 5), it = v.getUint8(o + 6);
        racers.push({ x: v.getUint16(o, true) / 20, y: v.getUint8(o + 2) / 50, fate: FATE[v.getUint8(o + 3)], antic: v.getUint8(o + 4), item: it & 15, count: it >> 4, place: v.getUint8(o + 7),
          boost: !!(f & 1), shield: !!(f & 2), fog: !!(f & 4), fly: !!(f & 8), cheered: !!(f & 16) });
      }
      slow = !!(v.getUint8(4) & 1);
      finish = v.getUint16(5, true) / 10;
      if (snaps.length && tick <= snaps.at(-1).tick) return;
      snaps.push({ tick, racers });
      if (v.getUint8(4) & 2 && !decided) { decided = true; shout("커피 담당 결정!", 4000); play("alarm"); }
    },
    events(list) {
      for (const e of list) {
        const name = i => m.actors[i].name, mine = e.who === me;
        if (e.kind === "ice") ices.push(e);
        else if (e.kind === "melt") ices = ices.filter(x => x.id !== e.id);
        else if (e.kind === "start" || e.kind === "cheer") { if (mine || n <= 14 || e.kind === "cheer") say(e.who, e.text, "#ffe08a"); if (e.kind === "cheer") puff(e.who); if (mine) play(e.text.includes("헛") ? "smack" : "boost"); }
        else if (e.kind === "block") { say(e.who, "우산이 막았다!", "#9fd8ff"); if (e.who === me) play("beep"); }
        else if (e.kind === "ufo") { ufo = e; shout(`UFO가 ${e.lane + 1}번 길로 와요! 피하세요!`); play("ufo"); }
        else if (e.kind === "beam") { ufo = null; beam = { lane: e.lane, at: performance.now() }; play("laser"); }
        else if (e.kind === "backward") { shout("전원 거꾸로!"); play("gust"); }
        else if (e.kind === "runaway") { shout("결승선이 도망갔어요!"); play("alarm"); }
        else if (e.kind === "item") {
          const id = ITEM_ID[e.text], label = ITEMS[id][1];
          say(e.who, label + "!", "#ffe08a");
          if (id === 6) { shout(`${name(e.who)}: 긴급 회의 소집!`); play("bell"); }
          else if (id === 7) shout(`${name(e.who)}: 안개 살포!`);
          else if (id === 8 && e.target != null && (mine || e.target === me || n <= 12)) { shout(`${name(e.who)} ↔ ${name(e.target)} 자리 바꾸기!`); if (mine || e.target === me) play("zap"); }
          else if (mine) play(id <= 2 ? "boost" : "dash");
        }
      }
    },
    close() { over = true; clearInterval(alive); clearTimeout(alertTimer); removeEventListener("keydown", key); box.remove(); bgm(null); },
  };
}
