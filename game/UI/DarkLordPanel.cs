using Godot;
using System;
using System.Linq;

// Bottom-right HUD panel for the Dark Lord (see DarkLord): his portrait (click to select him), his
// world spells, active effects, and buttons for his skill tree and the Blacksmith (forging items and
// rings, not built yet). No stats here: those are in the unit panel when he is selected.
// A field spell is armed by its button and cast with a click on the map (right-click cancels).
// Built in code, like BuildWindow.
public partial class DarkLordPanel : PanelContainer
{
	// The portrait was clicked
	public event Action<unit> LordClicked;
	// The Skills button was pressed
	public event Action<unit> SkillsRequested;

	private TextureButton _portrait;
	private Label _title;
	private Label _effects;
	private GridContainer _spells;
	private Button _skillsButton;
	private int _shownRevision = -1;
	private unit _shownSelection;

	public override void _Ready()
	{
		Name = "DarkLordPanel";
		Theme = UIText.CompactTheme();
		MouseFilter = MouseFilterEnum.Stop;
		SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight);
		GrowHorizontal = GrowDirection.Begin;
		GrowVertical = GrowDirection.Begin;
		OffsetRight = -8;
		OffsetBottom = -8;

		var row = new HBoxContainer();
		row.AddThemeConstantOverride("separation", 8);
		AddChild(row);

		_portrait = new TextureButton
		{
			IgnoreTextureSize = true,
			StretchMode = TextureButton.StretchModeEnum.KeepAspectCentered,
			CustomMinimumSize = new Vector2(52, 52),
			SizeFlagsVertical = SizeFlags.ShrinkBegin,
			TooltipText = "Select the Dark Lord",
			FocusMode = FocusModeEnum.None,
		};
		_portrait.Pressed += () =>
		{
			if (DarkLord.IsAlive)
				LordClicked?.Invoke(DarkLord.Unit);
		};
		row.AddChild(_portrait);

		var column = new VBoxContainer();
		column.AddThemeConstantOverride("separation", 4);
		row.AddChild(column);

		var header = new HBoxContainer();
		header.AddThemeConstantOverride("separation", 6);
		_title = new Label { ThemeTypeVariation = "HeaderLabel", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		header.AddChild(_title);
		_skillsButton = StatIcons.MakeIconButton(Stat.Skills, "Skills - open the Dark Lord's skill tree");
		_skillsButton.Pressed += () =>
		{
			if (DarkLord.IsAlive)
				SkillsRequested?.Invoke(DarkLord.Unit);
		};
		header.AddChild(_skillsButton);
		var blacksmith = StatIcons.MakeIconButton(Stat.Blacksmith, "Blacksmith - the Dark Lord's forge: craft items and rings for your agents.\nComing soon.");
		blacksmith.Disabled = true;
		header.AddChild(blacksmith);
		column.AddChild(header);

		_effects = new Label();
		_effects.AddThemeColorOverride("font_color", new Color(1f, 0.6f, 0.35f));
		column.AddChild(_effects);

		_spells = new GridContainer { Columns = 6 };
		_spells.AddThemeConstantOverride("h_separation", 4);
		_spells.AddThemeConstantOverride("v_separation", 4);
		column.AddChild(_spells);

		DarkLord.Changed += Refresh;
		PlayerResources.Changed += OnResourceChanged;
		Refresh();
	}

	public override void _ExitTree()
	{
		DarkLord.Changed -= Refresh;
		PlayerResources.Changed -= OnResourceChanged;
	}

	// Skills and levels change his spells (and bump the unit's Revision); unit spells depend on the selection
	public override void _Process(double delta)
	{
		var selected = DarkLord.SelectedUnit?.Invoke();
		if (DarkLord.IsAlive && (DarkLord.Unit.Revision != _shownRevision || selected != _shownSelection))
			Refresh();
	}

	private void OnResourceChanged(ResourceType type, float amount)
	{
		if (type == ResourceType.Mana)
			Refresh();
	}

	private void Refresh()
	{
		Visible = DarkLord.IsAlive;
		if (!Visible)
			return;
		var lord = DarkLord.Unit;
		_shownRevision = lord.Revision;
		_shownSelection = DarkLord.SelectedUnit?.Invoke();
		_portrait.TextureNormal = lord.GetIcon();
		_title.Text = lord.Template?.Name ?? "Dark Lord";
		int points = lord.Progression.SkillPoints;
		StatIcons.SetBadge(_skillsButton, points);
		_skillsButton.TooltipText = points > 0
			? $"Skills - open the Dark Lord's skill tree ({points} point{(points == 1 ? "" : "s")} to spend)"
			: "Skills - open the Dark Lord's skill tree";

		var effects = DarkLord.GlobalSpells.Where(s => DarkLord.EffectLeft(s) > 0).Select(s => $"{s.Name} {DarkLord.EffectLeft(s)}s").ToList();
		var pending = DarkLord.PendingFieldSpell;
		if (pending != null)
			effects.Insert(0, $"{pending.Name}: click {(pending.TargetsPoint ? "anywhere on the map" : "a field")} (right-click cancels)");
		_effects.Text = string.Join("   ", effects);
		_effects.Visible = effects.Count > 0;

		UIText.ClearChildren(_spells);
		foreach (var spell in DarkLord.GlobalSpells)
		{
			string why = DarkLord.WhyCantCast(spell);
			bool armed = pending == spell;
			int cooldown = DarkLord.CooldownLeft(spell);
			var button = new Button
			{
				// Just the painted icon; the name shows on hover (text only for a spell without art)
				Text = spell.Icon == null ? $"{spell.Name} ({spell.ManaCost})" + (cooldown > 0 ? $" {cooldown}s" : "") : "",
				ExpandIcon = true,
				Icon = spell.Icon,
				ToggleMode = true,
				ButtonPressed = armed,
				Disabled = why != "" && !armed,
				FocusMode = FocusModeEnum.None,
				CustomMinimumSize = spell.Icon == null ? new Vector2(0, 26) : new Vector2(44, 44),
				TooltipText = $"{spell.Name}" + (cooldown > 0 ? $" (ready in {cooldown}s)" : "") + $"\n{spell.Description}\n{spell.EffectText}. {spell.ManaCost} mana, ready again {spell.Cooldown}s later."
					+ (spell.TargetsPoint ? "\nPress, then click anywhere on the map."
						: spell.NeedsField ? "\nPress, then click a field on the map." : "")
					+ (spell.NeedsUnit ? "\nSelect an agent first, then press." : "")
					+ (why != "" ? $"\n{why}" : ""),
			};
			button.Pressed += () => Callable.From(() => DarkLord.Press(spell)).CallDeferred();
			_spells.AddChild(button);
		}
	}
}
