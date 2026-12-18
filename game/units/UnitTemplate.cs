using Godot;
using System;
[GlobalClass]
public partial class UnitTemplate : Resource
{

	[Export] public string Name = "Imp";
	// How big a threat a neutral of this type is, 1-5; shown to the player, does not change stats
	[Export(PropertyHint.Range, "1,5")] public int Level = 1;
	// Where neutrals of this type live (see Biomes.Of); the map editor suggests them for those fields
	[Export] public Biome Biome = Biome.None;
	// More biomes it also lives in (the bear: forests and winter forests)
	[Export] public Godot.Collections.Array<Biome> ExtraBiomes = new();

	public bool LivesIn(Biome biome) => biome != Biome.None && (Biome == biome || ExtraBiomes.Contains(biome));
	[Export] public Texture2D Icon;
	// Animated map sprite with "idle" and "walk" animations; units without one show Icon instead
	[Export] public SpriteFrames MapSprite;
	// Painted cutout for the battle screen, animated in code; units without one use MapSprite there
	[Export] public Texture2D BattleSprite;
	// The same cutout in its attack pose, at the same scale (tools/sprites "attack_source"); shown
	// at the moment of the strike. Optional
	[Export] public Texture2D BattleAttackSprite;
	// Size of the map sprite and battle image compared with other units (1 = normal)
	[Export(PropertyHint.Range, "0.5,2,0.05")] public float SpriteScale = 1f;
	// Pixels the battle image is moved down on its ring (at SpriteScale 1), for art whose feet spread
	// wide below the body (spiders), so it doesn't look like it hovers
	[Export] public float BattleSink;
	// Tilt the battle sprite when it attacks; off where bending looks wrong (four-legged creatures)
	[Export] public bool BattleAttackLean = true;
	// Colour of the bolt a ranged unit shoots with its normal attack
	[Export] public Color AttackProjectileColor = new Color(1f, 0.7f, 0.3f);

	[Export] public AudioStream SelectSound;
	// --- Battle sounds (see BattleSounds and docs/SOUND_LIST.md) ---
	// What its normal attack sounds like; Auto = Bow for ranged units, Blade otherwise
	[Export] public AttackSound AttackSound = AttackSound.Auto;
	// What it sounds like when it dies; Auto = Flesh
	[Export] public BodySound BodySound = BodySound.Auto;
	// Optional own voice, played on top of the generic sounds (a bear's roar, a wolf's growl)
	[Export] public AudioStream AttackVoice;
	[Export] public AudioStream HurtVoice;
	[Export] public AudioStream DeathVoice;
	[Export] public BattleStats DefaultStats;
	// Deadliness/Strength/Durability/Cleverness/Quickness; added on top of DefaultStats
	[Export] public SpecialAttributes Attributes;
	// Shared by every unit of this type; each unit chooses which skills to unlock
	[Export] public SkillTree SkillTree;
	// Battle traits and actions every unit of this type has; skills can add more
	[Export] public Godot.Collections.Array<CombatPassive> CombatPassives = new();
	[Export] public Godot.Collections.Array<CombatAbility> CombatAbilities = new();

	// --- The Dark Lord (see DarkLord) ---
	// The player's Dark Lord: never leaves the castle field, isn't an agent, and his death loses the game
	[Export] public bool IsDarkLord;
	// Spells he casts into any battle from the battle screen's spell bar (paid with stockpiled Mana)
	[Export] public Godot.Collections.Array<CombatAbility> LordBattleSpells = new();
	// Spells he casts on the world map
	[Export] public Godot.Collections.Array<GlobalSpell> GlobalSpells = new();
	// Mana he adds to the stockpile every tick
	[Export] public float ManaPerTick;
}
