using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

// Full-screen battle on one field: the player's units there against its neutral units.
// 1. Positioning: put up to 5 of your units into the 3 front and 2 back positions.
// 2. Planning: 3 seconds to change targets before anyone moves.
// 3. Fighting: units act one at a time by initiative. Click one of your units, then an enemy to
//    change its target, or an ability button to have it use that ability on its next turn, or
//    Move and then a position to spend its next turn moving there (swapping with an ally).
// 4. Result: the outcome is written back to the units and the field.
// The world is paused while the screen is open. Built in code, like BuildWindow.
public partial class BattleScreen : Control
{
	private enum Phase { Positioning, Planning, Fighting, Finished }

	private const double PlanningSeconds = 3;
	private const double TurnPause = 0.35;

	private static readonly Color SkyTop = new Color(0.07f, 0.06f, 0.09f);
	private static readonly Color SkyBottom = new Color(0.17f, 0.13f, 0.18f);
	private static readonly Color GroundTop = new Color(0.2f, 0.19f, 0.14f);
	private static readonly Color GroundBottom = new Color(0.1f, 0.1f, 0.08f);
	// Laid over a painted battleground so the fighters stand out from it
	private static readonly Color BackgroundDim = new Color(0, 0, 0, 0.25f);
	private static readonly Color Gold = new Color(1f, 0.82f, 0.4f);
	private static readonly Color Muted = new Color(1f, 1f, 1f, 0.35f);
	private static readonly Color SpellColor = new Color(0.45f, 1f, 0.4f);
	private static readonly Color FireColor = new Color(1f, 0.45f, 0.15f);
	private static readonly Color ManaColor = new Color(0.4f, 0.65f, 1f);
	private static readonly Color FrostColor = new Color(0.55f, 0.85f, 1f);
	private static readonly Color BleedColor = new Color(0.85f, 0.1f, 0.12f);
	private static readonly Color HealColor = new Color(0.55f, 1f, 0.55f);
	private static readonly Color CurseColor = new Color(0.75f, 0.45f, 1f);
	private static readonly Color RootColor = new Color(0.6f, 0.8f, 0.3f);
	private static readonly Color TauntColor = new Color(1f, 0.5f, 0.25f);
	private static readonly Color PoisonColor = new Color(0.7f, 1f, 0.15f);
	private static readonly Color WebColor = new Color(0.9f, 0.88f, 0.95f);
	private static readonly Color BlastColor = new Color(0.8f, 0.4f, 1f);

	private field _field;
	// Painted backdrop of the field (see Battlegrounds); null draws the plain sky and ground
	private Texture2D _background;
	private BattleSimulation _sim;
	private Phase _phase;
	// Every player unit on the field; those not in a slot sit out
	private readonly List<Combatant> _playerUnits = new();
	private readonly List<Combatant> _allEnemies = new();
	private readonly Dictionary<Combatant, BattleFighterView> _views = new();
	private Combatant _selected;
	private CombatAbility _armedAbility;

	// --- The Dark Lord's spell bar (see DarkLord) ---
	// Casts his battle spells: his own combatant when he fights here, otherwise a copy outside the slots
	private Combatant _lordCaster;
	// That copy, shown faintly above the battlefield while he casts from his tower
	private BattleFighterView _lordGhost;
	// A spell picked on the bar, waiting for a click on its target
	private CombatAbility _armedLordSpell;
	// Spells cast before the next turn, in order (Mana is paid when they go off)
	private readonly List<(CombatAbility Spell, Combatant Target)> _lordQueue = new();
	// Rounds until each spell is ready again
	private readonly Dictionary<CombatAbility, int> _lordCooldowns = new();
	private int _lordRound;
	private VBoxContainer _lordBox;
	private Label _lordLabel;
	private HBoxContainer _lordRow;
	// Move was pressed: the next click on one of your positions queues the selected unit's move
	private bool _armingMove;
	private Combatant _activeActor;
	private float _speed = 1f; // the speed button: 1x, 2x, 3x
	// Everything in battle runs at this fraction of real time at 1x
	private const float BasePace = 0.5f;
	private float Pace => _speed * BasePace;
	// Experience each survivor gets, worked out when the result is shown
	private int _experience;
	private bool _paused;
	// Bumped on every open/close, so a battle loop from an earlier battle stops
	private int _battleId;
	// Set for a quest's battle (see OpenQuestBattle): told whether the player won
	private Action<bool> _onFinished;
	// Player units use their abilities on their own when not given orders (see BattleSimulation)
	public bool AutoCastPlayerAbilities;

	private Control _fighters;
	private Control _topBar;
	private Control _bottomBar;
	private Label _title;
	private Label _subtitle;
	private HBoxContainer _turnStrip;
	private Button _startButton;
	private Button _cancelButton;
	private Button _pauseButton;
	private Button _speedButton;
	private Label _bigLabel;
	private Label _hint;
	private HBoxContainer _bench;
	private Control _benchBox;
	private Control _orderBox;
	private RichTextLabel _orderLabel;
	private HBoxContainer _abilityRow;
	private Label _log;
	private readonly List<string> _logLines = new();
	private PanelContainer _resultPanel;
	private Label _resultTitle;
	private RichTextLabel _resultText;

	public override void _Ready()
	{
		Visible = false;
		ProcessMode = ProcessModeEnum.Always; // keeps running while the world is paused
		MouseFilter = MouseFilterEnum.Stop;
		SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		Resized += Layout;

		_fighters = new Control { MouseFilter = MouseFilterEnum.Ignore };
		_fighters.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		AddChild(_fighters);

		BuildTopBar();
		BuildBottomBar();

		_bigLabel = new Label { HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = MouseFilterEnum.Ignore };
		_bigLabel.LabelSettings = new LabelSettings { FontSize = 34, FontColor = Gold, OutlineSize = 6, OutlineColor = Colors.Black };
		_bigLabel.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterTop);
		_bigLabel.Position = new Vector2(0, 70);
		AddChild(_bigLabel);

		BuildResultPanel();
	}

	private void BuildTopBar()
	{
		var top = new PanelContainer();
		_topBar = top;
		top.SetAnchorsAndOffsetsPreset(LayoutPreset.TopWide);
		AddChild(top);
		var row = new HBoxContainer();
		row.AddThemeConstantOverride("separation", 12);
		top.AddChild(row);

		var titles = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1 };
		_title = new Label { ThemeTypeVariation = "HeaderLabel" };
		_subtitle = new Label { ThemeTypeVariation = "MutedLabel" };
		titles.AddChild(_title);
		titles.AddChild(_subtitle);
		row.AddChild(titles);

		_turnStrip = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1.4f, Alignment = BoxContainer.AlignmentMode.Center };
		_turnStrip.AddThemeConstantOverride("separation", 4);
		row.AddChild(_turnStrip);

		var buttons = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsStretchRatio = 1, Alignment = BoxContainer.AlignmentMode.End };
		row.AddChild(buttons);
		_cancelButton = MakeButton("Cancel", Close);
		_cancelButton.TooltipText = "Leave without fighting";
		_startButton = MakeButton("Start battle", StartBattle);
		_pauseButton = MakeButton("Pause", () => SetPaused(!_paused));
		_pauseButton.TooltipText = "Pause after the current action (Space)";
		_speedButton = MakeButton("Speed 1x", ToggleSpeed);
		foreach (var button in new[] { _speedButton, _pauseButton, _cancelButton, _startButton })
			buttons.AddChild(button);
	}

	private void BuildBottomBar()
	{
		var bottom = new PanelContainer();
		_bottomBar = bottom;
		bottom.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide);
		bottom.GrowVertical = GrowDirection.Begin;
		AddChild(bottom);
		var row = new HBoxContainer();
		row.AddThemeConstantOverride("separation", 16);
		bottom.AddChild(row);

		var left = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
		row.AddChild(left);
		_hint = new Label { ThemeTypeVariation = "MutedLabel" };
		left.AddChild(_hint);

		// Positioning: units waiting for a slot
		var benchBox = new VBoxContainer();
		_benchBox = benchBox;
		_bench = new HBoxContainer();
		_bench.AddThemeConstantOverride("separation", 6);
		benchBox.AddChild(_bench);
		left.AddChild(benchBox);

		// Fighting: orders for the selected unit
		var orderBox = new VBoxContainer();
		_orderBox = orderBox;
		_orderLabel = StatIcons.MakeLabel(14); // stats as icons
		_abilityRow = new HBoxContainer();
		_abilityRow.AddThemeConstantOverride("separation", 6);
		orderBox.AddChild(_orderLabel);
		orderBox.AddChild(_abilityRow);
		left.AddChild(orderBox);

		// Fighting: the Dark Lord's spells, cast from his tower into this battle
		_lordBox = new VBoxContainer { Visible = false };
		_lordLabel = new Label();
		_lordLabel.AddThemeColorOverride("font_color", new Color(1f, 0.6f, 0.35f));
		_lordRow = new HBoxContainer();
		_lordRow.AddThemeConstantOverride("separation", 6);
		_lordBox.AddChild(_lordLabel);
		_lordBox.AddChild(_lordRow);
		left.AddChild(_lordBox);

		_log = new Label
		{
			CustomMinimumSize = new Vector2(430, 108), // 6 lines, so the bar keeps its height
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			VerticalAlignment = VerticalAlignment.Bottom,
		};
		_log.AddThemeFontSizeOverride("font_size", 12);
		row.AddChild(_log);
	}

	private void BuildResultPanel()
	{
		_resultPanel = new PanelContainer { Visible = false };
		AddChild(_resultPanel);
		var box = new VBoxContainer();
		box.AddThemeConstantOverride("separation", 10);
		_resultPanel.AddChild(box);
		_resultTitle = new Label { HorizontalAlignment = HorizontalAlignment.Center };
		_resultTitle.LabelSettings = new LabelSettings { FontSize = 30, FontColor = Gold, OutlineSize = 4, OutlineColor = Colors.Black };
		box.AddChild(_resultTitle);
		_resultText = StatIcons.MakeLabel(14, wrap: true); // loot and health show stat icons
		_resultText.CustomMinimumSize = new Vector2(340, 0);
		box.AddChild(_resultText);
		box.AddChild(MakeButton("Return to map", FinishAndClose));
	}

	private static Button MakeButton(string text, Action pressed)
	{
		var button = new Button { Text = text, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(0, 34) };
		button.Pressed += pressed;
		return button;
	}

	// --- Opening and closing --------------------------------------------------

	public static bool CanFightOn(field battleField, out string reason)
	{
		reason = "";
		if (battleField == null)
			reason = "Select a field first";
		else if (battleField.presentPlayerUnits.Count == 0)
			reason = "None of your units stand on this field";
		else if (!battleField.presentNeutralUnits.Any(n => (n.GetEffectiveStats()?.health ?? 0) > 0))
			reason = "No enemies on this field";
		else if (battleField.Village?.GuardsStandDown == true)
			reason = $"The guards of {battleField.Village.Name} stand down: your influence is {battleField.Village.InfluenceShown} (75+)";
		return reason == "";
	}

	public void Open(field battleField)
	{
		if (!CanFightOn(battleField, out _))
			return;
		Open(battleField, battleField.presentPlayerUnits, battleField.presentNeutralUnits, null);
	}

	// A quest's battle stage: only its agents fight, against the quest's enemies (not the field's
	// neutrals). onFinished gets whether they won; Cancel closes without calling it.
	public void OpenQuestBattle(Quest quest, Action<bool> onFinished)
	{
		if (quest?.Field == null || quest.Agents.Count == 0 || quest.Enemies.Count == 0)
			return;
		var players = quest.Agents.AsEnumerable();
		if (DarkLord.IsAlive && DarkLord.Unit.currentField == quest.Field && !quest.Agents.Contains(DarkLord.Unit))
			players = players.Append(DarkLord.Unit);
		Open(quest.Field, players, quest.Enemies, onFinished);
		_sim.Arena = quest.Definition.Arena;
		_title.Text = $"{quest.Title} - {quest.CurrentStage?.Name}";
	}

	private void Open(field battleField, IEnumerable<unit> players, IEnumerable<NeutralUnit> enemies, Action<bool> onFinished)
	{
		_battleId++;
		_field = battleField;
		_onFinished = onFinished;
		_background = Battlegrounds.For(battleField);
		ClearBattle();

		foreach (var playerUnit in players)
			if (IsInstanceValid(playerUnit) && playerUnit.battleStats != null && playerUnit.battleStats.health > 0)
				_playerUnits.Add(Combatant.FromUnit(playerUnit));
		foreach (var neutral in enemies)
			if ((neutral.GetEffectiveStats()?.health ?? 0) > 0)
				_allEnemies.Add(Combatant.FromNeutral(neutral));

		// The Dark Lord always takes a place in a battle at his castle
		var lord = _playerUnits.FirstOrDefault(c => IsInstanceValid(c.PlayerUnit) && c.PlayerUnit.IsDarkLord);
		if (lord != null)
		{
			_playerUnits.Remove(lord);
			_playerUnits.Insert(0, lord);
		}

		_sim = new BattleSimulation(_allEnemies) { AutoCastPlayerAbilities = AutoCastPlayerAbilities };
		BattleFormation.AutoPlace(_sim.PlayerSlots, _playerUnits.Take(BattleFormation.SlotCount));
		foreach (var combatant in _sim.All)
			AddView(combatant);
		SetUpLord(lord);

		_phase = Phase.Positioning;
		_title.Text = $"Battle - {battleField.type?.Name ?? battleField.Name}";
		Log(_allEnemies.Count > BattleFormation.SlotCount
			? $"{_allEnemies.Count} enemies: they will come in waves of {BattleFormation.SlotCount}"
			: _allEnemies.Count == 1 ? "1 enemy stands against you" : $"{_allEnemies.Count} enemies stand against you");

		GetTree().Paused = true;
		Visible = true;
		Layout();
		RefreshAll();
	}

	public void Close()
	{
		_battleId++;
		_onFinished = null;
		ClearBattle();
		Visible = false;
		_resultPanel.Visible = false;
		_paused = false;
		GetTree().Paused = false;
	}

	private void ClearBattle()
	{
		foreach (var view in _views.Values)
			view.QueueFree();
		_views.Clear();
		if (_lordGhost != null)
			_lordGhost.QueueFree();
		_lordGhost = null;
		_lordCaster = null;
		_armedLordSpell = null;
		_lordQueue.Clear();
		_lordCooldowns.Clear();
		_lordRound = 0;
		_playerUnits.Clear();
		_allEnemies.Clear();
		_logLines.Clear();
		_log.Text = "";
		_bigLabel.Text = "";
		_selected = null;
		_armedAbility = null;
		_activeActor = null;
		_paused = false;
		_pauseButton.Text = "Pause";
		_resultPanel.Visible = false;
	}

	private void AddView(Combatant combatant)
	{
		var view = new BattleFighterView(combatant);
		view.Clicked += OnFighterClicked;
		_fighters.AddChild(view);
		view.SetAnimationSpeed(Pace);
		_views[combatant] = view;
	}

	// --- Layout --------------------------------------------------------------

	// Where a slot's unit stands (its feet)
	private Vector2 SlotPosition(BattleSide side, int slot)
	{
		float centre = Size.X / 2;
		float front = Mathf.Min(Size.X * 0.12f, 170);
		float back = Mathf.Min(Size.X * 0.27f, 370);
		float offset = BattleFormation.IsBack(slot) ? back : front;
		float x = side == BattleSide.Player ? centre - offset : centre + offset;
		// The three front rows share the space between the bars
		float top = _topBar.Size.Y + BattleFighterView.Feet.Y + 6;
		float bottom = Size.Y - _bottomBar.Size.Y - 20;
		float spacing = Mathf.Max(60, (bottom - top) / 2);
		return new Vector2(x, top + BattleFormation.Lane(slot) * spacing);
	}

	private Vector2 HomePosition(Combatant combatant) => SlotPosition(combatant.Side, combatant.Slot) - BattleFighterView.Feet;

	private void Layout()
	{
		if (!Visible || _sim == null)
			return;
		foreach (var (combatant, view) in _views)
			if (combatant.Slot >= 0)
				view.Position = HomePosition(combatant);
		if (_lordGhost != null)
		{
			// In the empty middle between the two sides, halfway down
			float top = _topBar.Size.Y + BattleFighterView.Feet.Y + 6;
			float bottom = Size.Y - _bottomBar.Size.Y - 20;
			_lordGhost.Position = new Vector2(Size.X / 2, (top + bottom) / 2) - BattleFighterView.Feet;
		}
		SortFighters();
		_resultPanel.ResetSize();
		_resultPanel.Position = (Size - _resultPanel.Size) / 2;
		_bigLabel.Size = new Vector2(Size.X, 50);
		_bigLabel.Position = new Vector2(0, Size.Y * 0.14f);
		QueueRedraw();
	}

	// Lower units are drawn in front of higher ones
	private void SortFighters()
	{
		var ordered = _views.Values.OrderBy(view => view.Position.Y).ToList();
		for (int i = 0; i < ordered.Count; i++)
			_fighters.MoveChild(ordered[i], i);
	}

	// --- Drawing -------------------------------------------------------------

	public override void _Process(double delta)
	{
		if (Visible && (_phase == Phase.Planning || _phase == Phase.Fighting))
			QueueRedraw(); // target lines follow the moving units
	}

	public override void _Draw()
	{
		if (_sim == null)
			return;
		if (_background != null)
		{
			// Cover the screen, keeping the picture's shape (cropped at the sides or top and bottom)
			Vector2 picture = _background.GetSize();
			float scale = Mathf.Max(Size.X / picture.X, Size.Y / picture.Y);
			Vector2 drawn = picture * scale;
			DrawTextureRect(_background, new Rect2((Size - drawn) / 2, drawn), false);
			DrawRect(new Rect2(Vector2.Zero, Size), BackgroundDim);
		}
		else
		{
			float horizon = Size.Y * 0.3f;
			DrawPolygon(new[] { Vector2.Zero, new Vector2(Size.X, 0), new Vector2(Size.X, horizon), new Vector2(0, horizon) },
				new[] { SkyTop, SkyTop, SkyBottom, SkyBottom });
			DrawPolygon(new[] { new Vector2(0, horizon), new Vector2(Size.X, horizon), Size, new Vector2(0, Size.Y) },
				new[] { GroundTop, GroundTop, GroundBottom, GroundBottom });
		}

		foreach (BattleSide side in new[] { BattleSide.Player, BattleSide.Enemy })
		{
			var slots = _sim.SlotsOf(side);
			if (_phase == Phase.Positioning && side == BattleSide.Player)
			{
				// Guard links: each back slot is covered by its two closest front slots
				foreach (int back in BattleFormation.BackSlots)
					foreach (int guard in BattleFormation.GuardsOf(back))
						DrawDashedLine(SlotPosition(side, back), SlotPosition(side, guard), Muted with { A = 0.18f }, 2f, 8f);
			}
			for (int slot = 0; slot < BattleFormation.SlotCount; slot++)
			{
				if (slots[slot] != null)
					continue;
				var feet = SlotPosition(side, slot);
				bool open = _phase == Phase.Positioning && side == BattleSide.Player;
				DrawSlotRing(feet, open ? (_selected != null ? Gold : Muted) : Muted with { A = 0.12f }, open ? 2.5f : 1.5f);
				if (open)
					DrawString(ThemeDB.FallbackFont, feet + new Vector2(-50, 5), BattleFormation.IsBack(slot) ? "Back" : "Front",
						HorizontalAlignment.Center, 100, 13, Muted);
			}
		}

		if (_phase == Phase.Planning || _phase == Phase.Fighting)
		{
			DrawMoves();
			DrawTargetLines();
		}
	}

	private void DrawSlotRing(Vector2 feet, Color color, float width)
	{
		DrawSetTransform(feet, 0, new Vector2(1, 0.32f));
		DrawArc(Vector2.Zero, 44, 0, Mathf.Tau, 40, color, width, true);
		DrawSetTransform(Vector2.Zero, 0, Vector2.One);
	}

	// Positions the selected unit may move to, and the queued moves
	private void DrawMoves()
	{
		if (_armingMove && _selected != null)
			for (int slot = 0; slot < BattleFormation.SlotCount; slot++)
				if (slot != _selected.Slot)
					DrawSlotRing(SlotPosition(BattleSide.Player, slot), Gold, 2.5f);
		foreach (var combatant in _sim.Players)
		{
			if (!combatant.IsAlive || combatant.QueuedMove < 0)
				continue;
			var color = Gold with { A = combatant == _selected ? 0.9f : 0.4f };
			Vector2 from = SlotPosition(BattleSide.Player, combatant.Slot), to = SlotPosition(BattleSide.Player, combatant.QueuedMove);
			DrawSlotRing(to, color, 3f);
			DrawDashedLine(from, to, color, 2f, 8f);
		}
	}

	private void DrawTargetLines()
	{
		foreach (var combatant in _sim.Players)
		{
			if (!combatant.IsAlive || !_views.TryGetValue(combatant, out var from))
				continue;
			bool selected = combatant == _selected;
			Combatant target;
			Color color;
			if (combatant.QueuedAbility != null && combatant.QueuedAbility.NeedsTarget)
			{
				target = combatant.QueuedAbilityTarget;
				color = combatant.QueuedAbility.TargetsAlly ? HealColor : SpellColor;
			}
			else
			{
				target = _sim.PlannedTarget(combatant);
				color = combatant.OrderedTarget != null && combatant.OrderedTarget == target ? Gold : new Color(1, 1, 1);
			}
			if (target == null || !target.IsAlive || !_views.TryGetValue(target, out var to))
				continue;
			color.A = selected ? 0.9f : 0.28f;
			Vector2 a = from.Chest, b = to.Chest;
			DrawDashedLine(a, b, color, selected ? 3f : 2f, 10f);
			Vector2 dir = (b - a).Normalized();
			Vector2 side = new Vector2(-dir.Y, dir.X);
			DrawColoredPolygon(new[] { b - dir * 6, b - dir * 20 + side * 8, b - dir * 20 - side * 8 }, color);
		}
	}

	// --- Positioning ---------------------------------------------------------

	private void RefreshBench()
	{
		UIText.ClearChildren(_bench);
		var waiting = _playerUnits.Where(c => c.Slot < 0).ToList();
		foreach (var combatant in waiting)
		{
			var button = new RichButton
			{
				Text = combatant.Name,
				Icon = combatant.Icon,
				ExpandIcon = true,
				CustomMinimumSize = new Vector2(120, 44),
				ToggleMode = true,
				ButtonPressed = combatant == _selected,
				FocusMode = FocusModeEnum.None,
				TooltipText = $"{BattleFighterView.CombatStats(combatant)}\nClick, then click a position",
			};
			button.AddThemeConstantOverride("icon_max_width", 36);
			// Deferred: the refresh rebuilds this row, button included
			button.Pressed += () => Callable.From(() => Select(_selected == combatant ? null : combatant)).CallDeferred();
			_bench.AddChild(button);
		}
		if (waiting.Count == 0)
			_bench.AddChild(new Label { Text = "All your units here are placed", ThemeTypeVariation = "MutedLabel" });
	}

	private void Select(Combatant combatant)
	{
		_selected = combatant;
		_armedAbility = null;
		_armingMove = false;
		RefreshAll();
	}

	// Puts the selected unit into `slot`; a unit already there swaps with it
	private void PlaceSelected(int slot)
	{
		var moving = _selected;
		var slots = _sim.PlayerSlots;
		var occupant = slots[slot];
		int from = moving.Slot;
		if (from >= 0)
			slots[from] = null;
		if (occupant != null)
		{
			occupant.Slot = from;
			if (from >= 0)
				slots[from] = occupant;
			else
				RemoveView(occupant);
		}
		moving.Slot = slot;
		slots[slot] = moving;
		if (!_views.ContainsKey(moving))
			AddView(moving);
		_selected = null;
		Layout();
		RefreshAll();
	}

	private void Bench(Combatant combatant)
	{
		if (combatant.Slot < 0)
			return;
		_sim.PlayerSlots[combatant.Slot] = null;
		combatant.Slot = -1;
		RemoveView(combatant);
		_selected = null;
		RefreshAll();
	}

	private void RemoveView(Combatant combatant)
	{
		if (_views.Remove(combatant, out var view))
			view.QueueFree();
	}

	public override void _GuiInput(InputEvent @event)
	{
		if (@event is not InputEventMouseButton { Pressed: true } mouse)
			return;
		var hit = FighterAt(mouse.Position);
		if (hit != null && (mouse.ButtonIndex == MouseButton.Left || mouse.ButtonIndex == MouseButton.Right))
		{
			hit.Click(mouse.ButtonIndex);
			AcceptEvent();
			return;
		}
		if (mouse.ButtonIndex == MouseButton.Right)
		{
			Select(null);
			return;
		}
		if (mouse.ButtonIndex != MouseButton.Left)
			return;
		if (_phase == Phase.Positioning && _selected != null)
		{
			// Click on an empty slot
			int slot = SlotAt(mouse.Position);
			if (slot >= 0)
			{
				PlaceSelected(slot);
				return;
			}
		}
		if (_armingMove && _selected != null && _selected.IsAlive)
		{
			int slot = SlotAt(mouse.Position);
			if (slot >= 0)
				QueueMove(slot);
			return;
		}
		Select(null);
	}

	// Your position under `point`, or -1
	private int SlotAt(Vector2 point)
	{
		for (int slot = 0; slot < BattleFormation.SlotCount; slot++)
			if (point.DistanceTo(SlotPosition(BattleSide.Player, slot) + new Vector2(0, -35)) < 55)
				return slot;
		return -1;
	}

	// The unit whose body is nearest to `point`, so overlapping units can all be clicked
	private BattleFighterView FighterAt(Vector2 point) =>
		_views.Values
			.Select(view => (view, distance: view.HitDistance(point)))
			.Where(hit => hit.distance != null)
			.OrderBy(hit => hit.distance)
			.Select(hit => hit.view)
			.FirstOrDefault();

	// Fighter views ignore the mouse, so their tooltips are shown from here
	public override string _GetTooltip(Vector2 atPosition) => FighterAt(atPosition)?.TooltipText ?? "";
	public override GodotObject _MakeCustomTooltip(string forText) => StatIcons.RichTooltip(forText);

	public override void _UnhandledInput(InputEvent @event)
	{
		if (!Visible)
			return;
		if (@event.IsActionPressed("ui_cancel"))
		{
			Select(null);
			GetViewport().SetInputAsHandled();
		}
		else if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Space } && _phase == Phase.Fighting)
		{
			SetPaused(!_paused);
			GetViewport().SetInputAsHandled();
		}
	}

	private void OnFighterClicked(BattleFighterView view, MouseButton button)
	{
		var clicked = view.Combatant;
		if (_phase == Phase.Positioning)
		{
			if (!clicked.IsPlayer)
				return;
			if (button == MouseButton.Right)
				Bench(clicked);
			else if (_selected == null || _selected == clicked)
				Select(_selected == clicked ? null : clicked);
			else
				PlaceSelected(clicked.Slot);
			return;
		}
		if (_phase != Phase.Planning && _phase != Phase.Fighting)
			return;
		if (_armedLordSpell != null)
		{
			if (button == MouseButton.Right)
				_armedLordSpell = null;
			else if (_sim.ValidTargets(_lordCaster, _armedLordSpell).Contains(clicked))
			{
				QueueLordSpell(_armedLordSpell, clicked);
				_armedLordSpell = null;
			}
			RefreshAll();
			return;
		}
		if (button == MouseButton.Right)
		{
			Select(null);
			return;
		}
		// Picking where to move: an ally's position means swapping with it
		if (_armingMove && _selected != null && _selected.IsAlive && clicked.IsPlayer)
		{
			QueueMove(clicked.Slot);
			return;
		}
		// Clicking your own unit selects it, unless a heal is waiting for its target
		bool pickingAlly = _armedAbility != null && _armedAbility.TargetsAlly && _selected != null && _selected.IsAlive;
		if (clicked.IsPlayer && !pickingAlly)
		{
			Select(_selected == clicked ? null : clicked);
			return;
		}
		if (_selected == null || !_selected.IsAlive)
		{
			_hint.Text = "Click one of your units first, then the enemy it should attack";
			return;
		}
		OrderAgainst(clicked);
	}

	// --- Orders --------------------------------------------------------------

	private void OrderAgainst(Combatant enemy)
	{
		var unit = _selected;
		_armingMove = false;
		if (_armedAbility != null)
		{
			if (!_sim.ValidTargets(unit, _armedAbility).Contains(enemy))
				return;
			unit.QueuedAbility = _armedAbility;
			unit.QueuedAbilityTarget = enemy;
			Log($"{unit.Name} will cast {_armedAbility.Name} {(_armedAbility.TargetsAlly ? "on" : "at")} {(enemy == unit ? "itself" : enemy.Name)} on its turn");
			_armedAbility = null;
		}
		else if (_sim.ReachableTargets(unit).Contains(enemy))
		{
			unit.OrderedTarget = enemy;
			Log($"{unit.Name} now targets {enemy.Name}");
		}
		else
		{
			_hint.Text = $"{enemy.Name} is guarded: kill the front units next to it first (ranged units and spells can reach it)";
			return;
		}
		RefreshAll();
	}

	private void OnMovePressed()
	{
		var unit = _selected;
		if (unit == null)
			return;
		_armedAbility = null;
		if (unit.QueuedMove >= 0)
		{
			unit.QueuedMove = -1; // cancel
			_armingMove = false;
		}
		else
			_armingMove = !_armingMove;
		RefreshAll();
	}

	// The selected unit spends its next turn moving to `slot`; its own position cancels the move
	private void QueueMove(int slot)
	{
		var unit = _selected;
		_armingMove = false;
		if (slot == unit.Slot)
			unit.QueuedMove = -1;
		else
		{
			unit.QueuedMove = slot;
			var occupant = _sim.PlayerSlots[slot];
			Log($"{unit.Name} will move to the {BattleFormation.SlotName(slot)} on its turn"
				+ (occupant != null && occupant.IsAlive ? $", swapping places with {occupant.Name}" : ""));
		}
		RefreshAll();
	}

	private void OnAbilityPressed(CombatAbility ability)
	{
		var unit = _selected;
		if (unit == null)
			return;
		_armingMove = false;
		if (unit.QueuedAbility == ability)
		{
			unit.QueuedAbility = null; // cancel
			unit.QueuedAbilityTarget = null;
			_armedAbility = null;
		}
		else if (ability.NeedsTarget)
		{
			_armedAbility = _armedAbility == ability ? null : ability;
		}
		else
		{
			unit.QueuedAbility = ability;
			_armedAbility = null;
			Log($"{unit.Name} will use {ability.Name} on its turn");
		}
		RefreshAll();
	}

	private void RefreshOrders()
	{
		UIText.ClearChildren(_abilityRow);
		var unit = _selected;
		if (unit == null || !unit.IsAlive || !unit.IsPlayer)
		{
			_orderLabel.Text = "";
			return;
		}
		var target = _sim.PlannedTarget(unit);
		string targetText = target == null ? "nobody in reach"
			: target.Name + (unit.OrderedTarget == target ? " (your order)" : " (closest)");
		_orderLabel.Text = $"{unit.Name}   {BattleFighterView.CombatStats(unit, _sim.EffectiveAttack(unit))}   -   attacks {targetText}";

		bool moving = unit.QueuedMove >= 0;
		var move = new Button
		{
			Text = moving ? $"Move to {BattleFormation.SlotName(unit.QueuedMove)} - queued" : "Move",
			ToggleMode = true,
			ButtonPressed = moving || _armingMove,
			FocusMode = FocusModeEnum.None,
			CustomMinimumSize = new Vector2(0, 34),
			TooltipText = "Spend the next turn moving to another position (an ally standing there swaps places).\n"
				+ "Its target and queued ability wait for the turn after, unless they are out of reach from the new position."
				+ (unit.RootedTurns > 0 ? "\nHeld by roots: moves once free" : "")
				+ (moving ? "\nClick to cancel" : ""),
		};
		move.Pressed += () => Callable.From(OnMovePressed).CallDeferred();
		_abilityRow.AddChild(move);

		foreach (var ability in unit.Abilities)
		{
			string why = _sim.WhyCantUse(unit, ability);
			bool queued = unit.QueuedAbility == ability;
			var button = new RichButton
			{
				Text = ability.Icon != null ? "" : ability.Name + (queued ? " - queued" : ""),
				Icon = ability.Icon,
				ExpandIcon = true,
				ToggleMode = true,
				ButtonPressed = queued || _armedAbility == ability,
				Disabled = why != "" && !queued,
				FocusMode = FocusModeEnum.None,
				CustomMinimumSize = ability.Icon != null ? new Vector2(44, 44) : new Vector2(0, 34),
				TooltipText = ability.Name + (ability.ManaCost > 0 ? $"   {StatIcons.Bb(Stat.Mana, ability.ManaCost)}" : "") + (queued ? " - queued" : "")
					+ "\n" + ability.Description + (why != "" ? $"\n{why}" : queued ? "\nClick to cancel" : ""),
			};
			button.Pressed += () => Callable.From(() => OnAbilityPressed(ability)).CallDeferred();
			_abilityRow.AddChild(button);
		}
		foreach (var passive in unit.Passives)
			_abilityRow.AddChild(new Label { Text = passive.Name, ThemeTypeVariation = "MutedLabel", TooltipText = passive.Description, MouseFilter = MouseFilterEnum.Pass });
	}

	// --- Refresh -------------------------------------------------------------

	private void RefreshAll()
	{
		if (_sim == null)
			return;
		bool positioning = _phase == Phase.Positioning;
		bool fighting = _phase == Phase.Planning || _phase == Phase.Fighting;
		_startButton.Visible = _cancelButton.Visible = positioning;
		_startButton.Disabled = !_sim.Players.Any();
		_pauseButton.Visible = _speedButton.Visible = fighting;
		_benchBox.Visible = positioning;
		_orderBox.Visible = fighting;

		_subtitle.Text = positioning ? "Place your units: 3 front positions guard the 2 back positions"
			: $"Round {Math.Max(1, _sim.Round)}" + (_allEnemies.Count > BattleFormation.SlotCount ? $"   -   wave {_sim.Wave}" : "");
		_hint.Text = HintText();

		var reachable = new HashSet<Combatant>();
		if (fighting && _armedLordSpell != null && _lordCaster != null)
			reachable.UnionWith(_sim.ValidTargets(_lordCaster, _armedLordSpell));
		else if (fighting && _selected != null && _selected.IsAlive)
			reachable.UnionWith(_armedAbility != null ? _sim.ValidTargets(_selected, _armedAbility) : _sim.ReachableTargets(_selected));
		foreach (var (combatant, view) in _views)
		{
			view.Selected = combatant == _selected;
			view.Targetable = reachable.Contains(combatant);
			view.Active = combatant == _activeActor;
			var orders = new List<string>();
			if (combatant.IsPlayer && combatant.QueuedMove >= 0)
				orders.Add("Moving");
			if (combatant.IsPlayer && combatant.QueuedAbility != null)
				orders.Add($"{combatant.QueuedAbility.Name} queued");
			view.Status = string.Join(", then ", orders);
			view.Refresh();
		}
		if (positioning)
			RefreshBench();
		else
			RefreshOrders();
		RefreshLordSpells();
		RefreshTurnStrip();
		QueueRedraw();
	}

	private string HintText()
	{
		switch (_phase)
		{
			case Phase.Positioning:
				int sittingOut = _playerUnits.Count(c => c.Slot < 0);
				string bench = sittingOut > 0 ? $"   {sittingOut} unit(s) will sit out." : "";
				return (_selected == null ? "Click a unit, then a position to move it there (right-click a unit to take it out)."
					: $"Click a position for {_selected.Name}.") + bench;
			case Phase.Planning:
			case Phase.Fighting:
				if (_armedLordSpell != null)
					return $"Pick a target for the Dark Lord's {_armedLordSpell.Name} (right-click to cancel)";
				if (_armingMove && _selected != null)
					return $"Click the position {_selected.Name} should move to (an ally there swaps places)";
				if (_armedAbility != null)
					return $"Pick a target for {_armedAbility.Name}";
				return _selected == null ? "Click one of your units to give it orders" : $"Click an enemy for {_selected.Name} to attack, or pick an ability";
			default:
				return "";
		}
	}

	private void RefreshTurnStrip()
	{
		UIText.ClearChildren(_turnStrip);
		if (_phase != Phase.Fighting && _phase != Phase.Planning)
			return;
		var order = new List<Combatant>();
		if (_activeActor != null && _activeActor.IsAlive)
			order.Add(_activeActor);
		order.AddRange(_sim.UpcomingTurns);
		foreach (var combatant in order.Take(10))
		{
			bool current = combatant == _activeActor;
			var frame = new PanelContainer { TooltipText = combatant.Name, MouseFilter = MouseFilterEnum.Pass };
			var style = new StyleBoxFlat
			{
				BgColor = new Color(0, 0, 0, 0.4f),
				BorderColor = current ? Gold : combatant.IsPlayer ? new Color(0.45f, 0.7f, 1f) : new Color(1f, 0.45f, 0.4f),
			};
			style.SetBorderWidthAll(current ? 3 : 2);
			style.SetCornerRadiusAll(4);
			frame.AddThemeStyleboxOverride("panel", style);
			float size = current ? 40 : 30;
			frame.AddChild(new TextureRect
			{
				Texture = combatant.Icon,
				ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
				StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
				CustomMinimumSize = new Vector2(size, size),
				MouseFilter = MouseFilterEnum.Ignore,
			});
			_turnStrip.AddChild(frame);
		}
	}

	private void Log(string line)
	{
		_logLines.Add(line);
		while (_logLines.Count > 6)
			_logLines.RemoveAt(0);
		_log.Text = string.Join("\n", _logLines);
	}

	// --- Battle loop ---------------------------------------------------------

	private void StartBattle()
	{
		if (!_sim.Players.Any())
			return;
		// Units that sit out keep their place on the field and take no part
		_selected = null;
		Sfx.Play(Sfx.BattleStart);
		RunBattle(_battleId);
	}

	private async void RunBattle(int battleId)
	{
		await PlanningCountdown(battleId);
		while (battleId == _battleId)
		{
			await CastLordSpells(battleId);
			if (battleId != _battleId)
				return;
			var actor = _sim.NextActor();
			if (_sim.Round != _lordRound)
			{
				_lordRound = _sim.Round;
				foreach (var spell in _lordCooldowns.Keys.ToList())
					if (--_lordCooldowns[spell] <= 0)
						_lordCooldowns.Remove(spell);
			}
			if (actor == null)
			{
				if (_sim.SideDefeated(BattleSide.Enemy) && _sim.HasMoreWaves)
				{
					await NextWave(battleId);
					continue;
				}
				break;
			}
			_activeActor = actor;
			// A new round can change health (Lord)
			foreach (var (combatant, view) in _views)
				view.ShownHealth = combatant.Health;
			RefreshAll();
			await Wait(0.25, battleId);
			if (battleId != _battleId)
				return;

			var events = _sim.TakeTurn(actor);
			foreach (var battleEvent in events)
			{
				Log(battleEvent.Message);
				await Animate(battleEvent, battleId);
				if (battleId != _battleId)
					return;
			}
			_activeActor = null;
			foreach (var (combatant, view) in _views)
				view.ShownHealth = combatant.Health;
			if (_selected != null && !_selected.IsAlive)
				_selected = null;
			RefreshAll();
			await Wait(TurnPause, battleId);
		}
		if (battleId == _battleId)
			ShowResult();
	}

	private async Task PlanningCountdown(int battleId)
	{
		_phase = Phase.Planning;
		RefreshAll();
		for (int second = (int)PlanningSeconds; second > 0 && battleId == _battleId; second--)
		{
			_bigLabel.Text = $"Give your orders: {second}";
			await Wait(1, battleId, ignoreSpeed: true);
		}
		_bigLabel.Text = "";
		_phase = Phase.Fighting;
		RefreshAll();
	}

	private async Task NextWave(int battleId)
	{
		foreach (var enemy in _sim.Enemies.ToList())
			RemoveView(enemy);
		_sim.StartNextWave();
		foreach (var enemy in _sim.Enemies)
			AddView(enemy);
		// Fallen player units are left where they fell; orders against the old wave are void
		foreach (var player in _sim.Players)
		{
			player.OrderedTarget = null;
			player.QueuedAbilityTarget = null;
		}
		Log($"Wave {_sim.Wave} arrives!");
		Layout();
		await PlanningCountdown(battleId);
	}

	private async Task Wait(double seconds, int battleId, bool ignoreSpeed = false)
	{
		double left = seconds;
		while (left > 0 || _paused)
		{
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			if (battleId != _battleId)
				return;
			if (!_paused)
				left -= GetProcessDeltaTime() * (ignoreSpeed ? 1 : Pace);
		}
	}

	private void SetPaused(bool paused)
	{
		_paused = paused;
		_pauseButton.Text = paused ? "Resume" : "Pause";
		_bigLabel.Text = paused ? "Paused" : "";
	}

	private void ToggleSpeed()
	{
		_speed = _speed >= 3 ? 1 : _speed + 1;
		_speedButton.Text = $"Speed {_speed}x";
		foreach (var view in _views.Values)
			view.SetAnimationSpeed(Pace);
		_lordGhost?.SetAnimationSpeed(Pace);
	}

	// --- The Dark Lord's spells ------------------------------------------------

	private void SetUpLord(Combatant present)
	{
		_lordCaster = present ?? (DarkLord.IsAlive ? Combatant.FromUnit(DarkLord.Unit) : null);
		if (_lordCaster == null || present != null)
			return;
		_lordGhost = new BattleFighterView(_lordCaster) { Ghost = true, Visible = false };
		_fighters.AddChild(_lordGhost);
		_lordGhost.SetAnimationSpeed(Pace);
	}

	private bool LordCanCast => _lordCaster != null && _lordCaster.IsAlive && DarkLord.IsAlive;

	private int ReservedLordMana => _lordQueue.Sum(queued => queued.Spell.ManaCost);

	// Empty when the spell can be queued now
	private string WhyLordCantCast(CombatAbility spell)
	{
		if (!LordCanCast)
			return "The Dark Lord has fallen";
		if (_lordCooldowns.GetValueOrDefault(spell) > 0)
			return $"Ready in {_lordCooldowns[spell]} round{(_lordCooldowns[spell] == 1 ? "" : "s")}";
		if (PlayerResources.Get(ResourceType.Mana) - ReservedLordMana < spell.ManaCost)
			return $"Needs {spell.ManaCost} mana (you have {(int)PlayerResources.Get(ResourceType.Mana) - ReservedLordMana})";
		return "";
	}

	private void RefreshLordSpells()
	{
		UIText.ClearChildren(_lordRow);
		bool fighting = _phase == Phase.Planning || _phase == Phase.Fighting;
		var spells = DarkLord.BattleSpells.ToList();
		_lordBox.Visible = fighting && LordCanCast && spells.Count > 0;
		if (!_lordBox.Visible)
			return;
		int mana = (int)PlayerResources.Get(ResourceType.Mana);
		int reserved = ReservedLordMana;
		_lordLabel.Text = $"Dark Lord's spells   -   Mana {mana}" + (reserved > 0 ? $" ({reserved} for queued spells)" : "");
		foreach (var spell in spells)
		{
			bool queued = _lordQueue.Any(q => q.Spell == spell);
			string why = queued ? "" : WhyLordCantCast(spell);
			int cooldown = _lordCooldowns.GetValueOrDefault(spell);
			var button = new RichButton
			{
				// Just the painted icon; the name shows on hover (text only for a spell without art)
				Text = spell.Icon != null ? "" : spell.Name + (queued ? " - queued" : cooldown > 0 ? $" - {cooldown}" : ""),
				Icon = spell.Icon,
				ExpandIcon = true,
				ToggleMode = true,
				ButtonPressed = queued || _armedLordSpell == spell,
				Disabled = why != "",
				FocusMode = FocusModeEnum.None,
				CustomMinimumSize = spell.Icon != null ? new Vector2(44, 44) : new Vector2(0, 34),
				TooltipText = $"{spell.Name}   {StatIcons.Bb(Stat.Mana, spell.ManaCost)}" + (queued ? " - queued" : cooldown > 0 ? $" - ready in {cooldown}" : "")
					+ "\n" + spell.Description + "\nCast from the tower before the next turn, paid from your Mana."
					+ (why != "" ? $"\n{why}" : queued ? "\nClick to cancel" : ""),
			};
			button.Pressed += () => Callable.From(() => OnLordSpellPressed(spell)).CallDeferred();
			_lordRow.AddChild(button);
		}
	}

	private void OnLordSpellPressed(CombatAbility spell)
	{
		int queuedAt = _lordQueue.FindIndex(q => q.Spell == spell);
		_armingMove = false;
		_armedAbility = null;
		if (queuedAt >= 0)
		{
			_lordQueue.RemoveAt(queuedAt);
			_armedLordSpell = null;
		}
		else if (spell.NeedsTarget)
			_armedLordSpell = _armedLordSpell == spell ? null : spell;
		else
		{
			_armedLordSpell = null;
			QueueLordSpell(spell, null);
		}
		RefreshAll();
	}

	private void QueueLordSpell(CombatAbility spell, Combatant target)
	{
		if (WhyLordCantCast(spell) != "")
			return;
		_lordQueue.Add((spell, target));
		Log($"The Dark Lord will cast {spell.Name}" + (target != null ? $" {(spell.TargetsAlly ? "on" : "at")} {target.Name}" : "") + " before the next turn");
	}

	// Everything queued goes off now, one spell after another
	private async Task CastLordSpells(int battleId)
	{
		while (_lordQueue.Count > 0 && battleId == _battleId)
		{
			var (spell, target) = _lordQueue[0];
			_lordQueue.RemoveAt(0);
			if (!LordCanCast || _sim.SideDefeated(BattleSide.Enemy))
				continue;
			if (!DarkLord.PayForBattleSpell(spell))
			{
				Log($"Not enough mana for the Dark Lord's {spell.Name}");
				continue;
			}
			var events = _sim.CastFromAfar(_lordCaster, spell, target);
			if (events.Count == 0)
			{
				PlayerResources.Add(ResourceType.Mana, spell.ManaCost); // nobody to cast it at
				continue;
			}
			if (spell.Cooldown > 0)
				_lordCooldowns[spell] = spell.Cooldown;
			RefreshAll();
			await ShowLordGhost(true, spell);
			foreach (var battleEvent in events)
			{
				Log(battleEvent.Message);
				await Animate(battleEvent, battleId);
				if (battleId != _battleId)
					return;
			}
			await ShowLordGhost(false, spell);
			foreach (var (combatant, view) in _views)
				view.ShownHealth = combatant.Health;
			RefreshAll();
			await Wait(TurnPause, battleId);
		}
	}

	// Fades the Dark Lord in above the battle (only when he isn't fighting in it)
	private async Task ShowLordGhost(bool show, CombatAbility spell)
	{
		if (_lordGhost == null)
			return;
		if (show)
		{
			Layout();
			_lordGhost.Modulate = new Color(1f, 0.85f, 0.8f, 0f);
			_lordGhost.Visible = true;
			_fighters.MoveChild(_lordGhost, -1);
			Popup(_lordGhost, "THE DARK LORD", new Color(1f, 0.45f, 0.2f), 16);
			if (spell.Kind == CombatAbilityKind.Firebolt)
				Popup(_lordGhost, spell.Name.ToUpper() + "!", FireColor, 22, 0.2f);
		}
		var tween = _lordGhost.CreateTween();
		tween.SetSpeedScale(Pace);
		tween.TweenProperty(_lordGhost, "modulate:a", show ? 0.85f : 0f, 0.35);
		await ToSignal(tween, Tween.SignalName.Finished);
		if (!show)
			_lordGhost.Visible = false;
	}

	// --- Animations ----------------------------------------------------------

	private async Task Animate(BattleEvent battleEvent, int battleId)
	{
		if (!_views.TryGetValue(battleEvent.Actor, out var actorView))
		{
			// The Dark Lord casting from his tower
			if (battleEvent.Actor != _lordCaster || _lordGhost == null)
				return;
			actorView = _lordGhost;
		}
		switch (battleEvent)
		{
			case HitEvent hit:
				await AnimateHit(hit, actorView, battleId);
				break;
			case AreaEvent area:
				await AnimateArea(area, actorView, battleId);
				break;
			case BuffEvent buff:
				bool curse = buff.Ability.IsCurse;
				bool regrowth = buff.Ability.Kind == CombatAbilityKind.Rejuvenation;
				bool taunt = buff.Ability.Kind == CombatAbilityKind.Taunt;
				bool fortify = buff.Ability.Kind == CombatAbilityKind.Fortify;
				Color buffColor = curse ? CurseColor : regrowth ? HealColor : taunt ? TauntColor : Gold;
				string effect = buff.Effect != "" ? buff.Effect : curse ? StatIcons.Bb(Stat.Attack, $"-{buff.Ability.Amount}", 18) : regrowth ? StatIcons.Bb(Stat.Health, $"+{buff.Ability.Amount}", 18) + "/turn" : taunt ? "Taunted!" : fortify ? StatIcons.Bb(Stat.Defence, $"+{buff.Ability.Amount}", 18) : StatIcons.Bb(Stat.Attack, $"+{buff.Ability.Amount}", 18);
				Popup(actorView, buff.Ability.Name.ToUpper() + "!", buffColor, 22);
				BattleSounds.Effect(buff.Ability);
				actorView.PlayAttack();
				await actorView.Pulse(Pace);
				foreach (var affected in buff.Affected)
					if (_views.TryGetValue(affected, out var affectedView))
					{
						if (curse || regrowth || taunt)
							affectedView.Flash(buffColor);
						Popup(affectedView, effect, buffColor, 16, 0.25f);
						affectedView.Refresh();
					}
				await Wait(0.6, battleId);
				actorView.PlayIdle();
				break;
			case HealEvent { Ability: null } tick:
				// Rejuvenation at the end of the healed unit's turn
				actorView.ShownHealth = tick.Actor.Health;
				Sfx.Play(Sfx.Heal, -8f);
				Popup(actorView, $"+{tick.Healed[0].Amount} HP", HealColor, 18);
				actorView.Refresh();
				await Wait(0.4, battleId);
				break;
			case RootEvent root:
				bool web = IsWeb(root.Target.RootName);
				Color holdColor = web ? WebColor : RootColor;
				Popup(actorView, root.Ability.Name.ToUpper() + "!", holdColor, 22);
				BattleSounds.Effect(root.Ability);
				actorView.PlayAttack();
				if (_views.TryGetValue(root.Target, out var rootedView))
				{
					await Projectile(actorView.Chest, rootedView.Chest, holdColor);
					rootedView.Flash(holdColor);
					Popup(rootedView, web ? "Webbed!" : "Rooted!", holdColor, 22);
					rootedView.Refresh();
				}
				await Wait(0.6, battleId);
				actorView.PlayIdle();
				break;
			case RootedTurnEvent rooted:
				bool webbed = IsWeb(rooted.Actor.RootName);
				string held = webbed ? "Webbed" : "Rooted";
				actorView.ShownHealth = Math.Max(0, actorView.ShownHealth - rooted.Damage);
				actorView.Flash(webbed ? WebColor : RootColor);
				Sfx.Play(Sfx.Roots, -6f);
				Popup(actorView, rooted.Damage > 0 ? $"{held}  -{rooted.Damage}" : held, webbed ? WebColor : RootColor, 20);
				if (rooted.Killed)
				{
					BattleSounds.Death(rooted.Actor);
					actorView.SetDead();
				}
				actorView.Refresh();
				await Wait(0.7, battleId);
				break;
			case HealEvent heal:
				Popup(actorView, heal.Ability.Name.ToUpper() + "!", HealColor, 22);
				BattleSounds.Effect(heal.Ability);
				actorView.PlayAttack();
				await actorView.Pulse(Pace);
				foreach (var (patient, amount) in heal.Healed)
					if (_views.TryGetValue(patient, out var patientView))
					{
						patientView.Flash(HealColor);
						patientView.ShownHealth = patient.Health;
						Popup(patientView, $"+{amount} HP", HealColor, 20, 0.15f);
						patientView.Refresh();
					}
				await Wait(0.6, battleId);
				actorView.PlayIdle();
				break;
			case MoveEvent move:
				await AnimateMove(move, actorView);
				break;
			case BleedTickEvent bleed:
				actorView.ShownHealth = Math.Max(0, actorView.ShownHealth - bleed.Damage);
				actorView.Flash(bleed.Poison ? PoisonColor : BleedColor);
				Sfx.Play(bleed.Poison ? Sfx.Poison : Sfx.Bleed, -3f);
				Popup(actorView, $"{(bleed.Poison ? "Poison" : "Bleeding")}  -{bleed.Damage}", bleed.Poison ? PoisonColor : BleedColor, 20);
				if (bleed.Killed)
				{
					BattleSounds.Death(bleed.Actor);
					actorView.SetDead();
				}
				actorView.Refresh();
				await Wait(0.6, battleId);
				break;
			case PassiveEvent passive:
				actorView.Flash(HealColor);
				Sfx.Play(Sfx.Heal, -4f);
				Popup(actorView, passive.Passive.Name.ToUpper() + "!", HealColor, 22);
				actorView.Refresh();
				await Wait(0.6, battleId);
				break;
			case ExplosionEvent explosion:
				actorView.Flash(BlastColor);
				Sfx.Play(Sfx.Explosion);
				Popup(actorView, explosion.Passive.Name.ToUpper() + "!", BlastColor, 22);
				await Wait(0.25, battleId);
				foreach (var (victim, damage, killed) in explosion.Hits)
					if (_views.TryGetValue(victim, out var victimView))
					{
						victimView.ShownHealth = victim.Health;
						victimView.Flash(BlastColor);
						Popup(victimView, damage.ToString(), BlastColor, 24, 0.1f);
						if (killed)
						{
							BattleSounds.Death(victim, 0.1);
							victimView.SetDead();
						}
						victimView.Refresh();
					}
				await Wait(0.6, battleId);
				break;
			case SummonEvent summon:
				Popup(actorView, summon.Ability.Name.ToUpper() + "!", PoisonColor, 22);
				BattleSounds.Effect(summon.Ability);
				actorView.PlayAttack();
				await actorView.Pulse(Pace);
				if (summon.Replaced != null)
					RemoveView(summon.Replaced);
				AddView(summon.Summoned);
				Layout();
				if (_views.TryGetValue(summon.Summoned, out var eggView))
					await eggView.Pulse(Pace);
				await Wait(0.4, battleId);
				actorView.PlayIdle();
				break;
			case HatchEvent hatch:
				if (hatch.Hatched == null)
				{
					Popup(actorView, $"Hatching in {hatch.TurnsLeft}", PoisonColor, 18);
					await actorView.Pulse(Pace);
					await Wait(0.3, battleId);
					break;
				}
				actorView.Flash(PoisonColor);
				Sfx.Play(Sfx.EggCrack);
				await actorView.Pulse(Pace);
				RemoveView(hatch.Actor);
				AddView(hatch.Hatched);
				Layout();
				if (_views.TryGetValue(hatch.Hatched, out var hatchlingView))
				{
					Popup(hatchlingView, "Hatched!", PoisonColor, 22);
					await hatchlingView.Pulse(Pace);
				}
				await Wait(0.4, battleId);
				break;
			case SkipEvent:
				Popup(actorView, "Stunned", new Color(0.75f, 0.55f, 1f), 18);
				await Wait(0.7, battleId);
				break;
		}
	}

	private async Task AnimateHit(HitEvent hit, BattleFighterView attacker, int battleId)
	{
		if (!_views.TryGetValue(hit.Target, out var target))
			return;
		_fighters.MoveChild(attacker, -1); // draw the attacker on top while it acts
		bool melee = (hit.Ability == null || hit.Ability.IsMeleeHit) && !hit.Actor.Ranged;
		Vector2 home = attacker.Position;
		if (hit.Ability?.Kind is CombatAbilityKind.AimedShot or CombatAbilityKind.PoisonSpit || hit.Ability?.IsMeleeHit == true)
			Popup(attacker, hit.Ability.Name.ToUpper() + "!", Gold, 22);
		if (melee)
		{
			Vector2 inFront = target.Position + new Vector2(hit.Actor.IsPlayer ? -70 : 70, 6);
			await attacker.MoveTo(inFront, 0.3, Pace);
		}

		float length = attacker.PlayAttack();
		BattleSounds.Attack(hit.Actor, hit.Ability, melee);
		if (melee)
		{
			// The blow lands about halfway through the swing
			await Wait(length > 0 ? length * 0.5f : 0.12, battleId);
			if (length <= 0)
				await attacker.MoveTo(attacker.Position + new Vector2(hit.Actor.IsPlayer ? 18 : -18, 0), 0.08, Pace);
		}
		else
		{
			await Wait(length * 0.5f, battleId);
			await Projectile(attacker.Chest, target.Chest, ProjectileColor(hit));
		}
		if (battleId != _battleId)
			return;

		ShowImpact(hit, target);
		await Wait(Math.Max(0.35, length * 0.5f), battleId);
		attacker.PlayIdle();
		if (melee)
			await attacker.MoveTo(home, 0.3, Pace);
		SortFighters();
	}

	// Both units walk to their new places at the same time
	private async Task AnimateMove(MoveEvent move, BattleFighterView mover)
	{
		_fighters.MoveChild(mover, -1);
		Sfx.Play(Sfx.Step, -4f);
		Popup(mover, "Moves", Gold, 18);
		var walks = new List<Task> { mover.MoveTo(HomePosition(move.Actor), 0.5, Pace) };
		if (move.SwappedWith != null && _views.TryGetValue(move.SwappedWith, out var other))
			walks.Add(other.MoveTo(HomePosition(move.SwappedWith), 0.5, Pace));
		await Task.WhenAll(walks);
		SortFighters();
	}

	// Web holds look white, roots green
	private static bool IsWeb(string holdName) => holdName.Contains("web");

	private static Color ProjectileColor(HitEvent hit) => hit.Ability?.Kind switch
	{
		null or CombatAbilityKind.AimedShot => hit.Actor.ProjectileColor,
		// The Dark Lord's Hellfire burns in his own colour
		CombatAbilityKind.Firebolt when hit.Actor.PlayerUnit?.IsDarkLord == true => FireColor,
		CombatAbilityKind.Fireball => FireColor,
		CombatAbilityKind.Blizzard => FrostColor,
		CombatAbilityKind.ManaSteal => ManaColor,
		CombatAbilityKind.PoisonSpit => PoisonColor,
		_ => SpellColor,
	};

	// Fireball, Volley: one cast, a projectile to every target at the same time.
	// Whirling Blades: one spin in place, every reachable target is hit at once
	private async Task AnimateArea(AreaEvent area, BattleFighterView attacker, int battleId)
	{
		_fighters.MoveChild(attacker, -1);
		bool spin = area.Ability.Kind == CombatAbilityKind.WhirlingBlades;
		Color color = area.Ability.Kind switch
		{
			CombatAbilityKind.Fireball => FireColor,
			CombatAbilityKind.Blizzard => FrostColor,
			_ => Gold,
		};
		Popup(attacker, area.Ability.Name.ToUpper() + "!", color, 22);
		// Cleave: steps up to the middle of the front row it sweeps, swings, then walks back
		bool cleave = area.Ability.Kind == CombatAbilityKind.Cleave;
		Vector2 home = attacker.Position;
		if (cleave)
		{
			var struck = area.Hits.Select(hit => _views.GetValueOrDefault(hit.Target)).Where(view => view != null).ToList();
			if (struck.Count > 0)
			{
				var middle = new Vector2(struck.Average(view => view.Position.X), struck.Average(view => view.Position.Y));
				await attacker.MoveTo(middle + new Vector2(area.Actor.IsPlayer ? -80 : 80, 6), 0.3, Pace);
			}
		}
		float length = attacker.PlayAttack();
		BattleSounds.Attack(area.Actor, area.Ability, spin || cleave);
		await Wait(length * 0.5f, battleId);
		if (spin || cleave)
		{
			await attacker.Pulse(Pace);
		}
		else
		{
			var flights = new List<Task>();
			foreach (var hit in area.Hits)
				if (_views.TryGetValue(hit.Target, out var target))
					flights.Add(Projectile(attacker.Chest, target.Chest, area.Ability.Kind == CombatAbilityKind.Volley ? area.Actor.ProjectileColor : color));
			await Task.WhenAll(flights);
		}
		if (battleId != _battleId)
			return;
		foreach (var hit in area.Hits)
			if (_views.TryGetValue(hit.Target, out var target))
				ShowImpact(hit, target);
		await Wait(Math.Max(0.35, length * 0.5f), battleId);
		attacker.PlayIdle();
		if (cleave)
			await attacker.MoveTo(home, 0.3, Pace);
		SortFighters();
	}

	private void ShowImpact(HitEvent hit, BattleFighterView target)
	{
		BattleSounds.Impact(hit);
		target.ShownHealth = hit.Target.Health;
		if (hit.ManaStolen > 0)
		{
			Popup(target, StatIcons.Bb(Stat.Mana, $"-{hit.ManaStolen}", 24), ManaColor, 22);
			if (_views.TryGetValue(hit.Actor, out var casterView))
			{
				Popup(casterView, StatIcons.Bb(Stat.Mana, $"+{hit.ManaStolen}", 20), ManaColor, 18, 0.2f);
				casterView.Refresh();
			}
		}
		else if (hit.Damage == 0 && hit.Ability?.Kind != CombatAbilityKind.PoisonSpit)
		{
			Popup(target, hit.ShieldBlocked ? "Shield block!" : hit.Dodged ? "Dodged!" : "Blocked", new Color(0.8f, 0.8f, 0.8f), hit.ShieldBlocked || hit.Dodged ? 22 : 18);
		}
		else
		{
			if (!hit.Killed)
				target.Flash(new Color(1f, 0.35f, 0.35f));
			if (hit.Critical)
				Popup(target, $"{hit.Damage}!  CRITICAL", new Color(1f, 0.85f, 0.2f), 26);
			else
				Popup(target, hit.Damage.ToString(), new Color(1f, 0.3f, 0.25f), 24);
		}
		if (hit.Stunned)
			Popup(target, "Stunned!", new Color(0.75f, 0.55f, 1f), 18, 0.3f);
		if (hit.Bleeding)
			Popup(target, hit.Target.Poisoned ? "Poisoned!" : "Bleeding!", hit.Target.Poisoned ? PoisonColor : BleedColor, hit.Target.Poisoned ? 22 : 18, 0.3f);
		if (hit.Frozen)
		{
			target.Flash(FrostColor);
			Popup(target, "Frozen!", FrostColor, 18, 0.3f);
		}
		if (hit.DefenceCrushed > 0)
			Popup(target, $"Defence -{hit.DefenceCrushed}", new Color(1f, 0.6f, 0.2f), 18, 0.3f);
		if (hit.AttackerFrozen && _views.TryGetValue(hit.Actor, out var frozenView))
		{
			frozenView.Flash(FrostColor);
			Popup(frozenView, "Frost Armor: frozen!", FrostColor, 18, 0.35f);
		}
		if (hit.Killed)
			target.SetDead();
		target.Refresh();
	}

	private void Popup(BattleFighterView over, string text, Color color, int size, float delay = 0)
	{
		// Rich text: buffs and mana show as stat icons
		var label = new RichTextLabel { BbcodeEnabled = true, Text = $"[center]{text}[/center]", ScrollActive = false, MouseFilter = MouseFilterEnum.Ignore };
		label.AddThemeFontSizeOverride("normal_font_size", size);
		label.AddThemeColorOverride("default_color", color);
		label.AddThemeConstantOverride("outline_size", 5);
		label.AddThemeColorOverride("font_outline_color", Colors.Black);
		label.Size = new Vector2(220, 40);
		label.Position = over.Position + new Vector2(BattleFighterView.ViewSize.X / 2 - 110, 30);
		label.Modulate = delay > 0 ? Colors.Transparent : Colors.White;
		AddChild(label);
		var tween = label.CreateTween();
		tween.SetSpeedScale(Pace);
		if (delay > 0)
			tween.TweenInterval(delay);
		tween.TweenProperty(label, "modulate", Colors.White, 0.01);
		tween.TweenProperty(label, "position:y", label.Position.Y - 46, 0.9).SetEase(Tween.EaseType.Out).SetTrans(Tween.TransitionType.Cubic);
		tween.Parallel().TweenProperty(label, "modulate:a", 0f, 0.9).SetDelay(0.4);
		tween.TweenCallback(Callable.From(label.QueueFree));
	}

	private async Task Projectile(Vector2 from, Vector2 to, Color color)
	{
		var bolt = new ColorRect { Color = color, Size = new Vector2(16, 16), PivotOffset = new Vector2(8, 8), MouseFilter = MouseFilterEnum.Ignore };
		bolt.Position = from - bolt.PivotOffset;
		bolt.Rotation = Mathf.Pi / 4;
		AddChild(bolt);
		var tween = bolt.CreateTween();
		tween.SetSpeedScale(Pace);
		tween.TweenProperty(bolt, "position", to - bolt.PivotOffset, 0.35).SetTrans(Tween.TransitionType.Sine);
		tween.Parallel().TweenProperty(bolt, "rotation", bolt.Rotation + Mathf.Tau, 0.35);
		await ToSignal(tween, Tween.SignalName.Finished);
		bolt.QueueFree();
	}

	// --- Result --------------------------------------------------------------

	private bool Won => _sim.SideDefeated(BattleSide.Enemy) && !_sim.HasMoreWaves;

	private List<Combatant> Fought => _sim.Players.ToList();

	private void ShowResult()
	{
		_phase = Phase.Finished;
		_selected = null;
		_activeActor = null;
		RefreshAll();
		var fought = Fought;
		var killed = _allEnemies.Where(c => !c.IsAlive).ToList();
		int experience = _experience = Won ? BattleSimulation.ExperienceFor(killed, fought.Count(c => c.IsAlive)) : 0;

		_resultTitle.Text = Won ? "Victory!" : "Defeat";
		Sfx.Play(Won ? Sfx.BattleVictory : Sfx.BattleDefeat);
		var lines = new List<string> { $"Enemies slain: {killed.Count} of {_allEnemies.Count}" };
		foreach (var combatant in fought)
			lines.Add(combatant.IsAlive
				? $"{combatant.Name}: {StatIcons.Bb(Stat.Health, $"{combatant.Health}/{combatant.MaxHealth}")}" + (experience > 0 ? $"  {StatIcons.Bb(Stat.Experience, $"+{experience}")}" : "")
				: $"{combatant.Name} has fallen");
		// Clearing a field's guards wins what they sat on (see field.ClaimLoot)
		if (Won && _onFinished == null && _field != null)
			foreach (var loot in _field.Loot)
				lines.Add($"Loot: {loot.Name} ({loot.StatsText()}) - added to your items");
		_resultText.Text = string.Join("\n", lines);
		_resultPanel.Visible = true;
		Layout();
		CallDeferred(MethodName.Layout); // the panel's size is known after the label updates
	}

	// Writes the outcome back to the units and the field, then closes
	private void FinishAndClose()
	{
		var killed = _allEnemies.Where(c => !c.IsAlive).ToList();
		foreach (var combatant in Fought)
		{
			var playerUnit = combatant.PlayerUnit;
			if (!IsInstanceValid(playerUnit))
				continue;
			if (!combatant.IsAlive)
			{
				playerUnit.Die();
				continue;
			}
			playerUnit.ApplyBattleOutcome(combatant.Health, combatant.Mana);
			if (_experience > 0)
				playerUnit.AddExperience(_experience);
		}
		foreach (var enemy in _allEnemies)
		{
			var stats = enemy.Neutral?.GetEffectiveStats();
			if (stats != null)
				stats.health = enemy.Health;
		}
		_field.RemoveNeutralUnits(killed.Select(c => c.Neutral));
		_field.NotifyContentsChanged();
		var onFinished = _onFinished;
		bool won = Won;
		Close();
		onFinished?.Invoke(won);
	}
}
