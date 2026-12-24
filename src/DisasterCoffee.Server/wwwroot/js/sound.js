// 파일 없이 브라우저가 직접 만드는 효과음. 기본은 음소거.
let ctx;
export let muted = localStorage.getItem("sound") !== "on";
export function toggleSound() {
  muted = !muted;
  localStorage.setItem("sound", muted ? "off" : "on");
  if (!muted) { ctx ??= new AudioContext(); ctx.resume(); play("beep"); }
}

function tone(freq, to, time, type = "sine", volume = .15, delay = 0) {
  const t = ctx.currentTime + delay, o = ctx.createOscillator(), v = ctx.createGain();
  o.type = type;
  o.frequency.setValueAtTime(freq, t);
  o.frequency.exponentialRampToValueAtTime(to, t + time);
  v.gain.setValueAtTime(volume, t);
  v.gain.exponentialRampToValueAtTime(.001, t + time);
  o.connect(v).connect(ctx.destination);
  o.start(t); o.stop(t + time);
}

/** 짧은 잡음: 부딪히는 소리의 거친 부분 */
function noise(time, cutoff, volume) {
  const n = Math.floor(ctx.sampleRate * time), b = ctx.createBuffer(1, n, ctx.sampleRate), d = b.getChannelData(0);
  for (let i = 0; i < n; i++) d[i] = (Math.random() * 2 - 1) * (1 - i / n) ** 2;
  const s = ctx.createBufferSource(), f = ctx.createBiquadFilter(), v = ctx.createGain();
  s.buffer = b; f.type = "lowpass"; f.frequency.value = cutoff; v.gain.value = volume;
  s.connect(f).connect(v).connect(ctx.destination);
  s.start();
}

const sounds = {
  beep: () => tone(660, 660, .12, "triangle"),
  go: () => tone(660, 1320, .35, "triangle", .2),
  boom: () => tone(130, 35, .35, "sawtooth", .12),
  zap: () => tone(1600, 200, .18, "square", .05),
  hit: () => { noise(.16, 2600, .5); tone(170, 42, .24, "sine", .55); tone(520, 120, .12, "square", .08); },
  smack: () => { noise(.08, 1500, .14); tone(150, 60, .1, "sine", .14); },
  ko: () => { noise(.35, 1800, .6); tone(140, 30, .5, "sine", .6); tone(700, 90, .45, "square", .08, .06); },
  near: () => { tone(900, 1500, .12, "triangle", .12); },
  dash: () => tone(300, 700, .1, "triangle", .06),
  heart: () => { tone(70, 50, .12, "sine", .4); tone(62, 45, .14, "sine", .3, .18); },
  drum: () => tone(190, 90, .06, "triangle", .16),
  win: () => [523, 659, 784, 1047].forEach((f, i) => tone(f, f, .22, "triangle", .15, i * .11)),
};
export function play(name) {
  if (muted) return;
  if (!ctx) { ctx = new AudioContext(); }
  if (ctx.state === "running") sounds[name]();
  else ctx.resume();
}
