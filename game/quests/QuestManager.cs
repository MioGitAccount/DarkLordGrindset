using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// Every quest in play. Random quests appear every 75-105 seconds on explored fields that fit them
// (at most MaxRandomQuests waiting at once, one quest per field), up to one level above the
// player's best agent, near the castle: a quest of level L appears at most L + 5 steps away, and
// closer fields are picked more often; as agents level up, quests off the castle move further out. Quests come out of shuffle bags, so one doesn't repeat until
// the others had their turn. Castle buildings with a QuestPool (Arena, Prison...) hand
// out their own quests, one at a time each: on the castle, or near it for quests of other biomes;
// those quests never appear at random. Story quests come from the map file. Ticks the quests and
// hands out rewards. Created by the map; the UI listens to the events.
public partial class QuestManager : Node
{
	public const int FirstSpawnDelay = 30;
	public const int MinSpawnInterval = 75;
	public const int MaxSpawnInterval = 105;
	public const int MaxRandomQuests = 3;
	// Steps from the castle a quest of level L may appear at: L + this (level 1 = 6, level 5 = 10)
	public const int ExtraStepsPerLevel = 5;
	// How much less likely each step away from the castle is (weight / (1 + steps * this))
	public const float DistanceFalloff = 0.5f;
	// As the game goes on, quests move out: every level of the best agent above 1 pushes quests that
	// aren't on the castle itself one step further out (both the nearest and the farthest step they
	// may appear at), up to this many steps
	public const int MaxOutwardSteps = 4;

	// Set by the map: the player's castle field; random quests appear around it
	public field Home;

	private readonly List<Quest> _quests = new();
	private List<QuestDefinition> _definitions;
	private IEnumerable<field> _fields = Array.Empty<field>();
	private int _ticksToSpawn = FirstSpawnDelay;
	// Castle building -> ticks until it hands out its next quest
	private readonly Dictionary<BuildingDefinition, int> _buildingTimers = new();
	// Castle building -> its open quest
	private readonly Dictionary<BuildingDefinition, Quest> _buildingQuests = new();
	// Village works: (village, building) -> ticks until it offers its next work, and its open work
	private readonly Dictionary<(Village, VillageBuildingDefinition), int> _workTimers = new();
	private readonly Dictionary<(Village, VillageBuildingDefinition), Quest> _works = new();
	private readonly Dictionary<(Village, VillageBuildingDefinition), HashSet<QuestDefinition>> _workBags = new();

	// Open quests (available or in progress)
	public IReadOnlyList<Quest> Quests => _quests;

	public event Action<Quest> QuestAdded;
	// Raised once a quest has ended (done, failed, expired, abandoned) and left the list
	public event Action<Quest> QuestRemoved;
	public event Action<Quest> QuestChanged;
	// A line for the player, e.g. "Steal the Ring: Lift it passed (64%)"
	public event Action<Quest, string> Notified;

	// Set by the map: puts a unit that joined (a quest reward) on a field
	public Func<UnitTemplate, field, int, unit> SpawnUnit;

	public override void _Ready()
	{
		_definitions = MapCatalog.QuestNames.Select(MapCatalog.LoadQuest).Where(d => d != null).ToList();
		GlobalTickManager.Instance.OnTick += Tick;
	}

	public override void _ExitTree()
	{
		if (GlobalTickManager.Instance != null)
			GlobalTickManager.Instance.OnTick -= Tick;
	}

	public void SetFields(IEnumerable<field> fields) => _fields = fields;

	public IEnumerable<Quest> QuestsOn(field place) => _quests.Where(q => q.Field == place);

	// Highest level of random quest that can appear: one above the player's best agent
	public static int OutwardSteps(IEnumerable<unit> agents) => Math.Clamp(BestAgentLevel(agents) - 1, 0, MaxOutwardSteps);

	// Whether a quest of `level` may appear `steps` from the castle, pushed out by `outward`, and how
	// likely that field is compared with the nearest allowed one (0 = not allowed). The castle itself is
	// never pushed out.
	public static float DistanceWeight(int level, int steps, int outward)
	{
		if (steps == 0)
			return 1f;
		int beyond = steps - outward;
		if (beyond < 0 || steps > level + ExtraStepsPerLevel + outward)
			return 0f;
		return 1f / (1 + beyond * DistanceFalloff);
	}

	private static int BestAgentLevel(IEnumerable<unit> agents) =>
		agents.Where(GodotObject.IsInstanceValid).Select(a => a.Progression.Level).DefaultIfEmpty(1).Max();

	public static int MaxSpawnLevel(IEnumerable<unit> agents) =>
		Math.Min(QuestDefinition.MaxLevel, 1 + agents.Where(GodotObject.IsInstanceValid).Select(a => a.Progression.Level).DefaultIfEmpty(0).Max());

	// Set by the map: the player's units, for MaxSpawnLevel
	public Func<IEnumerable<unit>> PlayerUnits = () => Array.Empty<unit>();

	// A quest placed on a field by the map file
	public Quest AddStoryQuest(QuestDefinition definition, field place) => Add(definition, place, isStory: true);

	private Quest Add(QuestDefinition definition, field place, bool isStory)
	{
		var quest = new Quest(this, definition, place, isStory);
		quest.Changed += OnQuestChanged;
		_quests.Add(quest);
		QuestAdded?.Invoke(quest);
		place.NotifyContentsChanged();
		return quest;
	}

	private void OnQuestChanged(Quest quest)
	{
		QuestChanged?.Invoke(quest);
		if (quest.IsOpen || !_quests.Remove(quest))
			return;
		quest.Changed -= OnQuestChanged;
		foreach (var (building, open) in _buildingQuests.ToList())
			if (open == quest)
				_buildingQuests.Remove(building);
		foreach (var (key, open) in _works.ToList())
			if (open == quest)
			{
				_works.Remove(key);
				_workTimers[key] = WorkDelay(key.Item2);
				if (quest.State == QuestState.Failed)
				{
					key.Item1.AddInfluence(-Village.FailedWorkInfluence);
					Notify(quest, $"{key.Item1.Name}: -{Village.FailedWorkInfluence:0} influence");
				}
			}
		QuestRemoved?.Invoke(quest);
		quest.Field.NotifyContentsChanged();
	}

	public void Notify(Quest quest, string message)
	{
		GD.Print($"[Quest] {message}");
		Notified?.Invoke(quest, message);
	}

	private void Tick()
	{
		foreach (var quest in _quests.ToList())
			quest.Tick();
		TickBuildingQuests();
		TickVillageWorks();
		if (--_ticksToSpawn > 0)
			return;
		_ticksToSpawn = (int)GD.RandRange(MinSpawnInterval, MaxSpawnInterval);
		TrySpawnRandom();
	}

	// Steps from Home to every field it connects to (Home = 0); empty without a Home
	public Dictionary<field, int> StepsFromHome()
	{
		var steps = new Dictionary<field, int>();
		if (!GodotObject.IsInstanceValid(Home))
			return steps;
		var queue = new Queue<field>();
		steps[Home] = 0;
		queue.Enqueue(Home);
		while (queue.Count > 0)
		{
			var current = queue.Dequeue();
			foreach (var next in current.Neighbors)
				if (next != null && !steps.ContainsKey(next))
				{
					steps[next] = steps[current] + 1;
					queue.Enqueue(next);
				}
		}
		return steps;
	}

	// Shuffle bags, so quests don't repeat: a quest leaves its bag when it appears, and only quests
	// still in the bag can appear. When nothing left in a bag can appear, the bag is refilled.
	private readonly HashSet<QuestDefinition> _randomBag = new();
	private readonly Dictionary<BuildingDefinition, HashSet<QuestDefinition>> _buildingBags = new();

	// Picks a fitting (quest, field) pair from the random bag, weighted by the quest's SpawnWeight
	// and by how close the field is to the castle
	public Quest TrySpawnRandom()
	{
		if (_quests.Count(q => !q.IsStory && q.State == QuestState.Available) >= MaxRandomQuests)
			return null;
		var options = RandomOptions(_randomBag);
		if (options.Count == 0)
		{
			_randomBag.Clear();
			_randomBag.UnionWith(_definitions);
			options = RandomOptions(_randomBag);
		}
		if (options.Count == 0)
			return null;
		float pick = GD.Randf() * options.Sum(o => o.Item3);
		foreach (var (definition, place, weight) in options)
		{
			pick -= weight;
			if (pick <= 0)
			{
				_randomBag.Remove(definition);
				var quest = Add(definition, place, isStory: false);
				Notify(quest, $"New quest in {place.type?.Name ?? place.Name}: {quest.Title}");
				Sfx.Play(Sfx.QuestNew);
				return quest;
			}
		}
		return null;
	}

	// Every (quest from the bag, field) pair that can appear now, with its weight
	private List<(QuestDefinition, field, float)> RandomOptions(HashSet<QuestDefinition> bag)
	{
		var taken = _quests.Select(q => q.Field).ToHashSet();
		var open = _quests.Select(q => q.Definition).ToHashSet();
		int maxLevel = MaxSpawnLevel(PlayerUnits());
		int outward = OutwardSteps(PlayerUnits());
		var stepsFromHome = StepsFromHome();
		var pooled = PooledQuests();
		var options = new List<(QuestDefinition, field, float)>();
		foreach (var place in _fields)
		{
			if (!GodotObject.IsInstanceValid(place) || place.Fog == FogState.Unexplored || taken.Contains(place))
				continue;
			// Without a castle (or off its network) the distance rule doesn't apply
			int steps = stepsFromHome.Count == 0 ? 0 : stepsFromHome.TryGetValue(place, out int s) ? s : int.MaxValue;
			foreach (var definition in bag)
				if (definition.SpawnWeight > 0 && !pooled.Contains(definition) && !open.Contains(definition) && definition.Level <= maxLevel
					&& DistanceWeight(definition.Level, steps, outward) > 0 && definition.FitsField(place))
					options.Add((definition, place, definition.SpawnWeight * DistanceWeight(definition.Level, steps, outward)));
		}
		return options;
	}

	// Quests that only castle buildings hand out (every QuestPool of the castle, built or not)
	private HashSet<QuestDefinition> PooledQuests()
	{
		var castle = GodotObject.IsInstanceValid(Home) ? Home.Castle : null;
		return castle == null ? new() : castle.Buildings.SelectMany(b => b.QuestPool).Where(q => q != null).ToHashSet();
	}

	private static int BuildingQuestDelay(BuildingDefinition building) =>
		(int)GD.RandRange(building.QuestIntervalMin, Math.Max(building.QuestIntervalMin, building.QuestIntervalMax));

	// Each built quest building counts down; at zero it hands out a quest unless its last one is still open.
	// A newly built one gives its first quest after FirstSpawnDelay.
	private void TickBuildingQuests()
	{
		var castle = GodotObject.IsInstanceValid(Home) ? Home.Castle : null;
		if (castle == null)
			return;
		var built = castle.QuestBuildings.ToList();
		foreach (var gone in _buildingTimers.Keys.Except(built).ToList())
			_buildingTimers.Remove(gone);
		foreach (var building in built)
		{
			if (_buildingQuests.ContainsKey(building))
				continue;
			int ticks = _buildingTimers.TryGetValue(building, out int left) ? left - 1 : FirstSpawnDelay;
			if (ticks > 0)
			{
				_buildingTimers[building] = ticks;
				continue;
			}
			_buildingTimers[building] = BuildingQuestDelay(building);
			var quest = SpawnFromBuilding(building);
			if (quest != null)
				_buildingQuests[building] = quest;
			else
				_buildingTimers[building] = FirstSpawnDelay; // nothing fits yet: try again soon
		}
	}

	// A quest from the building's pool, up to one level above the best agent: on the castle when it
	// fits there, else on an explored field near it (closer ones more likely)
	public Quest SpawnFromBuilding(BuildingDefinition building)
	{
		int maxLevel = MaxSpawnLevel(PlayerUnits());
		if (!_buildingBags.TryGetValue(building, out var bag))
			_buildingBags[building] = bag = new HashSet<QuestDefinition>();
		var pool = bag.Where(q => q.Level <= maxLevel).ToList();
		if (pool.Count == 0)
		{
			bag.Clear();
			bag.UnionWith(building.QuestPool.Where(q => q != null));
			pool = bag.Where(q => q.Level <= maxLevel).ToList();
		}
		if (pool.Count == 0)
			return null;
		float pick = GD.Randf() * pool.Sum(q => Math.Max(q.SpawnWeight, 0.01f));
		var definition = pool.Last();
		foreach (var option in pool)
		{
			pick -= Math.Max(option.SpawnWeight, 0.01f);
			if (pick <= 0)
			{
				definition = option;
				break;
			}
		}
		var place = definition.FitsField(Home) ? Home : PickNearHome(definition);
		if (place == null)
			return null;
		bag.Remove(definition);
		var quest = Add(definition, place, isStory: false);
		Notify(quest, $"{building.Name}: {quest.Title}");
		Sfx.Play(Sfx.QuestNew);
		return quest;
	}

	private field PickNearHome(QuestDefinition definition)
	{
		var taken = _quests.Select(q => q.Field).ToHashSet();
		int outward = OutwardSteps(PlayerUnits());
		var options = StepsFromHome()
			.Where(p => GodotObject.IsInstanceValid(p.Key) && p.Key.Fog != FogState.Unexplored && !taken.Contains(p.Key)
				&& DistanceWeight(definition.Level, p.Value, outward) > 0 && definition.FitsField(p.Key))
			.Select(p => (place: p.Key, weight: DistanceWeight(definition.Level, p.Value, outward)))
			.ToList();
		if (options.Count == 0)
			return null;
		float pick = GD.Randf() * options.Sum(o => o.weight);
		foreach (var (place, weight) in options)
		{
			pick -= weight;
			if (pick <= 0)
				return place;
		}
		return options[^1].place;
	}

	// --- Village works ---------------------------------------------------------------------------

	// Whether this quest is a work of a village building
	public bool IsWork(Quest quest) => _works.ContainsValue(quest);

	// The building whose work this is, or null
	public VillageBuildingDefinition WorkBuilding(Quest quest) =>
		_works.FirstOrDefault(p => p.Value == quest).Key.Item2;

	// The open work of one building of a village, or null
	public Quest WorkOf(Village village, VillageBuildingDefinition building) =>
		_works.GetValueOrDefault((village, building));

	private static int WorkDelay(VillageBuildingDefinition building) =>
		(int)GD.RandRange(building.WorkIntervalMin, Math.Max(building.WorkIntervalMin, building.WorkIntervalMax));

	// Every explored village's work buildings count down; at zero they offer a work (one at a time
	// each, never expiring). A village seen for the first time offers its first works after FirstSpawnDelay.
	private void TickVillageWorks()
	{
		foreach (var place in _fields)
		{
			if (!GodotObject.IsInstanceValid(place) || place.Village == null || place.Fog == FogState.Unexplored)
				continue;
			var village = place.Village;
			foreach (var building in village.WorkBuildings)
			{
				var key = (village, building);
				if (_works.ContainsKey(key))
					continue;
				int ticks = _workTimers.TryGetValue(key, out int left) ? left - 1 : FirstSpawnDelay;
				_workTimers[key] = ticks;
				if (ticks > 0)
					continue;
				if (SpawnWork(village, building) == null)
					_workTimers[key] = FirstSpawnDelay; // nothing fits yet (levels): try again soon
			}
		}
	}

	// A work from the building's pool, up to one level above the best agent, from a shuffle bag;
	// null when the building already has an open work or nothing fits
	public Quest SpawnWork(Village village, VillageBuildingDefinition building)
	{
		var key = (village, building);
		if (_works.ContainsKey(key))
			return null;
		int maxLevel = MaxSpawnLevel(PlayerUnits());
		if (!_workBags.TryGetValue(key, out var bag))
			_workBags[key] = bag = new HashSet<QuestDefinition>();
		var pool = bag.Where(q => q.Level <= maxLevel).ToList();
		if (pool.Count == 0)
		{
			bag.Clear();
			bag.UnionWith(building.WorkPool.Where(q => q != null));
			pool = bag.Where(q => q.Level <= maxLevel).ToList();
		}
		if (pool.Count == 0)
			return null;
		var definition = pool[(int)(GD.Randi() % (uint)pool.Count)];
		bag.Remove(definition);
		var quest = Add(definition, village.Field, isStory: false);
		_works[key] = quest;
		QuestChanged?.Invoke(quest); // listeners saw QuestAdded before it was known as this building's work
		Notify(quest, $"{village.Name} {building.Name}: {quest.Title}");
		return quest;
	}

	// Called by a quest that succeeded, with the agents that finished it
	public void GiveReward(Quest quest, List<unit> agents)
	{
		var reward = quest.Definition.Reward;
		if (reward == null)
			return;
		float multiplier = quest.Definition.RewardMultiplier;
		foreach (var cost in reward.Resources)
			if (cost != null)
				PlayerResources.Add(cost.Type, reward.ResourceAmount(cost, multiplier));
		// XP was paid stage by stage (Quest.StagePassed)
		var place = quest.Field;
		foreach (var perk in reward.AddPerks)
		{
			if (perk == null)
				continue;
			if (reward.AddPerksSeconds > 0)
				place.AddTimedPerk(perk, reward.AddPerksSeconds);
			else
				place.AddPerk(perk);
		}
		foreach (var perk in reward.RemovePerks)
			if (perk != null)
				place.RemovePerk(perk);
		foreach (var template in reward.RemoveNeutrals)
			if (template != null)
				place.RemoveNeutralOfType(template);
		if (reward.Influence != 0 && place.Village != null)
		{
			place.Village.AddInfluence(reward.Influence);
			Notify(quest, $"{place.Village.Name}: {reward.Influence:+0;-0} influence ({place.Village.InfluenceShown}/100)");
		}
		if (reward.GivesItem)
			PlayerInventory.Add(reward.Item ?? ItemCatalog.RandomOfTier(reward.ItemTier), $"reward for {quest.Title}");
		if (reward.JoiningUnit != null && SpawnUnit != null)
		{
			SpawnUnit(reward.JoiningUnit, place, reward.JoiningUnitLevel);
			Notify(quest, $"{reward.JoiningUnit.Name} joined you");
		}
		place.NotifyContentsChanged();
	}
}
