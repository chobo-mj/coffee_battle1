"""생성 원본 PNG(마젠타 배경)를 투명 처리해 게임용 WebP 아틀라스로 묶는다.
사용법: python build.py <원본 폴더> <wwwroot/assets>   (필요: pillow, numpy, scipy)"""
import json, sys
import numpy as np
from PIL import Image
from scipy import ndimage

src, out = sys.argv[1], sys.argv[2]
SKINS = "cat bear rabbit penguin dog frog chick panda fox hamster".split()


def key(name):
    """가장자리와 이어진 마젠타(그림자 포함)를 지우고 경계의 분홍 번짐을 없앤다."""
    a = np.asarray(Image.open(f"{src}/{name}.png").convert("RGB")).astype(np.float32)
    r, g, b = a[..., 0], a[..., 1], a[..., 2]
    magenta = (np.minimum(r, b) - g) / np.maximum(np.maximum(r, b), 1)   # 0..1
    mask = (magenta > .45) & (np.abs(r - b) < 90)
    lab, n = ndimage.label(mask)
    edge = np.unique(np.concatenate([lab[0], lab[-1], lab[:, 0], lab[:, -1]]))
    sizes = ndimage.sum(mask, lab, range(n + 1))
    keep = [i for i in range(1, n + 1) if i in edge or sizes[i] > 60]
    bg = np.isin(lab, keep)
    near = ndimage.binary_dilation(bg, iterations=3) & ~bg
    alpha = np.where(bg, 0, 1.0)
    alpha[near] = np.clip(1 - magenta[near] / .6, 0, 1)
    spill = near & (magenta > .02)
    lim = g[spill] + 20
    a[..., 0][spill] = np.minimum(r[spill], np.maximum(lim, 60))
    a[..., 2][spill] = np.minimum(b[spill], lim)
    im = Image.fromarray(np.dstack([a, alpha * 255]).clip(0, 255).astype(np.uint8), "RGBA")
    # 본체와 떨어진 작은 얼룩 제거
    lab, n = ndimage.label(alpha > .5)
    if n > 1:
        s = ndimage.sum(alpha > .5, lab, range(1, n + 1))
        drop = np.isin(lab, [i + 1 for i in range(n) if s[i] < 40])
        arr = np.array(im); arr[drop] = 0; im = Image.fromarray(arr, "RGBA")
    return im


def small(im, size):
    """미리 곱한 알파로 줄여 테두리가 지저분해지지 않게 한다."""
    return im.convert("RGBa").resize(size, Image.LANCZOS).convert("RGBA")


def tight(im, box):
    im = im.crop(im.getchannel("A").point(lambda v: 255 if v > 20 else 0).getbbox())
    k = min(box / im.width, box / im.height)
    return small(im, (max(1, round(im.width * k)), max(1, round(im.height * k))))


frames = {}
CELL = 112
for s in SKINS:
    base = key(f"{s}_a")
    bb = base.getchannel("A").point(lambda v: 255 if v > 20 else 0).getbbox()
    k = (CELL - 4) / (bb[3] - bb[1]) * base.width          # 원본 폭 대비 배율
    for pose in ("a", "r1", "h", "k"):
        im = key(f"{s}_{pose}")
        b = im.getchannel("A").point(lambda v: 255 if v > 20 else 0).getbbox()
        im = im.crop(b)
        z = k / Image.open(f"{src}/{s}_{pose}.png").width
        z = min(z, (CELL - 2) / im.width, (CELL - 2) / im.height)
        im = small(im, (round(im.width * z), round(im.height * z)))
        cell = Image.new("RGBA", (CELL, CELL))
        cell.paste(im, ((CELL - im.width) // 2, CELL - 1 - im.height))   # 발 위치를 맞춘다
        frames[f"{s}_{pose}"] = cell

for name, box in dict(meteor=150, boom2=190, pow=150, star=36, target=128, wind=120, cup=150, heart=48, bean=40, robot=36).items():
    frames[name] = tight(key(name), box)
bolt = key("bolt")
frames["bolt"] = small(bolt.crop((bolt.getchannel("A").getbbox()[0], 0, bolt.getchannel("A").getbbox()[2], bolt.height)), (60, 200))
for name in ("hot2", "crack", "tile1", "tile2"):
    im = Image.open(f"{src}/{name}.png").convert("RGBA")
    d = im.width // 64   # 가장자리 여백을 잘라 타일이 빈틈없이 맞물리게 한다
    frames[name] = im.crop((d, d, im.width - d, im.height - d)).resize((120, 120), Image.LANCZOS)
# 체스판 대비를 낮춰 예고 표시가 잘 보이게 한다.
frames["tile2"] = Image.blend(frames["tile1"], frames["tile2"], .55)
# 검은 배경의 빛은 밝기를 투명도로 바꾼다.
b = np.asarray(Image.open(f"{src}/beam.png").convert("RGB")).astype(np.float32)
row = b[:, :b.shape[1] // 8].mean(1, keepdims=True).repeat(120, 1)
al = row.max(2)
lit = np.where(al[:, 0] > 40)[0]
row, al = row[lit[0]:lit[-1] + 1], al[lit[0]:lit[-1] + 1]
al = np.clip((al - 40) * 255 / 215, 0, 255)
rgb = row / np.maximum(row.max(2, keepdims=True), 1) * 255
frames["beam"] = small(Image.fromarray(np.dstack([rgb, al]).clip(0, 255).astype(np.uint8), "RGBA"), (120, 48))


def pack(frames, W, name):
    x, y, h, m = 0, 0, 0, {}
    order = sorted(frames, key=lambda n: -frames[n].height)
    pos = {}
    for n in order:
        im = frames[n]
        if x + im.width + 2 > W: x, y, h = 0, y + h + 2, 0
        pos[n] = (x, y); x += im.width + 2; h = max(h, im.height)
    atlas = Image.new("RGBA", (W, y + h))
    for n in order:
        atlas.paste(frames[n], pos[n]); m[n] = [*pos[n], *frames[n].size]
    atlas.save(f"{out}/{name}.webp", quality=84, alpha_quality=90, method=6)
    json.dump(m, open(f"{out}/{name}.json", "w"), separators=(",", ":"))


pack(frames, 1232, "atlas")

# 말도 안 되는 경마: 탈것(v_)과 아이템·장애물(i_). 경마를 할 때만 받는다.
race = {f"v_{k}": tight(key(f"v_{k}"), 220) for k in "chair snail robot duck banana horse cart toilet carpet dog washer bed stroller rocket fish ostrich".split()}
race["v_stroller"] = race["v_stroller"].transpose(Image.FLIP_LEFT_RIGHT)
race |= {f"i_{k}": tight(key(f"i_{k}"), 130) for k in "espresso coldbrew umbrella teleport ice meeting fog swap box cone ufo".split()}
race["i_cheer"] = tight(key("i_cheer2"), 130)
pack(race, 1232, "race")
Image.open(f"{src}/r_bg.png").convert("RGB").save(f"{out}/race-bg.webp", quality=76, method=6)

Image.open(f"{src}/hero.png").convert("RGB").save(f"{out}/hero.webp", quality=74, method=6)
# 이음매가 보이지 않도록 네 귀퉁이를 섞어 반복 가능한 무늬로 만든다.
c = np.asarray(Image.open(f"{src}/coffee2.png").convert("RGB").resize((320, 320), Image.LANCZOS)).astype(np.float32)
c = (c.mean((0, 1)) + (c - c.mean((0, 1))) * .3) * .82   # 캐릭터보다 눈에 띄지 않게
n, f = 256, 64
t = np.linspace(0, 1, f)[None, :, None]
c = np.concatenate([c[:, n:n + f] * (1 - t) + c[:, :f] * t, c[:, f:n]], 1)
t = t.transpose(1, 0, 2)
c = np.concatenate([c[n:n + f] * (1 - t) + c[:f] * t, c[f:n]], 0)
Image.fromarray(c.astype(np.uint8)).save(f"{out}/coffee.webp", quality=70, method=6)
small(frames["cup"], (64, round(64 * frames["cup"].height / frames["cup"].width))).save(f"{out}/icon.webp", quality=85)
