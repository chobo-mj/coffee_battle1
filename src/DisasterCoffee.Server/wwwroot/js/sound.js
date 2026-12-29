// 생성한 음원 파일을 재생한다. 기본은 켜짐이고, 끈 사람은 파일을 받지 않는다.
// 자주 나는 소리는 여러 개 중 하나를 골라 매번 다르게 들린다.
const VARIANTS = { hit: 3, smack: 3, ko: 3 };
const files = name => VARIANTS[name] ? Array.from({ length: VARIANTS[name] }, (_, i) => name + (i + 1)) : [name];
const VOLUME = { sparkle: .55, kneel: .7, boom: .55, zap: .4, laser: .35, crack: .4, flood: .5, gust: .35, hit: 1, smack: .35, ko: 1, near: .6, dash: .4, beep: .7, go: .7, alarm: .5, drum: .8, win: .9, neigh: .6, getitem: .6, boost: .6, slip: .7, ufo: .5, bell: .5 };
const TUNES = ["lobby", "main", "final", "race", "gallery", "plead"], MUSIC = .38;   // 경기 중에 받지 않게 배경음도 미리 받는다
const buffers = {}, lastAt = {};
let ctx, music, roll, wanted = null;
export let muted = localStorage.getItem("sound") === "off";

export const soundLabel = () => muted ? "소리 켜기" : "소리 끄기";

// 브라우저는 사용자가 한 번 누르거나 키를 치기 전에는 소리를 막는다.
const silent = () => muted || !navigator.userActivation.hasBeenActive;

/** 처음 필요할 때 한 번만 받아서 풀어 둔다. 못 받았으면 null을 주고, 3초 뒤부터 다시 받는다. */
const load = name => buffers[name] ??= fetch(`/assets/sound/${name}.ogg`).then(r => r.arrayBuffer()).then(b => ctx.decodeAudioData(b))
  .catch(() => { setTimeout(() => delete buffers[name], 3000); return null; });

function wake() {
  if (!ctx) { ctx = new AudioContext(); [...Object.keys(VOLUME).flatMap(files), ...TUNES].forEach(load); }
  if (ctx.state === "suspended") ctx.resume();
}

function start(buffer, volume, loop = false) {
  const s = ctx.createBufferSource(), v = ctx.createGain();
  s.buffer = buffer; s.loop = loop; v.gain.value = volume;
  s.connect(v).connect(ctx.destination);
  s.start();
  return { s, v };
}

export async function play(name) {
  if (silent()) return;
  wake();
  // 운석이 한꺼번에 떨어져도 같은 소리가 뭉개지지 않게 간격을 둔다.
  const now = performance.now();
  if (now - (lastAt[name] ?? -999) < 70) return;
  lastAt[name] = now;
  const list = files(name), b = await load(list[Math.floor(Math.random() * list.length)]);
  // 늦게 받아진 소리는 장면과 어긋나므로 버린다.
  if (b && !muted && ctx.state === "running" && performance.now() - now < 250) {
    if (name === "win") roll?.s.stop();   // 연출을 건너뛰면 드럼롤도 끊는다
    const sound = start(b, VOLUME[name]);
    if (name === "drum") roll = sound;
  }
}

/** 배경음을 바꾼다. null이면 끈다. */
export async function bgm(name) {
  wanted = name;
  if (silent()) return;
  wake();
  if (music?.name === name) return;
  const b = name && await load(name);
  if (muted || wanted !== name || music?.name === name || (name && !b)) return;
  if (music) { music.v.gain.setTargetAtTime(0, ctx.currentTime, .08); music.s.stop(ctx.currentTime + .5); }
  music = name ? { name, ...start(b, MUSIC, true) } : null;
}

/** 크게 맞았을 때 배경음을 잠깐 낮춰 타격음을 살린다. */
export function duck() {
  if (!music) return;
  const g = music.v.gain, t = ctx.currentTime;
  g.cancelScheduledValues(t);
  g.setValueAtTime(MUSIC * .25, t);
  g.setTargetAtTime(MUSIC, t + .15, .15);
}

export function toggleSound() {
  muted = !muted;
  localStorage.setItem("sound", muted ? "off" : "on");
  if (!muted) { wake(); play("beep"); bgm(wanted); }
  else if (music) { music.s.stop(); music = null; }
}

// 새로고침한 뒤 첫 조작에서 배경음을 다시 켠다.
for (const e of ["pointerdown", "keydown"]) addEventListener(e, () => bgm(wanted));
