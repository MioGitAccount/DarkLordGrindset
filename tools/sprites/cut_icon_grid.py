# Cuts a sheet of square paintings laid out in a grid with dark gutters (e.g. a ChatGPT 2x2 of
# spell icons) into tools/sprites/source/skill_icons/<name>.png, in reading order. Then run
# make_skill_icons.py on the names to get the round game icons.
#
#   python tools/sprites/cut_icon_grid.py <sheet> <cols> <rows> <name> [...] [--out DIR --size PX --ext webp]
#
# Quest paintings: --out images/quests --size 512 --ext webp (QuestArt looks them up by quest file name).
# Gutters are found as the darkest lines near each expected split, so panels that ChatGPT drew
# a little unequal still cut cleanly. A few pixels are trimmed off each panel edge.
import os, sys
import numpy as np
from PIL import Image

OUT = 'tools/sprites/source/skill_icons'
SEARCH = 0.08   # look for a gutter within this share of the sheet around each expected split
TRIM = 6        # px shaved off each panel side so no gutter shows


def gutter(profile, expected, span):
    # The gutter is the run of dark lines nearest the expected split: take the darkest line, then
    # widen it while neighbours stay nearly as dark
    lo, hi = max(0, expected - span), min(len(profile), expected + span)
    i = lo + int(np.argmin(profile[lo:hi]))
    limit = profile[i] + 12
    a = b = i
    while a > lo and profile[a - 1] <= limit: a -= 1
    while b < hi - 1 and profile[b + 1] <= limit: b += 1
    return a, b + 1


def splits(profile, parts):
    n = len(profile)
    edges = [0]
    for k in range(1, parts):
        a, b = gutter(profile, n * k // parts, int(n * SEARCH))
        edges += [a, b]
    edges.append(n)
    return [(edges[2 * i], edges[2 * i + 1]) for i in range(parts)]


def option(args, flag, default):
    if flag in args:
        i = args.index(flag)
        value = args[i + 1]
        del args[i:i + 2]
        return value
    return default


def main():
    args = sys.argv[1:]
    out = option(args, '--out', OUT)
    size = int(option(args, '--size', 0))
    ext = option(args, '--ext', 'png')
    sheet_path, cols, rows, names = args[0], int(args[1]), int(args[2]), args[3:]
    if len(names) != cols * rows:
        sys.exit(f'need {cols * rows} names, got {len(names)}')
    im = Image.open(sheet_path).convert('RGB')
    lum = np.array(im.convert('L')).astype(float)
    xs = splits(lum.mean(axis=0), cols)
    ys = splits(lum.mean(axis=1), rows)
    os.makedirs(out, exist_ok=True)
    for idx, name in enumerate(names):
        (x0, x1), (y0, y1) = xs[idx % cols], ys[idx // cols]
        panel = im.crop((x0 + TRIM, y0 + TRIM, x1 - TRIM, y1 - TRIM))
        side = min(panel.size)  # square it up around the middle
        l, t = (panel.width - side) // 2, (panel.height - side) // 2
        square = panel.crop((l, t, l + side, t + side))
        if size:
            square = square.resize((size, size), Image.LANCZOS)
        square.save(os.path.join(out, f'{name}.{ext}'), **({'quality': 90} if ext == 'webp' else {}))
        print(f'{name}: {side}px from {x0}-{x1} x {y0}-{y1}')


main()
