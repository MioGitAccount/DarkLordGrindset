using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public enum VillageSize { Small, Large }

// A village on a Village field: its building spaces, the Dark Lord's influence over it (0-100) and
// the guards its buildings bring. Buildings decide the works (see QuestManager) and guards; a Church
// slowly eats influence. At GuardsStandDownAt influence the guards stand down (can't be fought).
// Created by the map at game start from the map file (VillageData), random where it says nothing.
public class Village
{
	public const float MaxInfluence = 100;
	public const float GuardsStandDownAt = 75;
	// Lost when a work of this village fails
	public const float FailedWorkInfluence = 5;
	public const string BuildingsDir = "res://resources/village_buildings";

	public static int SpaceCount(VillageSize size) => size == VillageSize.Small ? 4 : 6;

	private static readonly string[] Names =
	{
		"Ashford", "Millbrook", "Thornhill", "Oakridge", "Greywater", "Fenwick", "Briarwood", "Stonebridge",
		"Elmstead", "Harrowby", "Coldwell", "Marrowfield", "Duskmere", "Hollin", "Wrenfold", "Barrowdale",
	};

	public field Field { get; }
	public string Name { get; }
	public VillageSize Size { get; }
	// One entry per space; null = empty
	public VillageBuildingDefinition[] Spaces { get; }
	// Which of its building's looks each space shows (see VillageBuildingDefinition.LookAt)
	private readonly int[] _looks;
	public float Influence { get; private set; }
	public int InfluenceShown => (int)Influence;
	public bool GuardsStandDown => Influence >= GuardsStandDownAt;

	// Raised after influence changes by a whole point or the guards' stance changes
	public event Action Changed;

	public Village(field place, string name, VillageSize size, VillageBuildingDefinition[] spaces, RandomNumberGenerator rng)
	{
		Field = place;
		Name = name;
		Size = size;
		Spaces = spaces;
		// Each building kind deals its looks out in a shuffled order, so two houses differ while it has looks left
		_looks = new int[spaces.Length];
		var decks = new Dictionary<VillageBuildingDefinition, Queue<int>>();
		for (int i = 0; i < spaces.Length; i++)
		{
			var building = spaces[i];
			if (building == null)
				continue;
			if (!decks.TryGetValue(building, out var deck) || deck.Count == 0)
				decks[building] = deck = new Queue<int>(Enumerable.Range(0, building.LookCount).OrderBy(_ => rng.Randi()));
			_looks[i] = deck.Dequeue();
		}
	}

	// The picture of the building in a space; null for an empty space or a building without art
	public Texture2D PictureAt(int space) => Spaces[space]?.LookAt(_looks[space]);

	public IEnumerable<VillageBuildingDefinition> Buildings => Spaces.Where(b => b != null);
	public IEnumerable<VillageBuildingDefinition> WorkBuildings => Buildings.Where(b => b.GivesWorks).Distinct();
	public float DecayPerMinute => Buildings.Sum(b => b.InfluenceDecayPerMinute);

	public void AddInfluence(float amount)
	{
		int before = InfluenceShown;
		bool stood = GuardsStandDown;
		Influence = Math.Clamp(Influence + amount, 0, MaxInfluence);
		if (InfluenceShown != before || GuardsStandDown != stood)
		{
			Changed?.Invoke();
			Field.NotifyContentsChanged();
		}
	}

	// Called by the village's field every tick (one second)
	public void Tick()
	{
		if (Influence > 0 && DecayPerMinute > 0)
			AddInfluence(-DecayPerMinute / 60f);
	}

	// The guards at the start: 1-2 militia and an archer, plus each building's own
	public List<UnitTemplate> StartingGuards(RandomNumberGenerator rng)
	{
		var guards = new List<UnitTemplate>();
		var militia = MapCatalog.LoadUnitTemplate("villager_militia");
		var archer = MapCatalog.LoadUnitTemplate("villager_archer");
		int militiaCount = rng.RandiRange(1, 2);
		for (int i = 0; i < militiaCount && militia != null; i++)
			guards.Add(militia);
		if (archer != null)
			guards.Add(archer);
		foreach (var building in Buildings)
			guards.AddRange(building.Guards.Where(g => g != null));
		return guards;
	}

	// --- Building catalog and map data -----------------------------------------------------------

	private static List<string> _buildingNames;
	// Files in res://resources/village_buildings without .tres
	public static List<string> BuildingNames => _buildingNames ??= ListBuildings();

	public static VillageBuildingDefinition LoadBuilding(string name) =>
		!string.IsNullOrEmpty(name) && ResourceLoader.Exists($"{BuildingsDir}/{name}.tres") ? GD.Load<VillageBuildingDefinition>($"{BuildingsDir}/{name}.tres") : null;

	private static List<string> ListBuildings()
	{
		var names = new List<string>();
		using var access = DirAccess.Open(BuildingsDir);
		if (access == null)
			return names;
		foreach (var file in access.GetFiles())
		{
			string name = file.Replace(".remap", "");
			if (name.EndsWith(".tres"))
				names.Add(name[..^5]);
		}
		names.Sort();
		return names;
	}

	public static VillageSize? ParseSize(string size) =>
		size?.ToLowerInvariant() switch { "small" => VillageSize.Small, "large" => VillageSize.Large, _ => null };

	// The village the map file describes; whatever it leaves out is rolled. `usedNames` keeps
	// random names from repeating on one map.
	public static Village FromData(field place, VillageData data, RandomNumberGenerator rng, HashSet<string> usedNames)
	{
		var size = ParseSize(data?.Size) ?? (rng.Randf() < 0.5f ? VillageSize.Small : VillageSize.Large);
		int count = SpaceCount(size);
		VillageBuildingDefinition[] spaces;
		if (data?.Buildings != null)
		{
			spaces = new VillageBuildingDefinition[count];
			for (int i = 0; i < count && i < data.Buildings.Count; i++)
			{
				spaces[i] = LoadBuilding(data.Buildings[i]);
				if (spaces[i] == null && !string.IsNullOrEmpty(data.Buildings[i]))
					GD.PushWarning($"Village {place.Name}: unknown building '{data.Buildings[i]}'");
			}
		}
		else
			spaces = RandomSpaces(size, rng);
		string name = data?.Name;
		if (string.IsNullOrWhiteSpace(name))
		{
			var free = Names.Where(n => !usedNames.Contains(n)).ToList();
			name = free.Count > 0 ? free[rng.RandiRange(0, free.Count - 1)] : $"Village {place.Name}";
		}
		usedNames.Add(name);
		return new Village(place, name, size, spaces, rng);
	}

	// Space 0 is the middle of the village and always holds the Town Hall. Each other special
	// building (RandomChance > 0) maybe once, a large village a bit likelier; houses fill the rest
	// (no empty spaces), shuffled around the Town Hall.
	public const int CenterSpace = 0;
	public const string CenterBuilding = "town_hall";

	public static VillageBuildingDefinition[] RandomSpaces(VillageSize size, RandomNumberGenerator rng)
	{
		int count = SpaceCount(size);
		var townHall = LoadBuilding(CenterBuilding);
		var house = LoadBuilding("house");
		var picked = new List<VillageBuildingDefinition>();
		// In a random order, so the first buildings in the folder don't always take the few spaces
		foreach (var name in BuildingNames.OrderBy(_ => rng.Randi()).ToList())
		{
			var building = LoadBuilding(name);
			if (building == null || building == townHall || building.RandomChance <= 0 || picked.Count >= count - 2)
				continue;
			float chance = building.RandomChance + (size == VillageSize.Large ? 0.15f : 0);
			if (rng.Randf() < chance)
				picked.Add(building);
		}
		while (picked.Count < count - 1)
			picked.Add(house);
		for (int i = picked.Count - 1; i > 0; i--)
		{
			int j = rng.RandiRange(0, i);
			(picked[i], picked[j]) = (picked[j], picked[i]);
		}
		picked.Insert(CenterSpace, townHall);
		return picked.ToArray();
	}
}
