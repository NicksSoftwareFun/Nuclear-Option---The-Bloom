# Map and HUD icon of a Skate flock: three rays in a wedge, white on clear, nose up.
from PIL import Image, ImageDraw
S = 4
def ray(d, x, y, k):
    # half outline: nose, wing front, tip, wing back, body, tail
    h = [(0, -34), (9, -27), (30, -12), (62, 10), (34, 8), (14, 20), (4, 28), (2.5, 62)]
    p = [(x + a * k, y + b * k) for a, b in h] + [(x - a * k, y + b * k) for a, b in reversed(h)]
    d.polygon([(a * S, b * S) for a, b in p], fill=255)
m = Image.new('L', (256 * S, 256 * S), 0)
d = ImageDraw.Draw(m)
for x, y, k in [(128, 58, 1.15), (66, 158, 1.02), (190, 158, 1.02)]:
    ray(d, x, y, k)
m = m.resize((256, 256), Image.LANCZOS)
im = Image.new('RGBA', (256, 256), (255, 255, 255, 0)); im.putalpha(m)
im.save('flock.png')
