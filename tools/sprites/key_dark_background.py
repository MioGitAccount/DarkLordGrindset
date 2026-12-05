"""Make the flat dark background of cut icons transparent (in place).

ChatGPT icon sheets paint each icon on a near-black cell. This keys out the background colour
(taken from the icon's border) where it is connected to the border, with a soft ramp so glows fade
out instead of ending in a hard edge. Dark parts inside the icon (shadows, eye sockets) are kept.

    python tools/sprites/key_dark_background.py images/ui/stats/*.png
"""
import sys
from collections import deque

import numpy as np
from PIL import Image

SOLID = 85     # colour distance from the background at which a pixel is fully opaque
FADE_START = 24  # below this distance a border-connected pixel is fully transparent


def key(path):
    img = np.asarray(Image.open(path).convert("RGB")).astype(np.float32)
    h, w, _ = img.shape
    border = np.concatenate([img[0], img[-1], img[:, 0], img[:, -1]])
    bg = np.median(border, axis=0)
    dist = np.abs(img - bg).max(axis=2)

    # Flood from the border through pixels that are not clearly part of the icon
    reach = np.zeros((h, w), bool)
    queue = deque()
    for y in range(h):
        for x in (0, w - 1):
            queue.append((y, x))
    for x in range(w):
        for y in (0, h - 1):
            queue.append((y, x))
    while queue:
        y, x = queue.popleft()
        if reach[y, x] or dist[y, x] >= SOLID:
            continue
        reach[y, x] = True
        for ny, nx in ((y + 1, x), (y - 1, x), (y, x + 1), (y, x - 1)):
            if 0 <= ny < h and 0 <= nx < w and not reach[ny, nx]:
                queue.append((ny, nx))

    ramp = np.clip((dist - FADE_START) / (SOLID - FADE_START), 0, 1)
    alpha = np.where(reach, ramp, 1.0)
    # Un-blend the background from the soft pixels so glows keep their colour
    a = np.maximum(alpha, 1e-3)[..., None]
    rgb = np.clip((img - bg * (1 - a)) / a, 0, 255)
    out = np.dstack([rgb, alpha * 255]).astype(np.uint8)
    Image.fromarray(out, "RGBA").save(path)


if __name__ == "__main__":
    for p in sys.argv[1:]:
        key(p)
        print("keyed", p)
