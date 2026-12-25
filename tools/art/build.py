"""생성 원본 PNG(마젠타 배경)를 투명 처리해 게임용 WebP 아틀라스로 묶는다.
사용법: python build.py <원본 폴더> <wwwroot/assets>   (필요: pillow, numpy, scipy)"""
import json, sys
import numpy as np
from PIL import Image, ImageDraw
from scipy import ndimage

src, out = sys.argv[1], sys.argv[2]
SKINS = "cat bear rabbit penguin dog frog chick panda fox hamster pig lion koala sheep dino".split()
PROPS = "sprout ribbon flower party propeller egg duckling berry wizard donut".split()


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


def undress(im, green):
    """파란(펭귄·강아지는 초록) 옷을 회색 명암으로 바꾸고, 옷이 있는 자리를 나타내는 가림막을 돌려준다. 화면에서 여기에 색을 곱한다."""
    a = np.asarray(im).astype(np.float32)
    r, g, b = a[..., 0], a[..., 1], a[..., 2]
    main, rest = (g, np.maximum(r, b)) if green else (b, np.maximum(r, g))
    # 연두색 옷에 섞인 붉은 기는 조금 봐준다. 옷은 채도가 아주 높아 털이나 눈물과 겹치지 않는다.
    if green: rest = np.maximum(b, r * .95)
    cover = np.clip((main - rest) / np.maximum(main, 1) * 2.8 - .35, 0, 1) * np.clip((main - 70) / 60, 0, 1) * (a[..., 3] > 0)
    lab, n = ndimage.label(cover > .3)
    if n:
        size = ndimage.sum(cover > .3, lab, range(1, n + 1))
        cover[np.isin(lab, [i + 1 for i in range(n) if size[i] < size.max() * .02])] = 0
    top = np.percentile(main[cover > .8], 80)
    gray = np.clip(main / top, .0, 1) * 255
    for i in range(3): a[..., i] = a[..., i] * (1 - cover) + gray * cover
    return Image.fromarray(a.clip(0, 255).astype(np.uint8), "RGBA"), Image.fromarray((cover * 255).astype(np.uint8))


frames, clothes, heads = {}, {}, {}
CELL = 112
for s in SKINS:
    base = key(f"n_{s}_a")
    bb = base.getchannel("A").point(lambda v: 255 if v > 20 else 0).getbbox()
    k = (CELL - 4) / (bb[3] - bb[1]) * base.width          # 원본 폭 대비 배율
    for pose in ("a", "r1", "h", "k"):
        im, cover = undress(key(f"n_{s}_{pose}"), s in ("penguin", "dog"))
        b = im.getchannel("A").point(lambda v: 255 if v > 20 else 0).getbbox()
        im, cover = im.crop(b), cover.crop(b)
        z = k / Image.open(f"{src}/n_{s}_{pose}.png").width
        z = min(z, (CELL - 2) / im.width, (CELL - 2) / im.height)
        im = small(im, (round(im.width * z), round(im.height * z)))
        at = ((CELL - im.width) // 2, CELL - 1 - im.height)   # 발 위치를 맞춘다
        cell, mask = Image.new("RGBA", (CELL, CELL)), Image.new("L", (CELL, CELL))
        cell.paste(im, at); mask.paste(cover.resize(im.size, Image.LANCZOS), at)
        frames[f"{s}_{pose}"], clothes[f"{s}_{pose}"] = cell, mask
        # 머리 장식을 놓을 정수리: 윗부분의 가운데 열에서 처음 나오는 불투명한 점
        solid = np.asarray(cell.getchannel("A")) > 128
        rows = np.where(solid.any(1))[0]
        head = solid[rows[0]:rows[0] + int((rows[-1] - rows[0]) * .45)]
        hx = int(np.round(np.nonzero(head)[1].mean()))
        heads[f"{s}_{pose}"] = [round(hx / CELL, 3), round(float(np.argmax(solid[:, hx])) / CELL, 3)]
for p in PROPS: frames[f"p_{p}"] = tight(key(f"p_{p}"), 52)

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
        atlas.paste(frames[n], pos[n]); m[n] = [*pos[n], *frames[n].size, *heads.get(n, [])]
    atlas.save(f"{out}/{name}.webp", quality=84, alpha_quality=90, method=6)
    json.dump(m, open(f"{out}/{name}.json", "w"), separators=(",", ":"))
    return atlas.size, pos


size, pos = pack(frames, 1232, "atlas")
# 옷 자리만 담은 가림막. 색을 곱할 때 쓴다.
mask = Image.new("L", size)
for n, im in clothes.items(): mask.paste(im, pos[n])
sheet = Image.new("RGBA", size, "white"); sheet.putalpha(mask)
sheet.save(f"{out}/clothes.webp", quality=60, alpha_quality=80, method=6)

# 경마: 탈것(v_)과 아이템·장애물(i_). 경마를 할 때만 받는다.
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

# 프로그램 아이콘: 산호색 둥근 바탕 위의 왕관 쓴 커피잔. EXE용 app.ico와 웹 화면용 icon.webp.
cup = key("app"); cup = cup.crop(cup.getbbox())
icon = Image.new("RGBA", (1024, 1024))
ImageDraw.Draw(icon).rounded_rectangle((0, 0, 1023, 1023), 230, fill="#f2644b")
scale = 960 / max(cup.size)
cup = cup.resize((round(cup.width * scale), round(cup.height * scale)), Image.LANCZOS)
icon.alpha_composite(cup, ((1024 - cup.width) // 2, (1024 - cup.height) // 2))
icon.resize((128, 128), Image.LANCZOS).save(f"{out}/icon.webp", quality=90)
icon.resize((256, 256), Image.LANCZOS).save(f"{out}/../../app.ico", sizes=[(n, n) for n in (16, 20, 24, 32, 40, 48, 64, 128, 256)])
