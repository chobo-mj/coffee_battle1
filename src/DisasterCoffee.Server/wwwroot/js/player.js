import { Net } from "./net.js";
import { GameView } from "./view.js";
import { showResult } from "./result.js";
import { face } from "./art.js";
import { play } from "./sound.js";

const $ = id => document.getElementById(id);
const LABEL = {
  difficulty: { Easy: "평화", Normal: "보통", Hard: "지옥" },
  collision: { None: "없음", Weak: "약함", Normal: "보통", Strong: "강함" },
  ai: { Novice: "초급", Normal: "보통", Expert: "고급" },
};
let me = null, lobby = null, inMatch = false, resultBox = null;

const view = new GameView($("game"), { onAuto: on => net.send({ type: "auto", on }) });
const show = id => { for (const s of ["join", "lobby", "game"]) $(s).hidden = s !== id; };
const banner = text => { $("banner").hidden = !text; $("banner").textContent = text ?? ""; };

const net = new Net({
  welcome(m) {
    me = m.id ?? null;
    if (m.token) sessionStorage.setItem("token", m.token);
    history.replaceState(null, "", "/");
    show("lobby");
  },
  refused(code, text) {
    sessionStorage.removeItem("token");
    banner(null);
    view.stop(); inMatch = false;
    show("join");
    $("joinError").textContent = text;
  },
  online(ok, text) { banner(ok ? null : text); },
  lobby(m) {
    lobby = m;
    if (m.phase === "Lobby" && !inMatch) { closeResult(); show("lobby"); }
    renderLobby();
  },
  start(m) {
    closeResult();
    inMatch = true;
    view.start(m, me);
    show("game");
    document.activeElement?.blur();
    keys.clear();
  },
  hazards(m) { view.addHazards(m.list); },
  snapshot(v) { if (inMatch) view.snapshot(v); },
  result(m) {
    const drama = inMatch;
    inMatch = false;
    if (m.voidReason) { view.stop(); show("lobby"); banner(`${m.voidReason}: 당첨자 없음`); setTimeout(() => banner(null), 5000); return; }
    show("game");
    const back = document.createElement("button");
    back.textContent = "대기실로";
    back.onclick = () => { closeResult(); show("lobby"); };
    // 마지막 순간을 보여준 뒤 연출을 시작한다.
    setTimeout(() => { if (inMatch) return; view.stop(); resultBox = showResult($("game"), m, { myId: me, drama, calm: view.calm, buttons: [back] }); }, drama ? 700 : 0);
  },
});

function closeResult() { resultBox?.remove(); resultBox = null; }

function renderLobby() {
  if (!lobby) return;
  $("count").textContent = `${lobby.slots.length}명`;
  $("slots").replaceChildren(...lobby.slots.map((s, i) => {
    const li = document.createElement("li"), state = document.createElement("small");
    li.className = (s.id === me ? "mine " : "") + (s.ready ? "ready" : "");
    state.textContent = s.ready ? "준비 완료" : s.connected ? "접속 중" : "자동 플레이";
    li.append(face(i), document.createTextNode(s.name), state);
    return li;
  }));
  const index = lobby.slots.findIndex(s => s.id === me), mine = lobby.slots[index];
  document.querySelector(".me").hidden = !mine;
  if (mine) {
    if ($("myFace").dataset.i !== String(index)) { $("myFace").dataset.i = index; $("myFace").replaceChildren(face(index).firstChild); }
    $("myName").textContent = mine.name;
    $("ready").textContent = mine.ready ? "준비 완료! (취소)" : "준비하기";
    $("ready").classList.toggle("on", mine.ready);
    $("readyHint").textContent = mine.ready ? "방장이 시작하면 바로 게임이 열려요." : "준비하지 않으면 자동 플레이로 시작해요.";
  }
  const c = lobby.config;
  $("rules").replaceChildren(...[["커피 담당", `${c.penaltyCount}명`], ["시간", `${c.durationSeconds}초`], ["재난 난이도", LABEL.difficulty[c.difficulty]],
    ["캐릭터 충돌", LABEL.collision[c.collision]], ["AI 실력", LABEL.ai[c.ai]], ["운 요소", c.luck]].map(([k, v]) => {
    const li = document.createElement("li"), b = document.createElement("b");
    b.textContent = v; li.append(k, b);
    return li;
  }));
}

$("ready").onclick = () => net.send({ type: "ready", ready: !lobby.slots.find(s => s.id === me)?.ready });
$("joinForm").onsubmit = e => {
  e.preventDefault();
  const code = $("code").value.trim().toUpperCase();
  $("joinError").textContent = code ? "" : "참가 코드를 넣어 주세요.";
  if (code) net.connect({ code });
};
setInterval(() => { $("net").textContent = net.rtt >= 0 ? `연결 좋음 ${net.rtt}ms` : "연결 확인 중"; }, 1000);

// ───────── 키 입력: 바뀌면 즉시, 그대로면 0.1초마다 보낸다 ─────────
const MOVE = { KeyW: [0, -1], ArrowUp: [0, -1], KeyS: [0, 1], ArrowDown: [0, 1], KeyA: [-1, 0], ArrowLeft: [-1, 0], KeyD: [1, 0], ArrowRight: [1, 0] };
const keys = new Set();
function sendInput(dash = false) {
  if (!inMatch || me === null) return;
  let x = 0, y = 0;
  for (const k of keys) { x += MOVE[k][0]; y += MOVE[k][1]; }
  net.send({ type: "input", x: Math.sign(x), y: Math.sign(y), dash });
}
addEventListener("keydown", e => {
  if (!inMatch || e.ctrlKey || e.altKey || e.metaKey) return;
  if (e.code === "Space") { e.preventDefault(); if (!e.repeat) { sendInput(true); play("dash"); } }
  else if (MOVE[e.code]) { e.preventDefault(); if (!e.repeat) { keys.add(e.code); sendInput(); } }
});
addEventListener("keyup", e => { if (keys.delete(e.code)) sendInput(); });
const release = () => { keys.clear(); sendInput(); };
addEventListener("blur", release);
addEventListener("pagehide", release);
document.addEventListener("visibilitychange", () => { if (document.hidden) release(); });
setInterval(sendInput, 100, false);

// 초대 링크(#코드)나 이전 접속 정보가 있으면 바로 들어간다.
const code = location.hash.slice(1), token = sessionStorage.getItem("token");
if (code) { $("code").value = code; net.connect({ code }); }
else if (token) net.connect({ token });
