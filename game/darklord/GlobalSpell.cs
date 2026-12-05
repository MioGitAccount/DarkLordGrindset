using Godot;

public enum GlobalSpellKind
{
	RevealFog,  // Lifts the fog in Amount pixels around the target field for Duration seconds
	WorkSpeed,  // Every agent's work (abilities like Cut or Mining) runs Amount times as fast for Duration seconds
	FieldRegen, // The target field's resources grow back Amount times as fast for Duration seconds
	TeleportHome, // The selected agent is pulled back to the Dark Lord's tower at once
	Haste,      // The selected agent moves Amount times as fast for Duration seconds
}

// A spell the Dark Lord casts on the world map from his tower, paid with Mana from the stockpile.
// The Dark Lord template lists the ones he starts with; skills add more (SkillDefinition.GrantedGlobalSpell).
[GlobalClass]
public partial class GlobalSpell : Resource
{
	[Export] public string Name = "Spell";
	[Export(PropertyHint.MultilineText)] public string Description = "";
	[Export] public Texture2D Icon;
	[Export] public GlobalSpellKind Kind;
	[Export] public int ManaCost = 5;
	// Seconds before it can be cast again
	[Export] public int Cooldown = 60;
	// Seconds the effect lasts
	[Export] public int Duration = 60;
	// Vision radius (RevealFog) or speed multiplier (WorkSpeed, FieldRegen)
	[Export] public float Amount = 1.5f;
	// A weaker version of this spell; the Dark Lord keeps only this one
	[Export] public GlobalSpell Replaces;

	// Cast on a spot the player clicks on the map: anywhere (TargetsPoint) or on a field
	public bool NeedsField => Kind == GlobalSpellKind.RevealFog || Kind == GlobalSpellKind.FieldRegen;
	public bool TargetsPoint => Kind == GlobalSpellKind.RevealFog;
	// Cast on the agent selected right now
	public bool NeedsUnit => Kind == GlobalSpellKind.TeleportHome || Kind == GlobalSpellKind.Haste;

	public string EffectText => Kind switch
	{
		GlobalSpellKind.RevealFog => $"Reveals {Amount:0} around any spot for {Duration}s",
		GlobalSpellKind.WorkSpeed => $"Agents work {(Amount - 1) * 100:0}% faster for {Duration}s",
		GlobalSpellKind.FieldRegen => $"A field regrows {Amount:0.#}x as fast for {Duration}s",
		GlobalSpellKind.TeleportHome => "Brings the selected agent back to the tower",
		GlobalSpellKind.Haste => $"The selected agent moves {(Amount - 1) * 100:0}% faster for {Duration}s",
		_ => "",
	};
}
