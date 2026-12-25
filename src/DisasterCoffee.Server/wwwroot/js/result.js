// 결과는 이미 서버에서 확정됐다. 여기서는 두구두구 연출만 하고 순서를 바꾸지 않는다.
import { face } from "./art.js";
import { play, bgm } from "./sound.js";
import { seconds } from "./tiebreak.js";
import { drawing, points } from "./shape.js";
import { raceIcon } from "./race.js";

const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
const wait = ms => new Promise(r => setTimeout(r, ms));

// 동점자의 7초 맞추기 기록
const record = x => x.stopMs == null ? "안 누름" : `${seconds(x.stopMs)}초`;
const miss = x => x.stopMs == null ? "" : `, ${seconds(Math.abs(x.stopMs - 7000))}초 차이`;

export function showResult(root, r, { myId, drama, calm, buttons }) {
  root.querySelector(".result")?.remove();
  const box = el("div", "result"), title = el("h2"), stage = el("div", "winners");
  let skip = !drama || calm;
  const losers = r.ranking.filter(x => x.penalty);
  const many = losers.length > 3, race = r.game === "Race", shapes = r.ranking.some(x => x.score != null);
  const made = x => r.target && x.angle != null ? ` (${x.angle}°)` : "";
  const time = x => x.timeMs == null ? "도착 못 함" : `${(x.timeMs / 1000).toFixed(2)}초`;
  const badge = (x, pose, note) => {
    const w = el("div", "winner");
    w.append(shapes ? drawing(x) : face(x.look, pose), ...(race ? [raceIcon(`v_${x.ride.key}`)] : []), el("span", "", x.name));
    if (note) w.append(el("small", "", note));
    return w;
  };
  const skipper = el("button", "ghost", "건너뛰기");
  skipper.onclick = () => { skip = true; };
  box.append(title, stage);
  root.append(box);

  (async () => {
    if (!skip) {
      title.textContent = "오늘의 커피 담당은…";
      box.append(skipper);
      play("drum");
      // 동점이었다면 7초 맞추기를 한 사람들 사이에서 고른다.
      const tied = r.ranking.filter(x => x.tied), pool = tied.length ? tied : r.ranking.slice(0, Math.max(losers.length + 3, 6));
      for (let i = 0, delay = 60; i < 20 && !skip; i++, delay *= 1.09) {
        stage.replaceChildren(badge(pool[i % pool.length], "a"));
        stage.firstChild.classList.add("still");
        await wait(delay);
      }
      if (!skip) { stage.replaceChildren(el("div", "winner", "?")); await wait(800); }   // 이때 큰북이 크게 한 번 울린다
      skipper.remove();
      if (!box.isConnected) return;   // 연출 중에 새 판이 시작됐다
    }
    const mine = losers.some(x => x.id === myId);
    title.textContent = mine ? "커피 잘 마실게요!" : losers.length === 1 ? "커피 담당 확정!" : `커피 담당 ${losers.length}명 확정!`;
    if (r.target) title.append(el("span", "asked", `제시한 각도 ${r.target}°`));
    box.classList.toggle("dial", !!r.target);
    stage.classList.toggle("many", many);
    stage.replaceChildren(...losers.map(x => badge(x, "k", `${shapes ? points(x) + made(x) : race ? `${x.ride.name} 타고 ${x.damage}등` : `벌점 ${x.damage}점`}${x.tied ? ` (7초 맞추기 ${record(x)}${miss(x)})` : ""}`)));
    play("win");
    bgm("lobby");
    const list = el("ol", "ranks");
    list.append(...r.ranking.map((x, i) => {
      const li = el("li", (x.penalty ? "danger " : "") + (x.id === myId ? "self" : ""));
      if (race) { const name = el("span", "", x.name + (x.tied ? ` (${record(x)})` : "")); name.prepend(raceIcon(`v_${x.ride.key}`, 52)); li.append(el("b", "", `${x.damage}등`), name, el("b", "", time(x))); return li; }
      li.append(el("b", "", i + 1), el("span", "", x.name + (x.tied ? ` (${record(x)})` : "") + (x.handovers ? " (자동 전환 있음)" : "")), el("b", "", `${x.damage}점`));
      return li;
    }));
    // 도형 그리기는 잘 그린 순서대로 모두의 그림을 보여준다.
    const gallery = el("ol", "gallery" + (r.ranking.length <= 12 ? " few" : r.ranking.length > 26 ? " many" : ""));
    if (shapes) gallery.append(...r.ranking.toReversed().map((x, i) => {
      const li = el("li", (x.penalty ? "danger " : "") + (x.id === myId ? "self" : ""));
      li.append(drawing(x), el("span", "", `${i + 1}. ${x.name}`), el("b", "", points(x)));
      if (made(x)) li.append(el("small", "", `${x.angle}°`));
      if (x.tied) li.append(el("small", "", record(x)));
      return li;
    }));
    const proof = el("details", "proof");
    proof.append(el("summary", "", "공정성 확인 정보"),
      el("p", "", "시작할 때 공개한 약속값 = SHA-256(\"판 번호|설정 해시|시드\")"));
    for (const [k, v] of [["판 번호", r.roundId], ["설정 해시", r.configHash], ["시드", r.seed], ["약속값", r.commit]]) {
      const p = el("p", "", `${k} `);
      p.append(el("code", "", v));
      proof.append(p);
    }
    const row = el("div", "row");
    row.append(...buttons);
    box.append(shapes ? gallery : list, proof, row);
  })();
  return box;
}
