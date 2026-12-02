import os, sys
from PIL import Image, ImageDraw, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, ".probe", "rebrand")
OUT = os.path.join(ROOT, "docs", "images")
os.makedirs(OUT, exist_ok=True)

def load(name):
    return Image.open(os.path.join(SRC, name)).convert("RGBA")

# ---- 1. 直接搬运的离屏渲染图 ----
render = load("render-sheet.png")          # 1180x1480, 10 species + tint palette
render.save(os.path.join(OUT, "species.png"), optimize=True)

for src, dst in [("panel.png", "panel.png"),
                 ("panel_fish.png", "panel_fish.png"),
                 ("panel_all.png", "panel_all.png")]:
    load(src).save(os.path.join(OUT, dst), optimize=True)

load("light-test.png").convert("RGB").save(os.path.join(OUT, "light-bg.png"), optimize=True)

# ---- 2. Hero 横幅：从渲染图里自动裁鱼，贴到深色渐变背景 ----
BG = render.getpixel((1180 - 3, 1480 - 3))[:3]   # 取角落背景色
rgb = render.convert("RGB")
W, H = render.size

def diff(p, q):
    return abs(p[0]-q[0]) + abs(p[1]-q[1]) + abs(p[2]-q[2])

rows = []
for y0 in range(40, 900, 8):
    pass

# 用行扫描找出“有内容”的水平带（跳过标题与底部色板）
px = rgb.load()
content = []
for y in range(0, H):
    n = 0
    for x in range(200, W, 4):
        if diff(px[x, y], BG) > 24:
            n += 1
    content.append(n)

# 找连续的内容块
bands = []
inband = False
for y, n in enumerate(content):
    if n > 3 and not inband:
        inband = True; start = y
    elif n <= 3 and inband:
        inband = False
        if y - start > 12:
            bands.append((start, y))
if inband:
    bands.append((start, H))

# bands[0] 可能是标题行，保留前 6 个鱼种行
fish_bands = bands[1:7] if len(bands) > 7 else bands[:6]

def crop_fish(band):
    y0, y1 = band
    x0, x1 = 400, 1000
    mask = Image.new("L", (x1 - x0, y1 - y0), 0)
    mp = mask.load()
    for y in range(y0, y1):
        for x in range(x0, x1):
            if diff(px[x, y], BG) > 24:
                mp[x - x0, y - y0] = 255
    bbox = mask.getbbox()
    if not bbox:
        return None
    l, t, r, b = bbox
    return render.crop((x0 + l, y0 + t, x0 + r, y0 + b))

# ---- 背景渐变 ----
HW, HH = 1200, 420
hero = Image.new("RGBA", (HW, HH), (0, 0, 0, 255))
d = ImageDraw.Draw(hero)
top = (7, 16, 28); bottom = (12, 34, 52)
for y in range(HH):
    t = y / (HH - 1)
    d.line([(0, y), (HW, y)], fill=(int(top[0] + (bottom[0]-top[0])*t),
                                   int(top[1] + (bottom[1]-top[1])*t),
                                   int(top[2] + (bottom[2]-top[2])*t), 255))
# 光斑
glow = Image.new("RGBA", (HW, HH), (0, 0, 0, 0))
gd = ImageDraw.Draw(glow)
gd.ellipse([HW*0.55, -HH*0.6, HW*1.05, HH*0.75], fill=(34, 211, 238, 46))
gd.ellipse([-HW*0.25, HH*0.25, HW*0.45, HH*1.1], fill=(103, 232, 249, 26))
hero = Image.alpha_composite(hero, glow.filter(ImageFilter.GaussianBlur(60)))

# 波纹线
line = Image.new("RGBA", (HW, HH), (0, 0, 0, 0))
ld = ImageDraw.Draw(line)
for i in range(5):
    y = HH - 30 - i * 26
    ld.line([(0, y), (HW, y)], fill=(34, 211, 238, 10 + i * 5), width=1)
hero = Image.alpha_composite(hero, line)

# 贴鱼
plan = [(0.55, 60, 0.30, 1.0), (1.15, 150, 0.42, 0.85), (0.30, 250, 0.26, 0.95),
        (1.60, 300, 0.33, 0.80), (0.95, 360, 0.22, 0.75)]
fishes = [crop_fish(b) for b in fish_bands]
fishes = [f for f in fishes if f is not None]
for i, (fx, fy, fs, alpha) in enumerate(plan):
    if not fishes:
        break
    f = fishes[i % len(fishes)].copy()
    tw = int(HW * fs)
    th = max(1, int(f.height * tw / f.width))
    f = f.resize((tw, th), Image.LANCZOS)
    if alpha < 1.0:
        a = f.getchannel("A").point(lambda v: int(v * alpha))
        f.putalpha(a)
    hero.alpha_composite(f, (int(HW * fx) - tw // 2, fy))

hero.convert("RGB").save(os.path.join(OUT, "hero.png"), optimize=True)
print("hero size", hero.size, "fish", len(fishes), "bands", len(fish_bands))

# ---- 3. 汇总报告 ----
for n in ["hero.png", "species.png", "panel.png", "panel_fish.png", "panel_all.png", "light-bg.png"]:
    p = os.path.join(OUT, n)
    im = Image.open(p)
    print(n, im.size, os.path.getsize(p), "bytes")
