"""python -I tools/make_icon.py
Draws release/icon.png (256x256) with code alone: a stack of six silver bars."""
import os
from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
K = 4
N = 256 * K
im = Image.new("RGB", (N, N), (13, 16, 20))
d = ImageDraw.Draw(im)
for i in range(0, N, 32 * K):
    d.line([(i, 0), (i, N)], fill=(24, 30, 37), width=K)
    d.line([(0, i), (N, i)], fill=(24, 30, 37), width=K)

def bar(cx, cy, w=70, h=34):
    """A cast bar seen from the front: narrower on top, a lit top face."""
    t = 12
    body = [(cx - w / 2, cy + h / 2), (cx + w / 2, cy + h / 2), (cx + w / 2 - t, cy - h / 2), (cx - w / 2 + t, cy - h / 2)]
    d.polygon([(x * K, y * K) for x, y in body], fill=(168, 174, 182), outline=(92, 98, 108))
    d.polygon([(x * K, y * K) for x, y in [(cx - w / 2 + t, cy - h / 2), (cx + w / 2 - t, cy - h / 2), (cx + w / 2 - t - 4, cy - h / 2 + 7), (cx - w / 2 + t + 4, cy - h / 2 + 7)]], fill=(226, 230, 236))
    d.line([((cx - w / 2 + t + 8) * K, (cy + 4) * K), ((cx + w / 2 - t - 8) * K, (cy + 4) * K)], fill=(140, 146, 156), width=2 * K)

for x in (58, 128, 198):
    bar(x, 172)
for x in (93, 163):
    bar(x, 136)
bar(128, 100)
im = im.resize((256, 256), Image.LANCZOS)
im.save(os.path.join(ROOT, "release", "icon.png"))
print("release/icon.png")
