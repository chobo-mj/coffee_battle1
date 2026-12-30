// 결과는 이미 서버에서 확정됐다. 여기서는 두구두구 연출만 하고 순서를 바꾸지 않는다.
import { face } from "./art.js";
import { play, bgm, toggleSound, soundLabel } from "./sound.js";
import { seconds } from "./tiebreak.js";
import { distanceLabel } from "./vsem.js";
import { drawing } from "./shape.js";
import { raceIcon } from "./race.js";

const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
const wait = ms => new Promise(r => setTimeout(r, ms));

// 동점자의 7초 맞추기 기록
const record = x => x.stopMs == null ? "안 누름" : `${seconds(x.stopMs)}초`;
const miss = x => x.stopMs == null ? "" : `, ${seconds(Math.abs(x.stopMs - 7000))}초 차이`;

const games = { Disaster: "재난 커피", Shape: "도형 그리기", Race: "경마" };
const score = n => (n / 100).toFixed(2);
const button = (text, fn, cls = "") => {
  const b = el("button", cls, text);
  b.onclick = fn;
  return b;
};

export function showResult(root, r, { myId, host, net, calm }) {
  const box = el("div", "result recap"), head = el("div", "recap-head"), body = el("div", "recap-body");
  const footer = el("div", "recap-actions"), clock = el("b", "recap-clock");
  const mine = r.ranking.find(x => x.id === myId), last = r.ranking[0], ordered = r.ranking.toReversed();
  const send = action => net.send({ type: "review", roundId: r.roundId, action });
  const sound = button(soundLabel(), () => { toggleSound(); sound.textContent = soundLabel(); }, "ghost");
  const skip = button("스킵", () => send("skip"), "skip-round");
  const extend = button("시간 연장 +20초", () => send("extend"), "extend-round");
  const title = el("h2"), label = el("span", "recap-label");
  const proof = el("details", "proof");
  proof.append(el("summary", "", "공정성 확인 정보"));
  for (const [k, v] of [["판 번호", r.roundId], ["설정 해시", r.configHash], ["시드", r.seed], ["약속값", r.commit]]) {
    const p = el("p", "", k + " ");
    p.append(el("code", "", v));
    proof.append(p);
  }
  const seats = r.ranking.filter(x => x.penalty);
  const info = el("div", "recap-info"), rows = el("div", "recap-rows");
  let state, end, timer, drama, selected;
  const countdown = () => { clock.textContent = Math.max(0, Math.ceil((end - performance.now()) / 1000)) + "초"; };
  head.append(label, title, sound);
  box.append(head, body, footer, proof);
  root.append(box);

  function select(x, b) {
    if (selected === b) return;
    if (selected) { selected.ariaPressed = "false"; play("sparkle"); }
    selected = b;
    b.ariaPressed = "true";
    const art = el("div", "recap-art");
    if (r.game === "Shape") art.append(drawing(x));
    else {
      art.append(face(x.look, x.penalty && state.summary ? "k" : "a"));
      if (x.ride) art.append(raceIcon("v_" + x.ride.key));
    }
    const detail = r.vsem ? "점선 목표 " + distanceLabel(r.vsem.targetNm) + "  ·  " + (x.lengthNm == null ? "미제출" : "실선 " + distanceLabel(x.lengthNm))
      : r.game === "Shape" ? r.target ? "목표 " + r.target + "°  ·  " + (x.angle == null ? "미제출" : x.angle + "°") : "점선은 가장 잘 맞는 도형이에요"
      : x.ride ? x.ride.name + "  ·  " + x.damage + "등  ·  " + (x.timeMs == null ? "미도착" : (x.timeMs / 1000).toFixed(2) + "초")
      : "피격 " + x.damage + "회  ·  −" + x.damage * 3 + "점" + (x.handovers ? "  ·  자동 전환 있음" : "");
    info.replaceChildren(el("h3", "", x.name + (x === mine ? " (나)" : "")), art, el("strong", "", score(x.score) + "점"), el("span", "", detail));
    if (r.vsem && x.lengthNm != null)
      info.append(el("small", "", "오차 " + Math.abs(x.lengthNm - r.vsem.targetNm).toFixed(2) + " nm · " + r.vsem.zeroErrorNm + " nm부터 0점"));
    if (x.tied) info.append(el("small", "", "7초 맞추기 " + record(x) + miss(x)));
  }

  function renderList(summary) {
    selected = null;
    const multi = r.rounds === 3;
    const board = el("div", "recap-board");
    const columns = el("div", "recap-line recap-columns");
    const labels = summary ? r.games.map((g, i) => (i + 1) + " · " + games[g]) : ["이번 판"];
    if (multi) labels.push("합계");
    columns.append(el("span", "", summary ? "순위" : ""), el("span", "", "참가자 선택"), ...labels.map(l => el("span", "", l)));
    board.style.setProperty("--figures", labels.length);
    board.append(columns, rows);
    body.replaceChildren(info, board);
    const order = summary ? ordered : ordered.toSorted((a, b) => b.score - a.score);
    const chosen = summary ? last : mine ?? order[0];
    rows.replaceChildren(...order.map((x, i) => {
      const b = button("", () => select(x, b), "recap-line");
      const figures = summary ? [...x.scores] : [x.score];
      if (multi) figures.push(x.total);
      b.classList.toggle("coffee", summary && x.penalty);
      const name = el("span", "recap-name", (summary && x.penalty ? "☕ " : "") + x.name + (x === mine ? " (나)" : ""));
      b.append(summary ? el("b", "", i + 1) : r.game === "Shape" ? drawing(x) : face(x.look), name, ...figures.map(v => el("span", "", score(v))));
      if (x === chosen) select(x, b);
      return b;
    }));
    selected.scrollIntoView({ block: "nearest" });
  }

  function gallery() {
    label.textContent = (r.rematch ? "재경기 · " : "") + r.round + " / " + r.rounds + " 라운드";
    title.textContent = (r.vsem ? "VSEM" : games[r.game]) + " 감상하기";
    footer.append(clock, el("span", "", r.round === r.rounds ? "뒤 최종 발표" : "뒤 대기실로"));
    if (mine || host) footer.append(extend, skip);
    renderList(false);
    bgm("gallery");
    play("sparkle");
  }

  function summary(animate) {
    label.textContent = (r.rematch ? "재경기 · " : "") + (r.rounds === 3 ? "세판 합산" : "단판승부");
    title.textContent = "최종 순위";
    const winners = el("div", "winners" + (seats.length > 3 ? " many" : ""));
    for (const x of seats) {
      const tile = el("div", "winner");
      tile.append(face(x.look, "k"), el("span", "", x.name), el("small", "", score(x.total) + "점"));
      winners.append(tile);
    }
    function reveal() {
      drama = null;
      if (!box.isConnected) return;
      title.textContent = "최종 순위 · 커피 담당 " + seats.length + "명";
      renderList(true);
      info.replaceChildren(winners);
      if (r.ranking.some(x => x.tied)) info.append(el("small", "", "동점자 이름을 누르면 7초 기록이 보여요."));
      info.prepend(el("h3", "", seats.includes(mine) ? "커피 잘 마실게요!" : "커피 담당 확정!"));
      selected.ariaPressed = "false"; selected = null;
      bgm("lobby");
      play("win");
      actions();
    }
    if (!animate || calm) return reveal();
    bgm(null);
    play("drum");
    title.textContent = "오늘의 커피 담당은…";
    const pool = r.ranking.filter(x => x.tied);
    let skip = false;
    footer.replaceChildren(button("건너뛰기", () => { skip = true; }, "ghost"));
    body.replaceChildren(el("div", "drum-stage"));
    drama = () => { skip = true; };
    (async () => {
      for (let i = 0, delay = 60; i < 20 && !skip; i++, delay *= 1.09) {
        const list = pool.length ? pool : r.ranking;
        const x = list[i % list.length];
        body.firstChild.replaceChildren(face(x.look), el("h2", "", x.name));
        await wait(delay);
      }
      if (!skip) { body.firstChild.replaceChildren(el("h2", "", "?")); await wait(700); }
      reveal();
    })();
  }

  function actions() {
    const s = state;
    if (s.voting) {
      title.textContent = "재경기 투표";
      const eligible = s.voters.includes(myId), voted = s.voted.includes(myId);
      if (!box.querySelector(".pleading")) {
        bgm("plead"); play("kneel");
        const panel = el("section", "pleading card");
        panel.setAttribute("role", "dialog");
        panel.ariaLabel = "재경기 투표";
        panel.append(face(last.look, "k"), el("h2", "", last.name + "님이 결과에 승복하지 못합니다."),
          el("p", "", "제발 다시 하자고 무릎 꿇고 두 손을 모았습니다. 다시 해줄까요?"));
        panel.append(footer);
        body.replaceChildren(panel);
        proof.open = false;
      }
      footer.replaceChildren(clock, el("span", "", "허락 " + s.yes + "표 · " + s.needed + "표 필요"));
      if (eligible && !voted) footer.append(button("허락", () => send("yes")), button("거절", () => send("no"), "refuse"));
      else footer.append(el("span", "", voted ? "투표 완료" : "투표를 기다리고 있어요"));
      return;
    }
    if (box.querySelector(".pleading")) { proof.before(footer); summary(false); return; }
    footer.replaceChildren();
    if (s.rejected) footer.append(el("span", "", "과반수 허락을 받지 못했어요. 결과가 유지됩니다."));
    else if (s.canPlead && (last === mine || (host && !s.participants))) {
      const solo = host && s.participants === (mine ? 1 : 0);
      const text = !mine ? "꼴찌 대신 빌기 · 다시 하자고 조르기" : "빌기 · 결과에 승복할 수 없음! 다시 하자고 조르기";
      footer.append(button(text, () => {
        if (!solo) send("plead");
        else if (confirm(last.name + "님의 무릎꿇기 1회로 기록하고 처음부터 다시 할까요? 다른 접속 참가자가 없어 투표 없이 한 번만 재경기해요.")) send("soloPlead");
      }, "refuse"));
    }
    if (host) footer.append(button("대기실로", () => net.send({ type: "lobby" })));
    else if (!footer.childElementCount) footer.append(el("span", "", "방장이 대기실로 돌아가면 함께 이동해요."));
  }

  return {
    update(s) {
      if (s.roundId !== r.roundId) return;
      const prev = state;
      state = s;
      end = performance.now() + s.remaining;
      countdown();
      clearInterval(timer);
      if (!s.summary || s.voting) timer = setInterval(countdown, 200);
      if (!s.summary) {
        if (!prev) gallery();
        extend.disabled = s.extended;
        extend.textContent = s.extended ? "20초 연장됨" : "시간 연장 +20초";
        const waiting = !mine && s.participants > 0;
        skip.disabled = waiting || s.skips.includes(myId);
        skip.textContent = !s.participants ? "바로 스킵" :
          (waiting ? "참가자 스킵 대기 " : skip.disabled ? "스킵 완료 " : "스킵 ") + s.skips.length + "/" + s.participants;
      } else if (!prev?.summary) summary(!!prev && !s.voting);
      else if (drama) { if (s.voting) drama(); }
      else actions();
    },
    remove() { clearInterval(timer); drama?.(); box.remove(); },
  };
}
