#!/usr/bin/env python3
"""Draws the camo pictures the Windows setup program uses (installer/welcome.bmp and
installer/header.bmp). Needs Pillow: python3 -m pip install pillow"""
import math, os, random
from PIL import Image, ImageDraw, ImageFont

BASE = (86, 107, 62)
SHADES = [(52, 74, 40), (107, 89, 59), (128, 135, 88), (33, 40, 28)]

def camo(w, h, seed=1944):
    im = Image.new('RGB', (w, h), BASE)
    d = ImageDraw.Draw(im)
    rnd = random.Random(seed)
    for i in range(int(w * h / 600)):
        cx, cy = rnd.randint(-30, w + 30), rnd.randint(-30, h + 30)
        r = rnd.randint(8, 30)
        pts = []
        for k in range(8):
            a = 2 * math.pi * k / 8
            rr = r * (0.55 + rnd.random() * 0.7)
            pts.append((cx + math.cos(a) * rr * 1.6, cy + math.sin(a) * rr))
        d.polygon(pts, fill=SHADES[i % len(SHADES)])
    return im

def font(size, bold=True):
    for p in ['/usr/share/fonts/truetype/dejavu/DejaVuSerif-Bold.ttf', 'C:/Windows/Fonts/georgiab.ttf']:
        if os.path.exists(p):
            return ImageFont.truetype(p, size)
    return ImageFont.load_default()

here = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'installer')
# Welcome and finish page picture: 164 x 314
w = camo(164, 314)
ov = Image.new('RGBA', w.size, (0, 0, 0, 0)); od = ImageDraw.Draw(ov)
od.rectangle([0, 96, 164, 226], fill=(20, 36, 24, 210))
w = Image.alpha_composite(w.convert('RGBA'), ov).convert('RGB')
d = ImageDraw.Draw(w)
for i, line in enumerate(['Carry On', 'Editor']):
    f = font(26)
    tw = d.textlength(line, font=f)
    d.text(((164 - tw) / 2, 112 + i * 40), line, font=f, fill=(255, 255, 255))
w.save(os.path.join(here, 'welcome.bmp'))
# Header picture: 150 x 57
camo(150, 57, seed=7).save(os.path.join(here, 'header.bmp'))
print('wrote welcome.bmp and header.bmp')
