# Cuts a sheet of map objects painted on a flat dark background (used for snowy art, which a
# white background would eat into) into images/map_objects/<name>.png, standing on the bottom edge.
# Objects are found as separate blobs and named in reading order (top row first, left to right).
#
#   python tools/sprites/cut_map_sheet.py <sheet> <height> <name>[:height] [...] [--shared]
#
# <height> is the output height in px. With --shared every object gets the same scale (the
# tallest is <height>, the others are padded on top to <height>), like the mountain sets.
# Sources are copied to tools/sprites/source/map_objects/. Then reimport in Godot with mipmaps on.
import os, sys
import numpy as np
from scipy import ndimage
from PIL import Image, ImageFilter

OUT = 'images/map_objects'
SRC_COPY = 'tools/sprites/source/map_objects'
REGION = 7               # flood tolerance from the background colour (ChatGPT's flat fills vary by ~2)
KEY_LOW, KEY_HIGH = 4, 22  # largest per-channel difference: dark needles sit close to a dark grey bg
MIN_BLOB = 0.002         # blobs smaller than this share of the sheet are specks


def background(im):
    a = np.array(im)
    corners = np.concatenate([a[:8, :8], a[:8, -8:], a[-8:, :8], a[-8:, -8:]]).reshape(-1, 3)
    return tuple(int(v) for v in np.median(corners, axis=0))


def key(im, bg):
    # Largest per-channel difference, so a dark green that is as bright as the grey still counts
    d = np.abs(np.array(im).astype(int) - np.array(bg)).max(axis=2).astype(np.uint8)
    d = np.array(Image.fromarray(d).filter(ImageFilter.MedianFilter(3)))
    labels, _ = ndimage.label(d < REGION)
    border = np.unique(np.concatenate([labels[0], labels[-1], labels[:, 0], labels[:, -1]]))
    outside = np.isin(labels, border[border > 0])
    outside = ndimage.binary_dilation(outside, iterations=1)
    ramp = np.clip((d.astype(float) - KEY_LOW) / (KEY_HIGH - KEY_LOW), 0, 1) * 255
    alpha = np.where(outside, ramp, 255).astype(np.uint8)
    out = im.convert('RGBA')
    out.putalpha(Image.fromarray(alpha))
    return out


def main():
    args = [a for a in sys.argv[1:] if a != '--shared']
    shared = '--shared' in sys.argv
    sheet_path, height = args[0], int(args[1])
    # name or name:height (a height of its own, to match the object it is a version of)
    names = [a.split(':')[0] for a in args[2:]]
    heights = [int(a.split(':')[1]) if ':' in a else height for a in args[2:]]
    sheet = Image.open(sheet_path).convert('RGB')
    keyed = key(sheet, background(sheet))
    alpha = np.array(keyed.getchannel('A'))

    labels, count = ndimage.label(ndimage.binary_dilation(alpha > 60, iterations=10))
    blobs = []
    for i, sl in enumerate(ndimage.find_objects(labels), 1):
        size = (labels[sl] == i).sum()
        if size >= MIN_BLOB * alpha.size:
            blobs.append((sl, i))
    if len(blobs) < len(names):
        sys.exit(f'found {len(blobs)} objects, expected {len(names)}')
    # Extra blobs are loose bits (a stray twig, a fleck of snow): keep the biggest ones
    blobs = sorted(blobs, key=lambda b: -(labels[b[0]] == b[1]).sum())[:len(names)]
    # Reading order: group into rows by vertical centre, then left to right
    blobs.sort(key=lambda b: (b[0][0].start + b[0][0].stop) / 2)
    rows, row = [], []
    for b in blobs:
        cy = (b[0][0].start + b[0][0].stop) / 2
        if row and cy - (row[0][0][0].start + row[0][0][0].stop) / 2 > sheet.height * 0.15:
            rows.append(row); row = []
        row.append(b)
    rows.append(row)
    ordered = [b for r in rows for b in sorted(r, key=lambda b: b[0][1].start)]

    crops = []
    for sl, i in ordered:
        crop = keyed.crop((sl[1].start, sl[0].start, sl[1].stop, sl[0].stop))
        own = Image.fromarray(np.where(labels[sl] == i, np.array(crop.getchannel('A')), 0).astype(np.uint8))
        crop.putalpha(own)
        crops.append(crop.crop(own.point(lambda a: 255 if a > 30 else 0).getbbox()))

    tallest = max(c.height for c in crops)
    os.makedirs(OUT, exist_ok=True)
    for name, height, crop in zip(names, heights, crops):
        scale = height / (tallest if shared else crop.height)
        w, h = max(1, round(crop.width * scale)), max(1, round(crop.height * scale))
        icon = crop.resize((w, h), Image.LANCZOS)
        if shared:
            canvas = Image.new('RGBA', (w, height), (0, 0, 0, 0))
            canvas.paste(icon, (0, height - h))
            icon = canvas
        icon.save(os.path.join(OUT, name + '.png'))
        print(f'{name}: {icon.size}')
    os.makedirs(SRC_COPY, exist_ok=True)
    sheet.save(os.path.join(SRC_COPY, os.path.splitext(os.path.basename(sheet_path))[0] + '.png'))


main()
