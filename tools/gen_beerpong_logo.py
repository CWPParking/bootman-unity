"""Generates Resources/Art/beerpong-felt-logo.png: the cream "THE BOOTMAN" mark printed on the beer-pong felt
(laurel wreath, lettering and a work-boot silhouette). Original art; transparent background.
Usage: python3 tools/gen_beerpong_logo.py <output.png>"""
import math, sys
from PIL import Image, ImageDraw, ImageFont

W, H, SS = 1024, 512, 3
INK = (236, 220, 170, 255)
img = Image.new("RGBA", (W * SS, H * SS), (0, 0, 0, 0))
d = ImageDraw.Draw(img)
S = lambda v: int(round(v * SS))
serif = "/usr/share/fonts/truetype/dejavu/DejaVuSerif-Bold.ttf"

def text(cx, cy, s, size, spacing=0):
    f = ImageFont.truetype(serif, S(size))
    widths = [d.textlength(ch, font=f) for ch in s]
    total = sum(widths) + S(spacing) * (len(s) - 1)
    x = S(cx) - total / 2
    for ch, w in zip(s, widths):
        d.text((x, S(cy)), ch, font=f, fill=INK, anchor="lm")
        x += w + S(spacing)

def leaf(cx, cy, ang, ln, wd):
    pts = []
    for i in range(25):
        t = i / 24 * 2 * math.pi
        x, y = math.cos(t) * ln / 2, math.sin(t) * wd / 2 * (1 - .35 * math.cos(t))
        pts.append((S(cx + x * math.cos(ang) - y * math.sin(ang)), S(cy + x * math.sin(ang) + y * math.cos(ang))))
    d.polygon(pts, fill=INK)

def wreath(sign):
    cx, cy, rx, ry = 512, 250, 400, 190
    prev = None
    for i in range(13):
        a = math.radians(205 - i * 9.5)          # from lower centre-side up the outside
        x, y = cx + sign * -math.cos(a) * rx * -1, cy - math.sin(a) * ry
        x = cx + sign * (math.cos(math.radians(-70 + i * 11)) * rx)
        y = cy - math.sin(math.radians(-70 + i * 11)) * ry
        if prev: d.line([S(prev[0]), S(prev[1]), S(x), S(y)], fill=INK, width=S(5))
        tang = math.atan2(-(math.cos(math.radians(-70 + i * 11)) * ry), -sign * math.sin(math.radians(-70 + i * 11)) * rx)
        size = 46 - i * 1.6
        for side in (-1, 1):
            la = tang + side * .75
            leaf(x + math.cos(la) * size * .5, y + math.sin(la) * size * .5, la, size, size * .36)
        prev = (x, y)

wreath(1); wreath(-1)
text(512, 120, "THE", 54, 14)
text(512, 215, "BOOTMAN", 104, 6)
d.rectangle([S(330), S(282), S(694), S(288)], fill=INK)

# Work boot silhouette (side view, toe to the right)
bx, by, k = 430, 300, 1.0
boot = [(18, 0), (78, 0), (80, 62), (112, 78), (150, 88), (164, 104), (164, 122), (0, 122), (0, 104), (14, 96), (22, 60)]
d.polygon([(S(bx + x * k), S(by + y * k)) for x, y in boot], fill=INK)
d.rectangle([S(bx - 4), S(by + 126), S(bx + 168), S(by + 138)], fill=INK)        # sole
d.rectangle([S(bx - 4), S(by + 138), S(bx + 46), S(by + 150)], fill=INK)         # heel
for i in range(3):                                                                # lace marks cut out
    y = by + 22 + i * 16
    d.line([S(bx + 58), S(y), S(bx + 80), S(y + 4)], fill=(0, 0, 0, 0), width=S(4))

out = img.resize((W, H), Image.LANCZOS)
out.save(sys.argv[1])
