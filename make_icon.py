#!/usr/bin/env python3
"""音频格式转换图标:渐变圆角方块 + 白色声波条 + 环绕转换箭头。"""
from PIL import Image, ImageDraw, ImageFilter
import math

S = 1024
img = Image.new("RGBA", (S, S), (0, 0, 0, 0))

# diagonal gradient indigo -> violet -> cyan
grad = Image.new("RGBA", (S, S))
px = grad.load()
c1 = (79, 70, 229)    # indigo
c2 = (147, 51, 234)   # violet
c3 = (6, 182, 212)    # cyan
for y in range(S):
    for x in range(S):
        t = (x + y) / (2 * S)
        if t < 0.5:
            k = t * 2
            r = int(c1[0] + (c2[0] - c1[0]) * k)
            g = int(c1[1] + (c2[1] - c1[1]) * k)
            b = int(c1[2] + (c2[2] - c1[2]) * k)
        else:
            k = (t - 0.5) * 2
            r = int(c2[0] + (c3[0] - c2[0]) * k)
            g = int(c2[1] + (c3[1] - c2[1]) * k)
            b = int(c2[2] + (c3[2] - c2[2]) * k)
        px[x, y] = (r, g, b, 255)

mask = Image.new("L", (S, S), 0)
md = ImageDraw.Draw(mask)
md.rounded_rectangle([24, 24, S - 24, S - 24], radius=225, fill=255)
img.paste(grad, (0, 0), mask)

d = ImageDraw.Draw(img)
# soft top highlight
hl = Image.new("RGBA", (S, S), (0, 0, 0, 0))
hd = ImageDraw.Draw(hl)
hd.ellipse([-200, -520, S + 200, 380], fill=(255, 255, 255, 40))
hl = hl.filter(ImageFilter.GaussianBlur(60))
img = Image.alpha_composite(img, Image.composite(hl, Image.new("RGBA", (S, S), (0, 0, 0, 0)), mask))
d = ImageDraw.Draw(img)

cx = cy = S // 2

# circular conversion arrows (two arcs with arrowheads), behind waveform
R = 330
W = 54
for start, end in [(-58, 118), (122, 298)]:
    d.arc([cx - R, cy - R, cx + R, cy + R], start=start, end=end,
          fill=(255, 255, 255, 235), width=W)
    # arrowhead at end angle
    a = math.radians(end)
    ex, ey = cx + R * math.cos(a), cy + R * math.sin(a)
    # tangent direction (direction of travel)
    tx, ty = -math.sin(a), math.cos(a)
    # normal
    nx, ny = math.cos(a), math.sin(a)
    tip = (ex + tx * 92, ey + ty * 92)
    b1 = (ex - tx * 30 + nx * 78, ey - ty * 30 + ny * 78)
    b2 = (ex - tx * 30 - nx * 78, ey - ty * 30 - ny * 78)
    d.polygon([tip, b1, b2], fill=(255, 255, 255, 255))

# waveform bars center
heights = [150, 300, 430, 300, 150]
bw = 72
gap = 46
total = len(heights) * bw + (len(heights) - 1) * gap
x = cx - total // 2
for h in heights:
    d.rounded_rectangle([x, cy - h // 2, x + bw, cy + h // 2], radius=bw // 2,
                        fill=(255, 255, 255, 255))
    x += bw + gap

img.save("/home/hatch/workspace/audio-convert-app/src/AudioConvert/icon.png")
sizes = [(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)]
img.save("/home/hatch/workspace/audio-convert-app/src/AudioConvert/app.ico", sizes=sizes)
# preview on dark + light
prev = Image.new("RGBA", (700, 340), (24, 26, 34, 255))
prev.paste(img.resize((300, 300)), (20, 20), img.resize((300, 300)))
small = img.resize((64, 64))
prev.paste(small, (380, 130), small)
tiny = img.resize((32, 32))
prev.paste(tiny, (500, 146), tiny)
prev.convert("RGB").save("/tmp/icon-preview.png")
print("ok")
