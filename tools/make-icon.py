"""Draws the Carry-on Editor icon: a cream fountain pen nib over woodland camo in a rounded tile.

python3 tools/make-icon.py            writes src/CarryOnEditor/app.ico
python3 tools/make-icon.py out.png    also writes a 512px preview
"""
import math, os, random, sys
from PIL import Image, ImageDraw, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
ICO = os.path.join(HERE, '..', 'src', 'CarryOnEditor', 'app.ico')
N = 1024  # drawing size

FOREST = (34, 70, 42)
CAMO = [(52, 74, 40), (107, 89, 59), (128, 135, 88), (33, 40, 28)]
CREAM = (247, 239, 220)
BRASS = (201, 160, 82)
INK = (30, 38, 30)


def rounded_mask(size, radius):
    m = Image.new('L', (size, size), 0)
    ImageDraw.Draw(m).rounded_rectangle([0, 0, size - 1, size - 1], radius=radius, fill=255)
    return m


def camo(size, seed=1944, blobs=True):
    im = Image.new('RGB', (size, size), (86, 107, 62))
    if not blobs:
        return Image.new('RGB', (size, size), FOREST)
    d = ImageDraw.Draw(im)
    rnd = random.Random(seed)
    for i in range(70):
        cx, cy = rnd.uniform(-0.1, 1.1) * size, rnd.uniform(-0.1, 1.1) * size
        r = rnd.uniform(0.06, 0.16) * size
        pts = []
        for k in range(9):
            a = 2 * math.pi * k / 9
            rr = r * rnd.uniform(0.6, 1.25)
            pts.append((cx + math.cos(a) * rr * 1.5, cy + math.sin(a) * rr))
        d.polygon(pts, fill=CAMO[i % 4])
    im = im.filter(ImageFilter.GaussianBlur(size / 160))
    # darken toward the edges so the nib stands out
    shade = Image.new('L', (size, size), 0)
    sd = ImageDraw.Draw(shade)
    for i in range(40):
        f = i / 40
        sd.ellipse([-size * 0.25 + f * size * 0.3, -size * 0.25 + f * size * 0.3, size * 1.25 - f * size * 0.3, size * 1.25 - f * size * 0.3], fill=int(150 * (1 - f)))
    dark = Image.new('RGB', (size, size), (16, 26, 18))
    return Image.composite(dark, im, shade.filter(ImageFilter.GaussianBlur(size / 20)).point(lambda v: int(v * 0.75)))


def quad(p0, p1, p2, n=24):
    return [((1 - t) ** 2 * p0[0] + 2 * (1 - t) * t * p1[0] + t * t * p2[0], (1 - t) ** 2 * p0[1] + 2 * (1 - t) * t * p1[1] + t * t * p2[1]) for t in [i / n for i in range(n + 1)]]


def nib(size, simple=False):
    """A fountain pen nib pointing down, on a transparent layer, then tilted like it's writing."""
    s = size
    layer = Image.new('RGBA', (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    cx = s / 2
    w = s * (0.22 if not simple else 0.27)    # half width at the shoulder
    top, shoulder, tip = s * 0.20, s * 0.42, s * 0.86
    left = [(cx - w * 0.82, top)] + quad((cx - w, shoulder - s * 0.10), (cx - w * 1.02, shoulder + s * 0.06), (cx - w * 0.55, s * 0.68))[1:] + quad((cx - w * 0.55, s * 0.68), (cx - w * 0.12, s * 0.82), (cx, tip))[1:]
    right = [(2 * cx - x, y) for x, y in reversed(left)]
    body = left + right
    d.polygon(body, fill=CREAM)
    # brass collar
    cw = w * 0.86
    d.rounded_rectangle([cx - cw, s * 0.115, cx + cw, top + s * 0.035], radius=s * 0.02, fill=BRASS)
    if not simple:
        d.line([(cx - cw, s * 0.16), (cx + cw, s * 0.16)], fill=(168, 128, 60), width=max(1, int(s * 0.008)))
        # soft side shading
        shade = Image.new('L', (s, s), 0)
        ImageDraw.Draw(shade).polygon([(cx, top)] + [p for p in right] + [(cx, tip)], fill=40)
        layer = Image.composite(Image.new('RGBA', (s, s), (120, 100, 70, 255)), layer, Image.composite(shade, Image.new('L', (s, s), 0), layer.split()[3]))
        d = ImageDraw.Draw(layer)
    # breather hole and slit
    hr = s * (0.045 if not simple else 0.06)
    hy = s * 0.47
    d.ellipse([cx - hr, hy - hr, cx + hr, hy + hr], fill=INK)
    d.line([(cx, hy), (cx, tip - s * 0.012)], fill=INK, width=max(2, int(s * (0.018 if not simple else 0.035))))
    if not simple:
        # a little ink at the tip
        d.ellipse([cx - s * 0.018, tip - s * 0.02, cx + s * 0.018, tip + s * 0.016], fill=INK)
    return layer.rotate(-38, resample=Image.BICUBIC, center=(s / 2, s / 2))


def tile(px):
    simple = px <= 32
    big = N
    radius = int(big * 0.22)
    bg = camo(big, blobs=not simple)
    art = bg.convert('RGBA')
    n = nib(big, simple)
    if not simple:
        sh = Image.new('RGBA', (big, big), (0, 0, 0, 0))
        alpha = n.split()[3].filter(ImageFilter.GaussianBlur(big / 45)).point(lambda v: int(v * 0.6))
        sh.putalpha(alpha)
        black = Image.new('RGBA', (big, big), (0, 0, 0, 255)); black.putalpha(alpha)
        art.alpha_composite(black, (int(big * 0.02), int(big * 0.035)))
    art.alpha_composite(n)
    # thin light edge
    edge = Image.new('RGBA', (big, big), (0, 0, 0, 0))
    ImageDraw.Draw(edge).rounded_rectangle([3, 3, big - 4, big - 4], radius=radius, outline=(190, 200, 160, 120), width=int(big * 0.012))
    art.alpha_composite(edge)
    art.putalpha(rounded_mask(big, radius))
    return art.resize((px, px), Image.LANCZOS)


def main():
    sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
    images = [tile(p) for p in sizes]
    # small sizes as plain bitmaps (works everywhere in Windows), 256 as PNG
    images[-1].save(ICO, format='ICO', sizes=[(p, p) for p in sizes], append_images=images[:-1], bitmap_format='bmp')
    tile(256).resize((128, 128), Image.LANCZOS).save(os.path.join(os.path.dirname(ICO), 'mark.png'))
    print('wrote', os.path.normpath(ICO))
    if len(sys.argv) > 1:
        tile(512).save(sys.argv[1])
        sheet = Image.new('RGBA', (16 + 24 + 32 + 48 + 64 + 256 + 7 * 24, 300), (255, 255, 255, 255))
        x = 24
        for p in [16, 24, 32, 48, 64, 256]:
            sheet.alpha_composite(images[sizes.index(p)], (x, 150 - p // 2)); x += p + 24
        sheet.save(sys.argv[1].replace('.png', '-sizes.png'))


if __name__ == '__main__':
    main()
