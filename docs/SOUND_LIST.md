# Sound effects: what to download

The game already plays every sound below at the right moment (`game/audio/Sfx.cs`,
`game/audio/BattleSounds.cs`). A sound with no file is just silent, so you can add them a few at
a time.

## How to add a sound

1. Download it (any of .ogg, .wav or .mp3).
2. Rename it to its **key** from the tables, e.g. `hit_blade.wav`.
3. For variety, give a key several files: `hit_blade_1.wav`, `hit_blade_2.wav`, `hit_blade_3.wav`.
   A random one plays each time, never the same one twice in a row. 2-4 variants are plenty for
   sounds you hear often (hits, swings, clicks).
4. Drop them in `art_src/sfx/` and tell me. I trim the silence, match their loudness, convert them
   to .ogg and put them in `sound/sfx/`.

**Licence:** take only **CC0** ("public domain", no credit needed) unless you want to keep a credits
list. On Freesound, filter by licence **Creative Commons 0**.

**Length:** keep them short. Hits, swings and clicks: under 0.5 s. Deaths and spells: under 1.5 s.
Victory/defeat: 2-5 s.

## Where to look

| Source | Best for |
|---|---|
| [Kenney.nl](https://kenney.nl/assets?q=audio) packs: **RPG Audio**, **Impact Sounds**, **Interface Sounds**, **UI Audio** | UI clicks, footsteps, cloth, coins, metal and wood impacts. One download per pack. CC0 |
| [Freesound.org](https://freesound.org) (filter: Creative Commons 0) | Creatures, roars, swords, magic. Search terms are in the tables |
| [OpenGameArt.org](https://opengameart.org) (filter: CC0) | Fantasy SFX packs, e.g. search "RPG sound effects" or "creature sfx" |
| ElevenLabs Sound Effects (text to sound) | Signature sounds nobody else has: the Dark Lord's spells, frost, the egg |

★ = part of the first set (25 sounds that cover most of a battle and the HUD).

## Interface and world map

| Key | ★ | When it plays | What to look for |
|---|---|---|---|
| `ui_click` | ★ | Every button | Kenney Interface Sounds / UI Audio: a soft wooden or leather click, not a beep |
| `unit_select` | ★ | Selecting a unit without its own select sound | Short cloth rustle or armour shift (Kenney RPG Audio "cloth") |
| `unit_move` | ★ | Ordering a unit to a field | Footsteps on dirt, 2-3 steps (Kenney RPG Audio "footstep") |
| `level_up` | ★ | A unit levels up | Freesound: "level up fanfare orchestral", "magic chime rise" |
| `item_found` | | Loot found | Kenney RPG Audio coins / "handleSmallLeather"; Freesound "treasure pickup" |
| `build_complete` | ★ | A castle building is finished | Freesound: "hammer anvil finish", "construction complete medieval" |
| `recruit_complete` | | A recruit is trained | Freesound: "war drum hit", "sword unsheathe" |
| `quest_new` | | A new quest appears | Freesound: "parchment unroll", "paper scroll open" |
| `quest_stage_passed` | | A quest stage passed or won | Short soft chime |
| `quest_stage_failed` | | A quest stage failed | Low dull thud or muted horn |
| `quest_complete` | ★ | A quest is finished | Freesound: "quest complete fanfare", "success medieval" |
| `quest_failed` | | A quest is failed | Freesound: "fail low brass", "dark sting" |
| `spell_world` | | The Dark Lord casts a world spell | Freesound: "dark magic whoosh", "evil spell cast" |

## Battle: start and end

| Key | ★ | When it plays | What to look for |
|---|---|---|---|
| `battle_start` | ★ | The Fight button | Freesound: "war horn", "battle horn medieval" |
| `battle_victory` | ★ | Victory screen | Freesound: "victory fanfare orchestral" (short, 2-4 s) |
| `battle_defeat` | ★ | Defeat screen | Freesound: "defeat sting", "sad horn" |
| `step` | | A unit moves to another tile | Footstep on dirt (same as unit_move is fine) |

## Battle: attacks

Every unit has an attack kind on its template (`AttackSound`): Blade, Heavy, Claw, Bite, Bow,
Crossbow or Spell. Melee units play `swing_<kind>` and then `hit_<kind>`. Ranged units play
`shot_<kind>` and then `hit_arrow`.

| Key | ★ | Who uses it | What to look for |
|---|---|---|---|
| `swing_blade` | ★ | Imp, skeleton, militia, elves, knight | Freesound: "sword swing whoosh" |
| `hit_blade` | ★ | | Freesound: "sword hit flesh", "blade slash impact" |
| `swing_heavy` | ★ | Orc, dwarfs, golems, treant, crocodile | Freesound: "heavy weapon swing", "axe whoosh" |
| `hit_heavy` | ★ | | Freesound: "heavy punch impact", "club hit", Kenney Impact Sounds "impactPunch_heavy" |
| `swing_claw` | | War bear | Freesound: "claw swipe whoosh" |
| `hit_claw` | | | Freesound: "claw scratch flesh" |
| `swing_bite` | | Wolves, spiders | Freesound: "wolf snarl short", "animal lunge" |
| `hit_bite` | ★ | | Freesound: "bite crunch", "animal bite" |
| `shot_bow` | ★ | Archers, Volley | Freesound: "bow release arrow" |
| `shot_crossbow` | | Dwarf crossbowman | Freesound: "crossbow shot" |
| `hit_arrow` | ★ | Arrows and bolts landing | Freesound: "arrow hit flesh", "arrow impact" |

## Battle: defence and effects

| Key | ★ | When it plays | What to look for |
|---|---|---|---|
| `block` | ★ | A hit does 0 damage | Kenney Impact Sounds "impactMetal" / armour clank |
| `shield_block` | | Shield Block stops a hit | Freesound: "shield block wood", "sword hits shield" |
| `dodge` | | Evasion dodges a hit | Fast whoosh |
| `critical` | | A critical hit (plays on top of the hit) | Freesound: "bone crack", "heavy crunch" |
| `stun` | | A unit is stunned | Freesound: "dizzy stun", "bell ring short" |
| `bleed` | | Bleeding starts or ticks | Freesound: "blood splatter small" |
| `poison` | | Poison starts or ticks, Spit Poison lands | Freesound: "acid sizzle", "poison bubble" |
| `freeze` | | Frost Spear or Frost Armor freezes a unit | Freesound: "ice freeze crackle" |
| `explosion` | | Spider Death Explosion / Death Blast | Freesound: "gore splat burst", "squelch explosion" |

## Battle: deaths

Each unit has a body kind (`BodySound`): Flesh, Beast, Bone, Stone, Wood, Insect or Egg.

| Key | ★ | Who | What to look for |
|---|---|---|---|
| `death_flesh` | ★ | Humans, orcs, imps, elves, dwarfs, frogs, the Dark Lord | Freesound: "death grunt male", "body fall" (a groan + thud) |
| `death_beast` | ★ | Wolves, bear, crocodile | Freesound: "wolf death whimper", "animal death" |
| `death_bone` | ★ | Skeleton | Freesound: "bones collapse", "skeleton break" |
| `death_stone` | | Ice golems | Freesound: "rock crumble", "stone collapse" |
| `death_wood` | | Treant | Freesound: "wood crack tree fall", "branch snap" |
| `death_insect` | | Spiders | Freesound: "insect squish", "bug splat" |
| `death_egg` | | Spider egg destroyed | Freesound: "egg crack squish" |

## Battle: spells and abilities

| Key | ★ | When it plays | What to look for |
|---|---|---|---|
| `spell_cast` | ★ | Spell-kind attacks (witch, druid, shaman), Mana Steal, Thorn Bolt | Freesound: "magic spell cast whoosh" |
| `spell_hit` | ★ | Their bolt landing | Freesound: "magic impact" |
| `fire_cast` | ★ | Firebolt, Fireball, the Dark Lord's Hellfire | Freesound: "fireball whoosh" |
| `fire_hit` | ★ | Fire landing | Freesound: "fire impact burst" |
| `frost_cast` | | Blizzard | Freesound: "ice wind magic", "blizzard gust" |
| `frost_hit` | | Blizzard landing | Freesound: "ice shatter" |
| `holy_cast` | | Village Priest's Holy Smite | Freesound: "holy spell choir short" |
| `holy_hit` | | Holy Smite landing | Freesound: "light magic impact" |
| `hit_thorn` | | Druid's Thorn Bolt landing | Freesound: "thorns impact", "branch whip" |
| `heal` | ★ | Heal, Dark Mending, Rejuvenation, Swamp Regeneration | Freesound: "heal spell chime" |
| `buff` | | Fortify, Rune of Stone, Shell Guard | Freesound: "power up armor", "shield buff" |
| `war_cry` | | Roar, War Cry, War Croak, Taunt | Freesound: "orc war cry", "battle shout" |
| `curse` | | Curse, Dread | Freesound: "dark curse whisper", "evil magic" |
| `roots` | | Entangling Roots, Web, each held turn | Freesound: "vines creak", "rope stretch" |
| `summon` | | Brood Matriarch lays an egg | Freesound: "slime squelch" |
| `egg_crack` | | The egg hatches | Freesound: "egg crack" |
| `spit` | | Spit Poison | Freesound: "spit", "creature spit" |

## Creature voices (optional, later)

Any unit template can have its own `AttackVoice`, `HurtVoice` and `DeathVoice` (set in the
template, any file). They play on top of the generic sounds. Good first ones: a bear roar, a wolf
growl, an orc grunt, the Dark Lord's laugh. These can go anywhere, e.g. `sound/voices/bear_roar.ogg`.
