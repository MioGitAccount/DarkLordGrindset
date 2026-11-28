# Cuts the painted item sheets (art_src/items/items_tier<N>.png, a 4x4 grid of items on a flat
# near-black background) into one transparent icon per item (images/items/<item id>.png).
# The background is keyed out by its distance from the sheet's corner colour, then each item is
# trimmed, centred on a square canvas and scaled to SIZE. ItemIcon draws these inside its frame.
#
#   python tools/sprites/make_item_icons.py [tier ...]     (no tiers = every sheet that exists)
import os, sys
import numpy as np
from scipy import ndimage
from PIL import Image, ImageFilter, ImageChops

SRC = 'art_src/items/items_tier{}.png'
OUT = 'images/items'
SIZE = 128
PAD = 0.06          # empty margin around the item, as a fraction of SIZE
KEY_LOW, KEY_HIGH = 12, 40   # colour distance from the background: below LOW = clear, above HIGH = solid
HOLE_MIN = 1.0               # enclosed bg patch at least this share of the cell = a hole (1 = off: holes stay
                             # dark, which matches the icon frame, and shadows in the paint stay solid)
SPECK_MAX = 0.03             # bits under this share of the item's size are dropped
REGION = 14                  # flood-fill tolerance: the flat background sits under ~10

# Item ids in grid order (left to right, top to bottom), matching the prompts each sheet was made from
SHEETS = {
    1: ['iron_ring', 'silver_ring', 'bone_bracelet', 'lucky_coin',
        'iron_chain', 'tattered_cloak', 'leather_jerkin', 'iron_cap',
        'wool_hood', 'pointed_hat', 'rusty_sword', 'skinning_knife',
        'wooden_shield', 'oak_staff', 'prayer_book', 'iron_mace'],
    2: ['silver_bracelet', 'gold_ring', 'gilded_coin', 'bone_amulet',
        'fur_cloak', 'iron_breastplate', 'dark_robe', 'iron_helmet',
        'bronze_circlet', 'wizard_cap', 'steel_sword', 'curved_dagger',
        'kite_shield', 'bearded_axe', 'book_of_hexes', 'bone_staff'],
    3: ['gold_necklace', 'gold_bracelet', 'bloodstone_ring', 'silver_signet',
        'steel_plate', 'silvered_chainmail', 'shadow_cloak', 'gold_crown',
        'horned_helm', 'archmage_hat', 'rune_sword', 'executioners_axe',
        'assassins_kris', 'tower_shield', 'grimoire_of_bones', 'gilded_staff'],
}


def background_colour(im):
    # Median of the four corner patches
    w, h = im.size
    pixels = []
    for x0, y0 in ((0, 0), (w - 8, 0), (0, h - 8), (w - 8, h - 8)):
        pixels += [im.getpixel((x0 + i, y0 + j)) for i in range(8) for j in range(8)]
    return tuple(sorted(p[c] for p in pixels)[len(pixels) // 2] for c in range(3))


def key_out(cell, bg):
    # Only background-coloured pixels connected to the cell's border are keyed out, so dark
    # shadows inside an item stay solid. Those get a soft alpha ramp so painted edges stay smooth.
    diff = ImageChops.difference(cell, Image.new('RGB', cell.size, bg)).convert('L')
    diff = diff.filter(ImageFilter.MedianFilter(3))
    regions = diff.point(lambda d: 255 if d < REGION else 0)
    # Background = bg-coloured areas touching the border, plus enclosed ones big enough to be a
    # hole (inside a ring or chain) rather than a shadow in the paint
    labels, count = ndimage.label(np.array(regions) == 255)
    sizes = ndimage.sum(np.ones_like(labels), labels, range(count + 1))
    border = set(np.unique(np.concatenate([labels[0], labels[-1], labels[:, 0], labels[:, -1]])))
    keep = np.zeros(count + 1, bool)
    for i in range(1, count + 1):
        keep[i] = i in border or sizes[i] >= HOLE_MIN * labels.size
    regions = Image.fromarray(np.where(keep[labels], 128, 0).astype(np.uint8))
    ramp = diff.point(lambda d: 0 if d <= KEY_LOW else 255 if d >= KEY_HIGH
                      else int(255 * (d - KEY_LOW) / (KEY_HIGH - KEY_LOW)))
    # Grow the background a little so the soft ramp covers the item's anti-aliased rim
    outside = regions.point(lambda v: 255 if v == 128 else 0).filter(ImageFilter.MaxFilter(5))
    alpha = Image.composite(ramp, Image.new('L', cell.size, 255), outside)
    out = cell.convert('RGBA')
    out.putalpha(alpha)
    return out


def drop_specks(icon):
    # Clears stray flecks of paint away from the item so they don't stretch its trimmed box
    alpha = np.array(icon.getchannel('A'))
    labels, count = ndimage.label(ndimage.binary_dilation(alpha > 40, iterations=3))
    if count > 1:
        sizes = ndimage.sum(alpha > 40, labels, range(count + 1))
        small = sizes < SPECK_MAX * sizes.max()
        small[0] = False
        alpha[small[labels]] = 0
        icon.putalpha(Image.fromarray(alpha))
    return icon


def make_sheet(tier):
    path = SRC.format(tier)
    sheet = Image.open(path).convert('RGB')
    bg = background_colour(sheet)
    ids = SHEETS[tier]
    cw, ch = sheet.width / 4, sheet.height / 4
    os.makedirs(OUT, exist_ok=True)
    for i, item_id in enumerate(ids):
        col, row = i % 4, i // 4
        cell = sheet.crop((round(col * cw), round(row * ch), round((col + 1) * cw), round((row + 1) * ch)))
        icon = key_out(cell, bg)
        icon = drop_specks(icon)
        box = icon.getchannel('A').point(lambda a: 255 if a > 40 else 0).getbbox()
        if box is None:
            print('  empty cell for', item_id)
            continue
        icon = icon.crop(box)
        side = int(max(icon.size) / (1 - 2 * PAD))
        canvas = Image.new('RGBA', (side, side), (0, 0, 0, 0))
        canvas.paste(icon, ((side - icon.width) // 2, (side - icon.height) // 2))
        canvas.resize((SIZE, SIZE), Image.LANCZOS).save(os.path.join(OUT, item_id + '.png'))
    print(f'tier {tier}: {len(ids)} icons (background {bg})')


tiers = [int(t) for t in sys.argv[1:]] or [t for t in SHEETS if os.path.exists(SRC.format(t))]
for t in tiers:
    make_sheet(t)
