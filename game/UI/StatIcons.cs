using Godot;
using System.Collections.Generic;

// Stats and some HUD buttons shown as small painted icons instead of words. Art lives in
// res://images/ui/stats/<name>.png (cut from tools/sprites/source/stat_icons.png by cut_icon_grid.py).
//
// Text with icons is BBCode for a RichTextLabel: Bb(Stat.Quickness, 3) gives an inline icon and the
// number, wrapped in a [hint] so hovering it shows "Quickness - ...". Plain Label/TooltipText can't
// show images, so labels that show stats are RichTextLabels (MakeLabel), and controls whose tooltip
// contains icons override _MakeCustomTooltip with StatIcons.Tooltip (see IconSlot, RichButton).
public enum Stat
{
	Health, Attack, Defence, Mana,
	Deadliness, Strength, Durability, Cleverness,
	Quickness, Initiative, Speed, Ranged,
	Inspect, Skills, Blacksmith, Experience,
	Items, Quests, Agents, Battle,
	Sound,
}

public static class StatIcons
{
	// Icon size inside text, for the usual 11-14 px fonts
	public const int TextIconSize = 16;
	// Text colours of the HUD theme's Label and MutedLabel (RichTextLabel doesn't read those)
	public static readonly Color TextColor = new(0.9f, 0.88f, 0.84f);
	public static readonly Color MutedColor = new(0.6f, 0.57f, 0.53f);

	private static readonly Dictionary<Stat, Texture2D> _cache = new();

	private static string FileName(Stat stat) => stat.ToString().ToLowerInvariant();
	public static string Path(Stat stat) => $"res://images/ui/stats/{FileName(stat)}.png";

	public static Texture2D Icon(Stat stat)
	{
		if (_cache.TryGetValue(stat, out var cached))
			return cached;
		string path = Path(stat);
		var icon = ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : null;
		_cache[stat] = icon;
		return icon;
	}

	// The attribute at `index` in SpecialAttributes order (0 = Deadliness ... 4 = Quickness)
	public static Stat Attribute(int index) => Stat.Deadliness + index;

	public static string Name(Stat stat) => stat switch
	{
		Stat.Speed => "Movement speed",
		_ => stat.ToString(),
	};

	public static string Description(Stat stat) => stat switch
	{
		Stat.Health => "damage it can take before it dies",
		Stat.Attack => "damage of each hit",
		Stat.Defence => "takes damage off every hit received",
		Stat.Mana => "spent on battle abilities and spells",
		Stat.Deadliness => "killing power, +1 attack per point",
		Stat.Strength => "raw might, +1 health per point",
		Stat.Durability => "toughness, +1 defence per 2 points",
		Stat.Cleverness => "wits and magic, +1 mana per point",
		Stat.Quickness => "speed, dodging and getting places first, +10% movement speed per point",
		Stat.Initiative => "who acts first in a battle round",
		Stat.Speed => "how fast it walks the world map",
		Stat.Ranged => "attacks from a distance",
		Stat.Inspect => "portrait, attributes and items",
		Stat.Skills => "spend skill points on the skill tree",
		Stat.Blacksmith => "forge items and rings for your agents",
		Stat.Experience => "earned by working, questing and fighting; levels up the unit",
		Stat.Items => "loot and quest rewards, drag them onto agents (I)",
		Stat.Quests => "every quest on the fields you have explored (Q)",
		Stat.Agents => "your units, and how many you can have",
		Stat.Battle => "fight the enemies on the selected field",
		Stat.Sound => "music and sound effect volume",
		_ => "",
	};

	// "Quickness - speed, dodging and getting places first"
	public static string Tooltip(Stat stat) => $"{Name(stat)} - {Description(stat)}";

	// Inline icon followed by `value` (if any), hovering shows the stat's name and description
	public static string Bb(Stat stat, string value = null, int size = TextIconSize)
	{
		string text = Icon(stat) != null
			? $"[img={size}x{size}]{Path(stat)}[/img]" + (string.IsNullOrEmpty(value) ? "" : $" {value}")
			: Name(stat) + (string.IsNullOrEmpty(value) ? "" : $" {value}");
		return $"[hint={Tooltip(stat)}]{text}[/hint]";
	}

	public static string Bb(Stat stat, int value, int size = TextIconSize) => Bb(stat, value.ToString(), size);

	// A RichTextLabel that sizes itself to its BBCode like a Label does
	public static RichTextLabel MakeLabel(int fontSize = 12, Color? color = null, bool wrap = false)
	{
		var label = new RichTextLabel
		{
			BbcodeEnabled = true,
			FitContent = true,
			ScrollActive = false,
			HintUnderlined = false, // no dotted line under hoverable icons
			AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
			MouseFilter = Control.MouseFilterEnum.Pass,
			SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
		};
		if (wrap)
			label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		label.AddThemeFontSizeOverride("normal_font_size", fontSize);
		label.AddThemeFontSizeOverride("bold_font_size", fontSize);
		label.AddThemeColorOverride("default_color", color ?? TextColor);
		return label;
	}

	public static RichTextLabel MakeLabel(string bbcode, int fontSize = 12, Color? color = null, bool wrap = false)
	{
		var label = MakeLabel(fontSize, color, wrap);
		label.Text = bbcode;
		return label;
	}

	// Swaps a Label from a scene for a RichTextLabel in the same place (the Label stays, hidden)
	public static RichTextLabel Replace(Label label, int fontSize = 12)
	{
		var rich = MakeLabel(fontSize);
		rich.SizeFlagsHorizontal = label.SizeFlagsHorizontal;
		rich.SizeFlagsVertical = label.SizeFlagsVertical;
		rich.CustomMinimumSize = label.CustomMinimumSize;
		var parent = label.GetParent();
		parent.AddChild(rich);
		parent.MoveChild(rich, label.GetIndex() + 1);
		label.Visible = false;
		return rich;
	}

	// Icon-only HUD button (Skills, Inspect, Blacksmith...), its name and what it does in the tooltip
	public static Button MakeIconButton(Stat stat, string tooltip = null, int size = 30)
	{
		var button = new Button
		{
			Icon = Icon(stat),
			Text = Icon(stat) == null ? Name(stat) : "",
			ExpandIcon = true,
			IconAlignment = HorizontalAlignment.Center,
			CustomMinimumSize = new Vector2(size, size),
			FocusMode = Control.FocusModeEnum.None,
			TooltipText = tooltip ?? Tooltip(stat),
		};
		button.AddThemeConstantOverride("h_separation", 0);
		return button;
	}

	// A small number in the corner of an icon button (e.g. unspent skill points); 0 hides it
	public static void SetBadge(Control button, int count)
	{
		var badge = button.GetNodeOrNull<Label>("Badge");
		if (badge == null)
		{
			badge = new Label
			{
				Name = "Badge",
				LabelSettings = new LabelSettings { FontSize = 11, FontColor = new Color(1f, 0.85f, 0.4f), OutlineSize = 4, OutlineColor = Colors.Black },
				MouseFilter = Control.MouseFilterEnum.Ignore,
			};
			badge.SetAnchorsPreset(Control.LayoutPreset.TopRight);
			badge.GrowHorizontal = Control.GrowDirection.Begin;
			badge.OffsetTop = -4;
			badge.OffsetRight = 2;
			button.AddChild(badge);
		}
		badge.Text = count.ToString();
		badge.Visible = count > 0;
	}

	// For _MakeCustomTooltip: tooltips with icons in them get a RichTextLabel, plain ones the
	// normal tooltip (null)
	public static Control RichTooltip(string text)
	{
		if (string.IsNullOrEmpty(text) || !text.Contains("[img") && !text.Contains("[hint"))
			return null;
		return MakeLabel(text, 13);
	}

	// The text without BBCode tags, for places that can only show plain text
	public static string Plain(string bbcode)
	{
		if (string.IsNullOrEmpty(bbcode) || !bbcode.Contains('['))
			return bbcode;
		var regex = new RegEx();
		regex.Compile(@"\[img[^\]]*\][^\[]*\[/img\]|\[[^\]]*\]");
		return regex.Sub(bbcode, "", true);
	}
}
