using Godot;

// Shared text formatting for UI labels and tooltips
public static class UIText
{
	// Health, attack, defence, mana and initiative as icons + numbers (BBCode for a RichTextLabel or a
	// rich tooltip, see StatIcons)
	public static string Stats(BattleStats stats)
	{
		if (stats == null)
			return "No stats";

		string hp = stats.maxHealth > 0 ? $"{stats.health}/{stats.maxHealth}" : stats.health.ToString();
		string text = $"{StatIcons.Bb(Stat.Health, hp)}   {StatIcons.Bb(Stat.Attack, stats.attack)}   {StatIcons.Bb(Stat.Defence, stats.defence)}";
		if (stats.maxMana > 0)
			text += $"   {StatIcons.Bb(Stat.Mana, $"{stats.mana}/{stats.maxMana}")}";
		if (stats.initiative != 0)
			text += $"   {StatIcons.Bb(Stat.Initiative, stats.initiative)}";
		if (stats.rangeUnit)
			text += $"   {StatIcons.Bb(Stat.Ranged)}";
		return text;
	}

	// The five attributes as icons + numbers (BBCode)
	public static string Attributes(SpecialAttributes attributes)
	{
		if (attributes == null)
			return "";
		var parts = new string[SpecialAttributes.Count];
		for (int i = 0; i < parts.Length; i++)
			parts[i] = StatIcons.Bb(StatIcons.Attribute(i), attributes.Get(i));
		return string.Join("  ", parts);
	}

	// What one attribute adds to the unit, e.g. "+6 <health icon>" or "+30% <speed icon>" (BBCode)
	public static string AttributeBonus(SpecialAttributes attributes, int index)
	{
		int value = attributes.Get(index);
		return index switch
		{
			0 => StatIcons.Bb(Stat.Attack, $"+{value * SpecialAttributes.AttackPerDeadliness}"),
			1 => StatIcons.Bb(Stat.Health, $"+{value * SpecialAttributes.HealthPerStrength}"),
			2 => StatIcons.Bb(Stat.Defence, $"+{SpecialAttributes.DefenceFrom(value)}"),
			3 => StatIcons.Bb(Stat.Mana, $"+{value * SpecialAttributes.ManaPerCleverness}"),
			_ => StatIcons.Bb(Stat.Speed, $"+{Mathf.RoundToInt(value * SpecialAttributes.MoveSpeedPerQuickness * 100)}%"),
		};
	}

	// Name, stats and attributes (BBCode: show it with a rich tooltip, see IconSlot)
	public static string UnitTooltip(string name, BattleStats stats, SpecialAttributes attributes = null)
	{
		string text = $"{name}\n{Stats(stats)}";
		if (attributes != null)
			text += $"\n{Attributes(attributes)}";
		return text;
	}

	// "Threat: level 2 of 5" for a neutral unit's level
	public static string Threat(int level) => $"Threat: level {Mathf.Clamp(level, 1, 5)} of 5";

	public static string AbilityTooltip(Ability ability, bool running)
	{
		string text = ability.Name ?? "Ability";
		if (!string.IsNullOrEmpty(ability.Description))
			text += $"\n{ability.Description}";
		text += running ? "\nWorking... click to stop" : "\nClick to start";
		return text;
	}

	// What the field's guards sit on, as far as the player knows: null when there are no guards
	public static string Loot(field f, bool guardsKnown)
	{
		if (!guardsKnown)
			return null;
		if (!f.LootRevealed)
			return "Loot: unknown - move an agent here or next to it to scout";
		if (f.Loot.Count == 0)
			return "Loot: none";
		return "Loot: " + string.Join(", ", System.Linq.Enumerable.Select(f.Loot, i => i.Name));
	}

	// Smaller text for the compact HUD panels (unit panel, Dark Lord panel). Anything not set here
	// still comes from the HUD theme.
	public static Theme CompactTheme()
	{
		if (_compactTheme != null)
			return _compactTheme;
		var theme = new Theme();
		theme.SetTypeVariation("HeaderLabel", "Label");
		theme.SetTypeVariation("MutedLabel", "Label");
		theme.SetFontSize("font_size", "Label", 12);
		theme.SetFontSize("font_size", "HeaderLabel", 14);
		theme.SetFontSize("font_size", "MutedLabel", 11);
		theme.SetFontSize("font_size", "Button", 12);
		return _compactTheme = theme;
	}
	private static Theme _compactTheme;

	public static void ClearChildren(Node node)
	{
		foreach (var child in node.GetChildren())
		{
			node.RemoveChild(child);
			child.QueueFree();
		}
	}
}
