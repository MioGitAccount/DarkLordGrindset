using System.Collections.Generic;
using System.Linq;

// Small painted ground details (grass tufts, stones, bones, reeds...). They are ordinary map
// objects (MapCatalog, Category "... details", Flat) that lie on the ground: the DetailLayer draws
// them under all other objects. The editor's Details brush fills an area with the ones that suit
// its terrain (Zones below). Pictures: res://images/map_details/<set>_<NN>.png, cut from
// art_src/map_details/<set>_details.png with tools/sprites/cut_details.py (numbered in reading order).
public static class DetailCatalog
{
	// Drawn width in world px of a detail whose catalog width is 1 (pictures are wider than tall)
	public const float WidthScale = 1.8f;

	public record Detail(string Id, string Name, string Set, int Number, float Width);

	private static readonly (string set, string category, (string name, float width)[] items)[] Sets =
	{
		("grass", "Grass details", new[]
		{
			("Tall grass", 10f), ("Grass tuft", 9f), ("Seeding grass", 9f), ("Yellow flowers", 9f), ("White flowers", 9f),
			("Stones", 11f), ("Pebbles", 10f), ("Dirt patch", 18f), ("Bare patch", 18f), ("Mossy log", 14f), ("Stump", 10f), ("Cattails", 9f),
		}),
		("blight", "Blight details", new[]
		{
			("Cracked earth", 20f), ("Veined earth", 20f), ("Broken earth", 18f), ("Skull and bones", 12f), ("Bone pile", 12f),
			("Brambles", 12f), ("Thorn bush", 13f), ("Black ooze", 16f), ("Ooze pool", 16f), ("Broken sword", 11f), ("Tattered banner", 10f), ("Withered grass", 10f),
		}),
		("desert", "Desert details", new[]
		{
			("Dune", 22f), ("High dune", 24f), ("Low dune", 22f), ("Dry scrub", 11f), ("Thornbush", 11f), ("Horned skull", 10f),
			("Ribcage", 13f), ("Cracked clay", 18f), ("Sandstone blocks", 16f), ("Sandstone rocks", 15f), ("Oasis", 26f), ("Dry grass", 10f),
		}),
		("water", "Water details", new[]
		{
			("Reeds in water", 11f), ("Rushes in water", 11f), ("Mixed reeds", 11f), ("Lily pads", 13f), ("Lily pond", 14f), ("Rock in water", 13f),
			("Rocks in water", 13f), ("Low rocks in water", 12f), ("Sea stack", 15f), ("Pier", 14f), ("Shipwreck", 20f), ("Sandbar", 20f),
		}),
		("snow", "Snow details", new[]
		{
			("Snowdrift", 20f), ("Snow mound", 20f), ("Low snowdrift", 20f), ("Frosted grass", 10f), ("Frosted tuft", 10f), ("Ice patch", 16f),
			("Cracked ice", 16f), ("Icy rocks", 12f), ("Snowy stump", 10f), ("Broken snowy stump", 10f), ("Snowy log", 14f), ("Frozen skeleton", 13f),
		}),
	};

	public static readonly List<Detail> All = Sets.SelectMany(s => s.items.Select((item, n) =>
		new Detail(IdOf(item.name), item.name, s.set, n, item.width))).ToList();

	public static string CategoryOf(Detail d) => Sets.First(s => s.set == d.Set).category;
	public static string Picture(Detail d) => $"res://images/map_details/{d.Set}_{d.Number:00}.png";

	private static string IdOf(string name) => name.ToLower().Replace(' ', '_');

	// Where details go when the brush fills an area
	public class Zone
	{
		public float Chance;                     // share of scatter cells that get a detail (before clumping)
		public (string id, float weight)[] Items;
	}

	private static (string, float)[] Grass(float flowers) => new[]
	{
		("tall_grass", 2f), ("grass_tuft", 2f), ("seeding_grass", 2f), ("yellow_flowers", flowers), ("white_flowers", flowers),
		("stones", 1.2f), ("pebbles", 1.2f), ("dirt_patch", 0.7f), ("bare_patch", 0.7f), ("mossy_log", 0.35f), ("stump", 0.35f),
	};

	// Key: terrain type id, or "blight" for land under blight, or "shore:<water type>" for water near land
	public static readonly Dictionary<string, Zone> Zones = new()
	{
		["grass"] = new Zone { Chance = 0.45f, Items = Grass(1.2f) },
		["meadow"] = new Zone { Chance = 0.55f, Items = Grass(3f) },
		["dirt"] = new Zone
		{
			Chance = 0.42f,
			Items = new[]
			{
				("stones", 2.5f), ("pebbles", 2.5f), ("dirt_patch", 1.5f), ("bare_patch", 1.5f),
				("grass_tuft", 1f), ("stump", 0.5f), ("dry_grass", 1.2f), ("dry_scrub", 0.6f),
			},
		},
		["swamp"] = new Zone
		{
			Chance = 0.6f,
			Items = new[]
			{
				("cattails", 3f), ("reeds_in_water", 2f), ("rushes_in_water", 1.5f), ("mixed_reeds", 1.5f),
				("tall_grass", 1.5f), ("mossy_log", 0.8f), ("stump", 0.8f),
			},
		},
		["desert"] = new Zone
		{
			Chance = 0.4f,
			Items = new[]
			{
				("dune", 1.5f), ("high_dune", 1.5f), ("low_dune", 1.5f), ("dry_scrub", 1.2f), ("thornbush", 1.2f),
				("horned_skull", 0.3f), ("ribcage", 0.25f), ("cracked_clay", 1.2f), ("sandstone_blocks", 0.9f),
				("sandstone_rocks", 0.9f), ("oasis", 0.12f), ("dry_grass", 2f),
			},
		},
		["snow"] = new Zone
		{
			Chance = 0.36f,
			Items = new[]
			{
				("snowdrift", 1.5f), ("snow_mound", 1.5f), ("low_snowdrift", 1.5f), ("frosted_grass", 1.2f), ("frosted_tuft", 1.2f),
				("ice_patch", 0.6f), ("cracked_ice", 0.6f), ("icy_rocks", 1.2f), ("snowy_stump", 0.5f), ("broken_snowy_stump", 0.5f),
				("snowy_log", 0.4f), ("frozen_skeleton", 0.15f),
			},
		},
		["blight"] = new Zone
		{
			Chance = 0.6f,
			Items = new[]
			{
				("cracked_earth", 1.2f), ("veined_earth", 1.2f), ("broken_earth", 1.2f), ("skull_and_bones", 0.6f), ("bone_pile", 0.6f),
				("brambles", 1.2f), ("thorn_bush", 1.2f), ("black_ooze", 0.8f), ("ooze_pool", 0.8f), ("broken_sword", 0.2f),
				("tattered_banner", 0.15f), ("withered_grass", 2f),
			},
		},
		// Lakes and rivers, close to the bank
		["shore:water"] = new Zone
		{
			Chance = 0.6f,
			Items = new[]
			{
				("reeds_in_water", 2f), ("rushes_in_water", 1.5f), ("mixed_reeds", 1.5f), ("lily_pads", 1.5f), ("lily_pond", 1.5f), ("low_rocks_in_water", 0.6f),
			},
		},
		// Sea near the coast
		["shore:ocean"] = new Zone
		{
			Chance = 0.14f,
			Items = new[]
			{
				("rock_in_water", 2f), ("rocks_in_water", 2f), ("low_rocks_in_water", 2f), ("sea_stack", 0.6f), ("shipwreck", 0.12f), ("sandbar", 0.5f),
			},
		},
		["shore:fjord"] = new Zone
		{
			Chance = 0.16f,
			Items = new[] { ("rock_in_water", 2f), ("rocks_in_water", 2f), ("low_rocks_in_water", 2f), ("sea_stack", 0.8f) },
		},
	};
}
