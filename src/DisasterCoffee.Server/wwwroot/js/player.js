import { Net } from "./net.js";
import { GameView } from "./view.js";
import { showResult } from "./result.js";
import { showTiebreak } from "./tiebreak.js";
import { showShape, SHAPE } from "./shape.js";
import { showRace } from "./race.js";
import { face } from "./art.js";
import { lookPicker } from "./look.js";
import { play, bgm, toggleSound, soundLabel } from "./sound.js";
import { captureKeys } from "./input.js";

const $ = id => document.getElementById(id);
const LABEL = {
  difficulty: { Easy: "평화", Normal: "보통", Hard: "지옥" },
  collision: { None: "없음", Weak: "약함", Normal: "보통", Strong: "강함" },
  ai: { Novice: "초급", Normal: "보통", Expert: "고급" },
};
let me = null, lobby = null, inMatch = false, resultBox = null, tie = null, shape = null, race = null, actors = [], noticeTimer;

const view = new GameView($("game"), { onAuto: on => net.send({ type: "auto", on }) });
const picker = lookPicker(m => net.send(m));
const show = id => { for (const s of ["join", "lobby", "game"]) $(s).hidden = s !== id; if (id !== "game") { bgm("lobby"); $("sound").textContent = soundLabel(); } };
function banner(text, ms) {
  clearTimeout(noticeTimer);   // 먼저 띄운 안내의 시간이 다 되어도 새 안내를 지우지 않는다
  $("banner").hidden = !text;
  $("banner").textContent = text ?? "";
  if (ms) noticeTimer = setTimeout(() => banner(null), ms);
}

const net = new Net({
  welcome(m) {
    me = m.id ?? null;
    // 관전자는 토큰이 없으므로 주소를 남겨 두어야 새로고침해도 돌아온다.
    if (m.token) { sessionStorage.setItem("token", m.token); history.replaceState(null, "", "/"); }
    show("lobby");
  },
  refused(code, text) {
    sessionStorage.removeItem("token");
    banner(null);
    view.stop(); inMatch = false; closeResult();
    picker.close();
    show("join");
    $("joinError").textContent = text;
  },
  online(ok, text) { banner(ok ? null : text); },
  lobby(m) {
    lobby = m;
    // 끊긴 사이에 무효가 된 판은 result가 오지 않으므로 여기서도 경기를 정리한다.
    if (m.phase === "Lobby") { inMatch = false; view.stop(); closeResult(); show("lobby"); }
    renderLobby();
  },
  start(m) {
    closeResult();
    if ($("announce").matches(":popover-open")) $("announce").hidePopover();
    picker.close();
    inMatch = true;
    actors = m.actors;
    view.root.classList.toggle("noview", m.config.game !== "Disaster");
    const options = { myId: me, auto: () => lobby.slots.find(s => s.id === me)?.auto, net, calm: view.calm, tools: [soundButton()] };
    if (m.config.game === "Shape") { view.stop(); shape = showShape($("game"), m, options); }
    else if (m.config.game === "Race") { view.stop(); race = showRace($("game"), m, options); }
    else view.start(m, me, lobby?.slots.find(s => s.id === me)?.auto);
    show("game");
    document.activeElement?.blur();
    release();
  },
  drawn(m) { shape?.drawn(m); },
  picked(m) { race?.picked(m); },
  rides(m) { race?.rides(m); },
  race(m) { race?.events(m.list); },
  hazards(m) { view.addHazards(m.list); },
  snapshot(v) { if (race) race.snapshot(v); else if (inMatch) view.snapshot(v); },
  tiebreak(m) {
    release();
    closeTie();
    view.stop();
    tie = showTiebreak($("game"), m, { actors, myId: me, auto: () => lobby.slots.find(s => s.id === me)?.auto, net });
  },
  stopped(m) { tie?.stopped(m); },
  result(m) {
    inMatch = false;
    view.stop();
    closeResult();
    if (m.voidReason) { show("lobby"); banner(`${m.voidReason} · 당첨자 없음`, 5000); return; }
    show("game");
    resultBox = showResult($("game"), m, { myId: me, host: false, net, calm: view.calm });
  },
  review(m) { resultBox?.update(m); },
});

function soundButton() {
  const b = document.createElement("button");
  b.textContent = soundLabel();
  b.onclick = () => { toggleSound(); b.textContent = soundLabel(); };
  return b;
}
function closeResult() { resultBox?.remove(); resultBox = null; closeTie(); }
function closeTie() { tie?.close(); shape?.close(); race?.close(); tie = shape = race = null; }

// 방장이 게임이나 그릴 도형을 바꾸면 크게 알린다. popover라서 캐릭터 고르는 창 위에도 보인다.
const GAME = { Disaster: "재난 커피", Shape: "도형 그리기", Race: "경마" };
let gameName = null, announceTimer;
function announceGame({ game, shape }) {
  const name = game === "Shape" ? `${GAME.Shape}: ${SHAPE[shape]}` : GAME[game], changed = gameName !== null && gameName !== name, box = $("announce");
  gameName = name;
  if (!changed || inMatch) return;
  clearTimeout(announceTimer);
  if (box.matches(":popover-open")) box.hidePopover();
  box.querySelector("b").textContent = `${name}!`;
  box.classList.toggle("pop", !view.calm);
  box.showPopover();
  play("bell");
  announceTimer = setTimeout(() => box.hidePopover(), 2500);
}

function renderLobby() {
  if (!lobby) return;
  announceGame(lobby.config);
  $("count").textContent = `${lobby.slots.length}명`;
  $("slots").replaceChildren(...lobby.slots.map(s => {
    const li = document.createElement("li"), state = document.createElement("small");
    li.className = (s.id === me ? "mine " : "") + (s.ready ? "ready" : "");
    state.textContent = !s.connected || s.auto ? "자동 플레이" : s.ready ? "준비 완료" : "직접 플레이";
    const total = lobby.series?.scores?.find(x => x.id === s.id)?.total;
    if (total != null) state.textContent += " · 합계 " + (total / 100).toFixed(2) + "점";
    li.append(face(s.look), document.createTextNode(s.name), state);
    return li;
  }));
  const mine = lobby.slots.find(s => s.id === me);
  picker.update(mine?.look);
  document.querySelector(".me").hidden = !mine;
  if (mine) {
    const key = JSON.stringify(mine.look);
    if ($("myFace").dataset.look !== key) { $("myFace").dataset.look = key; $("myFace").replaceChildren(face(mine.look).firstChild); }
    $("myName").textContent = mine.name;
    $("ready").textContent = mine.ready ? "준비 완료! (취소)" : "준비하기";
    $("ready").classList.toggle("on", mine.ready);
    $("ready").hidden = mine.auto;
    for (const b of $("mode").children) b.ariaPressed = String(b.dataset.auto === String(mine.auto));
    $("readyHint").textContent = mine.auto ? "AI가 대신 뛰고 나는 구경해요." : "방장이 시작하면 바로 게임이 열려요.";
  }
  const c = lobby.config, drawing = c.game === "Shape", onOff = v => v ? "켜짐" : "꺼짐";
  $("howDisaster").hidden = c.game !== "Disaster";
  $("howRace").hidden = c.game !== "Race";
  $("howVsem").hidden = !drawing || c.shape !== "Vsem";
  $("howShape").hidden = !drawing || c.shape === "Angle" || c.shape === "Vsem";
  $("howAngle").hidden = !drawing || c.shape !== "Angle";
  const format = (lobby.series?.rematch ? "재경기 · " : "") + (c.rounds === 3 ? "세판승부 " + (lobby.series?.round ?? 1) + "/3" : "단판승부");
  $("rules").replaceChildren(...[["승부 방식", format], ...(drawing ? [["게임", "도형 그리기"], ["커피 담당", `${c.penaltyCount}명`], ["그릴 도형", SHAPE[c.shape]], ...(c.shape === "Angle" ? [["각도 범위", `0~${c.angleMax}도`]] : []), ["선 안 보이기", onOff(c.hideLine)], c.shape === "Vsem" ? ["보조눈금", onOff(!c.hideTicks)] : ["움직이는 종이", onOff(c.moveCanvas)], ["AI 실력", LABEL.ai[c.ai]]]
    : c.game === "Race" ? [["게임", "경마"], ["커피 담당", `하위 ${c.penaltyCount}명`], ["경기 시간", "1분쯤"], ["AI 실력", LABEL.ai[c.ai]]]
    : [["게임", "재난 커피"], ["커피 담당", `${c.penaltyCount}명`], ["시간", `${c.durationSeconds}초`], ["재난 난이도", LABEL.difficulty[c.difficulty]],
    ["캐릭터 충돌", LABEL.collision[c.collision]], ["AI 실력", LABEL.ai[c.ai]], ["운 요소", c.luck]])].map(([k, v]) => {
    const li = document.createElement("li"), b = document.createElement("b");
    b.textContent = v; li.append(k, b);
    return li;
  }));
}

$("look").onclick = () => picker.open();
$("ready").onclick = () => net.send({ type: "ready", ready: !lobby.slots.find(s => s.id === me)?.ready });
$("sound").onclick = e => { toggleSound(); e.target.textContent = soundLabel(); };
for (const b of $("mode").children) b.onclick = () => net.send({ type: "auto", on: b.dataset.auto === "true" });
$("joinForm").onsubmit = e => {
  e.preventDefault();
  const name = $("name").value.trim().normalize();
  $("joinError").textContent = name ? "" : "이름을 넣어 주세요.";
  if (name) net.connect({ name, auto: document.querySelector("[name=mode]:checked").value === "auto" });
};
setInterval(() => { $("net").textContent = net.rtt >= 0 ? `연결 좋음 ${net.rtt}ms` : "연결 확인 중"; }, 1000);

const release = captureKeys(net, () => inMatch && !tie && !shape && !race && me !== null);

// 이미 열린 탭에 링크를 붙여 넣으면 # 뒤만 바뀌어 브라우저가 페이지를 다시 읽지 않는다.
addEventListener("hashchange", () => location.reload());
// 재접속 링크나 관전 링크(#코드), 또는 이전 접속 정보가 있으면 바로 들어간다.
const code = location.hash.slice(1), token = sessionStorage.getItem("token");
if (code) net.connect({ code });
else if (token) net.connect({ token });
