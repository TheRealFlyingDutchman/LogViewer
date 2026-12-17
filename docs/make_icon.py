import sys, math, struct, io
from PIL import Image, ImageDraw, ImageFilter

S = 1024

def gradient(c1, c2):
    g = Image.new("RGB", (S, S)); px = g.load()
    for y in range(S):
        for x in range(0, S, 2):
            t = (x * 0.35 + y * 0.65) / S
            c = tuple(int(c1[i] + (c2[i] - c1[i]) * t) for i in range(3))
            px[x, y] = c; px[x + 1, y] = c
    return g

def shadow(layer, offset, blur, opacity):
    a = layer.split()[-1].point(lambda v: v * opacity // 255)
    sh = Image.new("RGBA", layer.size, (15, 23, 70, 0)); sh.putalpha(a)
    sh = sh.filter(ImageFilter.GaussianBlur(blur))
    base = Image.new("RGBA", layer.size, (0, 0, 0, 0)); base.paste(sh, offset, sh)
    return base

def draw(simple=False):
    # Hintergrund: Squircle, Indigo → Blau, oben ein Hauch Glanz
    mask = Image.new("L", (S, S), 0)
    m = int(S * 0.04)
    ImageDraw.Draw(mask).rounded_rectangle([m, m, S - m, S - m], radius=int(S * 0.24), fill=255)
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    img.paste(gradient((0x81, 0x8C, 0xF8), (0x25, 0x63, 0xEB)), (0, 0), mask)
    gloss = Image.new("RGBA", (S, S), (255, 255, 255, 0))
    gd = ImageDraw.Draw(gloss)
    gd.ellipse([-S * 0.3, -S * 0.75, S * 1.3, S * 0.42], fill=(255, 255, 255, 30))
    gloss = gloss.filter(ImageFilter.GaussianBlur(S * 0.06))
    gm = Image.new("L", (S, S), 0); gm.paste(mask)
    img.alpha_composite(Image.composite(gloss, Image.new("RGBA", (S, S), (0, 0, 0, 0)), gm))

    # Blatt mit Knick
    x0, y0, x1, y1 = S * 0.20, S * 0.15, S * 0.68, S * 0.81
    fold = S * 0.13
    page = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    pm = Image.new("L", (S, S), 0)
    pd = ImageDraw.Draw(pm)
    pd.rounded_rectangle([x0, y0, x1, y1], radius=S * 0.055, fill=255)
    pd.polygon([(x1 - fold, y0 - 2), (x1 + 2, y0 - 2), (x1 + 2, y0 + fold)], fill=0)
    page.paste((255, 255, 255, 255), (0, 0), pm)
    d = ImageDraw.Draw(page)
    d.polygon([(x1 - fold, y0), (x1 - fold + S * 0.012, y0 + fold - S * 0.012), (x1, y0 + fold)], fill=(0xC7, 0xD2, 0xFE, 255))
    d.rounded_rectangle([x1 - fold, y0, x1 - fold + S*0.03, y0 + fold], radius=S*0.015, fill=(0,0,0,0)) if False else None
    if not simple:
        h = S * 0.048
        lx = x0 + S * 0.07
        rows = [((0x94, 0xA3, 0xB8), S * 0.25), ((0x3B, 0x82, 0xF6), S * 0.19), ((0xF5, 0x9E, 0x0B), S * 0.23), ((0xEF, 0x44, 0x44), S * 0.15)]
        for i, (c, w) in enumerate(rows):
            y = y0 + S * 0.17 + i * S * 0.105
            d.ellipse([lx, y, lx + h, y + h], fill=c + (255,))
            bx = lx + h * 1.6
            d.rounded_rectangle([bx, y, bx + w, y + h], radius=h / 2, fill=(0xD5, 0xDC, 0xE6, 255))
    img.alpha_composite(shadow(page, (0, int(S * 0.02)), S * 0.03, 90))
    img.alpha_composite(page)

    # Lupe
    lens = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(lens)
    cx, cy, r = (S * 0.645, S * 0.625, S * 0.17) if not simple else (S * 0.62, S * 0.6, S * 0.2)
    ring = (0x1E, 0x1B, 0x4B, 255)
    hw = S * (0.085 if not simple else 0.11)
    ang = math.radians(45)
    hx0, hy0 = cx + r * math.cos(ang) * 0.9, cy + r * math.sin(ang) * 0.9
    hx1, hy1 = cx + (r + S * 0.15) * math.cos(ang), cy + (r + S * 0.15) * math.sin(ang)
    d.line([(hx0, hy0), (hx1, hy1)], fill=ring, width=int(hw))
    d.ellipse([hx1 - hw / 2, hy1 - hw / 2, hx1 + hw / 2, hy1 + hw / 2], fill=ring)
    d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=ring)
    ri = r * (0.72 if not simple else 0.66)
    d.ellipse([cx - ri, cy - ri, cx + ri, cy + ri], fill=(0xE0, 0xF2, 0xFE, 255))
    if not simple:
        d.arc([cx - ri * 0.72, cy - ri * 0.72, cx + ri * 0.72, cy + ri * 0.72], 195, 255, fill=(255, 255, 255, 255), width=int(S * 0.022))
    img.alpha_composite(shadow(lens, (0, int(S * 0.015)), S * 0.02, 120))
    img.alpha_composite(lens)
    return img

full, simple = draw(False), draw(True)
out_ico, out_png, out_sheet = sys.argv[1], sys.argv[2], sys.argv[3]

# ICO mit eigenen Bildern je Größe: klein = vereinfacht (ohne Zeilen), groß = volles Motiv
sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
frames = []
for sz in sizes:
    src = simple if sz <= 24 else full
    im = src.resize((sz, sz), Image.LANCZOS)
    buf = io.BytesIO(); im.save(buf, "PNG"); frames.append((sz, buf.getvalue()))
with open(out_ico, "wb") as f:
    f.write(struct.pack("<HHH", 0, 1, len(frames)))
    offset = 6 + 16 * len(frames)
    for sz, data in frames:
        f.write(struct.pack("<BBBBHHII", sz % 256, sz % 256, 0, 0, 1, 32, len(data), offset))
        offset += len(data)
    for _, data in frames:
        f.write(data)
full.resize((256, 256), Image.LANCZOS).save(out_png)

sheet = Image.new("RGBA", (760, 300), (244, 246, 249, 255))
sheet.alpha_composite(full.resize((256, 256), Image.LANCZOS), (20, 20))
x = 300
for sz in [64, 48, 32, 24, 16]:
    src = simple if sz <= 24 else full
    sheet.alpha_composite(src.resize((sz, sz), Image.LANCZOS), (x, 40))
    x += sz + 24
dark = Image.new("RGBA", (440, 110), (32, 32, 32, 255))
x = 20
for sz in [48, 32, 24, 16]:
    src = simple if sz <= 24 else full
    dark.alpha_composite(src.resize((sz, sz), Image.LANCZOS), (x, 30))
    x += sz + 30
sheet.alpha_composite(dark, (300, 170))
sheet.save(out_sheet)
