# The Dark Lord

The player's avatar: a sorcerer-king in black spiked armour who sits in the castle's main tower.
Picked with the user on 2026-11-28.

## Who he is
- A real `unit` (`unit_templates/dark_lord.tres`, `IsDarkLord = true`), the `DarkLord` node under
  `Map/UnitList` in `game.tscn`. He starts on the castle field and **never moves** (`unit.MoveAlongPath`
  refuses), isn't an agent (not counted against caps) and can't take quests.
- Strong ranged caster in person: 40 HP, attack 4, DEA 4 / STR 5 / DUR 5 / CLE 8 / QUI 2, sprite scale 1.75 (user asked for 40% larger).
- He **joins every battle on his castle field** (field battles and quest battles there) and always gets a slot.
- **If he dies, the game is lost** ("The Dark Lord has fallen" screen, restart).

## Mana and experience
- He fills the Mana stockpile: 0.2 per tick (12/min) to start, more from skills.
- Every spell is paid from the stockpile; each Mana spent gives him 5 XP. Castle battles give XP as usual.

## World spells (bottom-right panel: portrait, spells, Skills button, Blacksmith button - forge, not built yet)
Field spells: press the button, then click any field on the map (even under fog); right-click cancels.
Agent spells (Recall, Haste): select an agent first, then press.

| Spell | Cost | Cooldown | Effect | Upgrade (skill) |
|---|---|---|---|---|
| All Seeing Eye | 8 | 90s | lifts the fog 175px around any spot clicked on the map (not only fields) for 60s | Lidless Eye: 275px, 120s, 60s cooldown |
| Dark Tidings | 15 | 180s | all agent work +50% for 60s | Black Tidings: x2 for 90s |
| Blight | 10 | 120s | a field's resources regrow x2 for 120s | Withering Blight: x3 for 180s |
| Recall | 12 | 120s | the selected agent is teleported back to the tower (stops walking/working) | - |
| Haste | 8 | 60s | the selected agent moves 70% faster for 40s | - |

## Battle spells (spell bar in every battle)
Cast from the tower into any battle. Queue a spell (and click its target); it goes off before the
next turn, paid then. A faint image of the Dark Lord appears mid-field to cast it (when he isn't
fighting there himself). Cooldowns count rounds.

| Spell | Cost | Cooldown | Effect | Upgrade |
|---|---|---|---|---|
| Hellfire | 4 | 1 | spell attack 6 + DEA + CLE/2 at any enemy | Hellfire II (9) |
| Dread | 5 | 3 | all enemies -2 attack, 2 turns | Terror (-3, 3 turns) |
| Dark Mending | 4 | 2 | heal an ally 5 + CLE/2 | Unholy Renewal (heal all) |
| Firestorm (skill) | 9 | 4 | spell attack 5 at every enemy | Rain of Ruin (9) |

## Skill tree (3 classes)
- **Hellfire** (left): Searing Will (+1 CLE), Hellfire II, Firestorm, Burning Hatred (+2 DEA), Rain of Ruin.
- **Dark Lord** (main): Font of Malice (+6 mana/min), Iron Crown (+1 DUR, +5 HP), Lidless Eye,
  Black Armour (+2 DEF), Black Tidings, Withering Blight, Tithe of Souls (+12 mana/min), Undying Will (+3 DUR, +10 HP).
- **Dominion** (right): Lord of Fear (+1 DEA), Terror, Unholy Renewal, Shadow Throne (+2 CLE).

## Code
- `game/darklord/DarkLord.cs`: static service (mana income, global spells, cooldowns, effects, game over event).
- `game/darklord/GlobalSpell.cs`, `FogRevealer.cs`; `game/UI/DarkLordPanel.cs`.
- Battle: `BattleScreen` spell bar / queue / ghost, `BattleSimulation.CastFromAfar`.
- Data: `resources/dark_lord/` (spells, classes), `resources/skill_trees/dark_lord_skill_tree.tres`.

## Later
- Raids: enemy groups marching on the castle (he already fights there).
- Skill icons for his skills and spell icons.
