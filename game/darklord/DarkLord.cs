using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// The player's Dark Lord: a unit (UnitTemplate.IsDarkLord) that never leaves the castle field.
// From his tower he
// - fills the Mana stockpile a little every tick (ManaPerTick, more with skills),
// - casts global spells on the world map (GlobalSpell; field spells wait for a click on the map),
// - casts battle spells into any battle from the battle screen's spell bar (see BattleScreen).
// Every spell is paid with Mana from the stockpile, and each Mana spent teaches him XpPerMana experience.
// He fights in person in battles on the castle field; if he falls, the game is lost (Fallen).
public static class DarkLord
{
	public const float XpPerMana = 5f;

	public static unit Unit { get; private set; }
	public static bool IsAlive => GodotObject.IsInstanceValid(Unit) && Unit.IsInsideTree();

	// Cooldowns, effects, the armed spell or the Dark Lord himself changed
	public static event Action Changed;
	// The Dark Lord died: the game is lost
	public static event Action Fallen;
	// A line for the player (a spell cast, or why it couldn't be)
	public static event Action<string> Notice;

	// A field spell picked on the spell bar, waiting for the player to click a field (see map)
	public static GlobalSpell PendingFieldSpell { get; private set; }

	private static Node _world;
	private static readonly Dictionary<GlobalSpell, int> _cooldowns = new();
	private static float _workSpeed = 1f;
	private static int _workSpeedLeft;
	private static readonly List<Effect> _fieldEffects = new();
	private static float _manaCarry;
	// Agents under Haste: speed multiplier and seconds left
	private static readonly Dictionary<unit, (float Multiplier, int SecondsLeft)> _haste = new();

	// The unit the player has selected on the map (set by the map); unit spells target it
	public static Func<unit> SelectedUnit = () => null;

	// How much faster than normal `agent` moves right now (Haste)
	public static float MoveSpeedMultiplierFor(unit agent) =>
		_haste.TryGetValue(agent, out var haste) && haste.SecondsLeft > 0 ? haste.Multiplier : 1f;

	private static unit SelectedAgent()
	{
		var selected = SelectedUnit?.Invoke();
		return GodotObject.IsInstanceValid(selected) && selected.IsInsideTree() ? selected : null;
	}

	private class Effect
	{
		public GlobalSpell Spell;
		public field Field;
		public Node2D Revealer;
		public int SecondsLeft;
	}

	public static IEnumerable<GlobalSpell> GlobalSpells => IsAlive ? Unit.GlobalSpells : Enumerable.Empty<GlobalSpell>();
	public static IEnumerable<CombatAbility> BattleSpells => IsAlive ? Unit.LordBattleSpells : Enumerable.Empty<CombatAbility>();
	public static float ManaPerTick => IsAlive ? Unit.ManaPerTick : 0;
	// Multiplies how fast every agent's work ticks (Dark Tidings)
	public static float WorkSpeedMultiplier => _workSpeedLeft > 0 ? _workSpeed : 1f;

	// Called by the map once its units and fields exist; `world` holds the fog revealers
	public static void Setup(unit lord, Node world)
	{
		Reset();
		Unit = lord;
		_world = world;
		if (lord != null)
		{
			lord.Died += OnDied;
			lord.Progression.Changed += _ => Changed?.Invoke();
		}
		if (GlobalTickManager.Instance != null)
			GlobalTickManager.Instance.OnTick += Tick;
		Changed?.Invoke();
	}

	// Start of a new game (or leaving the map)
	public static void Reset()
	{
		if (GlobalTickManager.Instance != null)
			GlobalTickManager.Instance.OnTick -= Tick;
		if (GodotObject.IsInstanceValid(Unit))
			Unit.Died -= OnDied;
		foreach (var effect in _fieldEffects)
			End(effect);
		_fieldEffects.Clear();
		_cooldowns.Clear();
		_workSpeedLeft = 0;
		_haste.Clear();
		SelectedUnit = () => null;
		_manaCarry = 0;
		PendingFieldSpell = null;
		Unit = null;
		_world = null;
	}

	private static void OnDied(unit lord)
	{
		Unit = null;
		PendingFieldSpell = null;
		Changed?.Invoke();
		Fallen?.Invoke();
	}

	private static void Tick()
	{
		if (!IsAlive)
			return;
		// Whole points only, so the top bar counts up evenly
		_manaCarry += ManaPerTick;
		int whole = (int)_manaCarry;
		if (whole > 0)
		{
			_manaCarry -= whole;
			PlayerResources.Add(ResourceType.Mana, whole);
		}

		bool changed = false;
		foreach (var spell in _cooldowns.Keys.ToList())
		{
			_cooldowns[spell]--;
			if (_cooldowns[spell] <= 0)
				_cooldowns.Remove(spell);
			changed = true;
		}
		if (_workSpeedLeft > 0)
		{
			_workSpeedLeft--;
			changed = true;
		}
		foreach (var agent in _haste.Keys.ToList())
		{
			var (multiplier, left) = _haste[agent];
			if (left <= 1 || !GodotObject.IsInstanceValid(agent))
				_haste.Remove(agent);
			else
				_haste[agent] = (multiplier, left - 1);
			changed = true;
		}
		foreach (var effect in _fieldEffects.ToList())
		{
			effect.SecondsLeft--;
			if (effect.SecondsLeft <= 0)
			{
				End(effect);
				_fieldEffects.Remove(effect);
			}
			changed = true;
		}
		if (changed)
			Changed?.Invoke();
	}

	public static int CooldownLeft(GlobalSpell spell) => _cooldowns.GetValueOrDefault(spell);

	// Seconds left of the spell's effect (the longest one, for field spells); 0 when not active
	public static int EffectLeft(GlobalSpell spell) => spell.Kind == GlobalSpellKind.WorkSpeed
		? _workSpeedLeft
		: spell.Kind == GlobalSpellKind.Haste ? _haste.Values.Select(h => h.SecondsLeft).DefaultIfEmpty(0).Max()
		: _fieldEffects.Where(e => e.Spell == spell).Select(e => e.SecondsLeft).DefaultIfEmpty(0).Max();

	// Why the spell can't be cast now ("" when it can); `target` is checked only when given
	public static string WhyCantCast(GlobalSpell spell, field target = null)
	{
		if (!IsAlive)
			return "The Dark Lord has fallen";
		if (CooldownLeft(spell) > 0)
			return $"Ready in {CooldownLeft(spell)}s";
		if (PlayerResources.Get(ResourceType.Mana) < spell.ManaCost)
			return $"Needs {spell.ManaCost} mana";
		if (spell.NeedsUnit)
		{
			var agent = SelectedAgent();
			string name = agent?.Template?.Name ?? agent?.Name;
			if (agent == null)
				return "Select one of your agents first";
			if (agent.IsDarkLord)
				return "Select one of your agents (not the Dark Lord)";
			if (agent.OnQuest)
				return $"{name} is busy with a quest";
			if (spell.Kind == GlobalSpellKind.TeleportHome && !agent.isMoving && agent.currentField == Unit.currentField)
				return $"{name} is already at the tower";
		}
		if (target != null && spell.Kind == GlobalSpellKind.FieldRegen && target.resourcesHolder?.Resources.Count is null or 0)
			return "Nothing grows on that field";
		return "";
	}

	// The spell bar button: field spells wait for a field click, the rest are cast at once.
	// Pressing the armed spell again disarms it.
	public static string Press(GlobalSpell spell)
	{
		if (PendingFieldSpell == spell)
		{
			PendingFieldSpell = null;
			Changed?.Invoke();
			return "";
		}
		string why = WhyCantCast(spell);
		if (why != "")
			return why;
		if (spell.NeedsField)
		{
			PendingFieldSpell = spell;
			Changed?.Invoke();
			return "";
		}
		return Cast(spell, null, null);
	}

	public static void CancelPending()
	{
		if (PendingFieldSpell == null)
			return;
		PendingFieldSpell = null;
		Changed?.Invoke();
	}

	// Casts the armed spell at a clicked map spot: on the field there (null when the click missed
	// every field) or, for spells that take any spot (All Seeing Eye), right at `point`.
	// "" when it worked, otherwise why not; a missed field keeps the spell armed.
	public static string CastPendingAt(Vector2 point, field target)
	{
		var spell = PendingFieldSpell;
		if (spell == null)
			return "No spell is waiting for a target";
		if (!spell.TargetsPoint && target == null)
			return "Click a field";
		PendingFieldSpell = null;
		string result = Cast(spell, target, point);
		if (result != "")
			Notice?.Invoke($"{spell.Name}: {result}");
		Changed?.Invoke();
		return result;
	}

	private static string Cast(GlobalSpell spell, field target, Vector2? point)
	{
		string why = WhyCantCast(spell, target);
		if (why != "")
			return why;
		if (spell.NeedsField && target == null && !(spell.TargetsPoint && point != null))
			return "Pick a field";
		var agentTarget = spell.NeedsUnit ? SelectedAgent() : null;
		PlayerResources.TrySpend(ResourceType.Mana, spell.ManaCost);
		Sfx.Play(Sfx.SpellWorld);
		if (spell.Cooldown > 0)
			_cooldowns[spell] = spell.Cooldown;
		Learn(spell.ManaCost);
		switch (spell.Kind)
		{
			case GlobalSpellKind.RevealFog:
				var revealer = new FogRevealer { Radius = spell.Amount };
				Vector2 spot = point ?? target.GlobalPosition;
				revealer.Position = _world is Node2D world ? world.ToLocal(spot) : spot;
				_world?.AddChild(revealer);
				_fieldEffects.Add(new Effect { Spell = spell, Field = target, Revealer = revealer, SecondsLeft = spell.Duration });
				break;
			case GlobalSpellKind.WorkSpeed:
				_workSpeed = spell.Amount;
				_workSpeedLeft = spell.Duration;
				break;
			case GlobalSpellKind.TeleportHome:
				agentTarget.TeleportTo(Unit.currentField);
				break;
			case GlobalSpellKind.Haste:
				_haste[agentTarget] = (spell.Amount, spell.Duration);
				break;
			case GlobalSpellKind.FieldRegen:
				// A second cast on the same field refreshes it
				foreach (var old in _fieldEffects.Where(e => e.Spell.Kind == GlobalSpellKind.FieldRegen && e.Field == target).ToList())
				{
					End(old);
					_fieldEffects.Remove(old);
				}
				target.resourcesHolder.RegenMultiplier = spell.Amount;
				_fieldEffects.Add(new Effect { Spell = spell, Field = target, SecondsLeft = spell.Duration });
				break;
		}
		GD.Print($"[DarkLord] cast {spell.Name}" + (target != null ? $" on {target.Name}" : ""));
		string on = target != null && !spell.TargetsPoint ? $" on {target.type?.Name ?? target.Name}"
			: agentTarget != null ? $" on {agentTarget.Template?.Name ?? agentTarget.Name}"
			: spell.TargetsPoint ? " on a distant land" : "";
		Notice?.Invoke($"The Dark Lord casts {spell.Name}{on} ({spell.EffectText.ToLower()})");
		Changed?.Invoke();
		return "";
	}

	private static void End(Effect effect)
	{
		if (GodotObject.IsInstanceValid(effect.Revealer))
			effect.Revealer.QueueFree();
		if (effect.Spell.Kind == GlobalSpellKind.FieldRegen && GodotObject.IsInstanceValid(effect.Field) && effect.Field.resourcesHolder != null)
			effect.Field.resourcesHolder.RegenMultiplier = 1f;
	}

	// Fields under one of his spells right now, with the spell (for map markers and tooltips)
	public static IEnumerable<(field Field, GlobalSpell Spell, int SecondsLeft)> FieldEffects =>
		_fieldEffects.Where(e => GodotObject.IsInstanceValid(e.Field)).Select(e => (e.Field, e.Spell, e.SecondsLeft));

	// --- Battle spells (cast from the battle screen) -----------------------------------------

	public static string WhyCantCastInBattle(CombatAbility spell)
	{
		if (!IsAlive)
			return "The Dark Lord has fallen";
		if (PlayerResources.Get(ResourceType.Mana) < spell.ManaCost)
			return $"Needs {spell.ManaCost} mana";
		return "";
	}

	// Takes the spell's Mana from the stockpile; false when there isn't enough
	public static bool PayForBattleSpell(CombatAbility spell)
	{
		if (WhyCantCastInBattle(spell) != "" || !PlayerResources.TrySpend(ResourceType.Mana, spell.ManaCost))
			return false;
		Learn(spell.ManaCost);
		return true;
	}

	private static void Learn(int manaSpent)
	{
		if (IsAlive && manaSpent > 0)
			Unit.AddExperience(Mathf.RoundToInt(manaSpent * XpPerMana));
	}
}
