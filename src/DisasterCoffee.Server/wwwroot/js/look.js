// 캐릭터와 옷 색을 고르는 창. 고를 때마다 바로 서버에 보내고, 서버가 정한 모습(장식 포함)을 다시 보여준다.
import { face, SKINS, COLORS, PROPS } from "./art.js";

const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };

export function lookPicker(send) {
  const box = el("dialog", "card look"), title = el("h3", "", "캐릭터와 옷 색"), close = el("button", "small", "완료"), me = el("div", "preview"), skins = el("div", "skins"), colors = el("div", "seg colors");
  close.onclick = () => box.close();
  title.append(close);
  box.append(title, me, skins, colors, el("p", "hint", "똑같이 고른 사람이 있으면 나중에 고른 사람 머리에 장식이 달려요."));
  document.body.append(box);
  let now = null;
  return {
    open() { box.showModal(); },
    close() { box.close(); },
    update(look) {
      if (!look) { now = null; box.close(); return; }
      if (now && now.skin === look.skin && now.color === look.color && now.prop === look.prop) return;
      const recolor = now?.color !== look.color;
      now = look;
      me.replaceChildren(face(look), el("span", "", `${COLORS[look.color][1]} 옷 ${SKINS[look.skin][1]}${look.prop ? ` + ${PROPS[look.prop - 1][1]}` : ""}`));
      if (recolor) skins.replaceChildren(...SKINS.map(([, name], skin) => {
        const b = el("button");
        b.append(face({ skin, color: look.color, prop: 0 }), el("small", "", name));
        b.onclick = () => send({ type: "look", skin, color: now.color });
        return b;
      }));
      if (!colors.children.length) colors.append(...COLORS.map(([color, name], i) => {
        const b = el("button", "", name);
        b.style.setProperty("--dye", color);
        b.onclick = () => send({ type: "look", skin: now.skin, color: i });
        return b;
      }));
      [...skins.children].forEach((b, i) => { b.ariaPressed = String(i === look.skin); });
      [...colors.children].forEach((b, i) => { b.ariaPressed = String(i === look.color); });
    },
  };
}
