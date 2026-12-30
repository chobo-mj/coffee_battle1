import { Net } from "./net.js";
import { GameView } from "./view.js";
import { showResult } from "./result.js";
import { showTiebreak } from "./tiebreak.js";
import { showShape, SHAPE } from "./shape.js";
import { showRace } from "./race.js";
import { lookPicker } from "./look.js";
import { bgm, toggleSound, soundLabel } from "./sound.js";
import { captureKeys } from "./input.js";

const $ = id => document.getElementById(id);
const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
const DEFAULTS = { rounds: 1, durationSeconds: 60, penaltyCount: 1, difficulty: "Hard", collision: "Strong", ai: "Expert", luck: 60, shape: "Circle", angleMax: 360, hideLine: false, moveCanvas: false, hideTicks: false };
const ON_OFF = [[false, "꺼짐"], [true, "켜짐"]];
// 마지막 값은 그 설정을 쓰는 게임이나 도형. 없으면 모든 게임에 쓴다.
const FIELDS = [
  ["game", "게임 종류", [["Disaster", "재난 커피"], ["Shape", "도형 그리기"], ["Race", "경마"]]],
  ["rounds", "승부 방식", [[1, "단판승부"], [3, "세판승부"]]],
  ["shape", "그릴 도형", Object.entries(SHAPE), "Shape"],
  ["angleMax", "각도 범위", [[360, "0~360도"], [720, "0~720도"]], "Angle"],
  ["hideLine", "선 안 보이기", ON_OFF, "Shape"],
  ["hideTicks", "보조눈금 끄기", ON_OFF, "Vsem"],
  ["moveCanvas", "움직이는 종이", ON_OFF, "Shape"],
  ["durationSeconds", "게임 시간", [[30, "30초"], [45, "45초"], [60, "60초"]], "Disaster"],
  ["difficulty", "재난 난이도", [["Easy", "평화"], ["Normal", "보통"], ["Hard", "지옥"]], "Disaster"],
  ["collision", "캐릭터 충돌", [["None", "없음"], ["Weak", "약함"], ["Normal", "보통"], ["Strong", "강함"]], "Disaster"],
  ["ai", "자동 플레이 실력", [["Novice", "초급"], ["Normal", "보통"], ["Expert", "고급"]]],
];
let state = null, inMatch = false, resultBox = null, tie = null, shape = null, race = null, actors = [], noticeTimer;

const abort = el("button", "", "경기 중단");
abort.onclick = () => { if (confirm("경기를 중단하면 이번 판은 무효가 되고 당첨자도 없어요. 중단할까요?")) net.send({ type: "abort" }); };
const view = new GameView($("game"), { onAuto: on => net.send({ type: "auto", on }), extraTools: [abort] });
const picker = lookPicker(m => net.send(m));
const show = id => { for (const s of ["room", "game"]) $(s).hidden = s !== id; if (id !== "game") { bgm("lobby"); $("sound").textContent = soundLabel(); } };
function banner(text, ms) {
  clearTimeout(noticeTimer);
  $("banner").hidden = !text;
  $("banner").textContent = text ?? "";
  if (ms) noticeTimer = setTimeout(() => banner(null), ms);
}
const LOST = "네트워크가 바뀌었어요. 접속을 닫고 다시 열어 주세요.";
/** 열어 둔 주소가 이 PC에서 사라졌는가. 그 주소로는 아무도 들어올 수 없으므로 복사해 주지 않는다. */
const lost = () => state.network.open && !state.network.adapters.some(a => a.address === state.network.address);
async function copy(text) {
  if (lost()) { banner(LOST, 4000); return; }
  try { await navigator.clipboard.writeText(text); banner("복사했어요.", 1500); }
  catch { prompt("직접 복사해 주세요.", text); }
}

const net = new Net({
  refused() { banner("방장 주소가 만료됐어요. 서버 창에 나온 주소로 다시 열어 주세요."); },
  online(ok, text) { banner(ok ? null : text); },
  welcome() {
    // 새로고침하거나 끊겼다 돌아오면 뛰던 캐릭터를 다시 맡는다.
    const id = sessionStorage.getItem("hostPlay");
    if (id) net.send({ type: "play", id });
  },
  host(m) {
    state = m;
    // 끊긴 사이에 무효가 된 판은 result가 오지 않으므로 여기서도 경기를 정리한다.
    if ((inMatch || resultBox) && m.phase === "Lobby") { inMatch = false; view.stop(); closeResult(); show("room"); }
    if (inMatch && view.info) view.setMe(m.me);
    render();
  },
  reply(m) { if (m.error) { banner(m.error, 4000); render(); } },   // 받아들여지지 않은 값을 화면에 남기지 않는다
  start(m) { $("stats").close(); picker.close(); closeResult(); inMatch = true; actors = m.actors;
    view.root.classList.toggle("noview", m.config.game !== "Disaster");
    if (m.config.game !== "Disaster") {
      const sound = el("button", "", soundLabel()), stop = el("button", "", "경기 중단");
      sound.onclick = () => { toggleSound(); sound.textContent = soundLabel(); };
      stop.onclick = () => abort.onclick();
      view.stop();
      const options = { myId: state?.me, auto: () => state.slots.find(s => s.id === state.me)?.auto, net, calm: view.calm, tools: [sound, stop] };
      if (m.config.game === "Shape") shape = showShape($("game"), m, options); else race = showRace($("game"), m, options);
    } else view.start(m, state?.me, state?.slots.find(s => s.id === state.me)?.auto);
    show("game"); document.activeElement?.blur(); release(); },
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
    tie = showTiebreak($("game"), m, { actors, myId: state?.me, auto: () => state.slots.find(s => s.id === state.me)?.auto, net });
  },
  stopped(m) { tie?.stopped(m); },
  result(m) {
    inMatch = false;
    view.stop();
    closeResult();
    if (m.voidReason) { show("room"); banner(`${m.voidReason} · 당첨자 없음`, 5000); return; }
    show("game");
    resultBox = showResult($("game"), m, { myId: state.me, host: true, net, calm: view.calm });
  },
  review(m) { resultBox?.update(m); },
});
function closeResult() { resultBox?.remove(); resultBox = null; closeTie(); }
function closeTie() { tie?.close(); shape?.close(); race?.close(); tie = shape = race = null; }

function setConfig(change) { net.send({ type: "config", config: change }); }

function buildSettings() {
  const root = $("settings"), stepper = el("div", "field");
  const less = el("button", "", "-"), more = el("button", "", "+"), out = el("output");
  less.type = more.type = "button";
  less.ariaLabel = "담당 줄이기"; more.ariaLabel = "담당 늘리기";
  less.onclick = () => setConfig({ penaltyCount: state.config.penaltyCount - 1 });
  more.onclick = () => setConfig({ penaltyCount: state.config.penaltyCount + 1 });
  const row = el("div", "step"); row.append(less, out, more);
  stepper.append(el("span", "", "커피 담당 인원"), row);
  root.append(stepper);
  const groups = FIELDS.map(([key, label, options, game]) => {
    const f = el("div", options === ON_OFF ? "field half" : "field"), seg = el("div", "seg");
    const buttons = options.map(([value, text]) => { const b = el("button", "", text); b.onclick = () => setConfig({ [key]: value }); seg.append(b); return [value, b]; });
    f.append(el("span", "", label), seg);
    if (key === "game") root.prepend(f); else root.append(f);
    return () => {
      const c = state.config;
      f.hidden = (game && game !== c.game && !(c.game === "Shape" && game === c.shape)) || (key === "moveCanvas" && c.shape === "Vsem");
      buttons.forEach(([v, b]) => { b.ariaPressed = String(c[key] === v); b.disabled = (key === "rounds" && !!state.series) || key === "moveCanvas" && c.shape === "Angle"; });
    };
  });
  const f = el("div", "field"), label = el("span"), range = el("input");
  range.type = "range"; range.min = 0; range.max = 100; range.step = 10; range.ariaLabel = "운 요소";
  range.onchange = () => setConfig({ luck: Number(range.value) });
  f.append(label, range);
  root.append(f);
  return players => {
    out.textContent = `${state.config.penaltyCount}명`;
    less.disabled = !!state.series || state.config.penaltyCount <= 1;
    more.disabled = !!state.series || state.config.penaltyCount >= players - 1;
    groups.forEach(g => g());
    f.hidden = state.config.game !== "Disaster";
    label.textContent = `재난 변동 폭(운 요소) ${state.config.luck}`;
    if (document.activeElement !== range) range.value = state.config.luck;
  };
}
const renderSettings = buildSettings();

function rosterRow(s) {
  const tr = el("tr"), cell = (...x) => { const td = el("td"); td.append(...x); tr.append(td); };
  const on = el("input"); on.type = "checkbox"; on.checked = s.enabled; on.ariaLabel = `${s.name} 참가`;
  on.onchange = () => net.send({ type: "edit", id: s.id, enabled: on.checked });
  const name = el("input", "name"); name.value = s.name; name.dataset.id = s.id; name.ariaLabel = "이름";
  name.onchange = () => net.send({ type: "edit", id: s.id, name: name.value.normalize() });
  const status = el("span", s.connected ? "on-line" : "off-line", !s.enabled ? "쉬는 중" : !s.connected ? "미접속 (자동)" : `${s.id === state.me ? (s.auto ? "방장 (자동)" : "방장 (나)") : s.auto ? "접속 (자동)" : s.ready ? "준비 완료" : "직접 플레이"}${s.rtt >= 0 ? ` ${s.rtt}ms` : ""}`);
  const link = el("button", "ghost", "개인 링크"), again = el("button", "ghost", "내보내기"), remove = el("button", "ghost", "삭제");
  link.title = "이 사람만 쓰는 링크. 경기 중에 브라우저를 껐을 때도 이 링크로 돌아올 수 있어요.";
  again.disabled = !s.connected || s.id === state.me;
  link.onclick = () => copy(invite(s));
  again.onclick = () => net.send({ type: "edit", id: s.id, newCode: true });
  remove.onclick = () => net.send({ type: "edit", id: s.id, remove: true });
  on.disabled = name.disabled = remove.disabled = !!state.series;
  if (state.series) again.disabled = true;
  const total = state.series?.scores?.find(x => x.id === s.id)?.total;
  if (total != null) status.append(el("div", "", "합계 " + (total / 100).toFixed(2) + "점"));
  cell(on); cell(name); cell(status); cell(link, " ", again, " ", remove);
  return tr;
}
const MIN_PLAYED = 3;   // 한두 판 이긴 사람이 최강자가 되지 않게 한다.
function renderStats() {
  const games = FIELDS[0][2].map(([, name]) => name), all = state.stats;
  // 가장 높은 사람들. 동점이면 함께 보여준다.
  const crown = (title, value, unit, none) => {
    const best = Math.max(0, ...all.map(value)), who = all.filter(p => best > 0 && value(p) === best).map(p => p.name), box = el("div");
    box.append(el("small", "", title), el("b", "", who.length ? who.slice(0, 3).join(", ") + (who.length > 3 ? ` 외 ${who.length - 3}명` : "") : "아직 없어요"), el("span", "hint", who.length ? `${best}${unit}` : none));
    return box;
  };
  $("crowns").replaceChildren(
    crown("1등을 가장 많이 한 사람", p => p.wins, "번", "직접 플레이해서 1등을 해 보세요"),
    crown("커피를 가장 많이 산 사람", p => p.coffees, "번", "아직 아무도 안 샀어요"),
    ...games.map((name, i) => crown(`${name} 최강자`, p => p.skills[i]?.played >= MIN_PLAYED ? p.skills[i].score : 0, "점", `${MIN_PLAYED}판 이상 직접 하면 나와요`)));
  const head = $("statsTable").tHead.rows[0];
  if (head.cells.length === 4) head.append(el("th", "", "무릎꿇기"), ...games.map(name => el("th", "", name)));
  if (!$("stats").open) $("personal").replaceChildren();
  $("statsTable").tBodies[0].replaceChildren(...all.map(p => {
    const tr = el("tr");
    const who = el("td", "who"), pick = el("button", "ghost", p.name);
    pick.onclick = () => {
      const panel = $("personal"), table = el("table"), row = table.createTHead().insertRow();
      panel.dataset.player = p.name;
      row.append(...["게임", "판수", "최고점", "최저점", "평균점수"].map(n => el("th", "", n)));
      const body = table.createTBody();
      games.forEach((name, i) => {
        const range = p.scores[i], line = body.insertRow();
        line.insertCell().textContent = name;
        line.insertCell().textContent = range?.count ?? 0;
        for (const key of ["high", "low", "average"]) line.insertCell().textContent = range ? (range[key] / 100).toFixed(2) : "—";
      });
      panel.replaceChildren(el("h3", "", p.name + " · 게임별 점수"), table, el("p", "hint", "자동 플레이 포함 · 점수가 저장된 라운드만 집계해요."));
      panel.scrollIntoView({ block: "nearest" });
    };
    who.append(pick);
    tr.append(who, el("td", "", `${p.played}판`), el("td", "", `${p.wins}번`), el("td", "", `${p.coffees}번`), el("td", "", `${p.kneels}번`));
    for (const s of p.skills) {
      const td = el("td", s ? "" : "hint", s ? `${s.score}점 ` : "-");
      if (s) td.append(el("span", "hint", `${s.played}판`));
      tr.append(td);
    }
    return tr;
  }));
}
const base = () => state.network.url ?? location.origin;
const invite = s => `${base()}/#${s.code}`;

function render() {
  const players = state.slots.filter(s => s.enabled), n = state.network;
  $("warning").textContent = state.warning ?? "";
  $("count").textContent = `${players.length}명`;
  // 이름을 고치는 중에는 표를 다시 그리지 않는다.
  if (!document.activeElement?.classList.contains("name")) $("roster").tBodies[0].replaceChildren(...state.slots.map(rosterRow));
  $("hostPlay").replaceChildren(new Option("안 함 (구경만)", ""), ...players.filter(s => !s.connected || s.id === state.me).map(s => new Option(`${s.name}(으)로 참가`, s.id)));
  $("hostPlay").value = state.me ?? "";
  const me = state.slots.find(s => s.id === state.me);
  $("hostAuto").hidden = !me;
  $("hostAuto").textContent = me?.auto ? "방장 자동 플레이 중 · 직접 플레이로 전환" : "방장도 자동 플레이";
  $("hostAuto").ariaPressed = String(!!me?.auto);
  $("look").hidden = !state.me;
  picker.update(state.slots.find(s => s.id === state.me)?.look);
  const chosen = $("adapter").value;
  $("adapter").replaceChildren(...n.adapters.map(a => { const o = el("option", "", `${a.name} (${a.address})`); o.value = a.address; return o; }),
    ...(lost() ? [new Option(`사라진 네트워크 (${n.address})`, n.address)] : []));
  $("adapter").value = n.address ?? (n.adapters.some(a => a.address === chosen) ? chosen : n.adapters[0]?.address ?? "");
  $("adapter").disabled = n.open;
  $("lan").textContent = n.open ? "접속 닫기" : "참가 접속 열기";
  $("lan").disabled = !n.open && !n.adapters.length;
  $("url").textContent = lost() ? LOST : n.open ? n.url : "왼쪽 버튼을 누르면 참가 주소가 나와요";
  $("copyUrl").hidden = !n.open || lost();
  renderSettings(players.length);
  const human = players.filter(s => s.connected && !s.auto).length, waiting = players.filter(s => s.connected && !s.auto && !s.ready).length;
  const why = players.length < 2 ? "참가자를 2명 이상 추가해 주세요." : state.config.penaltyCount >= players.length ? "커피 담당 수를 참가자보다 적게 정해 주세요." : null;
  $("start").disabled = !!why;
  const series = state.series;
  $("start").textContent = state.config.rounds === 3 ? (series?.round ?? 1) + "라운드 시작" : "게임 시작";
  $("addForm").hidden = !!series;
  for (const id of ["hostPlay", "clearHistory", "reset"]) $(id).disabled = !!series;
  $("series").hidden = !series;
  if (series) $("series").textContent = (series.rematch ? "재경기 · " : "") + series.round + " / " + state.config.rounds + "라운드 · 다음 게임을 고르세요. 명단과 담당 인원은 고정돼요.";
  $("summary").textContent = why ?? `직접 플레이 ${human}명, 자동 플레이 ${players.length - human}명으로 시작해요.${waiting ? ` (${waiting}명은 아직 준비 버튼을 안 눌렀어요)` : ""}`;
  $("openStats").disabled = !state.stats.length;
  renderStats();
  $("history").replaceChildren(...(state.history.length ? state.history.map(h => {
    const li = el("li"), when = new Date(h.atUtc).toLocaleString("ko-KR", { month: "numeric", day: "numeric", hour: "2-digit", minute: "2-digit" });
    li.append(`${when} `);
    if (h.config.rounds === 3) li.append(h.round + "/3 · ");
    if (h.replaced) li.append("재경기 성사");
    else if (h.rows.length && !h.rows.some(r => r.penalty)) li.append("라운드 완료");
    else if (h.rows.length) li.append(el("b", "", h.rows.filter(r => r.penalty).map(r => `${r.name}(${r.total != null ? (r.total / 100).toFixed(2) + "점" : h.config.game === "Race" ? `${r.damage}등` : `${r.score == null ? r.damage : (r.score / 100).toFixed(2)}점`})`).join(", ")), el("span", "hint", ` ${h.rows.length}명 중`));
    else li.append(el("span", "hint", h.status));
    return li;
  }) : [el("li", "hint", "아직 기록이 없어요.")]));
}

$("addForm").onsubmit = e => {
  e.preventDefault();
  const m = { type: "add", names: $("names").value.trim().normalize() };
  // 서버는 4KiB를 넘는 메시지를 받으면 연결을 끊는다.
  if (new Blob([JSON.stringify(m)]).size > 4096) { banner("한 번에 넣기에는 너무 길어요. 나눠서 넣어 주세요.", 4000); return; }
  if (m.names) net.send(m);
  $("names").value = "";
};
$("lan").onclick = () => net.send(state.network.open ? { type: "closeLan" } : { type: "openLan", address: $("adapter").value });
$("copyUrl").onclick = () => copy(state.network.url);
$("copySpectator").onclick = () => copy(`${base()}/#${state.spectatorCode}`);
$("sound").onclick = e => { toggleSound(); e.target.textContent = soundLabel(); };
show("room");
$("hostAuto").onclick = () => net.send({ type: "auto", on: !state.slots.find(s => s.id === state.me)?.auto });
$("hostPlay").onchange = e => { const id = e.target.value; if (id) sessionStorage.setItem("hostPlay", id); else sessionStorage.removeItem("hostPlay"); net.send({ type: "play", id }); };
$("start").onclick = () => net.send({ type: "start" });
$("look").onclick = () => picker.open();
$("reset").onclick = () => setConfig(DEFAULTS);
$("openStats").onclick = () => $("stats").showModal();
$("clearHistory").onclick = () => { if (confirm("이 PC에 저장된 기록을 모두 지울까요?")) net.send({ type: "clearHistory" }); };
$("shutdown").onclick = () => { if (confirm("서버를 끄면 모두의 접속이 끊겨요. 끌까요?")) net.send({ type: "shutdown" }); };

const release = captureKeys(net, () => inMatch && !tie && !shape && !race && !!state?.me);

// 이미 열린 탭에 새 방장 주소를 붙여 넣으면 # 뒤만 바뀌어 브라우저가 페이지를 다시 읽지 않는다.
addEventListener("hashchange", () => location.reload());
const key = location.hash.slice(1) || sessionStorage.getItem("hostKey");
if (key) { sessionStorage.setItem("hostKey", key); history.replaceState(null, "", "/host"); net.connect({ hostKey: key }); }
else banner("서버 창에 나온 방장 주소로 열어 주세요.");
