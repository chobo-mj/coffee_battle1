// 생성한 이미지를 한 장으로 묶은 아틀라스. 접속할 때 한 번만 받는다.
const load = src => new Promise((ok, no) => { const i = new Image(); i.onload = () => ok(i); i.onerror = no; i.src = src; });

// 순서와 개수는 서버의 Look과 같아야 한다.
export const SKINS = [["cat", "고양이"], ["bear", "곰"], ["rabbit", "토끼"], ["penguin", "펭귄"], ["dog", "강아지"], ["frog", "개구리"], ["chick", "병아리"], ["panda", "판다"], ["fox", "여우"], ["hamster", "햄스터"], ["pig", "돼지"], ["lion", "사자"], ["koala", "코알라"], ["sheep", "양"], ["dino", "공룡"]];
export const COLORS = [["#f2543d", "빨강"], ["#ffc21f", "노랑"], ["#35b36b", "초록"], ["#3f8cf0", "파랑"], ["#a05be0", "보라"]];
/** 똑같은 모습을 고른 사람끼리 구분하는 머리 장식 */
export const PROPS = [["sprout", "새싹"], ["ribbon", "리본"], ["flower", "꽃"], ["party", "고깔"], ["propeller", "프로펠러 모자"], ["egg", "달걀프라이"], ["duckling", "아기 오리"], ["berry", "딸기"], ["wizard", "마법사 모자"], ["donut", "도넛"]];
export const art = {};

function sheet(from, paint) {
  const c = document.createElement("canvas"), g = c.getContext("2d");
  c.width = from.width; c.height = from.height;
  g.drawImage(from, 0, 0);
  paint(g, c);
  return c;
}

export const ready = (async () => {
  const [atlas, clothes, coffee, map] = await Promise.all([
    load("/assets/atlas.webp"), load("/assets/clothes.webp"), load("/assets/coffee.webp"),
    fetch("/assets/atlas.json").then(r => r.json()),
  ]);
  const fill = color => (g, c) => { g.globalCompositeOperation = "source-in"; g.fillStyle = color; g.fillRect(0, 0, c.width, c.height); };
  // 맞는 순간 번쩍이는 데 쓰는 흰 실루엣
  const white = sheet(atlas, fill("#fff"));
  // 옷은 회색 명암으로 그려 두고 색을 곱해 다섯 벌을 만든다.
  const dyed = COLORS.map(([color]) => sheet(atlas, g => { g.globalCompositeOperation = "multiply"; g.drawImage(sheet(clothes, fill(color)), 0, 0); }));
  Object.assign(art, { atlas, white, dyed, coffee, map });
})();

/** 중심 (x, y)에 너비 w로 그린다. h를 주면 비율을 무시한다. */
export function draw(g, name, x, y, w, h, from = art.atlas) {
  const [sx, sy, sw, sh] = art.map[name];
  h ??= w * sh / sw;
  g.drawImage(from, sx, sy, sw, sh, x - w / 2, y - h / 2, w, h);
}

/** 캐릭터를 옷 색과 머리 장식까지 한 변 size인 칸에 그린다. white는 번쩍임 세기. */
export function drawLook(g, { skin, color, prop }, pose, x, y, size, white = 0) {
  const name = `${SKINS[skin][0]}_${pose}`, [, , , , hx, hy] = art.map[name];
  draw(g, name, x, y, size, size, art.dyed[color]);
  if (prop) {
    const p = `p_${PROPS[prop - 1][0]}`, [, , pw, ph] = art.map[p], w = size * .28 * Math.min(1, pw / ph), h = w * ph / pw;
    draw(g, p, x + (hx - .5) * size, y + (hy - .5) * size - h * .32, w, h);
  }
  if (white > 0) { g.globalAlpha = white; draw(g, name, x, y, size, size, art.white); }
}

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

export function face(look, pose = "a") {
  const s = document.createElement("span"), c = document.createElement("canvas"), size = 128;
  s.className = "face";
  c.width = c.height = size;
  // 장식이 잘리지 않게 위쪽을 조금 비운다.
  ready.then(() => drawLook(c.getContext("2d"), look, pose, size / 2, size * .59, size * .82));
  s.append(c);
  return s;
}
