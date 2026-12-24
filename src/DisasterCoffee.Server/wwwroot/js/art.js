// 생성한 이미지를 한 장으로 묶은 아틀라스. 접속할 때 한 번만 받는다.
const load = src => new Promise((ok, no) => { const i = new Image(); i.onload = () => ok(i); i.onerror = no; i.src = src; });

export const SKINS = ["cat", "bear", "rabbit", "penguin", "dog", "frog", "chick", "panda", "fox", "hamster"];
export const RINGS = ["#f2644b", "#3f9d7c", "#3b82d6", "#b266d9", "#f0a91e"];
export const art = {};

export const ready = (async () => {
  const [atlas, floor, coffee, map] = await Promise.all([
    load("/assets/atlas.webp"), load("/assets/floor.webp"), load("/assets/coffee.webp"),
    fetch("/assets/atlas.json").then(r => r.json()),
  ]);
  Object.assign(art, { atlas, floor, coffee, map });
})();

/** 중심 (x, y)에 너비 w로 그린다. h를 주면 비율을 무시한다. */
export function draw(g, name, x, y, w, h) {
  const [sx, sy, sw, sh] = art.map[name];
  h ??= w * sh / sw;
  g.drawImage(art.atlas, sx, sy, sw, sh, x - w / 2, y - h / 2, w, h);
}

export const skinOf = i => SKINS[i % SKINS.length];
export const ringOf = i => RINGS[Math.floor(i / SKINS.length) % RINGS.length];

/** 작은 아이콘 캔버스 하나 */
export function icon(name, size = 112) {
  const c = document.createElement("canvas");
  c.width = c.height = size;
  ready.then(() => {
    const [, , w, h] = art.map[name];
    draw(c.getContext("2d"), name, size / 2, size / 2, w >= h ? size : size * w / h);
  });
  return c;
}

export function face(index, pose = "a") {
  const s = document.createElement("span");
  s.className = "face";
  s.append(icon(`${skinOf(index)}_${pose}`));
  return s;
}
