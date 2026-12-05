using System;
using System.Collections.Generic;
using System.Linq;

// What happened during one turn, for the battle screen to animate and log
public abstract class BattleEvent
{
	public Combatant Actor;
	public string Message;
}

public class HitEvent : BattleEvent
{
	public Combatant Target;
	public CombatAbility Ability; // null for a normal attack
	public int AttackValue;
	public int DefenceRoll;
	public int Damage;
	public bool Critical;
	public bool Stunned;
	// Frost Spear: the target skips its next turns
	public bool Frozen;
	// Bleed: the target bleeds from now on
	public bool Bleeding;
	public bool Killed;
	// The target's Shield Block or Evasion stopped the whole hit
	public bool ShieldBlocked;
	public bool Dodged;
	// Mana Steal: mana taken from the target
	public int ManaStolen;
	// Crush Defence: defence the target lost for a few turns
	public int DefenceCrushed;
	// The target's Frost Armor froze the attacker
	public bool AttackerFrozen;
}

// One action hitting several enemies at once (Fireball, Volley, Whirling Blades)
public class AreaEvent : BattleEvent
{
	public CombatAbility Ability;
	public List<HitEvent> Hits = new();
}

public class BuffEvent : BattleEvent
{
	public CombatAbility Ability;
	public List<Combatant> Affected = new();
	// What each affected unit gets, for the popup; empty to describe it from the ability
	public string Effect = "";
}

// A passive kicking in on its own (Regeneration); Actor is its owner
public class PassiveEvent : BattleEvent
{
	public CombatPassive Passive;
}

// Health given back by Heal or HealAll, or by a Rejuvenation tick (Ability null; Actor is the healed unit)
public class HealEvent : BattleEvent
{
	public CombatAbility Ability;
	public List<(Combatant Target, int Amount)> Healed = new();
}

// Entangling Roots cast on Target
public class RootEvent : BattleEvent
{
	public CombatAbility Ability;
	public Combatant Target;
}

// A rooted unit takes the roots' damage; it can't use abilities or strike in melee this turn
public class RootedTurnEvent : BattleEvent
{
	public int Damage;
	public bool Killed;
}

public class SkipEvent : BattleEvent { }

// A bleeding unit loses health at the end of its turn
public class BleedTickEvent : BattleEvent
{
	public int Damage;
	public bool Killed;
	// Poison Spit's poison, not a Bleed
	public bool Poison;
}

// A fallen unit's Death Explosion or Death Blast (Actor is the fallen unit)
public class ExplosionEvent : BattleEvent
{
	public CombatPassive Passive;
	public List<(Combatant Target, int Damage, bool Killed)> Hits = new();
}

// Summon Egg: Summoned was laid in its slot, on top of Replaced (a fallen unit's body) if any
public class SummonEvent : BattleEvent
{
	public CombatAbility Ability;
	public Combatant Summoned;
	public Combatant Replaced;
}

// An egg's turn: it counts down, or hatches into Hatched (which takes its slot)
public class HatchEvent : BattleEvent
{
	public Combatant Hatched;
	public int TurnsLeft;
}

// The actor moved to another slot of its side; SwappedWith (alive or fallen) took its old slot
public class MoveEvent : BattleEvent
{
	public Combatant SwappedWith;
}

// Battle rules without any visuals: turn order, targeting, attacks, passives and abilities.
// Every round, the living units act once each, highest initiative first (ties: higher Quickness,
// then random). The battle screen asks for the next actor, runs its turn and animates the events.
public class BattleSimulation
{
	public const int ManaRegenPerTurn = 1;
	// Melee units attacking from the back row deal 35% less attack (Long Reach removes this)
	public const float BackRowMeleeFactor = 0.65f;
	// Contempt for the Weak works on targets below this share of their health
	public const float WeakHealthShare = 0.5f;

	public readonly Combatant[] PlayerSlots = new Combatant[BattleFormation.SlotCount];
	public Combatant[] EnemySlots { get; private set; } = new Combatant[BattleFormation.SlotCount];
	// Neutrals that didn't fit; they come as the next wave once the current one is beaten
	public readonly List<List<Combatant>> EnemyWaves = new();
	public int Round { get; private set; }
	// Player units without an order pick abilities on their own, like the enemies (trailer recording)
	public bool AutoCastPlayerAbilities;
	public int Wave { get; private set; } = 1;
	// An Arena fight: Champion's bonus counts double for everyone who has it
	public bool Arena;

	private readonly Random _rng = new();
	private readonly Queue<Combatant> _turnOrder = new();

	public IEnumerable<Combatant> Players => PlayerSlots.Where(c => c != null);
	public IEnumerable<Combatant> Enemies => EnemySlots.Where(c => c != null);
	public IEnumerable<Combatant> All => Players.Concat(Enemies);
	// Units still to act this round, in order
	public IEnumerable<Combatant> UpcomingTurns => _turnOrder.Where(c => c.IsAlive);

	public BattleSimulation(List<Combatant> enemies)
	{
		for (int i = 0; i < enemies.Count; i += BattleFormation.SlotCount)
			EnemyWaves.Add(enemies.Skip(i).Take(BattleFormation.SlotCount).ToList());
		StartNextWave();
	}

	public Combatant[] SlotsOf(BattleSide side) => side == BattleSide.Player ? PlayerSlots : EnemySlots;
	public Combatant[] OpponentsOf(Combatant combatant) => SlotsOf(combatant.IsPlayer ? BattleSide.Enemy : BattleSide.Player);
	public Combatant[] AlliesOf(Combatant combatant) => SlotsOf(combatant.Side);

	public bool SideDefeated(BattleSide side) => !SlotsOf(side).Any(c => c != null && c.IsAlive);
	public bool HasMoreWaves => EnemyWaves.Count > 0;

	// Puts the next wave of neutrals on the field; false when there is none left
	public bool StartNextWave()
	{
		if (EnemyWaves.Count == 0)
			return false;
		if (Round > 0)
			Wave++;
		var wave = EnemyWaves[0];
		EnemyWaves.RemoveAt(0);
		EnemySlots = new Combatant[BattleFormation.SlotCount];
		BattleFormation.AutoPlace(EnemySlots, wave);
		_turnOrder.Clear();
		Round = 0;
		return true;
	}

	// The unit whose turn it is, starting a new round when everyone has acted; null when one side is beaten
	public Combatant NextActor()
	{
		if (SideDefeated(BattleSide.Player) || SideDefeated(BattleSide.Enemy))
			return null;
		while (_turnOrder.Count > 0 && !_turnOrder.Peek().IsAlive)
			_turnOrder.Dequeue();
		if (_turnOrder.Count == 0)
		{
			ApplyLordBonuses();
			ApplyChampionBonuses();
			Round++;
			foreach (var combatant in All.Where(c => c.IsAlive).OrderByDescending(c => c.Initiative + c.BuffInitiative)
					.ThenByDescending(c => c.Quickness).ThenBy(_ => _rng.Next()))
				_turnOrder.Enqueue(combatant);
		}
		return _turnOrder.Dequeue();
	}

	public List<Combatant> ReachableTargets(Combatant attacker) => BattleFormation.Reachable(attacker, OpponentsOf(attacker));

	public List<Combatant> ValidTargets(Combatant caster, CombatAbility ability)
	{
		if (ability != null && ability.TargetsAlly)
			return AlliesOf(caster).Where(ally => ally != null && ally.IsAlive).ToList();
		return BattleFormation.Reachable(caster, OpponentsOf(caster), ignoreGuards: ability != null && IgnoresGuards(ability));
	}

	// The ally that needs healing most: the lowest share of its health left
	private Combatant MostWounded(Combatant caster) =>
		AlliesOf(caster).Where(ally => ally != null && ally.IsAlive)
			.OrderBy(ally => ally.Health / (float)ally.MaxHealth).FirstOrDefault();

	// Bleed damage per turn: Amount% of the attacker's Deadliness, at least 1
	public static int BleedPerTurn(Combatant attacker, CombatAbility ability) => Math.Max(1, attacker.Deadliness * ability.Amount / 100);

	public static int HealAmount(Combatant caster, CombatAbility ability) => ability.Amount + caster.Cleverness / 2;

	// Targeted spells (Firebolt, Mana Steal) fly over the guards; melee hits (Frost Spear) don't
	private static bool IgnoresGuards(CombatAbility ability) => ability.TargetsEnemy && !ability.IsMeleeHit;

	// Who `attacker` would hit with a normal attack on its turn right now
	public Combatant PlannedTarget(Combatant attacker)
	{
		// A taunt overrides orders while the taunter lives and can be reached
		var taunter = attacker.TauntedBy;
		if (attacker.TauntTurns > 0 && taunter != null && taunter.IsAlive && ReachableTargets(attacker).Contains(taunter))
			return taunter;
		var ordered = attacker.OrderedTarget;
		if (ordered != null && ordered.IsAlive && ReachableTargets(attacker).Contains(ordered))
			return ordered;
		return BattleFormation.DefaultTarget(attacker, OpponentsOf(attacker));
	}

	public int EffectiveAttack(Combatant combatant)
	{
		int attack = combatant.Attack + combatant.BuffAttack;
		var packHunter = combatant.GetPassive(CombatPassiveKind.PackHunter);
		if (packHunter != null && AlliesOf(combatant).Any(ally => ally != null && ally != combatant && ally.IsAlive && ally.TypeKey == combatant.TypeKey))
			attack += packHunter.Amount;
		if (IsBerserk(combatant))
			attack += combatant.GetPassive(CombatPassiveKind.Berserk).Amount;
		if (HasBackRowPenalty(combatant))
			attack = (int)MathF.Round(attack * BackRowMeleeFactor);
		return Math.Max(0, attack);
	}

	public static bool HasBackRowPenalty(Combatant combatant) =>
		!combatant.Ranged && BattleFormation.IsBack(combatant.Slot) && combatant.GetPassive(CombatPassiveKind.LongReach) == null;

	// Attack of Firebolt and Fireball: the spell's base power + Deadliness + half the Cleverness
	public static int SpellAttack(Combatant caster, CombatAbility ability) =>
		ability.Amount + caster.Deadliness + caster.Cleverness / 2;

	public static bool IsWeak(Combatant target) => target.Health < target.MaxHealth * WeakHealthShare;

	// Berserk: below half health and raging
	public static bool IsBerserk(Combatant combatant) => combatant.IsAlive && IsWeak(combatant) && combatant.GetPassive(CombatPassiveKind.Berserk) != null;

	// Lord: every unit of the Lord's type on its side gets +Amount Deadliness and Strength, once per battle.
	// Several Lords don't stack.
	private void ApplyLordBonuses()
	{
		foreach (var side in new[] { BattleSide.Player, BattleSide.Enemy })
		{
			var units = SlotsOf(side).Where(c => c != null && c.IsAlive).ToList();
			foreach (var lord in units)
			{
				var passive = lord.GetPassive(CombatPassiveKind.Lord);
				if (passive == null)
					continue;
				foreach (var subject in units.Where(c => c.TypeKey == lord.TypeKey && !c.HasLordBonus))
				{
					subject.HasLordBonus = true;
					subject.Deadliness += passive.Amount;
					subject.Attack += passive.Amount * SpecialAttributes.AttackPerDeadliness;
					subject.MaxHealth += passive.Amount * SpecialAttributes.HealthPerStrength;
					subject.Health += passive.Amount * SpecialAttributes.HealthPerStrength;
				}
			}
		}
	}

	// Champion: a unit fighting alone on its side (or in the Arena) gets its Champion bonus once more,
	// once per battle; checked at the start of every round, so it kicks in when the last ally falls
	private void ApplyChampionBonuses()
	{
		foreach (var side in new[] { BattleSide.Player, BattleSide.Enemy })
		{
			var units = SlotsOf(side).Where(c => c != null && c.IsAlive).ToList();
			foreach (var champion in units)
			{
				var passive = champion.GetPassive(CombatPassiveKind.Champion);
				if (passive == null || champion.HasChampionBonus || (units.Count > 1 && !Arena))
					continue;
				champion.HasChampionBonus = true;
				champion.Attack += passive.Amount;
				champion.Defence += passive.Amount;
				champion.MaxHealth += passive.HealthBonus;
				champion.Health += passive.HealthBonus;
			}
		}
	}

	// Charge: the front tile a back-row unit steps into - an empty one first, then one held by an
	// archer (who is better off in the back), otherwise the upper one; -1 when it isn't in the back row
	public int ChargeSlot(Combatant actor)
	{
		if (!BattleFormation.IsBack(actor.Slot))
			return -1;
		var allies = AlliesOf(actor);
		return BattleFormation.GuardsOf(actor.Slot)
			.OrderBy(slot => allies[slot] == null || !allies[slot].IsAlive ? 0 : allies[slot].Ranged ? 1 : 2)
			.First();
	}

	// Hit and Run: the back tile a front-row unit steps back into - an empty one first, then one held by a
	// melee ally (archers and casters stay in the back), closest to its lane; -1 when there is none or it
	// isn't in the front row (then it only strikes)
	public int RetreatSlot(Combatant actor)
	{
		if (BattleFormation.IsBack(actor.Slot))
			return -1;
		var allies = AlliesOf(actor);
		bool Free(int slot) => allies[slot] == null || !allies[slot].IsAlive;
		float lane = BattleFormation.Lane(actor.Slot);
		return BattleFormation.BackSlots
			.Where(slot => Free(slot) || !allies[slot].Ranged)
			.OrderBy(slot => Free(slot) ? 0 : 1)
			.ThenBy(slot => Math.Abs(BattleFormation.Lane(slot) - lane))
			.DefaultIfEmpty(-1).First();
	}

	// Empty when the ability can be used now, otherwise why not
	public string WhyCantUse(Combatant caster, CombatAbility ability)
	{
		if (caster.RootedTurns > 0)
			return $"Held by {caster.RootName}";
		if (caster.CooldownLeft(ability) > 0)
			return $"Ready in {caster.CooldownLeft(ability)} turns";
		if (caster.Mana < ability.ManaCost)
			return $"Needs {ability.ManaCost} mana";
		if (ability.Kind == CombatAbilityKind.Charge && !BattleFormation.IsBack(caster.Slot))
			return "Only from the back row";
		if (ability.Kind == CombatAbilityKind.HitAndRun && BattleFormation.IsBack(caster.Slot))
			return "Only from the front row";
		if (ability.Kind == CombatAbilityKind.SummonEgg && (ability.Summon == null || FreeSlots(AlliesOf(caster)).Count == 0))
			return "No free tile";
		return "";
	}

	public bool CanUse(Combatant caster, CombatAbility ability) => WhyCantUse(caster, ability) == "";

	// The Dark Lord casts `spell` from his tower between two turns (see BattleScreen); the screen has
	// paid its mana from the stockpile already. The caster may be him standing in the battle, or a
	// copy outside any slot. A target that died meanwhile is replaced by the weakest enemy (or the
	// most wounded ally). His own mana and cooldowns in the battle stay as they were.
	public List<BattleEvent> CastFromAfar(Combatant caster, CombatAbility spell, Combatant target)
	{
		var events = new List<BattleEvent>();
		if (spell.NeedsTarget)
		{
			var valid = ValidTargets(caster, spell);
			if (target == null || !valid.Contains(target))
				target = spell.TargetsAlly ? MostWounded(caster) : valid.OrderBy(enemy => enemy.Health).FirstOrDefault();
			if (target == null)
				return events;
		}
		int mana = caster.Mana;
		bool hadCooldown = caster.Cooldowns.TryGetValue(spell, out int cooldown);
		caster.Mana = spell.ManaCost;
		Use(caster, spell, target, events);
		caster.Mana = mana;
		if (hadCooldown)
			caster.Cooldowns[spell] = cooldown;
		else
			caster.Cooldowns.Remove(spell);
		HandleDeaths(events);
		return events;
	}

	public List<BattleEvent> TakeTurn(Combatant actor)
	{
		var events = new List<BattleEvent>();
		if (actor.HatchInto != null)
		{
			// An egg doesn't act: it counts down, then hatches in its own slot
			Hatch(actor, events);
			HandleDeaths(events);
			return events;
		}
		if (actor.StunnedTurns > 0)
		{
			actor.StunnedTurns--;
			events.Add(new SkipEvent { Actor = actor, Message = $"{Label(actor)} is stunned and skips the turn" });
		}
		else if (actor.RootedTurns > 0)
		{
			// Held by roots: takes the damage, no abilities; ranged units can still shoot, melee units can't strike
			actor.RootedTurns--;
			int damage = Math.Min(actor.Health, actor.RootDamage);
			actor.Health -= damage;
			bool shoots = actor.IsAlive && actor.Ranged;
			events.Add(new RootedTurnEvent
			{
				Actor = actor,
				Damage = damage,
				Killed = !actor.IsAlive,
				Message = $"{Label(actor)} is held by {actor.RootName}" + (damage > 0 ? $": takes {damage} damage" : "") + (!actor.IsAlive ? ", killed" : shoots ? " and can only shoot" : " and can't strike"),
			});
			actor.QueuedAbility = null;
			actor.QueuedAbilityTarget = null;
			var target = shoots ? PlannedTarget(actor) : null;
			if (target != null)
				events.Add(Hit(actor, target, null));
		}
		else
		{
			// Stunned and rooted units keep their move for when they're free
			if (actor.QueuedMove == actor.Slot)
				actor.QueuedMove = -1;
			int moveTo = actor.IsPlayer ? actor.QueuedMove : AiMoveSlot(actor);
			if (moveTo >= 0)
				Move(actor, moveTo, events);
			else
				ChooseAndAct(actor, events);
		}
		EndTurn(actor, events);
		HandleDeaths(events);
		return events;
	}

	private void Hatch(Combatant egg, List<BattleEvent> events)
	{
		egg.HatchTurns--;
		if (egg.HatchTurns > 0)
		{
			events.Add(new HatchEvent { Actor = egg, TurnsLeft = egg.HatchTurns, Message = $"{Label(egg)} pulses: hatches in {egg.HatchTurns} turns" });
			return;
		}
		var hatched = Combatant.Spawn(egg.HatchInto, egg.Side);
		hatched.Slot = egg.Slot;
		AlliesOf(egg)[egg.Slot] = hatched;
		egg.HatchInto = null;
		events.Add(new HatchEvent { Actor = egg, Hatched = hatched, Message = $"{Label(egg)} hatches: a {hatched.Name} crawls out" });
	}

	// Death Explosion and Death Blast of units that fell this turn; explosions can kill more units, so it repeats
	private void HandleDeaths(List<BattleEvent> events)
	{
		bool again = true;
		while (again)
		{
			again = false;
			foreach (var fallen in All.Where(c => !c.IsAlive && !c.DeathHandled).ToList())
			{
				fallen.DeathHandled = true;
				var explosion = fallen.GetPassive(CombatPassiveKind.DeathExplosion);
				var killer = fallen.KilledInMeleeBy;
				if (explosion != null && killer != null && killer.IsAlive)
				{
					events.Add(Explode(fallen, explosion, new[] { killer }, "explodes on"));
					again = true;
				}
				var blast = fallen.GetPassive(CombatPassiveKind.DeathBlast);
				if (blast != null)
				{
					var opponents = OpponentsOf(fallen);
					var front = FrontRow(opponents);
					if (front.Count > 0)
					{
						events.Add(Explode(fallen, blast, front, "bursts over"));
						again = true;
					}
				}
			}
		}
		CheckRegeneration(events);
	}

	// Regeneration: units that dropped below half health this turn start healing, once per battle
	private void CheckRegeneration(List<BattleEvent> events)
	{
		foreach (var unit in All.Where(c => c.IsAlive && !c.RegenerationUsed && IsWeak(c)))
		{
			var regeneration = unit.GetPassive(CombatPassiveKind.Regeneration);
			if (regeneration == null)
				continue;
			unit.RegenerationUsed = true;
			unit.Buffs.Add(new CombatBuff { Source = regeneration.Name, HealPerTurn = regeneration.Amount, TurnsLeft = regeneration.Duration });
			events.Add(new PassiveEvent
			{
				Actor = unit,
				Passive = regeneration,
				Message = $"{Label(unit)}'s {regeneration.Name} kicks in: +{regeneration.Amount} health at the end of each of its next {regeneration.Duration} turns",
			});
		}
	}

	private ExplosionEvent Explode(Combatant fallen, CombatPassive passive, IEnumerable<Combatant> victims, string verb)
	{
		var explosion = new ExplosionEvent { Actor = fallen, Passive = passive };
		foreach (var victim in victims)
		{
			int damage = Math.Min(victim.Health, passive.Amount);
			victim.Health -= damage;
			explosion.Hits.Add((victim, damage, !victim.IsAlive));
		}
		explosion.Message = $"{Label(fallen)}'s {passive.Name} {verb} " + string.Join(", ", explosion.Hits.Select(h => $"{Label(h.Target)} ({h.Damage}" + (h.Killed ? ", killed)" : ")")));
		return explosion;
	}

	// Free tiles of `side` for an egg: empty ones, then fallen units' bodies; back row first
	private List<int> FreeSlots(Combatant[] slots) =>
		Enumerable.Range(0, BattleFormation.SlotCount)
			.Where(slot => slots[slot] == null || !slots[slot].IsAlive)
			.OrderBy(slot => slots[slot] == null ? 0 : 1).ThenBy(slot => BattleFormation.IsBack(slot) ? 0 : 1).ToList();

	// Living units in the front row of `slots` (Cleave, Death Blast)
	private static List<Combatant> FrontRow(Combatant[] slots) =>
		BattleFormation.FrontSlots.Select(slot => slots[slot]).Where(c => c != null && c.IsAlive).ToList();

	private bool HasEgg(Combatant caster) => AlliesOf(caster).Any(c => c != null && c.IsAlive && c.HatchInto != null);

	// The actor's turn goes on swapping places with whoever stands in `slot` (a fallen unit's body too).
	// Their other orders stay for the next turn, unless the new places put the targets out of reach.
	private void Move(Combatant actor, int slot, List<BattleEvent> events)
	{
		actor.QueuedMove = -1;
		var slots = AlliesOf(actor);
		int from = actor.Slot;
		var other = slots[slot];
		slots[from] = other;
		if (other != null)
			other.Slot = from;
		slots[slot] = actor;
		actor.Slot = slot;
		events.Add(new MoveEvent
		{
			Actor = actor,
			SwappedWith = other,
			Message = $"{Label(actor)} moves to the {BattleFormation.SlotName(slot)}" + (other != null && other.IsAlive ? $", swapping places with {Label(other)}" : ""),
		});
		DropUnreachableOrders(actor);
		if (other != null)
			DropUnreachableOrders(other);
	}

	// Orders the unit can't carry out from where it stands now; it falls back to the closest target
	private void DropUnreachableOrders(Combatant combatant)
	{
		if (combatant.OrderedTarget != null && !ReachableTargets(combatant).Contains(combatant.OrderedTarget))
			combatant.OrderedTarget = null;
		var ability = combatant.QueuedAbility;
		if (ability != null && ability.NeedsTarget && !ValidTargets(combatant, ability).Contains(combatant.QueuedAbilityTarget))
		{
			combatant.QueuedAbility = null;
			combatant.QueuedAbilityTarget = null;
		}
	}

	// Neutral AI: archers in the front row step back behind a melee unit (or into a free back slot),
	// and melee units that lose attack in the back row step up into a free front slot or in front of
	// an archer. -1 when the unit stays where it is.
	private int AiMoveSlot(Combatant actor)
	{
		var allies = AlliesOf(actor);
		bool Free(int slot) => allies[slot] == null || !allies[slot].IsAlive;
		IEnumerable<int> candidates;
		if (actor.Ranged && !BattleFormation.IsBack(actor.Slot))
			candidates = BattleFormation.BackSlots.Where(slot => Free(slot) || !allies[slot].Ranged);
		else if (HasBackRowPenalty(actor))
			candidates = BattleFormation.FrontSlots.Where(slot => Free(slot) || allies[slot].Ranged);
		else
			return -1;
		float lane = BattleFormation.Lane(actor.Slot);
		return candidates.OrderBy(slot => Math.Abs(BattleFormation.Lane(slot) - lane)).DefaultIfEmpty(-1).First();
	}

	private void ChooseAndAct(Combatant actor, List<BattleEvent> events)
	{
		CombatAbility ability = null;
		Combatant target = null;
		if (actor.IsPlayer)
		{
			if (actor.QueuedAbility != null && CanUse(actor, actor.QueuedAbility))
			{
				ability = actor.QueuedAbility;
				target = actor.QueuedAbilityTarget;
			}
			actor.QueuedAbility = null;
			actor.QueuedAbilityTarget = null;
		}
		if (ability == null && (!actor.IsPlayer || AutoCastPlayerAbilities))
		{
			ability = actor.Abilities.FirstOrDefault(a => CanUse(actor, a) && WorthUsing(actor, a));
		}

		if (ability != null)
		{
			if (ability.NeedsTarget)
			{
				var valid = ValidTargets(actor, ability);
				if (target == null || !valid.Contains(target))
					target = ability.TargetsAlly ? MostWounded(actor)
						: actor.IsPlayer ? BattleFormation.DefaultTarget(actor, OpponentsOf(actor), true)
						// Neutrals root the strongest melee enemy that isn't held already (rooted archers still shoot), and shoot the weakest
						: ability.Kind == CombatAbilityKind.Roots ? valid.Where(enemy => enemy.RootedTurns == 0).OrderBy(enemy => enemy.Ranged).ThenByDescending(enemy => enemy.Attack).FirstOrDefault()
						// and poison someone who isn't poisoned yet, the healthiest first (the poison has time to work)
						: ability.Kind == CombatAbilityKind.PoisonSpit ? valid.Where(enemy => enemy.BleedTurns == 0).OrderByDescending(enemy => enemy.Health).FirstOrDefault()
						: valid.OrderBy(enemy => enemy.Health).FirstOrDefault();
				if (target != null)
				{
					Use(actor, ability, target, events);
					return;
				}
			}
			else
			{
				Use(actor, ability, null, events);
				return;
			}
		}

		target = PlannedTarget(actor);
		if (target != null)
			events.Add(Hit(actor, target, null));
	}

	// Neutral AI: don't roar while the side is still roaring, heal only the wounded,
	// save Volley and Whirling Blades for more than one target
	private bool WorthUsing(Combatant actor, CombatAbility ability) => ability.Kind switch
	{
		CombatAbilityKind.Volley => OpponentsOf(actor).Count(enemy => enemy != null && enemy.IsAlive) > 1,
		CombatAbilityKind.WhirlingBlades => ReachableTargets(actor).Count > 1,
		CombatAbilityKind.Cleave => FrontRow(OpponentsOf(actor)).Count > 1,
		CombatAbilityKind.Freeze => ReachableTargets(actor).Any(enemy => enemy.StunnedTurns == 0),
		CombatAbilityKind.Bleed => ReachableTargets(actor).Any(enemy => enemy.BleedTurns == 0),
		CombatAbilityKind.PoisonSpit => ValidTargets(actor, ability).Any(enemy => enemy.BleedTurns == 0),
		CombatAbilityKind.SummonEgg => !HasEgg(actor),
		CombatAbilityKind.CrushDefence => ReachableTargets(actor).Any(enemy => !enemy.Buffs.Any(buff => buff.Source == ability.Name)),
		CombatAbilityKind.Charge => ChargeSlot(actor) >= 0,
		CombatAbilityKind.HitAndRun => PlannedTarget(actor) != null,
		CombatAbilityKind.ShellGuard => !actor.Buffs.Any(buff => buff.Source == ability.Name) && OpponentsOf(actor).Any(enemy => enemy != null && enemy.IsAlive),
		CombatAbilityKind.Roots => OpponentsOf(actor).Any(enemy => enemy != null && enemy.IsAlive && enemy.RootedTurns == 0),
		CombatAbilityKind.Taunt => OpponentsOf(actor).Any(enemy => enemy != null && enemy.IsAlive && (enemy.TauntTurns == 0 || enemy.TauntedBy?.IsAlive != true)),
		CombatAbilityKind.Rejuvenation => AlliesOf(actor).Any(ally => ally != null && ally.IsAlive && ally.Health < ally.MaxHealth
			&& !ally.Buffs.Any(buff => buff.Source == ability.Name)),
		CombatAbilityKind.Roar or CombatAbilityKind.Fortify => !actor.Buffs.Any(buff => buff.Source == ability.Name),
		CombatAbilityKind.Heal or CombatAbilityKind.HealAll => AlliesOf(actor).Any(ally => ally != null && ally.IsAlive && ally.Health < ally.MaxHealth),
		_ => true,
	};

	private void Use(Combatant actor, CombatAbility ability, Combatant target, List<BattleEvent> events)
	{
		actor.Mana -= ability.ManaCost;
		if (ability.Cooldown > 0)
			actor.Cooldowns[ability] = ability.Cooldown + 1; // +1: this turn's countdown is in EndTurn
		switch (ability.Kind)
		{
			case CombatAbilityKind.Roar:
			case CombatAbilityKind.Fortify:
				bool fortify = ability.Kind == CombatAbilityKind.Fortify;
				var buff = new BuffEvent { Actor = actor, Ability = ability };
				foreach (var ally in AlliesOf(actor))
				{
					if (ally == null || !ally.IsAlive)
						continue;
					ally.Buffs.RemoveAll(b => b.Source == ability.Name); // refresh, don't stack
					ally.Buffs.Add(new CombatBuff
					{
						Source = ability.Name,
						AttackBonus = fortify ? 0 : ability.Amount,
						DefenceBonus = fortify ? ability.Amount : 0,
						InitiativeBonus = fortify ? 0 : ability.Initiative,
						TurnsLeft = ability.Duration,
						SkipNextCountdown = ally == actor,
					});
					buff.Affected.Add(ally);
				}
				string gain = $"+{ability.Amount} {(fortify ? "defence" : "attack")}" + (!fortify && ability.Initiative > 0 ? $" and +{ability.Initiative} initiative" : "");
				if (!fortify && ability.Initiative > 0)
					buff.Effect = $"{StatIcons.Bb(Stat.Attack, $"+{ability.Amount}", 18)}  {StatIcons.Bb(Stat.Initiative, $"+{ability.Initiative}", 18)}";
				buff.Message = $"{Label(actor)} uses {ability.Name}: {gain} to {buff.Affected.Count} allies for {ability.Duration} turns";
				events.Add(buff);
				break;
			case CombatAbilityKind.Firebolt:
			case CombatAbilityKind.AimedShot:
			case CombatAbilityKind.Freeze:
			case CombatAbilityKind.Bleed:
			case CombatAbilityKind.CrushDefence:
				events.Add(Hit(actor, target, ability));
				break;
			case CombatAbilityKind.Charge:
				int chargeSlot = ChargeSlot(actor);
				if (chargeSlot >= 0)
					Move(actor, chargeSlot, events);
				var charged = PlannedTarget(actor);
				if (charged != null)
					events.Add(Hit(actor, charged, ability));
				break;
			case CombatAbilityKind.Blizzard:
			case CombatAbilityKind.Fireball:
			case CombatAbilityKind.Volley:
			case CombatAbilityKind.WhirlingBlades:
			case CombatAbilityKind.Cleave:
				var area = new AreaEvent { Actor = actor, Ability = ability };
				var struck = ability.Kind == CombatAbilityKind.WhirlingBlades ? ReachableTargets(actor)
					: ability.Kind == CombatAbilityKind.Cleave ? FrontRow(OpponentsOf(actor))
					: OpponentsOf(actor).Where(enemy => enemy != null && enemy.IsAlive).ToList();
				foreach (var enemy in struck)
					area.Hits.Add(Hit(actor, enemy, ability));
				area.Message = $"{Label(actor)} {(ability.IsSpell ? "casts" : "uses")} {ability.Name} at {area.Hits.Count} enemies";
				events.Add(area);
				break;
			case CombatAbilityKind.ManaSteal:
				events.Add(StealMana(actor, target, ability));
				break;
			case CombatAbilityKind.Heal:
			case CombatAbilityKind.HealAll:
				var heal = new HealEvent { Actor = actor, Ability = ability };
				var patients = ability.Kind == CombatAbilityKind.Heal ? new[] { target } : AlliesOf(actor).Where(ally => ally != null && ally.IsAlive).ToArray();
				foreach (var patient in patients)
				{
					if (!patient.CanBeHealed)
						continue;
					int healed = Math.Min(HealAmount(actor, ability), patient.MaxHealth - patient.Health);
					patient.Health += healed;
					heal.Healed.Add((patient, healed));
				}
				heal.Message = $"{Label(actor)} casts {ability.Name}: " + string.Join(", ", heal.Healed.Select(h => $"{Label(h.Target)} +{h.Amount} health"));
				events.Add(heal);
				break;
			case CombatAbilityKind.Roots:
				target.RootedTurns = Math.Max(target.RootedTurns, ability.Duration);
				target.RootDamage = ability.Amount;
				target.RootName = ability.Name.ToLower();
				events.Add(new RootEvent
				{
					Actor = actor,
					Ability = ability,
					Target = target,
					Message = $"{Label(actor)} casts {ability.Name} at {Label(target)}: held for {ability.Duration} turns" + (ability.Amount > 0 ? $", {ability.Amount} damage each" : ""),
				});
				break;
			case CombatAbilityKind.HitAndRun:
				var struckTarget = PlannedTarget(actor);
				if (struckTarget != null)
					events.Add(Hit(actor, struckTarget, ability));
				int retreat = RetreatSlot(actor);
				if (actor.IsAlive && retreat >= 0)
					Move(actor, retreat, events);
				break;
			case CombatAbilityKind.ShellGuard:
				int doubled = Math.Max(0, actor.Defence);
				actor.Buffs.RemoveAll(b => b.Source == ability.Name); // refresh, don't stack
				actor.Buffs.Add(new CombatBuff { Source = ability.Name, DefenceBonus = doubled, TurnsLeft = ability.Duration, SkipNextCountdown = true });
				var shell = new BuffEvent { Actor = actor, Ability = ability, Effect = StatIcons.Bb(Stat.Defence, $"+{doubled}", 18) };
				shell.Affected.Add(actor);
				shell.Message = $"{Label(actor)} uses {ability.Name}: defence doubled (+{doubled}) for {ability.Duration} turns";
				events.Add(shell);
				break;
			case CombatAbilityKind.PoisonSpit:
				// A stronger or longer poison replaces a weaker one, it never stacks
				target.BleedTurns = Math.Max(target.BleedTurns, ability.Duration);
				target.BleedDamage = Math.Max(target.BleedDamage, ability.Amount);
				target.Poisoned = true;
				events.Add(new HitEvent
				{
					Actor = actor,
					Target = target,
					Ability = ability,
					Bleeding = true,
					Message = $"{Label(actor)} uses {ability.Name} on {Label(target)}: poisoned, {target.BleedDamage} damage for {target.BleedTurns} turns",
				});
				break;
			case CombatAbilityKind.SummonEgg:
				var allies = AlliesOf(actor);
				int eggSlot = FreeSlots(allies).First();
				var egg = Combatant.Spawn(ability.Summon, actor.Side);
				egg.HatchInto = ability.HatchInto;
				egg.HatchTurns = ability.Duration;
				egg.Slot = eggSlot;
				var replaced = allies[eggSlot];
				allies[eggSlot] = egg;
				events.Add(new SummonEvent
				{
					Actor = actor,
					Ability = ability,
					Summoned = egg,
					Replaced = replaced,
					Message = $"{Label(actor)} uses {ability.Name}: a {egg.Name} appears in the {BattleFormation.SlotName(eggSlot)}, hatching in {ability.Duration} turns",
				});
				break;
			case CombatAbilityKind.Taunt:
				var taunt = new BuffEvent { Actor = actor, Ability = ability };
				foreach (var enemy in OpponentsOf(actor))
				{
					if (enemy == null || !enemy.IsAlive)
						continue;
					enemy.TauntedBy = actor;
					enemy.TauntTurns = ability.Duration;
					taunt.Affected.Add(enemy);
				}
				taunt.Message = $"{Label(actor)} uses {ability.Name}: {taunt.Affected.Count} enemies must attack it for {ability.Duration} turns";
				events.Add(taunt);
				break;
			case CombatAbilityKind.Rejuvenation:
				var rejuvenation = new BuffEvent { Actor = actor, Ability = ability };
				foreach (var ally in AlliesOf(actor))
				{
					if (ally == null || !ally.IsAlive)
						continue;
					ally.Buffs.RemoveAll(b => b.Source == ability.Name); // refresh, don't stack
					ally.Buffs.Add(new CombatBuff
					{
						Source = ability.Name,
						HealPerTurn = ability.Amount,
						TurnsLeft = ability.Duration,
						SkipNextCountdown = ally == actor,
					});
					rejuvenation.Affected.Add(ally);
				}
				rejuvenation.Message = $"{Label(actor)} casts {ability.Name}: {rejuvenation.Affected.Count} allies heal {ability.Amount} per turn for {ability.Duration} turns";
				events.Add(rejuvenation);
				break;
			case CombatAbilityKind.Curse:
			case CombatAbilityKind.CurseAll:
				var curse = new BuffEvent { Actor = actor, Ability = ability };
				var victims = ability.Kind == CombatAbilityKind.Curse ? new[] { target } : OpponentsOf(actor).Where(enemy => enemy != null && enemy.IsAlive).ToArray();
				foreach (var victim in victims)
				{
					victim.Buffs.RemoveAll(b => b.Source == ability.Name); // refresh, don't stack
					victim.Buffs.Add(new CombatBuff { Source = ability.Name, AttackBonus = -ability.Amount, TurnsLeft = ability.Duration });
					curse.Affected.Add(victim);
				}
				curse.Message = $"{Label(actor)} casts {ability.Name}: -{ability.Amount} attack to {string.Join(", ", victims.Select(Label))} for {ability.Duration} turns";
				events.Add(curse);
				break;
		}
	}

	private HitEvent Hit(Combatant attacker, Combatant target, CombatAbility ability)
	{
		int attack = EffectiveAttack(attacker);
		int defence = target.Defence + target.BuffDefence + (target.GetPassive(CombatPassiveKind.BarkSkin)?.Amount ?? 0);
		if (!BattleFormation.IsBack(target.Slot))
			defence += target.GetPassive(CombatPassiveKind.Defender)?.Amount ?? 0;
		// Crush Defence can take it below 0; it never goes under nothing
		defence = Math.Max(0, defence);
		bool contempt = false;
		if (ability != null && ability.IsSpell)
		{
			attack = SpellAttack(attacker, ability);
			defence /= 2;
		}
		else if (ability?.Kind == CombatAbilityKind.AimedShot)
		{
			attack += ability.Amount;
			defence /= 2;
		}
		else if (ability?.Kind == CombatAbilityKind.Volley)
			attack = Math.Max(0, attack - ability.Amount);
		else if (ability?.Kind is CombatAbilityKind.WhirlingBlades or CombatAbilityKind.Freeze or CombatAbilityKind.Charge or CombatAbilityKind.CrushDefence or CombatAbilityKind.HitAndRun or CombatAbilityKind.Cleave)
			attack += ability.Amount;
		else if (ability == null && IsWeak(target))
		{
			var contemptPassive = attacker.GetPassive(CombatPassiveKind.ContemptForTheWeak);
			if (contemptPassive != null)
			{
				attack += contemptPassive.Amount;
				contempt = true;
			}
		}
		var hit = new HitEvent { Actor = attacker, Target = target, Ability = ability, AttackValue = attack };
		hit.DefenceRoll = BattleMath.RollDefence(defence, _rng);
		hit.Damage = BattleMath.Damage(attack, hit.DefenceRoll);

		var critical = attacker.GetPassive(CombatPassiveKind.Critical);
		if (ability == null && critical != null && hit.Damage > 0 && _rng.NextDouble() < critical.Chance)
		{
			hit.Critical = true;
			hit.Damage = (int)MathF.Round(hit.Damage * critical.Multiplier);
		}

		if ((ability == null || !ability.IsSpell) && hit.Damage > 0)
		{
			var shield = target.GetPassive(CombatPassiveKind.ShieldBlock);
			var evasion = target.GetPassive(CombatPassiveKind.Evasion);
			if (shield != null && _rng.NextDouble() < shield.Chance)
				hit.ShieldBlocked = true;
			else if (evasion != null && _rng.NextDouble() < evasion.Chance)
				hit.Dodged = true;
			if (hit.ShieldBlocked || hit.Dodged)
				hit.Damage = 0;
		}

		target.Health = Math.Max(0, target.Health - hit.Damage);
		hit.Killed = !target.IsAlive;

		var stun = attacker.GetPassive(CombatPassiveKind.Stun);
		if (ability == null && stun != null && hit.Damage > 0 && !hit.Killed && _rng.NextDouble() < stun.Chance)
		{
			hit.Stunned = true;
			target.StunnedTurns = Math.Max(target.StunnedTurns, stun.Amount);
		}
		if (ability?.Kind is CombatAbilityKind.Freeze or CombatAbilityKind.Blizzard && !hit.ShieldBlocked && !hit.Dodged && !hit.Killed)
		{
			hit.Frozen = true;
			target.StunnedTurns = Math.Max(target.StunnedTurns, ability.Duration);
		}
		if (ability?.Kind == CombatAbilityKind.Bleed && !hit.ShieldBlocked && !hit.Dodged && !hit.Killed)
		{
			// A stronger or longer bleed replaces a weaker one, it never stacks
			int perTurn = BleedPerTurn(attacker, ability);
			hit.Bleeding = true;
			target.BleedTurns = Math.Max(target.BleedTurns, ability.Duration);
			target.BleedDamage = Math.Max(target.BleedDamage, perTurn);
			target.BleedBlocksHealing |= ability.PreventsHealing;
			target.Poisoned = false;
		}
		if (ability?.Kind == CombatAbilityKind.CrushDefence && !hit.ShieldBlocked && !hit.Dodged && !hit.Killed && attacker.Deadliness > 0)
		{
			// Refreshes, doesn't stack
			hit.DefenceCrushed = attacker.Deadliness;
			target.Buffs.RemoveAll(buff => buff.Source == ability.Name);
			target.Buffs.Add(new CombatBuff { Source = ability.Name, DefenceBonus = -attacker.Deadliness, TurnsLeft = ability.Duration });
		}
		// Frost Armor: striking it in melee can freeze the attacker
		var frostArmor = target.GetPassive(CombatPassiveKind.FrostArmor);
		bool meleeStrike = !attacker.Ranged && (ability == null || ability.IsMeleeHit || ability.Kind is CombatAbilityKind.WhirlingBlades or CombatAbilityKind.Cleave);
		if (frostArmor != null && meleeStrike && !hit.Dodged && attacker.IsAlive && _rng.NextDouble() < frostArmor.Chance)
		{
			hit.AttackerFrozen = true;
			attacker.StunnedTurns = Math.Max(attacker.StunnedTurns, frostArmor.Amount);
		}
		// Death Explosion goes off on the melee killer once the turn's blows are done (see HandleDeaths)
		if (hit.Killed && meleeStrike)
			target.KilledInMeleeBy = attacker;

		string how = ability == null ? "hits" : ability.IsSpell ? $"casts {ability.Name} at" : $"uses {ability.Name} on";
		string damage = hit.ShieldBlocked ? "0 (shield block)"
			: hit.Dodged ? "0 (dodged)"
			: hit.Critical ? $"{BattleMath.Damage(attack, hit.DefenceRoll)}, critical x{critical.Multiplier:0.#} = {hit.Damage}"
			: hit.Damage.ToString();
		hit.Message = $"{Label(attacker)} {how} {Label(target)}{(contempt ? " (contempt for the weak)" : "")}{(IsBerserk(attacker) && (ability == null || !ability.IsSpell) ? " (berserk)" : "")}: {attack} attack - {hit.DefenceRoll} defence = {damage}" + (hit.Stunned ? ", stunned" : "") + (hit.Frozen ? ", frozen" : "") + (hit.Bleeding ? $", bleeds {target.BleedDamage} for {target.BleedTurns} turns" : "") + (hit.DefenceCrushed > 0 ? $", -{hit.DefenceCrushed} defence for {ability.Duration} turns" : "") + (hit.Killed ? ", killed" : "") + (hit.AttackerFrozen ? $"; {Label(attacker)} is frozen by {Label(target)}'s {frostArmor.Name}" : "");
		return hit;
	}

	// Mana Steal: takes the target's mana; a target without any takes damage instead
	private HitEvent StealMana(Combatant caster, Combatant target, CombatAbility ability)
	{
		var hit = new HitEvent { Actor = caster, Target = target, Ability = ability };
		int stolen = Math.Min(ability.Amount, target.Mana);
		if (stolen > 0)
		{
			target.Mana -= stolen;
			caster.Mana = Math.Min(caster.MaxMana, caster.Mana + stolen);
			hit.ManaStolen = stolen;
			hit.Message = $"{Label(caster)} casts {ability.Name} at {Label(target)}: steals {stolen} mana";
		}
		else
		{
			hit.Damage = Math.Min(target.Health, ability.EmptyDamage);
			target.Health -= hit.Damage;
			hit.Killed = !target.IsAlive;
			hit.Message = $"{Label(caster)} casts {ability.Name} at {Label(target)}: no mana to steal, drains {hit.Damage} health instead" + (hit.Killed ? ", killed" : "");
		}
		return hit;
	}

	private void EndTurn(Combatant actor, List<BattleEvent> events)
	{
		if (actor.IsAlive && actor.BleedTurns > 0)
		{
			actor.BleedTurns--;
			int bled = Math.Min(actor.Health, actor.BleedDamage);
			actor.Health -= bled;
			events.Add(new BleedTickEvent
			{
				Actor = actor,
				Damage = bled,
				Killed = !actor.IsAlive,
				Poison = actor.Poisoned,
				Message = $"{Label(actor)} {(actor.Poisoned ? "loses" : "bleeds")} {bled} health{(actor.Poisoned ? " to poison" : "")}" + (!actor.IsAlive ? ", killed" : ""),
			});
			if (actor.BleedTurns == 0)
			{
				actor.BleedDamage = 0;
				actor.BleedBlocksHealing = false;
				actor.Poisoned = false;
			}
		}
		// Rejuvenation heals before counting down; not on the turn it was cast by this unit
		int heal = actor.IsAlive && actor.CanBeHealed ? actor.Buffs.Where(buff => !buff.SkipNextCountdown).Sum(buff => buff.HealPerTurn) : 0;
		heal = Math.Min(heal, actor.MaxHealth - actor.Health);
		if (heal > 0)
		{
			actor.Health += heal;
			var tick = new HealEvent { Actor = actor, Message = $"{Label(actor)} regrows {heal} health" };
			tick.Healed.Add((actor, heal));
			events.Add(tick);
		}
		foreach (var buff in actor.Buffs)
		{
			if (buff.SkipNextCountdown)
				buff.SkipNextCountdown = false;
			else
				buff.TurnsLeft--;
		}
		actor.Buffs.RemoveAll(buff => buff.TurnsLeft <= 0);
		if (actor.TauntTurns > 0)
			actor.TauntTurns--;
		foreach (var ability in actor.Cooldowns.Keys.ToList())
			actor.Cooldowns[ability] = Math.Max(0, actor.Cooldowns[ability] - 1);
		if (actor.IsAlive)
			actor.Mana = Math.Min(actor.MaxMana, actor.Mana + ManaRegenPerTurn);
	}

	public static string Label(Combatant combatant) => combatant.IsPlayer ? combatant.Name : $"enemy {combatant.Name}";

	// Experience each surviving player unit gets for the enemies killed
	public static int ExperienceFor(IEnumerable<Combatant> killedEnemies, int survivors)
	{
		if (survivors <= 0)
			return 0;
		int total = killedEnemies.Sum(enemy => enemy.MaxHealth * 2 + enemy.Attack * 2);
		return (int)Math.Ceiling(total / (double)survivors);
	}
}
