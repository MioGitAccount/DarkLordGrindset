using Godot;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

public partial class unit : Node2D
{
	[Export] public string UnitType = "Warrior";  // Type of unit
	[Export] public UnitTemplate Template;
	// Base stats for this unit; falls back to Template.DefaultStats.
	// From _Ready on it holds the effective stats (base + attribute bonuses), see RecalculateStats.
	[Export] public BattleStats battleStats;
	// Per-unit attributes; falls back to Template.Attributes. From _Ready on: base + skill bonuses.
	[Export] public SpecialAttributes Attributes;

	// Field id (from the map file) the unit starts on; empty = the player's castle
	[Export] public string StartFieldId = "";

	[Export] public float VisibilityRadius = 200f; // Radius for visibility; skills can add to it

	// Abilities the unit starts with; skills add more
	[Export] public Godot.Collections.Array<Ability> Abilities = new Godot.Collections.Array<Ability>();

	// Level, experience, skill points and unlocked skills
	private int _statsLevel; // level the stats were last calculated for (level ups add health)
	public UnitProgression Progression { get; private set; }
	public SkillTree SkillTree => Template?.SkillTree;
	// Bumped whenever stats, attributes, abilities or progression change, so UI knows when to refresh
	public int Revision { get; private set; }
	// Battle traits and actions from the template plus unlocked skills, see RecalculateStats
	public List<CombatPassive> CombatPassives { get; private set; } = new();
	public List<CombatAbility> CombatAbilities { get; private set; } = new();
	// The Dark Lord's spells (template plus skills) and Mana income, see DarkLord
	public bool IsDarkLord => Template?.IsDarkLord == true;
	public List<CombatAbility> LordBattleSpells { get; private set; } = new();
	public List<GlobalSpell> GlobalSpells { get; private set; } = new();
	public float ManaPerTick { get; private set; }
	// Seconds between the 1 HP this unit heals every player unit on its field (0 = doesn't heal), see field
	public int FieldHealInterval { get; private set; }
	// Experience multiplier per ability from skills like Greed (missing = 1)
	private Dictionary<Ability, float> _experienceMultipliers = new();
	// The quest this unit works on; it can't move or use abilities until the quest ends
	public Quest ActiveQuest { get; set; }
	public bool OnQuest => ActiveQuest != null;
	// Raised when the unit dies (in battle), right before it is removed from the game
	public event Action<unit> Died;
	// Items the agent carries, one per slot (see ItemSlot); they add to attributes and stats
	private readonly Dictionary<ItemSlot, Item> _equipment = new();

	private BattleStats _baseStats;
	private SpecialAttributes _baseAttributes;
	private float _baseVisibilityRadius;
	private Godot.Collections.Array<Ability> _baseAbilities;
	private Godot.Sprite2D sprite { get; set; }
	private AnimatedSprite2D animatedSprite;
	public AbilityRunner abilityRunner { get; set; }
	private bool isSelected;
	private float radius = 20f; // Set a radius for detection
	public field currentField{ get; set; }

	//MOVEMENT
	private List<field> path;
	private int pathIndex = 0;
	[Export] public float MoveSpeed = 100f;
	// Seconds to cross one field at Quickness 0; each Quickness point makes the unit 10% faster
	[Export] public float BaseFieldTravelTime = 30f;
	public float FieldTravelTime => BaseFieldTravelTime / Attributes.MoveSpeedMultiplier;
	public bool isMoving;
	private Vector2 startPos;
	private Vector2 targetPos;
	private float moveTimer;

	// Units are hidden while standing on a field and fade in/out when they leave/enter one
	[Export] public float FadeDuration = 1.0f;
	private float _visibility = 1f;
	private Tween _fadeTween;

	public override void _Ready()
	{
		AddToGroup(FogOfWar.ViewerGroup); // the fog reveals VisibilityRadius around this unit

		// Own copies, so changing this unit's attributes or stats never touches the shared template
		_baseAttributes = (Attributes ?? Template?.Attributes)?.Duplicate() as SpecialAttributes ?? new SpecialAttributes();
		_baseStats = (battleStats ?? Template?.DefaultStats)?.Duplicate() as BattleStats ?? new BattleStats();
		_baseVisibilityRadius = VisibilityRadius;
		_baseAbilities = new Godot.Collections.Array<Ability>(Abilities);
		battleStats = null;

		Progression = new UnitProgression();
		Progression.Changed += skillsChanged =>
		{
			if (skillsChanged || Progression.Level != _statsLevel)
				RecalculateStats();
			else
				Revision++;
		};
		RecalculateStats();

		sprite = GetNode<Godot.Sprite2D>("Sprite2D");
		sprite.Scale = new Vector2(0.08f, 0.08f);
		sprite.Texture = GetIcon();
		animatedSprite = GetNode<AnimatedSprite2D>("AnimatedSprite");
		if (Template?.MapSprite != null)
		{
			animatedSprite.SpriteFrames = Template.MapSprite;
			animatedSprite.Scale *= Template.SpriteScale;
			animatedSprite.Visible = true;
			sprite.Visible = false;
			animatedSprite.Play("idle");
		}
		abilityRunner = GetNode<AbilityRunner>("AbilityRunner");
	}
	// Rebuilds attributes, stats, vision and abilities from the base values plus unlocked skills.
	// Damage taken and mana spent carry over.
	private void RecalculateStats()
	{
		var skills = new List<SkillDefinition>();
		if (SkillTree != null)
			foreach (var skill in SkillTree.AllSkills())
				if (Progression.IsUnlocked(skill))
					skills.Add(skill);

		var attributes = (SpecialAttributes)_baseAttributes.Duplicate();
		float vision = _baseVisibilityRadius;
		var abilities = new Godot.Collections.Array<Ability>(_baseAbilities);
		var combatPassives = new List<CombatPassive>();
		var combatAbilities = new List<CombatAbility>();
		var experienceMultipliers = new Dictionary<Ability, float>();
		int fieldHealInterval = 0;
		var lordSpells = new List<CombatAbility>();
		var globalSpells = new List<GlobalSpell>();
		float manaPerTick = Template?.ManaPerTick ?? 0;
		if (Template != null)
		{
			lordSpells.AddRange(Template.LordBattleSpells.Where(s => s != null));
			globalSpells.AddRange(Template.GlobalSpells.Where(s => s != null));
			foreach (var passive in Template.CombatPassives)
				if (passive != null)
					combatPassives.Add(passive);
			foreach (var combatAbility in Template.CombatAbilities)
				if (combatAbility != null)
					combatAbilities.Add(combatAbility);
		}
		foreach (var skill in skills)
		{
			for (int i = 0; i < SpecialAttributes.Count; i++)
				attributes.Set(i, attributes.Get(i) + skill.BonusAttribute(i));
			vision += skill.BonusVision;
			if (skill.GrantedAbility != null && !abilities.Contains(skill.GrantedAbility))
				abilities.Add(skill.GrantedAbility);
			if (skill.GrantedCombatPassive != null && !combatPassives.Contains(skill.GrantedCombatPassive))
				combatPassives.Add(skill.GrantedCombatPassive);
			if (skill.GrantedCombatAbility != null && !combatAbilities.Contains(skill.GrantedCombatAbility))
				combatAbilities.Add(skill.GrantedCombatAbility);
			if (skill.GrantedLordSpell != null && !lordSpells.Contains(skill.GrantedLordSpell))
				lordSpells.Add(skill.GrantedLordSpell);
			if (skill.GrantedGlobalSpell != null && !globalSpells.Contains(skill.GrantedGlobalSpell))
				globalSpells.Add(skill.GrantedGlobalSpell);
			manaPerTick += skill.BonusManaPerTick;
			if (skill.FieldHealInterval > 0 && (fieldHealInterval == 0 || skill.FieldHealInterval < fieldHealInterval))
				fieldHealInterval = skill.FieldHealInterval;
			foreach (var ability in skill.ExperienceBonusAbilities)
				if (ability != null)
					experienceMultipliers[ability] = experienceMultipliers.GetValueOrDefault(ability, 1f) + skill.ExperienceBonus;
		}
		foreach (var item in _equipment.Values)
			for (int i = 0; i < SpecialAttributes.Count; i++)
				attributes.Set(i, attributes.Get(i) + item.Definition.Attributes[i]);
		// Upgrades (Raid II, Firebolt II, ...) take the place of the version they replace
		RemoveReplaced(abilities, a => a.Replaces);
		RemoveReplaced(combatPassives, p => p.Replaces);
		RemoveReplaced(combatAbilities, a => a.Replaces);
		RemoveReplaced(lordSpells, a => a.Replaces);
		RemoveReplaced(globalSpells, s => s.Replaces);

		var stats = attributes.ApplyTo(_baseStats);
		int levelHealth = UnitProgression.HealthPerLevel * (Progression.Level - 1);
		stats.maxHealth += levelHealth;
		stats.health += levelHealth;
		foreach (var skill in skills)
		{
			stats.attack += skill.BonusAttack;
			stats.defence += skill.BonusDefence;
			stats.maxHealth += skill.BonusHealth;
			stats.health += skill.BonusHealth;
		}
		foreach (var item in _equipment.Values)
		{
			stats.attack += item.Definition.Attack;
			stats.defence += item.Definition.Defence;
			stats.maxHealth += item.Definition.Health;
			stats.health += item.Definition.Health;
		}
		if (battleStats != null)
		{
			// Damage taken carries over; taking off a health item never kills
			if (battleStats.maxHealth > 0)
				stats.health = Math.Max(1, stats.maxHealth - (battleStats.maxHealth - battleStats.health));
			stats.mana = Math.Max(0, stats.maxMana - (battleStats.maxMana - battleStats.mana));
		}

		Attributes = attributes;
		battleStats = stats;
		VisibilityRadius = vision;
		Abilities = abilities;
		CombatPassives = combatPassives;
		CombatAbilities = combatAbilities;
		_experienceMultipliers = experienceMultipliers;
		FieldHealInterval = fieldHealInterval;
		LordBattleSpells = lordSpells;
		GlobalSpells = globalSpells;
		ManaPerTick = manaPerTick;
		_statsLevel = Progression.Level;
		Revision++;
	}

	private static void RemoveReplaced<T>(IList<T> items, Func<T, T> replaces) where T : class
	{
		var replaced = new HashSet<T>();
		foreach (var item in items)
			if (replaces(item) != null)
				replaced.Add(replaces(item));
		for (int i = items.Count - 1; i >= 0; i--)
			if (replaced.Contains(items[i]))
				items.RemoveAt(i);
	}

	public float ExperienceMultiplier(Ability ability) =>
		ability != null ? _experienceMultipliers.GetValueOrDefault(ability, 1f) : 1f;

	// Health and mana left after a battle the unit survived
	public void ApplyBattleOutcome(int health, int mana)
	{
		battleStats.health = Math.Clamp(health, 0, battleStats.maxHealth);
		battleStats.mana = Math.Clamp(mana, 0, battleStats.maxMana);
		Revision++;
	}

	// Damage outside battle (e.g. a failed quest stage); leaves at least 1 health
	public void Injure(int amount)
	{
		if (amount <= 0)
			return;
		battleStats.health = Math.Max(1, battleStats.health - amount);
		Revision++;
		currentField?.NotifyContentsChanged();
	}

	// Gives back up to `amount` health; false when the unit was already at full health
	public bool Heal(int amount)
	{
		if (amount <= 0 || battleStats.health >= battleStats.maxHealth)
			return false;
		battleStats.health = Math.Min(battleStats.maxHealth, battleStats.health + amount);
		Revision++;
		return true;
	}

	// --- Items ---------------------------------------------------------------------------------

	public Item GetItem(ItemSlot slot) => _equipment.GetValueOrDefault(slot);
	public IEnumerable<Item> Items => _equipment.Values;

	// Why this item can't go onto the unit right now, or null when it can
	public string EquipBlockedReason(Item item)
	{
		if (item?.Definition == null)
			return "No item";
		var current = GetItem(item.Definition.Slot);
		if (current != null && current.IsLocked)
			return $"{current.Name} is locked on this agent for {Math.Ceiling(current.LockSecondsLeft)}s";
		return null;
	}

	// Why the item in this slot can't be taken off, or null when it can (or the slot is empty)
	public string UnequipBlockedReason(ItemSlot slot)
	{
		var current = GetItem(slot);
		if (current != null && current.IsLocked)
			return $"{current.Name} was just given - locked for {Math.Ceiling(current.LockSecondsLeft)}s";
		return null;
	}

	// Moves an inventory item onto the unit. The item already in that slot goes back to the
	// inventory. The new item is locked on the unit for Item.LockSeconds.
	public bool Equip(Item item)
	{
		if (EquipBlockedReason(item) != null || !PlayerInventory.Remove(item))
			return false;
		var slot = item.Definition.Slot;
		if (_equipment.Remove(slot, out var old))
			PlayerInventory.Return(old);
		_equipment[slot] = item;
		item.Lock();
		RecalculateStats();
		currentField?.NotifyContentsChanged();
		return true;
	}

	// Takes the item in this slot back to the inventory
	public Item Unequip(ItemSlot slot)
	{
		if (UnequipBlockedReason(slot) != null || !_equipment.Remove(slot, out var item))
			return null;
		PlayerInventory.Return(item);
		RecalculateStats();
		currentField?.NotifyContentsChanged();
		return item;
	}

	// Killed in battle: leaves its field and the game. Its items go back to the inventory.
	public void Die()
	{
		foreach (var item in _equipment.Values)
			PlayerInventory.Return(item);
		_equipment.Clear();
		abilityRunner?.StopAbility();
		currentField?.RemovePlayerUnit(this);
		currentField = null;
		Died?.Invoke(this);
		QueueFree();
	}

	public void AddExperience(int amount)
	{
		Progression.AddExperience(amount);
	}

	public bool UnlockSkill(SkillDefinition skill)
	{
		return Progression.TryUnlock(skill);
	}

	public Texture2D GetIcon()
	{
		return Template?.Icon;
	}
	private bool HasAnimatedSprite => animatedSprite != null && animatedSprite.Visible;

	public override void _Draw()
	{
		if (!HasAnimatedSprite)
			return;

		// Flat ellipse at the feet: a soft shadow, plus a ring when selected.
		// Sizes are for a 64px sprite and follow the sprite's scale.
		float s = animatedSprite.Scale.Y;
		DrawSetTransform(new Vector2(0, 28 * s), 0, new Vector2(1, 0.35f));
		DrawCircle(Vector2.Zero, 18 * s, new Color(0, 0, 0, 0.35f * _visibility));
		// The ring stays visible while hidden, so the selected unit's field is still marked
		if (isSelected)
			DrawArc(Vector2.Zero, 22 * s, 0, Mathf.Tau, 40, new Color(1f, 0.8f, 0.3f), 2f);
		DrawSetTransform(Vector2.Zero, 0, Vector2.One);
	}

	private void UpdateAnimation()
	{
		if (!HasAnimatedSprite)
			return;

		StringName animation = isMoving ? "walk" : "idle";
		if (animatedSprite.Animation != animation)
			animatedSprite.Play(animation);
		if (isMoving && !Mathf.IsEqualApprox(targetPos.X, startPos.X))
			animatedSprite.FlipH = targetPos.X < startPos.X;
	}

	public override void _Process(double delta)
	{
		UpdateAnimation();
		if (!isMoving) return;

		moveTimer += (float)delta * DarkLord.MoveSpeedMultiplierFor(this); // Haste
		float t = Mathf.Clamp(moveTimer / FieldTravelTime, 0f, 1f);

		// Interpolate between start and target
		Position = startPos.Lerp(targetPos, t);

		// If movement to current target is complete
		if (t >= 1f)
		{
			currentField = path[pathIndex];
			pathIndex++;
			MoveToNextNode(); // Go to next node
		}
	}
	public bool IsPointInside(Vector2 point)
	{
		if (_visibility < 0.5f)
			return false; // hidden on a field; pick it from the field panel instead
		return Position.DistanceTo(point) <= radius; // Check if within range
	}

	private void SetVisibility(float visibility)
	{
		_visibility = visibility;
		var modulate = new Color(1, 1, 1, visibility);
		sprite.Modulate = modulate;
		animatedSprite.Modulate = modulate;
		QueueRedraw();
	}

	private void FadeTo(float visibility, bool animate)
	{
		_fadeTween?.Kill();
		if (!animate || FadeDuration <= 0)
		{
			SetVisibility(visibility);
			return;
		}
		_fadeTween = CreateTween();
		_fadeTween.TweenMethod(Callable.From<float>(SetVisibility), _visibility, visibility, FadeDuration);
	}
	public void Select()
	{
		isSelected = true;
		sprite.Scale = new Vector2(0.1f, 0.1f); 
		QueueRedraw();
	}
	public void Deselect()
	{
		isSelected = false;
		sprite.Scale = new Vector2(0.08f, 0.08f); 
		QueueRedraw();
	}

	private void leaveCurrentField()
	{
		if (currentField != null)
		{
			currentField.RemovePlayerUnit(this);
			currentField = null;
			FadeTo(1f, true);
		}
	}

	// Pulled straight onto `destination` (the Dark Lord's Recall): stops walking and working
	public void TeleportTo(field destination)
	{
		if (destination == null)
			return;
		abilityRunner?.StopAbility();
		if (isMoving)
		{
			isMoving = false;
			path = null;
			currentField = null; // fields passed on the way were never entered
		}
		else
			leaveCurrentField();
		Position = destination.Position;
		EnterField(destination, fade: false);
	}

	public void EnterField(field newField, bool fade = true)
	{
		if (newField != null)
		{
			newField.AddPlayerUnit(this);
			currentField = newField;
			FadeTo(0f, fade);
		}
	}
	public void MoveAlongPath(List<field> newPath)
	{
		if (newPath == null || newPath.Count < 2) return;
		if (IsDarkLord) return; // he never leaves his tower

		path = newPath;
		pathIndex = 1; // Start from the second node (first is current position)
		startPos = GlobalPosition;
		targetPos = path[pathIndex].GlobalPosition;
		moveTimer = 0f;
		isMoving = true;
		abilityRunner.StopAbility(); // a new order ends whatever the unit was doing
		leaveCurrentField();
	}

	// The field the unit is walking to right now; null when it stands still
	public field NextField => isMoving ? path[pathIndex] : null;
	// The fields still ahead, the next one first (empty when standing still)
	public IEnumerable<field> RemainingPath => isMoving ? path.Skip(pathIndex) : Enumerable.Empty<field>();

	// A new route for a moving unit. It can't turn around mid-way: it first reaches NextField,
	// so `newPath` starts there; just [NextField] (ordering it to the next field) stops it there.
	public void Redirect(List<field> newPath)
	{
		if (IsDarkLord || !isMoving || newPath == null || newPath.Count == 0 || newPath[0] != NextField)
			return;
		path = newPath;
		pathIndex = 0; // the leg to path[0] carries on as it is
	}

	private void MoveToNextNode()
	{
		if (pathIndex >= path.Count)
		{
			isMoving = false; // Reached final destination
			EnterField(path[path.Count - 1]);
			return;
		}

		startPos = GlobalPosition;
		targetPos = path[pathIndex].GlobalPosition;
		moveTimer = 0f;
	}
	public bool IsUsingAbility(Ability ability) => ability != null && abilityRunner?.ActiveAbility == ability;

	// Starts the ability, or stops it when it is already running
	public void UseAbility(Ability ability)
	{
		if (OnQuest)
			return;
		if (IsUsingAbility(ability))
		{
			abilityRunner.StopAbility();
			return;
		}
		if (ability is TickingAbility tickingAbility)
		{
			abilityRunner.StartAbility(tickingAbility, new AbilityExecutionContext
			{
				Source = this,
				Ability = ability,
				Stats = ability.BaseStats
			});
		}
		else
		{
			GD.PushWarning($"Ability {ability?.Name} is not a TickingAbility and can't be started yet");
		}
	}
	public void MoveTo(field newField)
	{
		Position = newField.Position; 
	}
	public void MoveTo(Vector2 position)
	{
		GD.Print("Moving to: " + position);
		Position = position;
	}


}
