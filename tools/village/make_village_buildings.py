# Writes resources/village_buildings/*.tres from the BUILDINGS table below (docs/VILLAGES_DESIGN.md).
# Run from the project root: python tools/village/make_village_buildings.py
# A building picks up its picture when images/village/<id>.png exists (see cut_village.py).
import os

NEUTRALS = "res://unit_templates/neutral_unit_templates/"
QUESTS = "res://resources/quests/"

# guards: templates added to the village; works: quests from tools/quests/make_quests.py (WORKS);
# decay: influence lost per minute; chance: how likely the random fill picks it (houses fill the rest);
# looks: pictures in images/village/ (each space picks one at random), default: <id>.png
BUILDINGS = {
    "house": dict(name="House", desc="A villager's home. Nothing here for the Dark Lord - yet.",
                  guards=[], works=[], decay=0, chance=0, looks=["house_1", "house_2", "house_3", "house_4"]),
    "church": dict(name="Church", desc="The village prays here every morning. While the church stands, the priest slowly turns the villagers back against you.",
                   guards=["village_priest"],
                   works=["work_whisper_at_mass", "work_bribe_the_sexton", "work_desecrate_the_shrine", "work_corrupt_the_acolyte", "work_silence_the_preacher"],
                   decay=1, chance=0.5),
    "armory": dict(name="Armory", desc="Spears, shields and the men who drill with them. The armory keeps tougher guards in the village.",
                   guards=["night_watchman", "village_sergeant"],
                   works=["work_bribe_the_quartermaster", "work_shame_the_militia", "work_smuggle_out_blades", "work_arm_the_malcontents", "work_duel_the_sergeant"],
                   decay=0, chance=0.35),
    "town_hall": dict(name="Town Hall", desc="Where the elder rules, the reeve keeps the tax rolls and the bell calls the village together.",
                      guards=["villager_militia"],
                      works=["work_petition_the_elder", "work_collect_the_taxes", "work_rig_the_village_vote", "work_blackmail_the_reeve", "work_replace_the_elder"],
                      decay=0, chance=0.4),
    "market": dict(name="Market", desc="Stalls of bread, cheese and gossip. Whoever controls the market controls what the village eats - and hears.",
                   guards=[],
                   works=["work_corner_the_grain_trade", "work_hire_market_gossips", "work_protection_money", "work_sell_cursed_trinkets", "work_break_the_merchant_guild"],
                   decay=0, chance=0.4),
}


def write(root, bid, b):
    ext = [("res://game/village/VillageBuildingDefinition.cs", "Script", "s")]
    ext += [(NEUTRALS + g + ".tres", "Resource", f"g{i}") for i, g in enumerate(b["guards"])]
    ext += [(QUESTS + w + ".tres", "Resource", f"w{i}") for i, w in enumerate(b["works"])]
    looks = [f"images/village/{l}.png" for l in b.get("looks", [bid])]
    looks = [l for l in looks if os.path.exists(os.path.join(root, l))]
    ext += [("res://" + l, "Texture2D", f"l{i}") for i, l in enumerate(looks)]
    has_icon = len(looks) > 0
    out = [f'[gd_resource type="Resource" script_class="VillageBuildingDefinition" load_steps={len(ext) + 1} format=3]', ""]
    out += [f'[ext_resource type="{t}" path="{p}" id="{i}"]' for p, t, i in ext]
    out += ["", "[resource]", 'script = ExtResource("s")', f'Name = "{b["name"]}"', f'Description = "{b["desc"]}"']
    if has_icon:
        out.append('Icon = ExtResource("l0")')
        out.append("Looks = [" + ", ".join(f'ExtResource("l{i}")' for i in range(1, len(looks))) + "]")
    out.append("Guards = [" + ", ".join(f'ExtResource("g{i}")' for i in range(len(b["guards"]))) + "]")
    out.append("WorkPool = [" + ", ".join(f'ExtResource("w{i}")' for i in range(len(b["works"]))) + "]")
    out.append(f"InfluenceDecayPerMinute = {float(b['decay'])}")
    out.append(f"RandomChance = {float(b['chance'])}")
    with open(os.path.join(root, "resources", "village_buildings", bid + ".tres"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(out) + "\n")


if __name__ == "__main__":
    root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    os.makedirs(os.path.join(root, "resources", "village_buildings"), exist_ok=True)
    for bid, b in BUILDINGS.items():
        for w in b["works"]:
            assert os.path.exists(os.path.join(root, "resources", "quests", w + ".tres")), f"{bid}: missing work {w}"
        write(root, bid, b)
    print(f"wrote {len(BUILDINGS)} village buildings")
