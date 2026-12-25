"""CC0 녹음을 겹쳐 우당탕하는 게임 효과음을 만들고, 생성한 배경음을 이음매 없이 반복되게 다듬는다.
사용법: python build.py <game-sound-effects/public/sounds> <배경음 wav 폴더> <wwwroot/assets/sound>   (필요: ffmpeg, numpy, soundfile)"""
import os, subprocess, sys
import numpy as np
import soundfile as sf

src, music, out = sys.argv[1:4]
O, S, I, R = "opengameart/", "sci-fi-sounds/", "impact-sounds/", "rpg-audio/"
# 이름: [(파일, 시작 초, 음량 dB, 빠르기, 최대 길이 초)]
SFX = {
    "boom": [(S + "explosionCrunch_002", 0, 0, 1, 2), (S + "lowFrequency_explosion_000", 0, 3, 1, 2), (O + "ground_slam-1", 0, 0, .8, 1), (O + "dishes-2", .18, -8, 1, 1)],
    "zap": [(O + "thunder-1", 0, 4, 1.15, 1.8), (O + "electric-1", 0, -8, 1.2, .6), (O + "whip-1", 0, -2, 1, .4)],
    "laser": [(S + "laserLarge_000", 0, 2, .8, 1.2), ("freesound/frying_sizzle-1", .1, 8, 1, 1.3)],
    "crack": [(I + "impactMining_000", 0, 3, .8, 1.2), (O + "ice-1", .05, 0, .8, 1.4), (O + "ground_slam-3", .1, 0, .7, 1)],
    "flood": [(O + "ocean_wave-1", 0, 2, 1, 3), (O + "bubbles-1", 0, 4, .9, 3), (O + "splash-2", .1, 2, .7, .8), (O + "ocean_wave-4", 1.2, 2, 1, 2.5)],
    "gust": [(O + "wind-1", 0, 5, 1.2, 2.5), (O + "whoosh-3", 0, 0, 1, 2.2)],
    "hit1": [(I + "impactPunch_heavy_000", 0, 6, .9, 1), (R + "metalPot1", .01, 0, 1, 1.4), (O + "squish-1", .04, -4, 1, .4)],
    "hit2": [(I + "impactPunch_heavy_002", 0, 6, .9, 1), (O + "slap-1", 0, 0, .9, .4), (O + "bicycle_horn-1", .1, 0, 1.15, .8)],
    "hit3": [(I + "impactPunch_heavy_001", 0, 6, .85, 1), (O + "spring-4", .06, 4, 1, .7), (O + "cat-1", .1, -5, 1.2, .8)],
    "smack1": [(I + "impactPunch_medium_000", 0, 2, 1, .5), (R + "metalPot3", 0, -6, 1.2, .5)],
    "smack2": [(I + "impactPunch_medium_002", 0, 2, 1.1, .5), (O + "squish-2", .02, -4, 1.1, .5)],
    "smack3": [(I + "impactPlank_medium_000", 0, 4, 1.1, .5), (O + "pop-1", .03, -2, 1, .3)],
    "ko1": [(O + "scream-1", 0, 0, 1.25, 1.4), (O + "dishes-1", .55, 5, 1, 1.5), (O + "clang-1", .7, 0, .9, 1.4)],
    "ko2": [(O + "sheep-1", .05, 0, 1, 1), (O + "spring-5", 0, -2, .8, 1), (O + "car_crash-1", .6, 3, 1, 1.6)],
    "ko3": [(O + "cow-1", .05, 0, 1.3, 1.1), (O + "ground_slam-1", .75, 2, .8, .7), (R + "metalPot2", .8, 0, .8, 1), (O + "squish-3", .85, 0, .8, .5)],
    "near": [(O + "whoosh-4", 0, 0, 1.4, .7), (O + "ding-1", .12, 0, 1.3, .5)],
    "dash": [(O + "whoosh-4", 0, 0, 1.8, .5), (O + "spring-5", .04, -6, 1.5, .4), (O + "whoosh-5", 0, 2, 1, .2)],
    "beep": [(I + "impactWood_heavy_000", 0, 0, 1.2, .4), (O + "drum-1", 0, 0, 1.2, .4)],
    "go": [(O + "steam_whistle-1", 0, -2, 1.2, 1.4), (O + "car_horn-1", .05, 0, 1, .5), (O + "bicycle_horn-1", .35, 2, 1.1, .7), (O + "applause-1", .2, 4, 1, 2.2), (O + "laugh-2", .5, 0, 1.15, 1.8)],
    "alarm": [(O + "siren-1", 0, 0, 1.1, 2.2), (O + "steam_whistle-2", .2, -8, 1, 1.5)],
    # 말도 안 되는 경마
    "neigh": [(O + "horse-1", 0, 2, 1.15, 1.8), (O + "bicycle_horn-1", .7, -4, 1.2, .6)],
    "getitem": [(O + "magic-1", 0, 0, 1.2, .9), (O + "ding-1", .05, -2, 1.5, .5)],
    "boost": [(S + "spaceEngineSmall_000", 0, 0, 1.5, 1.1), (O + "whoosh-3", 0, 2, 1.3, 1.2), (O + "bicycle_horn-1", .1, -4, 1.4, .5)],
    "slip": [(O + "spring-4", 0, 3, .7, .9), (O + "squish-3", .25, 2, .9, .5), (O + "splash-2", .3, -4, 1.1, .7)],
    "ufo": [(S + "forceField_000", 0, 2, 1, 1.6), (S + "spaceEngineLow_000", 0, 0, 1.3, 1.6)],
    "bell": [(O + "bell-1", 0, 2, 1.2, .5), (O + "bell-1", .3, 2, 1.2, 1)],
    # 큰북이 둥… 둥… 하며 천천히 조여 오다가 마지막에 크게 한 번 울린다.
    "drum": [x for i, at in enumerate((0, .9, 1.65, 2.25, 2.7)) for x in ((O + "drum-3", at, i * 1.5 - 6, 1, .8), (O + "ground_slam-1", at, i * 1.5 - 15, .7, .6))]
            + [(O + "drum-4", 3.15, 4, 1, .8), (O + "drum-3", 3.15, 3, .8, 1), (O + "ground_slam-1", 3.15, -3, .6, .8), (S + "lowFrequency_explosion_000", 3.15, 0, 1, 2)],
    "win": [("music-jingles/jingles_SAX07", 0, 3, 1, 1.8), (O + "applause-1", .1, 2, 1, 6), (O + "laugh-1", .9, 3, 1, 1.9), (O + "laugh-2", 2, 3, 1.1, 2.2),
            (O + "bicycle_horn-1", .6, 0, 1, .8), (O + "bicycle_horn-1", 1.5, 0, 1.3, .8), (O + "steam_whistle-1", 2.4, -6, 1.3, 1.2)],
}


def run(*args):
    return subprocess.run(["ffmpeg", "-hide_banner", "-y", *args], check=True, capture_output=True, text=True).stderr


def encode(wav, name, rate):
    peak = float(run("-i", wav, "-af", "volumedetect", "-f", "null", "-").split("max_volume: ")[1].split(" dB")[0])
    run("-i", wav, "-af", f"volume={-1 - peak}dB", "-ar", "48000", "-c:a", "libopus", "-b:a", rate, f"{out}/{name}.ogg")   # mp3는 앞뒤에 무음이 붙어 반복이 끊긴다


for name, layers in SFX.items():
    inputs, chain = [], []
    for i, (f, at, gain, speed, length) in enumerate(layers):
        inputs += ["-i", f"{src}/{f}.mp3"]
        chain.append(f"[{i}]aresample=44100,asetrate={44100 * speed:.0f},aresample=44100,aformat=channel_layouts=stereo,atrim=0:{length},"
                     f"areverse,afade=d={min(.25, length / 3)},areverse,volume={gain}dB,adelay={at * 1000:.0f}:all=1[a{i}]")
    mix = "".join(f"[a{i}]" for i in range(len(layers))) + f"amix={len(layers)}:normalize=0:duration=longest,acompressor=threshold=.25:ratio=4:attack=3:release=80:makeup=2"
    run(*inputs, "-filter_complex", ";".join(chain) + ";" + mix, f"{out}/tmp.wav")
    encode(f"{out}/tmp.wav", name, "96k")


def loop(path):
    """서로 가장 비슷한 두 지점을 찾아 그 사이를 이음매 없이 반복되게 자른다."""
    a, rate = sf.read(path)
    level = np.array([np.sqrt((a[i:i + rate // 2] ** 2).mean()) for i in range(0, len(a) - rate // 2, rate // 2)])
    a = a[:(np.nonzero(level > np.median(level) * .5)[0][-1] + 1) * (rate // 2)]   # 끝의 여운과 무음은 버린다
    hop, n = rate // 50, len(a) // (rate // 50)
    mono = a.mean(1)
    spec = np.array([np.log1p(np.abs(np.fft.rfft(mono[i * hop:i * hop + 2048] * np.hanning(2048), 2048))[1:400:3]) for i in range(n - 3)])
    spec -= spec.mean(1, keepdims=True)
    spec /= np.linalg.norm(spec, axis=1, keepdims=True) + 1e-6
    span, best = 100, (-1, 0, 0)                                  # 2초를 비교
    for s in range(50, n // 4, 2):
        for e in range(max(s + n // 2, 0), n - span - 60):
            score = (spec[s:s + span:5] * spec[e:e + span:5]).sum(1).mean()
            if score > best[0]: best = (score, s, e)
    score, s, e = best[0], best[1] * hop, best[2] * hop
    ref = mono[s:s + rate]                                        # 표본 단위로 박자를 맞춘다
    lags = range(-hop, hop + 1, 4)
    e += max(lags, key=lambda k: float(ref @ mono[e + k:e + k + rate]))
    fade = rate // 8
    t = np.linspace(0, np.pi / 2, fade)[:, None]
    body = a[s:e].copy()
    body[:fade] = a[e:e + fade] * np.cos(t) + a[s:s + fade] * np.sin(t)
    print(os.path.basename(path), f"반복 {len(body) / rate:.1f}초, 이음매 유사도 {score:.2f}")
    sf.write(f"{out}/tmp.wav", body, rate)


for name in ("main", "final", "lobby", "race"):
    loop(f"{music}/{name}.wav")
    encode(f"{out}/tmp.wav", name, "128k")
os.remove(f"{out}/tmp.wav")
