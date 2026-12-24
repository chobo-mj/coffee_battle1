// 결과는 이미 서버에서 확정됐다. 여기서는 두구두구 연출만 하고 순서를 바꾸지 않는다.
import { face } from "./art.js";
import { play, bgm } from "./sound.js";

const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };
const wait = ms => new Promise(r => setTimeout(r, ms));

export function showResult(root, r, { myId, drama, calm, buttons }) {
  root.querySelector(".result")?.remove();
  const box = el("div", "result"), title = el("h2"), stage = el("div", "winners");
  let skip = !drama || calm;
  const losers = r.ranking.filter(x => x.penalty);
  const many = losers.length > 3;
  const badge = (x, pose, note) => {
    const w = el("div", "winner");
    w.append(face(x.skin, pose), el("span", "", x.name));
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
      const pool = r.ranking.slice(0, Math.max(losers.length + 3, 6));
      for (let i = 0, delay = 60; i < 20 && !skip; i++, delay *= 1.09) {
        stage.replaceChildren(badge(pool[i % pool.length], "a"));
        stage.firstChild.classList.add("still");
        await wait(delay);
      }
      if (!skip) { stage.replaceChildren(el("div", "winner", "?")); await wait(800); }   // 이때 큰북이 크게 한 번 울린다
      skipper.remove();
    }
    const mine = losers.some(x => x.id === myId);
    title.textContent = mine ? "커피 잘 마실게요!" : losers.length === 1 ? "커피 담당 확정!" : `커피 담당 ${losers.length}명 확정!`;
    stage.classList.toggle("many", many);
    stage.replaceChildren(...losers.map(x => badge(x, "k", `벌점 ${x.damage}점${x.tied ? " (동점 추첨)" : ""}`)));
    play("win");
    bgm("lobby");
    const list = el("ol", "ranks");
    list.append(...r.ranking.map((x, i) => {
      const li = el("li", (x.penalty ? "danger " : "") + (x.id === myId ? "self" : ""));
      li.append(el("b", "", i + 1), el("span", "", x.name + (x.tied ? " (동점)" : "") + (x.handovers ? " (자동 전환 있음)" : "")), el("b", "", `${x.damage}점`));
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
    box.append(list, proof, row);
  })();
  return box;
}
