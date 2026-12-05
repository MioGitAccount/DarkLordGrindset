using Godot;
using System;
using System.Collections;
using System.Collections.Generic;

public partial class field : Node2D
{
	public List<field> Neighbors = new List<field>(); // Connected nodes
	private bool isSelected = false;
	private bool isHovered = false;
	private bool hasMarker = false;
	private const float MarkerScale = 0.5f; // 64px biome marker drawn at 32px
	// Player units standing here are hidden, so the field shows one dot per unit under its marker
	private const int MaxUnitDots = 6;
	private static readonly Color UnitDotColor = new Color(1f, 0.82f, 0.35f);
	private static readonly Color UnitDotRim = new Color(0.1f, 0.08f, 0.06f, 0.9f);
	private float radius = 20f; // Set a radius for detection
	[Export] public string TypeName = "Default"; // Set in Inspector
	public fieldType type { get; private set; }
	private Godot.Sprite2D sprite{ get;  set; }
	[Export] public ResourcesHolder resourcesHolder{ get; set; }
	// Perks of this one field on top of its type's perks (e.g. a forest with an extra ore vein)
	[Export] public Godot.Collections.Array<FieldPerk> ExtraPerks = new();
	// Perks that wear off: perk -> ticks left (e.g. "Raided")
	private readonly Dictionary<FieldPerk, int> _timedPerks = new();
	// Perks taken away (e.g. by a quest), even ones the field type gives
	private readonly HashSet<FieldPerk> _removedPerks = new();
	// Ticks since the healers standing here (e.g. a Witch with Herbalist) last healed the units here
	private int _ticksSinceHeal;
	public Godot.Collections.Array<unit> presentPlayerUnits = new();
	[Export] public Godot.Collections.Array<NeutralUnit> presentNeutralUnits = new();
	// Raised when units enter or leave this field, or its fog state changes
	public event Action ContentsChanged;
	// Items the guards here sit on; they go to the player's inventory when the last guard is gone
	public List<ItemDefinition> Loot { get; } = new();
	// Set once an agent has stood on or next to this field: the panels show what the loot is
	public bool LootRevealed { get; private set; }
	public bool HasGuards => presentNeutralUnits.Count > 0;
	public FogState Fog { get; private set; } = FogState.Unexplored;
	// Neutral units as they were the last time a player unit could see this field
	public Godot.Collections.Array<NeutralUnit> LastSeenNeutrals { get; private set; } = new();
	// The player's castle when one of the field's perks has Buildings; null on other fields
	public Castle Castle { get; private set; }
	public bool IsPlayerOwned => Castle != null;
	// The village on a Village field (set by the map at game start); null elsewhere
	public Village Village { get; private set; }
	// Towns can be raided (see RaidAbility)
	public bool IsTown => type?.FieldTypeEnum == FieldTypeEnum.Village;
	public void SetVillage(Village village)
	{
		Village = village;
		village.Changed += () => ContentsChanged?.Invoke();
	}

	public override void _Ready()
	{
		type = FieldTypeManager.GetFieldType(TypeName);
		sprite = GetNode<Godot.Sprite2D>("Sprite2D"); // Get the child Sprite2D
		var marker = FieldMarkers.Get(type);
		if (marker != null)
		{
			sprite.Texture = marker;
			hasMarker = true;
		}
		UpdateMarker();
		ContentsChanged += QueueRedraw;
		resourcesHolder = GetNode<ResourcesHolder>("ResourcesHolder");
		resourcesHolder.ApplyPerks(Perks);
		foreach (var perk in Perks)
		{
			if (perk.Buildings == null)
				continue;
			Castle = new Castle(this, perk.Buildings);
			Castle.Changed += () => ContentsChanged?.Invoke();
			Castle.Progressed += QueueRedraw; // the work bars over the marker
			AddToGroup(FogOfWar.ViewerGroup); // the castle sees around itself, see Castle.VisionRadius
			break;
		}
		GlobalTickManager.Instance.OnTick += TickTimedPerks;
		GlobalTickManager.Instance.OnTick += TickHealing;
		GlobalTickManager.Instance.OnTick += TickVillage;
		if (Castle != null)
			GlobalTickManager.Instance.OnTick += Castle.Tick;
	}

	public override void _ExitTree()
	{
		if (GlobalTickManager.Instance != null)
		{
			GlobalTickManager.Instance.OnTick -= TickTimedPerks;
			GlobalTickManager.Instance.OnTick -= TickHealing;
			GlobalTickManager.Instance.OnTick -= TickVillage;
			if (Castle != null)
				GlobalTickManager.Instance.OnTick -= Castle.Tick;
		}
	}

	// The field type's perks followed by this field's ExtraPerks
	public IEnumerable<FieldPerk> Perks
	{
		get
		{
			if (type != null)
				foreach (var perk in type.Perks)
					if (!_removedPerks.Contains(perk))
						yield return perk;
			foreach (var perk in ExtraPerks)
				if (perk != null && !_removedPerks.Contains(perk))
					yield return perk;
			foreach (var perk in _timedPerks.Keys)
				yield return perk;
		}
	}

	// Ticks until a timed perk wears off; 0 for permanent perks and perks the field doesn't have
	public int GetTimedPerkTicksLeft(FieldPerk perk)
	{
		return _timedPerks.GetValueOrDefault(perk);
	}

	// Gives the field a perk for `ticks` more ticks (stacking on time it already has, up to maxTicks)
	public void AddTimedPerk(FieldPerk perk, int ticks, int maxTicks = int.MaxValue)
	{
		bool isNew = !_timedPerks.ContainsKey(perk);
		_timedPerks[perk] = Math.Min(_timedPerks.GetValueOrDefault(perk) + ticks, maxTicks);
		if (isNew)
		{
			UpdateGeneration();
			ContentsChanged?.Invoke();
		}
	}

	// Gives the field a perk for good (e.g. a quest reward)
	public void AddPerk(FieldPerk perk)
	{
		_removedPerks.Remove(perk);
		if (!ExtraPerks.Contains(perk))
			ExtraPerks.Add(perk);
		resourcesHolder.ApplyPerks(Perks);
		UpdateGeneration();
		ContentsChanged?.Invoke();
	}

	// Takes a perk away, timed or not, including perks of the field type
	public void RemovePerk(FieldPerk perk)
	{
		_timedPerks.Remove(perk);
		_removedPerks.Add(perk);
		UpdateGeneration();
		ContentsChanged?.Invoke();
	}

	private void TickVillage() => Village?.Tick();

	private void TickTimedPerks()
	{
		if (_timedPerks.Count == 0)
			return;
		bool removed = false;
		foreach (var perk in new List<FieldPerk>(_timedPerks.Keys))
		{
			int left = _timedPerks[perk] - 1;
			if (left > 0)
				_timedPerks[perk] = left;
			else
			{
				_timedPerks.Remove(perk);
				removed = true;
			}
		}
		if (removed)
		{
			UpdateGeneration();
			ContentsChanged?.Invoke();
		}
	}

	// Player units standing here get 1 health every FieldHealInterval ticks of the fastest healer here
	// (a castle's healing building counts as a healer too)
	private void TickHealing()
	{
		int interval = Castle?.HealInterval ?? 0;
		foreach (var playerUnit in presentPlayerUnits)
			if (IsInstanceValid(playerUnit) && playerUnit.FieldHealInterval > 0 && (interval == 0 || playerUnit.FieldHealInterval < interval))
				interval = playerUnit.FieldHealInterval;
		if (interval == 0)
		{
			_ticksSinceHeal = 0;
			return;
		}
		if (++_ticksSinceHeal < interval)
			return;
		_ticksSinceHeal = 0;
		bool healed = false;
		foreach (var playerUnit in presentPlayerUnits)
			if (IsInstanceValid(playerUnit))
				healed |= playerUnit.Heal(1);
		if (healed)
			ContentsChanged?.Invoke();
	}

	private void UpdateGeneration()
	{
		bool stopped = false;
		foreach (var perk in Perks)
			stopped |= perk.StopsGeneration;
		resourcesHolder.GenerationStopped = stopped;
	}
	public void AddNeighbor(field node)
	{
		if (!Neighbors.Contains(node))
			Neighbors.Add(node);
	}
	public void Select()
	{
		isSelected = true;
		UpdateMarker();
	}

	public void Deselect()
	{
		isSelected = false;
		UpdateMarker();
	}

	public void SetHovered(bool hovered)
	{
		isHovered = hovered;
		UpdateMarker();
	}

	private float Grow => isSelected ? 1.2f : isHovered ? 1.1f : 1f;

	private void UpdateMarker()
	{
		// Field nodes are scaled unevenly in the map scene; undo that so the marker stays round
		float size = (hasMarker ? MarkerScale : 0.8f) * Grow;
		sprite.Scale = new Vector2(size / Scale.X, size / Scale.Y);
		QueueRedraw();
	}

	public override void _Draw()
	{
		DrawSetTransform(Vector2.Zero, 0, new Vector2(1 / Scale.X, 1 / Scale.Y));
		float r = FieldMarkers.Size / 2f * MarkerScale * Grow + 2.5f;
		if (isSelected)
			DrawArc(Vector2.Zero, r, 0, Mathf.Tau, 48, new Color(1f, 0.82f, 0.35f, 0.95f), 2.5f, true);
		else if (isHovered)
			DrawArc(Vector2.Zero, r, 0, Mathf.Tau, 48, new Color(1f, 1f, 1f, 0.6f), 1.5f, true);
		DrawUnitDots(r);
		DrawCastleWork(r);
	}

	private static readonly Color WorkBack = new Color(0.08f, 0.06f, 0.06f, 0.85f);
	private static readonly Color BuildColor = new Color(1f, 0.75f, 0.3f);
	private static readonly Color TrainColor = new Color(0.55f, 0.8f, 1f);

	// Over a castle: what is being built and trained, each with a bar and the time left
	private void DrawCastleWork(float markerRadius)
	{
		if (Castle == null || Fog == FogState.Unexplored)
			return;
		const float width = 70, height = 5;
		float y = -markerRadius - 8;
		var font = ThemeDB.FallbackFont;
		foreach (var (work, color) in new[] { (Castle.Training, TrainColor), (Castle.Construction, BuildColor) })
		{
			if (work == null)
				continue;
			var bar = new Rect2(-width / 2, y, width, height);
			DrawRect(bar.Grow(1), WorkBack);
			DrawRect(new Rect2(bar.Position, new Vector2(width * work.Progress, height)), color);
			string text = $"{work.Name} {work.TimeLeft}";
			var at = new Vector2(-width / 2 - 20, y - 3);
			DrawStringOutline(font, at, text, HorizontalAlignment.Center, width + 40, 11, 3, WorkBack);
			DrawString(font, at, text, HorizontalAlignment.Center, width + 40, 11, color);
			y -= 22;
		}
	}

	// Dots in an arc along the bottom of the marker, centred under it; "+N" past MaxUnitDots
	private void DrawUnitDots(float markerRadius)
	{
		int count = presentPlayerUnits.Count;
		if (count == 0)
			return;
		int dots = Mathf.Min(count, MaxUnitDots);
		const float dotRadius = 3.2f;
		const float step = 0.42f; // radians between dots
		float ring = markerRadius + 4f;
		float first = Mathf.Pi / 2 + step * (dots - 1) / 2f; // straight down is Pi/2
		for (int i = 0; i < dots; i++)
		{
			float angle = first - step * i;
			var at = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * ring;
			DrawCircle(at, dotRadius + 1.2f, UnitDotRim);
			DrawCircle(at, dotRadius, UnitDotColor);
		}
		if (count > dots)
		{
			float last = first - step * (dots - 1) - step;
			var at = new Vector2(Mathf.Cos(last), Mathf.Sin(last)) * ring + new Vector2(-2, 4);
			var font = ThemeDB.FallbackFont;
			DrawStringOutline(font, at, $"+{count - dots}", HorizontalAlignment.Left, -1, 10, 3, UnitDotRim);
			DrawString(font, at, $"+{count - dots}", HorizontalAlignment.Left, -1, 10, UnitDotColor);
		}
	}

	public bool IsPointInside(Vector2 point)
	{
		return Position.DistanceTo(point) <= radius; // Check if within range
	}

	public void UpdateFog(FogState state)
	{
		if (state == FogState.Visible)
			LastSeenNeutrals = presentNeutralUnits.Duplicate();
		if (state == Fog)
			return;
		Fog = state;
		ContentsChanged?.Invoke();
	}

	public void AddPlayerUnit(unit newUnit)
	{
		presentPlayerUnits.Add(newUnit);
		// Scouting: an agent here sees what this field's and the neighbouring guards hold
		RevealLoot();
		foreach (var neighbor in Neighbors)
			neighbor.RevealLoot();
		ContentsChanged?.Invoke();
	}

	public void RevealLoot()
	{
		if (LootRevealed)
			return;
		LootRevealed = true;
		ContentsChanged?.Invoke();
	}

	// The guards are gone: their loot goes to the player
	private void ClaimLoot()
	{
		if (HasGuards || Loot.Count == 0)
			return;
		foreach (var item in Loot)
			PlayerInventory.Add(item, $"loot from {type?.Name ?? Name}");
		Loot.Clear();
	}
	// Neutral units killed in battle
	public void RemoveNeutralUnits(IEnumerable<NeutralUnit> killed)
	{
		bool removed = false;
		foreach (var neutral in killed)
			removed |= presentNeutralUnits.Remove(neutral);
		if (!removed)
			return;
		if (Fog == FogState.Visible)
			LastSeenNeutrals = presentNeutralUnits.Duplicate();
		ClaimLoot();
		ContentsChanged?.Invoke();
	}

	// One neutral of this type leaves the field (e.g. an assassinated guard); false when there is none
	public bool RemoveNeutralOfType(UnitTemplate template)
	{
		foreach (var neutral in presentNeutralUnits)
			if (neutral.Template == template)
			{
				RemoveNeutralUnits(new[] { neutral });
				return true;
			}
		return false;
	}

	// Lets the UI know something about the field's units changed (e.g. damage taken in battle)
	public void NotifyContentsChanged() => ContentsChanged?.Invoke();

	public void RemovePlayerUnit(unit unitToRemove)
	{
		if (presentPlayerUnits.Remove(unitToRemove))
			ContentsChanged?.Invoke();
	}

}
