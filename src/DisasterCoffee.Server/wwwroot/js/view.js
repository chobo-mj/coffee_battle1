// 경기 화면: 서버 스냅샷을 부드럽게 이어 그리고 HUD를 갱신한다. 판정은 하지 않는다.
import { art, ready, draw, drawLook, icon, COLORS } from "./art.js";
import { play, bgm, duck, toggleSound, soundLabel } from "./sound.js";
import { lateNotice } from "./late.js";

const HZ = 30, STEP = 1000 / HZ, DELAY = 1.6;   // 약 53ms 뒤를 그려 네트워크 흔들림을 흡수한다.
const KIND = { Meteor: "원두 운석", Laser: "에스프레소 광선", Lightning: "번개", Floor: "바닥 붕괴", Gust: "돌풍", Flood: "커피 범람" };
const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));

/** 값이 바뀔 때만 DOM을 건드린다. */
function setText(node, text) { if (node.last !== text) { node.last = text; node.textContent = text; } }

export class GameView {
  constructor(root, { onAuto, extraTools = [] }) {
    this.root = root;
    this.canvas = el("canvas", "stage");
    this.g = this.canvas.getContext("2d", { alpha: false });
    this.edge = el("div", "edge");
    this.hurt = el("div", "hurt");
    this.top = el("div", "hud top");
    this.time = el("div", "time");
    this.stageName = el("div", "stageName");
    this.top.append(this.time, this.stageName);
    this.mine = el("div", "hud mine-box");
    this.myName = el("div", "name");
    this.hearts = el("div", "hearts");
    for (let i = 0; i < 3; i++) this.hearts.append(icon("heart", 56));
    this.score = el("div", "score", "점수 ");
    this.scoreValue = el("b", "", "100");
    this.score.append(this.scoreValue);
    this.meter = el("div", "meter");
    this.meterFill = el("i");
    this.meter.append(this.meterFill);
    this.state = el("div", "state");
    this.riskText = el("div", "stageName");
    const risk = el("div", "meter risk");
    this.riskFill = el("i");
    risk.append(this.riskFill);
    this.mine.append(this.myName, this.hearts, this.score, this.riskText, risk, el("div", "stageName", "대시 (Space)"), this.meter, this.state);
    this.board = el("div", "hud board");
    this.boardList = el("ol");
    this.board.append(el("h4", "", "이번 판 위험 순위"), this.boardList);
    this.alert = el("div", "hud alert");
    this.big = el("div", "bigtext");
    this.tools = el("div", "hud tools");
    this.soundButton = el("button", "", "");
    this.soundButton.onclick = () => { toggleSound(); this.labels(); this.soundButton.blur(); };
    this.calmButton = el("button", "", "");
    this.calmButton.onclick = () => { this.calm = !this.calm; localStorage.setItem("calm", this.calm ? "on" : "off"); this.labels(); this.calmButton.blur(); };
    this.tools.append(this.soundButton, this.calmButton);
    if (onAuto) {
      this.autoButton = el("button", "", "");
      this.autoButton.onclick = () => { this.auto = !this.auto; onAuto(this.auto); this.labels(); this.autoButton.blur(); };
      this.tools.append(this.autoButton);
    }
    this.tools.append(...extraTools);
    root.append(this.canvas, this.edge, this.hurt, this.top, this.mine, this.board, this.alert, this.big, this.tools);
    this.late = lateNotice(root);
    this.calm = (localStorage.getItem("calm") ?? (matchMedia("(prefers-reduced-motion: reduce)").matches ? "on" : "off")) === "on";
    this.labels();
    addEventListener("resize", () => this.resize());
    this.frame = this.frame.bind(this);
  }

  labels() {
    this.soundButton.textContent = soundLabel();
    this.calmButton.textContent = this.calm ? "흔들림 켜기" : "흔들림 줄이기";
    this.root.classList.toggle("calm", this.calm);
    if (this.autoButton) this.autoButton.textContent = this.auto ? "직접 플레이" : "자동 플레이";
  }

  setMe(id) {
    this.me = this.info.actors.findIndex(a => a.id === id);
    this.mine.hidden = this.me < 0;
    if (this.autoButton) this.autoButton.hidden = this.me < 0;
    if (this.me >= 0) setText(this.myName, this.info.actors[this.me].name);
  }

  start(info, myId, auto = false) {
    this.info = info;
    this.setMe(myId);
    this.snaps = []; this.hazards = []; this.hits = []; this.bits = []; this.texts = []; this.known = new Set();
    this.actors = info.actors.map(() => ({ hitAt: -99, kick: 1, trail: [] }));
    this.offset = null; this.shake = 0; this.lastBoard = ""; this.auto = !!auto; this.freeze = 0; this.lag = 0; this.cut = Infinity; this.count = null;
    this.boardTick = -99; this.drawnAt = performance.now();
    this.alert.hidden = true; this.big.textContent = "";
    this.labels();
    this.resize();
    this.running = true;
    // 가려진 탭에서는 멈춘 판의 그리기 예약이 그대로 남아 있다. 취소하지 않으면 판이 바뀔 때마다 한 화면을 여러 번 그리게 된다.
    ready.then(() => { cancelAnimationFrame(this.next); this.next = requestAnimationFrame(this.frame); });
  }

  stop() { this.running = false; this.late.hide(); }

  addHazards(list) {
    for (const h of list) if (!this.known.has(h.id)) { this.known.add(h.id); this.hazards.push(h); }
  }

  snapshot(v) {
    if (!this.info) return;
    this.late.arrived();
    const tick = v.getUint16(1, true), n = v.getUint8(3), actors = [];
    for (let i = 0, o = 4; i < n; i++, o += 9) {
      const f = v.getUint8(o + 4);
      actors.push({
        x: v.getUint16(o, true) / 10, y: v.getUint16(o + 2, true) / 10,
        alive: !!(f & 1), ai: !!(f & 2), safe: !!(f & 4), dash: !!(f & 8), phase: !!(f & 16),
        hp: v.getUint8(o + 5), damage: v.getUint8(o + 6), cool: v.getUint8(o + 7), respawn: v.getUint8(o + 8),
      });
    }
    // 가장 빨리 도착한 스냅샷을 기준으로 서버 시각을 추정한다.
    const sample = performance.now() - tick * STEP;
    this.offset = this.offset === null || sample < this.offset || sample - this.offset > 500 ? sample : this.offset + (sample - this.offset) * .02;
    const prev = this.snaps.at(-1);
    if (prev && tick <= prev.tick) return;
    this.snaps.push({ tick, actors });
    if (this.snaps.length > 12) this.snaps.shift();
    if (prev) actors.forEach((a, i) => { if (a.damage > prev.actors[i].damage) this.hits.push({ i, a, amount: a.damage - prev.actors[i].damage, tick }); });
  }

  onHit({ i, a, amount, tick }) {
    const s = this.actors[i], mine = i === this.me, ko = !a.alive, near = mine || this.me < 0 || this.info.actors.length <= 12;
    s.hitAt = tick;
    this.boardTick = -99;   // 순위판도 바로 갱신
    // 운석에 맞았으면 중심 반대쪽으로, 아니면 아무 쪽으로나 튕긴다.
    const rock = this.hazards.find(h => h.kind === "Meteor" && tick >= h.start - 2 && tick < h.end + 4 && Math.hypot(h.x - a.x, h.y - a.y) < h.r + 30);
    s.kick = (rock ? a.x >= rock.x : Math.random() < .5) ? 1 : -1;
    const y = a.y - 18;
    this.bits.push({ name: "pow", x: a.x, y, size: mine ? (ko ? 210 : 160) : near ? 105 : 70, born: tick, life: mine ? 11 : 8, turn: Math.random() * 6 });
    const count = this.calm ? 0 : mine ? (ko ? 18 : 11) : near ? 4 : 0;
    for (let n = 0; n < count; n++) {
      const dir = Math.random() * 6.3, v = 5 + Math.random() * 5;
      this.bits.push({ name: n % 3 ? "star" : "bean", x: a.x, y, vx: Math.cos(dir) * v + s.kick * 2, vy: Math.sin(dir) * v - 4, size: 11 + Math.random() * 11, born: tick, life: 16 + Math.random() * 10, turn: dir, spin: .3 });
    }
    if (near) this.texts.push({ x: a.x, y: a.y - 62, text: mine ? (ko ? `쓰러짐! −${amount * 3}` : `−${amount * 3}점`) : `−${amount * 3}`, color: mine ? "#ff5a3c" : "#fff", size: mine ? 36 : 20, born: tick });
    if (!mine) { if (near) play("smack"); return; }
    this.shake = this.calm ? 0 : ko ? 34 : 24;
    if (!this.calm) this.freeze = performance.now() + (ko ? 150 : 90);
    play("hit");
    if (ko) play("ko");
    duck();
    for (const n of [this.hurt, this.mine]) { n.classList.remove("on"); void n.offsetWidth; n.classList.add("on"); }
  }

  resize() {
    const d = Math.min(devicePixelRatio || 1, 1.5);
    this.canvas.width = Math.round(innerWidth * d);
    this.canvas.height = Math.round(innerHeight * d);
    this.backdrop = null;
  }

  // ───────── 그리기 ─────────

  frame() {
    if (!this.running) return;
    this.next = requestAnimationFrame(this.frame);
    if (!this.snaps.length) return;
    const now = performance.now(), last = this.snaps.at(-1);
    // 지난번에 그린 뒤로 60Hz 화면이라면 몇 장이 지났는가. 주사율이 높은 화면에서도 흔들림과 걸음이 같은 빠르기로 보이게 한다.
    this.beats = clamp((now - this.drawnAt) * .06, .1, 6);
    this.drawnAt = now;
    this.late.update(last.tick < this.info.endTick);
    // 새 스냅샷이 끊기면 100ms(3틱)까지만 앞서 그리고 멈춘다.
    const live = clamp((now - this.offset) / STEP - DELAY, 0, last.tick + 3);
    // 맞는 순간 화면을 잠깐 붙잡았다가(히트스톱) 빠르게 따라잡는다. 서버 시간과 조작에는 영향이 없다.
    if (now < this.freeze) this.lag = Math.max(0, live - this.held);
    else this.lag = this.lag > .05 ? this.lag * .8 ** this.beats : 0;
    const tick = this.held = live - this.lag;
    for (const h of this.hits) if (h.tick <= tick) this.onHit(h);
    this.hits = this.hits.filter(h => h.tick > tick);
    const { g, canvas, info } = this;
    // 위쪽 시계와 양옆 정보판이 경기장을 가리지 않게 자리를 비워 둔다.
    const dpr = canvas.width / innerWidth, top = 60 * dpr, side = 158 * dpr, bottom = 6 * dpr;
    const scale = Math.min((canvas.width - side * 2) / info.w, (canvas.height - top - bottom) / info.h);
    const ox = (canvas.width - info.w * scale) / 2, oy = top + (canvas.height - top - bottom - info.h * scale) / 2;
    if (!this.backdrop) {
      this.backdrop = document.createElement("canvas");
      this.backdrop.width = Math.ceil(info.w * scale); this.backdrop.height = Math.ceil(info.h * scale);
      // 바닥 붕괴 판정과 같은 80단위 격자에 맞춰 타일을 깐다.
      const b = this.backdrop.getContext("2d");
      b.scale(scale, scale);
      for (let y = 0; y < info.h / 80; y++) for (let x = 0; x < info.w / 80; x++) draw(b, (x + y) % 2 ? "tile2" : "tile1", x * 80 + 40, y * 80 + 40, 80.5, 80.5);
      this.pattern = g.createPattern(art.coffee, "repeat");
    }
    g.setTransform(1, 0, 0, 1, 0, 0);
    g.fillStyle = "#3a2119";
    g.fillRect(0, 0, canvas.width, canvas.height);
    let sx = 0, sy = 0;
    if (this.shake > .3 && !this.calm) { sx = (Math.random() - .5) * this.shake; sy = (Math.random() - .5) * this.shake; }
    this.shake *= .88 ** this.beats;
    g.setTransform(scale, 0, 0, scale, ox + sx * scale, oy + sy * scale);
    g.save();
    g.beginPath(); g.rect(0, 0, info.w, info.h); g.clip();
    g.save(); g.setTransform(1, 0, 0, 1, ox + sx * scale, oy + sy * scale); g.drawImage(this.backdrop, 0, 0); g.restore();

    this.hazards = this.hazards.filter(h => tick < h.end + 12);
    for (const h of this.hazards) if (h.kind === "Floor") this.drawFloor(h, tick);
    for (const h of this.hazards) if (h.kind === "Flood") this.drawFlood(h, tick);
    for (const h of this.hazards) this.drawWarning(h, tick);
    this.drawBits(tick, true);
    this.drawActors(tick);
    for (const h of this.hazards) this.drawActive(h, tick);
    this.drawBits(tick, false);
    this.drawTexts(tick);
    g.restore();
    this.updateHud(tick, last);
  }

  drawFloor(h, tick) {
    const g = this.g, cols = Math.round(h.mapW / 80), warm = tick < h.start;
    const k = warm ? (tick - h.warn) / (h.start - h.warn) : 1 - clamp((tick - h.end + 8) / 8, 0, 1);
    for (const c of h.cells) {
      const x = (c % cols + .5) * 80, y = (Math.floor(c / cols) + .5) * 80;
      if (warm) {
        const j = this.calm ? 0 : Math.sin(tick * 1.7 + c) * k * 1.6;
        g.globalAlpha = .35 + .65 * k;
        draw(g, "crack", x + j, y, 80);
        g.globalAlpha = .25 + .2 * Math.sin(tick * .5);
        g.fillStyle = "#ff3b1f";
        g.fillRect(x - 38, y - 38, 76, 76);
      } else { g.globalAlpha = k; draw(g, "hot2", x, y, 80); }
    }
    g.globalAlpha = 1;
  }

  zone(h, tick) {
    const k = clamp((tick - h.start) / (h.full - h.start), 0, 1);
    return [h.x * k, h.y * k, h.mapW + (h.x + h.w - h.mapW) * k, h.mapH + (h.y + h.h - h.mapH) * k];
  }

  drawFlood(h, tick) {
    const g = this.g;
    if (tick < h.end && tick < h.full) {
      // 최종 안전 구역을 미리 점선으로 보여준다.
      g.save();
      g.setLineDash([14, 10]); g.lineDashOffset = -tick;
      g.lineWidth = 4; g.strokeStyle = "rgba(90,50,30,.55)";
      g.strokeRect(h.x, h.y, h.w, h.h);
      g.restore();
    }
    if (tick < h.start) return;
    const [x0, y0, x1, y1] = this.zone(h, tick), t = tick * .12, wave = p => Math.sin(p * .07 + t) * 3;
    const edge = () => {
      g.moveTo(x0, y0);
      for (let x = x0; x < x1; x += 12) g.lineTo(x, y0 + wave(x));
      for (let y = y0; y < y1; y += 12) g.lineTo(x1 + wave(y + 40), y);
      for (let x = x1; x > x0; x -= 12) g.lineTo(x, y1 + wave(x + 90));
      for (let y = y1; y > y0; y -= 12) g.lineTo(x0 + wave(y + 10), y);
      g.closePath();
    };
    g.beginPath(); g.rect(-20, -20, h.mapW + 40, h.mapH + 40); edge();
    this.pattern.setTransform(new DOMMatrix().translate(Math.sin(t * .3) * 14, t * 5).scale(.9));
    g.fillStyle = this.pattern;
    g.fill("evenodd");
    g.beginPath(); edge();
    g.lineWidth = 7; g.strokeStyle = "#f7dfb8"; g.stroke();
    g.lineWidth = 2; g.strokeStyle = "#8a5a3a"; g.stroke();
  }

  drawWarning(h, tick) {
    if (tick < h.warn || tick >= h.start) return;
    const g = this.g, k = (tick - h.warn) / (h.start - h.warn), blink = .55 + .25 * Math.sin(tick * (.4 + k * .8));
    if (h.kind === "Meteor") {
      g.globalAlpha = blink * .9;
      draw(g, "target", h.x, h.y, h.r * 2);
      g.globalAlpha = .4;
      g.fillStyle = "#ff3b1f";
      g.beginPath(); g.arc(h.x, h.y, h.r * k, 0, 7); g.fill();
    } else if (h.kind === "Lightning") {
      this.along(h.x, h.y, h.angle, () => {
        g.globalAlpha = blink * .55;
        g.fillStyle = "#ffd21f"; g.fillRect(-1500, -h.r, 3000, h.r * 2);
        g.globalAlpha = .5;
        g.fillStyle = "#ff3b1f"; g.fillRect(-1500, -h.r * k, 3000, h.r * 2 * k);
        g.globalAlpha = .9;
        g.fillStyle = "#b32812"; g.fillRect(-1500, -h.r - 1, 3000, 2.5); g.fillRect(-1500, h.r - 1, 3000, 2.5);
      });
    } else if (h.kind === "Laser") {
      this.along(h.x, h.y, h.angle, () => {
        g.globalAlpha = blink * .7;
        g.fillStyle = "#ff3b1f"; g.fillRect(-1500, -h.r, 3000, h.r * 2);
      });
      // 어느 쪽으로 도는지 잔상으로 미리 보여준다.
      const sweep = (tick - h.warn) % 12 / 12;
      this.along(h.x, h.y, h.angle + h.omega * sweep * .7, () => {
        g.globalAlpha = .45 * (1 - sweep);
        g.fillStyle = "#ff8a3c"; g.fillRect(-1500, -h.r * .6, 3000, h.r * 1.2);
      });
      g.globalAlpha = 1;
      draw(g, "target", h.x, h.y, 36);
    }
    g.globalAlpha = 1;
  }

  along(x, y, angle, paint) { const g = this.g; g.save(); g.translate(x, y); g.rotate(angle); paint(); g.restore(); }

  drawActive(h, tick) {
    const g = this.g;
    if (h.kind === "Meteor") {
      const fall = (h.start - tick) / 13;
      if (fall > 0 && fall < 1) draw(g, "meteor", h.x + fall * 90, h.y - 26 - fall * 620, h.r * 1.5);
      if (tick >= h.start) {
        const k = (tick - h.start) / 20;
        if (k < 1) { g.globalAlpha = 1 - k * k; draw(g, "boom2", h.x, h.y, h.r * (1.9 + k * .7)); }
      }
    } else if (h.kind === "Laser" && tick >= h.start && tick < h.end) {
      const a = h.angle + h.omega * (tick - h.start) / HZ, wide = h.r * (this.calm ? 2.6 : 2.5 + Math.sin(tick * 2) * .25);
      this.along(h.x, h.y, a, () => { for (let x = -1400; x <= 1400; x += 200) draw(g, "beam", x, 0, 202, wide * 1.7); });
    } else if (h.kind === "Lightning" && tick >= h.start) {
      const k = (tick - h.start) / 11;
      if (k < 1) {
        g.globalAlpha = 1 - k * k;
        this.along(h.x, h.y, h.angle - Math.PI / 2, () => { for (let y = -1300; y <= 1300; y += 200) draw(g, "bolt", 0, y, h.r * 2.3, 206); });
      }
    } else if (h.kind === "Gust" && tick < h.end) {
      const on = tick >= h.start, speed = on ? 9 : 3, d = Math.hypot(this.info.w, this.info.h);
      g.globalAlpha = (on ? .75 : .4) * clamp((h.end - tick) / 10, 0, 1);
      this.along(this.info.w / 2, this.info.h / 2, h.angle, () => {
        for (let i = 0; i < 14; i++) {
          const x = ((i * 397 + tick * speed * (1 + i % 3 * .25)) % (d + 200)) - d / 2 - 100, y = ((i * 211) % d) - d / 2;
          draw(g, "wind", x, y, 84 + i % 3 * 20);
        }
      });
    }
    g.globalAlpha = 1;
    if (!h.boomed && tick >= h.start) { h.boomed = true; this.onStrike(h, tick); }
  }

  onStrike(h, tick) {
    if (tick > h.start + 6) return;
    if (h.kind === "Meteor") { this.shake = Math.max(this.shake, 6); play("boom"); }
    if (h.kind === "Lightning" || h.kind === "Laser") { this.shake = Math.max(this.shake, 4); play(h.kind === "Laser" ? "laser" : "zap"); }
    if (h.kind === "Floor") play("crack");
    if (h.kind === "Gust") play("gust");
    if (h.kind === "Flood") { play("flood"); play("alarm"); }
    if (this.me < 0 || (h.kind !== "Meteor" && h.kind !== "Lightning")) return;
    const a = this.at(tick)[this.me];
    if (!a.alive || a.safe || tick - this.actors[this.me].hitAt < 20) return;
    const d = h.kind === "Meteor" ? Math.hypot(a.x - h.x, a.y - h.y) - h.r : Math.abs((a.x - h.x) * Math.sin(h.angle) - (a.y - h.y) * Math.cos(h.angle)) - h.r;
    if (d > 10 && d < 30) { this.texts.push({ x: a.x, y: a.y - 46, text: "아슬아슬!", color: "#ffe14d", size: 24, born: tick }); play("near"); }
  }

  at(tick) {
    const s = this.snaps;
    let i = s.length - 1;
    while (i > 0 && s[i].tick > tick) i--;
    const a = s[i], b = s[i + 1];
    if (!b) return a.actors;
    const k = clamp((tick - a.tick) / (b.tick - a.tick), 0, 1);
    return a.actors.map((p, n) => {
      const q = b.actors[n];
      // 부활처럼 멀리 순간이동한 경우에는 잇지 않는다.
      return Math.abs(q.x - p.x) + Math.abs(q.y - p.y) > 60 ? q : { ...q, x: p.x + (q.x - p.x) * k, y: p.y + (q.y - p.y) * k };
    });
  }

  drawActors(tick) {
    const g = this.g, list = this.at(tick), crowd = list.length > 12;
    const order = list.map((_, i) => i).sort((a, b) => list[a].y - list[b].y);
    const me = list[this.me], height = 58, keep = .8 ** this.beats;
    for (const i of order) {
      const a = list[i], s = this.actors[i], look = this.info.actors[i].look;
      const dx = a.x - (s.x ?? a.x), dy = a.y - (s.y ?? a.y);
      s.x = a.x; s.y = a.y;
      // 짧은 멈춤에 자세가 깜빡이지 않도록 속도를 부드럽게 본다.
      s.speed = (s.speed ?? 0) * keep + Math.hypot(dx, dy) / this.beats * (1 - keep);
      // 달리기: 뛰는 장면, 선 장면, 좌우 반전한 뛰는 장면, 선 장면을 돌려 쓴다.
      const step = Math.floor((tick + i * 3) / 3) % 4;
      const moving = s.speed > .6, stunned = tick - s.hitAt < 14 && tick >= s.hitAt - 2;
      const pose = !a.alive ? "k" : stunned ? "h" : moving && step % 2 === 0 ? "r1" : "a";
      const flip = pose === "r1" && step === 2 ? -1 : 1;
      const bob = !a.alive ? 0 : moving ? Math.abs(Math.cos((tick + i * 3) * Math.PI / 6)) * 5 : 0;
      const breathe = moving || !a.alive ? 1 : 1 + Math.sin(tick * .12 + i) * .025;
      g.globalAlpha = 1;
      g.fillStyle = "rgba(60,30,15,.28)";
      g.beginPath(); g.ellipse(a.x, a.y + 10, 15, 6, 0, 0, 7); g.fill();
      g.lineWidth = i === this.me ? 4 : 2.5; g.strokeStyle = i === this.me ? "#fff" : COLORS[look.color][0];
      g.beginPath(); g.ellipse(a.x, a.y + 10, 17, 7.5, 0, 0, 7); g.stroke();
      if (i === this.me) { g.lineWidth = 2; g.strokeStyle = "#f2644b"; g.beginPath(); g.ellipse(a.x, a.y + 10, 20, 9.5, 0, 0, 7); g.stroke(); }
      if (a.dash && !this.calm) s.trail.push({ x: a.x, y: a.y, t: tick });
      s.trail = s.trail.filter(p => tick - p.t < 7);
      // 맞으면 하얗게 번쩍이고, 납작해졌다가 옆으로 튕겨 오른다.
      const since = Math.max(0, tick - s.hitAt), power = this.calm ? .4 : 1;
      const white = since < 5 ? (this.calm ? .35 : .95) * (1 - since / 5) : 0;
      const squash = since < 10 ? .38 * power * Math.cos(since * .9) * (1 - since / 10) : 0;
      const jump = since < 12 ? Math.sin(since / 12 * Math.PI) * 22 * power : 0;
      const push = since < 12 ? Math.sin(since / 12 * Math.PI) * 12 * s.kick * power : 0;
      const put = (x, y, alpha) => {
        g.globalAlpha = alpha;
        g.save();
        g.translate(x, y + 13 - bob - jump);
        if (since < 14) g.rotate(s.kick * .35 * (1 - since / 14));
        g.scale(flip * (a.dash ? 1.12 : 1) * (1 + squash), breathe * (a.dash ? .92 : 1) * (1 - squash));
        drawLook(g, look, pose, 0, -height / 2, height, white);
        g.restore();
      };
      for (const p of s.trail) put(p.x, p.y, .25 * (1 - (tick - p.t) / 7));
      put(a.x + push, a.y, a.phase ? .5 : a.safe && a.alive && !stunned ? .55 + .4 * Math.sin(tick * .9) ** 2 : 1);
      g.globalAlpha = 1;
    }
    // 이름은 캐릭터 위에 겹쳐도 읽히도록 마지막에 그린다.
    g.textAlign = "center"; g.lineJoin = "round";
    for (const i of order) {
      const a = list[i], mine = i === this.me;
      this.drawGauge(a, i, tick, mine, crowd);
      if (!mine && crowd && me && Math.hypot(a.x - me.x, a.y - me.y) > 130) continue;
      const { name, look } = this.info.actors[i], y = a.y - (look.prop ? 72 : 59);
      g.font = `${mine ? 17 : 13}px Jua, "Malgun Gothic", sans-serif`;
      g.lineWidth = 4; g.strokeStyle = "rgba(74,44,32,.9)"; g.fillStyle = mine ? "#ffe14d" : "#fff";
      g.strokeText(name, a.x, y); g.fillText(name, a.x, y);
      if (a.ai) draw(g, "robot", a.x - g.measureText(name).width / 2 - 10, y - 5, 15);
      if (mine) {
        const j = this.calm ? 0 : Math.sin(tick * .25) * 3;
        g.fillStyle = "#f2644b"; g.strokeStyle = "#fff"; g.lineWidth = 3;
        g.beginPath(); g.moveTo(a.x - 9, y - 32 + j); g.lineTo(a.x + 9, y - 32 + j); g.lineTo(a.x, y - 19 + j); g.closePath(); g.stroke(); g.fill();
      }
    }
  }

  drawTexts(tick) {
    const g = this.g;
    this.texts = this.texts.filter(t => tick - t.born < 30);
    g.textAlign = "center"; g.lineJoin = "round";
    for (const t of this.texts) {
      const k = Math.max(0, tick - t.born) / 30;
      g.globalAlpha = 1 - k * k;
      g.font = `${t.size}px Jua, "Malgun Gothic", sans-serif`;
      g.lineWidth = 6; g.strokeStyle = "#4a2c20"; g.fillStyle = t.color;
      const half = g.measureText(t.text).width / 2 + 4, x = clamp(t.x, half, this.info.w - half), y = Math.max(t.size, t.y - k * 30);
      g.strokeText(t.text, x, y); g.fillText(t.text, x, y);
    }
    g.globalAlpha = 1;
  }

  /** 머리 위 체력 3칸과 점수. 지금 커피 담당 순위인 사람은 커피잔이 뜬다. */
  drawGauge(a, i, tick, mine, crowd) {
    const g = this.g, w = mine ? 46 : crowd ? 30 : 38, h = mine ? 8 : 6, x = a.x - w / 2, y = a.y - (this.info.actors[i].look.prop ? 68 : 55);   // 머리 장식을 가리지 않는다
    const danger = a.damage > 0 && a.damage >= this.cut, since = tick - this.actors[i].hitAt;
    g.fillStyle = "#4a2c20";
    g.beginPath(); g.roundRect(x - 2, y - 2, w + 4, h + 4, 4); g.fill();
    const cell = (w - 2) / 3;
    for (let n = 0; n < 3; n++) {
      // 방금 잃은 칸은 하얗게 남았다가 사라진다.
      const lost = n >= a.hp, fresh = n === a.hp && since >= 0 && since < 12;
      g.fillStyle = fresh ? "#fff" : lost ? "#7a5a4c" : a.hp === 1 ? "#ff5a3c" : a.hp === 2 ? "#ffc53d" : "#5fd08a";
      g.fillRect(x + n * (cell + 1), y, cell, h);
    }
    if (a.damage > 0) {
      const r = mine ? 11 : 9, bx = x + w + r, by = y + h / 2;
      g.fillStyle = danger ? "#e2472f" : "#4a2c20"; g.strokeStyle = "#fff"; g.lineWidth = 1.5;
      g.beginPath(); g.arc(bx, by, r, 0, 7); g.fill(); g.stroke();
      g.fillStyle = "#fff"; g.textAlign = "center";
      g.font = `${mine ? 14 : 12}px Jua, "Malgun Gothic", sans-serif`;
      g.fillText(100 - 3 * a.damage, bx, by + (mine ? 5 : 4));
    }
    if (danger) draw(g, "cup", x - 12, y + 1 + (this.calm ? 0 : Math.sin(tick * .2 + i) * 2), mine ? 26 : 22);
  }

  /** 맞은 자리의 충격 그림(캐릭터 뒤)과 튀는 별·원두(캐릭터 앞) */
  drawBits(tick, behind) {
    const g = this.g;
    this.bits = this.bits.filter(b => tick - b.born < b.life);
    for (const b of this.bits) {
      if ((b.name === "pow") !== behind) continue;
      const t = tick - b.born, k = t / b.life;
      g.globalAlpha = 1 - k ** 3;
      g.save();
      const go = t + 4;   // 멈칫하는 동안에도 캐릭터를 가리지 않게 조금 퍼진 곳에서 시작한다
      g.translate(b.x + (b.vx ?? 0) * go, b.y + (b.vy ?? 0) * go + (b.vy ? .32 * t * t : 0));
      g.rotate(b.turn + (b.spin ?? 0) * t);
      const grow = b.name === "pow" ? .75 + .4 * Math.min(1, t / 3) : 1;
      draw(g, b.name, 0, 0, b.size * grow);
      g.restore();
    }
    g.globalAlpha = 1;
  }

  // ───────── HUD ─────────

  updateHud(tick, last) {
    const { startTick, endTick, config } = this.info;
    const left = Math.max(0, endTick - Math.max(tick, startTick)) / HZ, final = tick >= startTick && left <= 10;
    setText(this.time, final ? left.toFixed(1) : String(Math.ceil(left)));
    this.top.classList.toggle("final", final);
    const warn = [...new Set(this.hazards.filter(h => tick >= h.warn && tick < h.start).map(h => KIND[h.kind]))];
    setText(this.stageName, final ? "마지막 10초!" : warn.length ? `${warn.join(", ")} 조심!` : "커피 담당을 피하세요");

    const count = tick < startTick ? Math.ceil((startTick - tick) / HZ) : tick < startTick + 20 ? "시작!" : left <= 3 && left > 0 ? Math.ceil(left) : "";
    if (count !== this.count) {
      this.count = count;
      this.big.textContent = count;
      this.big.classList.remove("pop"); void this.big.offsetWidth; this.big.classList.add("pop");
      if (count) play(count === "시작!" ? "go" : "beep");
    }
    // 마지막 10초에는 배경음이 더 급해진다. 결과가 정해지면 멈춘다.
    bgm(left <= 0 ? null : final ? "final" : "main");

    if (tick - this.boardTick > 6) { this.boardTick = tick; this.updateBoard(last, config, final); }

    if (this.me < 0) return;
    const a = last.actors[this.me];
    // 커피 위험도: 담당이 되는 벌점에 얼마나 가까운가
    const risk = a.damage === 0 ? 0 : clamp(a.damage / Math.max(1, this.cut), 0, 1);
    this.riskFill.style.transform = `scaleX(${risk})`;
    this.riskFill.classList.toggle("full", risk === 1);
    setText(this.riskText, risk === 1 ? "이번 판 위험!" : this.cut === 0 ? (this.most === 0 ? "아직 모두 100점" : "100점 동점") : `위험선까지 ${(this.cut - a.damage) * 3}점`);
    if (this.hp !== a.hp) { this.hp = a.hp; [...this.hearts.children].forEach((c, i) => c.classList.toggle("lost", i >= a.hp)); }
    setText(this.scoreValue, 100 - 3 * a.damage);
    this.meterFill.style.transform = `scaleX(${1 - a.cool / 75})`;
    this.meter.classList.toggle("full", a.cool === 0);
    setText(this.state, !a.alive ? `${(a.respawn / HZ).toFixed(1)}초 뒤 부활` : a.ai ? (this.auto ? "자동 플레이 중" : "자동 플레이 중: 움직이면 복귀") : a.phase ? "길막 탈출: 통과 중" : a.safe ? "잠깐 무적" : "");
  }

  updateBoard(last, config, final) {
    const rows = last.actors.map((a, i) => ({ i, damage: a.damage })).sort((a, b) => b.damage - a.damage || a.i - b.i);
    rows.forEach(r => { r.rank = rows.findIndex(x => x.damage === r.damage) + 1; });
    const k = config.penaltyCount, cut = rows[k - 1].damage, max = Math.max(1, rows[0].damage);
    this.cut = cut; this.most = rows[0].damage;
    const mine = rows.find(r => r.i === this.me);
    const shown = this.me < 0 ? rows.slice(0, Math.max(12, k + 2)) : rows.slice(0, Math.min(12, k + 2));
    if (mine && !shown.includes(mine)) shown.push(null, mine);
    const key = shown.map(r => r ? `${r.i}:${r.damage}:${r.rank}:${max}` : "-").join();
    if (key !== this.lastBoard) {
      this.lastBoard = key;
      this.boardList.replaceChildren(...shown.map(r => {
        if (!r) return el("li", "gap", "⋯");
        const li = el("li", (r.damage >= cut && r.damage > 0 ? "danger " : "") + (r.i === this.me ? "self" : ""));
        // 1등 벌점 대비 막대
        li.style.backgroundSize = `${r.damage / max * 100}% 100%`;
        li.append(el("b", "", r.rank), el("span", "", this.info.actors[r.i].name), el("b", "", 100 - 3 * r.damage));
        return li;
      }));
    }
    const risk = mine && mine.damage > 0 && mine.damage >= cut;
    this.alert.hidden = !risk;
    if (risk) setText(this.alert, rows.filter(r => r.damage === mine.damage).length > 1 && rows[k]?.damage === cut ? "이번 판 동점이에요!" : "이번 판 하위권이에요!");
    this.edge.classList.toggle("beat", !!(risk || (final && this.me >= 0)));
  }
}
