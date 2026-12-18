using Godot;
using System;
using System.Collections.Generic;

public enum BattleSide { Player, Enemy }

// Temporary attack bonus (e.g. from Roar), defence bonus (Fortify), malus (Curse) or healing (Rejuvenation), counted down
// at the end of its owner's turns
public class CombatBuff
{
	public string Source;
	public int AttackBonus;
	public int DefenceBonus;
	public int InitiativeBonus;
	// Health given back at the end of each of the owner's turns
	public int HealPerTurn;
	public int TurnsLeft;
	// Set on the caster's own buff, so the turn it was cast in doesn't count
	public bool SkipNextCountdown;
}

// One unit taking part in a battle. Holds a copy of its stats; the real unit (player unit or
// neutral) only gets the outcome (health, mana, death) when the battle is over.
public class Combatant
{
	public string Name;
	// The unit's type (sounds read it); null for units made in code
	public UnitTemplate Template;
	// Units of the same type count for Pack Hunter
	public string TypeKey;
	public Texture2D Icon;
	// "idle"/"attack" animations; null shows Icon instead
	public SpriteFrames Sprite;
	// Painted cutout, animated in code; preferred over Sprite
	public Texture2D BattleSprite;
	// Attack pose of BattleSprite, swapped in for the strike; may be null
	public Texture2D BattleAttackSprite;
	public bool AttackLean = true;
	// Drawn size compared with other units (UnitTemplate.SpriteScale)
	public float SpriteScale = 1f;
	// Pixels the battle image sits lower on its ring (UnitTemplate.BattleSink)
	public float BattleSink;
	// Bolt of a ranged unit's normal attack
	public Color ProjectileColor = new Color(1f, 0.7f, 0.3f);
	public BattleSide Side;
	// 0-4, see BattleFormation
	public int Slot = -1;

	public int Attack, Defence, Health, MaxHealth, Mana, MaxMana, Initiative, Quickness;
	// Attributes spells scale with (see BattleSimulation.SpellAttack)
	public int Deadliness, Cleverness;
	// Set once a Lord's bonus has been added to this unit
	public bool HasLordBonus;
	// Set once Champion's doubled bonus has been added to this unit
	public bool HasChampionBonus;
	public bool Ranged;
	public readonly List<CombatPassive> Passives = new();
	public readonly List<CombatAbility> Abilities = new();
	public readonly Dictionary<CombatAbility, int> Cooldowns = new();
	public readonly List<CombatBuff> Buffs = new();
	public int StunnedTurns;
	// Entangling Roots or Web: turns left held (no abilities, ranged attacks only), the damage taken on each,
	// and the name of what holds it
	public int RootedTurns, RootDamage;
	public string RootName = "roots";
	// Bleed or Poison Spit: turns left bleeding, the damage lost at the end of each, whether heals are blocked
	// meanwhile, and whether it is poison (only the wording differs)
	public int BleedTurns, BleedDamage;
	public bool BleedBlocksHealing, Poisoned;
	// An egg (Summon Egg): what it hatches into, after HatchTurns more of its turns
	public UnitTemplate HatchInto;
	public int HatchTurns;
	// Laid or hatched during the battle: not a guard of the field, gives no experience
	public bool Spawned;
	// Death Explosion: who killed it with a melee strike; set once its death passives have gone off
	public Combatant KilledInMeleeBy;
	public bool DeathHandled;
	// Set once Regeneration has kicked in this battle
	public bool RegenerationUsed;
	public bool CanBeHealed => !(BleedTurns > 0 && BleedBlocksHealing);
	// Taunt: the enemy this unit's normal attacks must go to (while it can reach it), for TauntTurns more turns
	public Combatant TauntedBy;
	public int TauntTurns;

	// Where the outcome goes; one of these is set, except for spawned units
	public unit PlayerUnit;
	public NeutralUnit Neutral;

	// Player orders: the target to keep attacking, and an ability to use on the next turn
	public Combatant OrderedTarget;
	public CombatAbility QueuedAbility;
	public Combatant QueuedAbilityTarget;
	// A move to this slot (swapping with whoever stands there) that takes the next turn; -1 for none.
	// The other orders wait for the turn after.
	public int QueuedMove = -1;

	public bool IsAlive => Health > 0;
	public bool IsPlayer => Side == BattleSide.Player;

	public int BuffAttack
	{
		get
		{
			int bonus = 0;
			foreach (var buff in Buffs)
				bonus += buff.AttackBonus;
			return bonus;
		}
	}

	public int BuffInitiative
	{
		get
		{
			int bonus = 0;
			foreach (var buff in Buffs)
				bonus += buff.InitiativeBonus;
			return bonus;
		}
	}

	public int BuffDefence
	{
		get
		{
			int bonus = 0;
			foreach (var buff in Buffs)
				bonus += buff.DefenceBonus;
			return bonus;
		}
	}

	public CombatPassive GetPassive(CombatPassiveKind kind) => Passives.Find(passive => passive.Kind == kind);

	public int CooldownLeft(CombatAbility ability) => Cooldowns.GetValueOrDefault(ability);

	public static Combatant FromUnit(unit playerUnit)
	{
		var stats = playerUnit.battleStats;
		var combatant = new Combatant
		{
			Name = playerUnit.Template?.Name ?? playerUnit.Name,
			TypeKey = playerUnit.Template?.ResourcePath ?? playerUnit.Name,
			Icon = playerUnit.GetIcon(),
			Sprite = playerUnit.Template?.MapSprite,
			BattleSprite = playerUnit.Template?.BattleSprite,
			BattleAttackSprite = playerUnit.Template?.BattleAttackSprite,
			AttackLean = playerUnit.Template?.BattleAttackLean ?? true,
			SpriteScale = playerUnit.Template?.SpriteScale ?? 1f,
			BattleSink = playerUnit.Template?.BattleSink ?? 0,
			ProjectileColor = playerUnit.Template?.AttackProjectileColor ?? new Color(1f, 0.7f, 0.3f),
			Side = BattleSide.Player,
			Template = playerUnit.Template,
			PlayerUnit = playerUnit,
		};
		combatant.CopyAttributes(playerUnit.Attributes);
		combatant.CopyStats(stats);
		combatant.Passives.AddRange(playerUnit.CombatPassives);
		combatant.Abilities.AddRange(playerUnit.CombatAbilities);
		return combatant;
	}

	public static Combatant FromNeutral(NeutralUnit neutral)
	{
		var template = neutral.Template;
		var combatant = new Combatant
		{
			Name = template?.Name ?? "Neutral",
			TypeKey = template?.ResourcePath ?? "neutral",
			Icon = neutral.GetIcon(),
			Sprite = template?.MapSprite,
			BattleSprite = template?.BattleSprite,
			BattleAttackSprite = template?.BattleAttackSprite,
			AttackLean = template?.BattleAttackLean ?? true,
			SpriteScale = template?.SpriteScale ?? 1f,
			BattleSink = template?.BattleSink ?? 0,
			ProjectileColor = template?.AttackProjectileColor ?? new Color(1f, 0.7f, 0.3f),
			Side = BattleSide.Enemy,
			Template = template,
			Neutral = neutral,
		};
		combatant.CopyAttributes(neutral.GetAttributes());
		combatant.CopyStats(neutral.GetEffectiveStats());
		if (template != null)
		{
			foreach (var passive in template.CombatPassives)
				if (passive != null)
					combatant.Passives.Add(passive);
			foreach (var ability in template.CombatAbilities)
				if (ability != null)
					combatant.Abilities.Add(ability);
		}
		return combatant;
	}

	// A unit that joins the battle on `side` without being a field guard (an egg, a hatchling)
	public static Combatant Spawn(UnitTemplate template, BattleSide side)
	{
		var combatant = FromNeutral(new NeutralUnit { Template = template });
		combatant.Neutral = null;
		combatant.Side = side;
		combatant.Spawned = true;
		return combatant;
	}

	private void CopyAttributes(SpecialAttributes attributes)
	{
		Quickness = attributes?.Quickness ?? 0;
		Deadliness = attributes?.Deadliness ?? 0;
		Cleverness = attributes?.Cleverness ?? 0;
	}

	private void CopyStats(BattleStats stats)
	{
		if (stats == null)
		{
			Health = MaxHealth = 1;
			return;
		}
		Attack = stats.attack;
		Defence = stats.defence;
		MaxHealth = Math.Max(1, stats.maxHealth > 0 ? stats.maxHealth : stats.health);
		Health = Math.Clamp(stats.health, 0, MaxHealth);
		MaxMana = stats.maxMana;
		Mana = Math.Clamp(stats.mana, 0, Math.Max(0, MaxMana));
		Initiative = stats.initiative;
		Ranged = stats.rangeUnit;
	}
}
