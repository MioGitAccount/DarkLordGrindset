# Points every Dark Lord spell (resources/dark_lord/<spell>.tres) at its icon
# images/skills/lord_<spell>.png, and gives the skill-tree nodes that grant a spell the same icon.
# Safe to rerun: spells whose icon doesn't exist yet are skipped.
import os, re

DIR = 'resources/dark_lord'


def icon_path(spell):
    return f'res://images/skills/lord_{spell}.png'


def has_icon(spell):
    return os.path.exists(f'images/skills/lord_{spell}.png')


def add_ext(text, path, ext_id):
    # Register the texture as an ext_resource (once) and bump load_steps to match
    if f'path="{path}"' in text:
        return text, re.search(rf'path="{re.escape(path)}" id="([^"]+)"', text).group(1)
    lines = text.split('\n')
    last_ext = max(i for i, l in enumerate(lines) if l.startswith('[ext_resource') or l.startswith('[gd_resource'))
    lines.insert(last_ext + 1, f'[ext_resource type="Texture2D" path="{path}" id="{ext_id}"]')
    text = '\n'.join(lines)
    text = re.sub(r'load_steps=(\d+)', lambda m: f'load_steps={int(m.group(1)) + 1}', text, count=1)
    return text, ext_id


def set_prop(block, key, value):
    if re.search(rf'^{key} = ', block, re.M):
        return re.sub(rf'^{key} = .*$', f'{key} = {value}', block, flags=re.M)
    return re.sub(r'^(script = .*)$', rf'\1\n{key} = {value}', block, count=1, flags=re.M)


def wire_spell(spell):
    path = os.path.join(DIR, spell + '.tres')
    text = open(path, encoding='utf-8').read()
    text, ext_id = add_ext(text, icon_path(spell), 'icon_tex')
    head, sep, body = text.partition('[resource]')
    body = set_prop(body, 'Icon', f'ExtResource("{ext_id}")')
    open(path, 'w', encoding='utf-8', newline='\n').write(head + sep + body)
    print('spell', spell)


def wire_tree(tree):
    path = os.path.join(DIR, tree + '.tres')
    text = open(path, encoding='utf-8').read()
    # ext id -> spell name for the spells this tree grants
    granted = {m.group(2): m.group(1) for m in re.finditer(r'path="res://resources/dark_lord/(\w+)\.tres" id="([^"]+)"', text)}
    parts = re.split(r'(?=^\[sub_resource )', text, flags=re.M)
    for i, part in enumerate(parts):
        m = re.search(r'^Granted(?:Lord|Global)Spell = ExtResource\("([^"]+)"\)', part, re.M)
        if not m or m.group(1) not in granted or not has_icon(granted[m.group(1)]):
            continue
        spell = granted[m.group(1)]
        joined = ''.join(parts)
        joined, ext_id = add_ext(joined, icon_path(spell), f'icon_{spell}')
        parts = re.split(r'(?=^\[sub_resource )', joined, flags=re.M)
        parts[i] = set_prop(parts[i], 'Icon', f'ExtResource("{ext_id}")')
        print(tree, '->', spell)
    open(path, 'w', encoding='utf-8', newline='\n').write(''.join(parts))


for f in sorted(os.listdir(DIR)):
    name = f[:-5]
    if f.endswith('.tres') and not name.startswith('class_') and has_icon(name):
        wire_spell(name)
for f in sorted(os.listdir(DIR)):
    if f.startswith('class_') and f.endswith('.tres'):
        wire_tree(f[:-5])
