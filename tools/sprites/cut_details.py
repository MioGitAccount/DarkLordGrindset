# Cuts a sheet of small ground details (one flat background colour: white, magenta, grey...)
# into images/map_details/<set>_<NN>.png, numbered in reading order (top row first, left to right).
# The background colour is taken from the corners and removed from the soft edges too, so no
# white or pink fringe is left. Each sprite is trimmed and scaled to at most MAX px.
#
#   python tools/sprites/cut_details.py <sheet> <set> [count] [max px]
#
# What each numbered sprite is (and how big it is drawn) lives in game/map/render/DetailCatalog.cs.
# Then reimport in Godot with mipmaps on.
import os, sys
import numpy as np
from scipy import ndimage
from PIL import Image, ImageFilter

OUT = 'images/map_details'
MAX = 192
REGION = 10
KEY_LOW, KEY_HIGH = 6, 40
MIN_BLOB = 0.001


def background(a):
    corners = np.concatenate([a[:8, :8], a[:8, -8:], a[-8:, :8], a[-8:, -8:]]).reshape(-1, 3)
    return np.median(corners, axis=0)


def key(a, bg):
    d = np.abs(a.astype(int) - bg).max(axis=2).astype(np.uint8)
    d = np.array(Image.fromarray(d).filter(ImageFilter.MedianFilter(3)))
    labels, _ = ndimage.label(d < REGION)
    border = np.unique(np.concatenate([labels[0], labels[-1], labels[:, 0], labels[:, -1]]))
    outside = np.isin(labels, border[border > 0])
    # Gaps of background enclosed inside an object (between branches, under palm leaves)
    sizes = ndimage.sum(np.ones_like(d), labels, index=np.arange(labels.max() + 1))
    tight = d < 4
    holes = (labels > 0) & ~outside & (sizes[labels] > 40) & tight
    outside = ndimage.binary_dilation(outside | holes, iterations=1)
    ramp = np.clip((d.astype(float) - KEY_LOW) / (KEY_HIGH - KEY_LOW), 0, 1)
    alpha = np.where(outside, ramp, 1.0)
    # Remove the background showing through soft edges: c = a*fg + (1-a)*bg
    safe = np.maximum(alpha, 0.05)[..., None]
    fg = np.clip((a.astype(float) - (1 - safe) * bg) / safe, 0, 255)
    rgb = np.where(alpha[..., None] < 1, fg, a.astype(float))
    if bg[0] > 150 and bg[2] > 150 and bg[1] < 100:
        # Magenta background: ChatGPT tints everything near it pink, take that tint back out
        spill = np.clip(np.minimum(rgb[..., 0], rgb[..., 2]) - rgb[..., 1], 0, None)
        rgb[..., 0] -= spill
        rgb[..., 2] -= spill
    return np.dstack([rgb, alpha * 255]).astype(np.uint8)


def main():
    sheet_path, name = sys.argv[1], sys.argv[2]
    expected = int(sys.argv[3]) if len(sys.argv) > 3 else None
    biggest = int(sys.argv[4]) if len(sys.argv) > 4 else MAX
    a = np.array(Image.open(sheet_path).convert('RGB'))
    rgba = key(a, background(a))
    alpha = rgba[..., 3]
    labels, _ = ndimage.label(ndimage.binary_dilation(alpha > 60, iterations=14))
    blobs = [(sl, i) for i, sl in enumerate(ndimage.find_objects(labels), 1)
             if (labels[sl] == i).sum() >= MIN_BLOB * alpha.size]
    if expected:
        if len(blobs) < expected:
            sys.exit(f'found {len(blobs)} objects, expected {expected}')
        blobs = sorted(blobs, key=lambda b: -(labels[b[0]] == b[1]).sum())[:expected]
    blobs.sort(key=lambda b: (b[0][0].start + b[0][0].stop) / 2)
    rows, row = [], []
    for b in blobs:
        cy = (b[0][0].start + b[0][0].stop) / 2
        if row and cy - (row[0][0][0].start + row[0][0][0].stop) / 2 > a.shape[0] * 0.12:
            rows.append(row); row = []
        row.append(b)
    rows.append(row)
    ordered = [b for r in rows for b in sorted(r, key=lambda b: b[0][1].start)]

    os.makedirs(OUT, exist_ok=True)
    for n, (sl, i) in enumerate(ordered):
        crop = rgba[sl].copy()
        crop[..., 3] = np.where(labels[sl] == i, crop[..., 3], 0)
        im = Image.fromarray(crop, 'RGBA')
        im = im.crop(im.getchannel('A').point(lambda v: 255 if v > 24 else 0).getbbox())
        s = min(1.0, biggest / max(im.size))
        if s < 1:
            im = im.resize((max(1, round(im.width * s)), max(1, round(im.height * s))), Image.LANCZOS)
        path = os.path.join(OUT, f'{name}_{n:02d}.png')
        im.save(path)
        print(f'{path}: {im.size}')


main()
