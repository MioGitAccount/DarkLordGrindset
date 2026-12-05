using Godot;
using System.Collections.Generic;
using System.Linq;

// One kind of building that can stand in a village space (House, Church, Armory...). Decides which
// works (non-expiring quests) the village offers and which guards it gets. Files live in
// res://resources/village_buildings; the map file names them by file name (see VillageData).
[GlobalClass]
public partial class VillageBuildingDefinition : Resource
{
	[Export] public string Name = "Building";
	[Export(PropertyHint.MultilineText)] public string Description = "";
	// Its picture on the village screen (images/village/); null = placeholder
	[Export] public Texture2D Icon;
	// Other looks of the same building (e.g. four kinds of house); each space picks one of Icon + Looks
	[Export] public Godot.Collections.Array<Texture2D> Looks = new();
	// Guards it adds to the village at the start (a template listed twice = two guards)
	[Export] public Godot.Collections.Array<UnitTemplate> Guards = new();
	// Works it offers in its village, one at a time; empty = no works (a plain house)
	[Export] public Godot.Collections.Array<QuestDefinition> WorkPool = new();
	// Seconds between one work ending and the next appearing
	[Export] public int WorkIntervalMin = 60;
	[Export] public int WorkIntervalMax = 120;
	// Influence the village loses every minute while this stands (a Church)
	[Export] public float InfluenceDecayPerMinute;
	// How likely the random fill picks it (0 = never; houses fill the rest)
	[Export(PropertyHint.Range, "0,1")] public float RandomChance;

	// How many pictures it has to pick from (Icon + Looks)
	public int LookCount => 1 + Looks.Count(l => l != null);

	public Texture2D LookAt(int look) =>
		look <= 0 ? Icon : Looks.Where(l => l != null).ElementAtOrDefault(look - 1) ?? Icon;

	public bool GivesWorks => WorkPool.Any(w => w != null);

	public List<string> EffectLines()
	{
		var lines = new List<string>();
		if (GivesWorks)
			lines.Add("Offers works: " + string.Join(", ", WorkPool.Where(w => w != null).Select(w => w.Title)));
		else
			lines.Add("No works");
		var guards = Guards.Where(g => g != null).GroupBy(g => g.Name).Select(g => g.Count() > 1 ? $"{g.Count()} {g.Key}" : g.Key).ToList();
		if (guards.Count > 0)
			lines.Add("Guarded by: " + string.Join(", ", guards));
		if (InfluenceDecayPerMinute > 0)
			lines.Add($"Lowers your influence by {InfluenceDecayPerMinute:0.#} every minute");
		return lines;
	}
}
