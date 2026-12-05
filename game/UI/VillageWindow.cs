using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// Centred window showing a village as a painted scene, like the castle's BuildWindow: one spot per
// building space (CastleLayout from resources/village/village_<size>_layout.json), the influence
// bar under the header and a details column on the right. Click a building to see what it does,
// its guards and its open work (Open work shows it in the quest window); click the background for
// the village overview. Nothing can be built in a village yet. F9 (debug builds) edits the spots.
public partial class VillageWindow : PanelContainer
{
	private const float DetailsWidth = 330;
	private static readonly Color BrightGold = new Color(1f, 0.82f, 0.4f);
	private static readonly Color InfluenceColor = new Color(0.62f, 0.35f, 0.85f);
	private static readonly Color StandDownColor = new Color(0.95f, 0.75f, 0.3f);

	// A work was picked: UIManager opens it in the quest window
	public event Action<Quest> QuestRequested;

	private Label _title;
	private InfluenceBar _influenceBar;
	private Label _influenceText;
	private Control _scene;
	private CastleLayout _layout;
	private Texture2D _backgroundArt, _plotArt;
	private readonly List<CastleSpot> _spots = new();
	private bool _layoutMode;
	private Button _layoutButton;
	private Label _detailName, _detailInfo, _detailEffects, _detailStatus;
	private Button _workButton;

	private Village _village;
	private QuestManager _quests;
	// The selected space, -1 = the village overview
	private int _pick = -1;

	public override void _Ready()
	{
		Visible = false;
		_plotArt = LoadArt("res://images/castle/plot_empty.png");

		var box = new VBoxContainer();
		box.AddThemeConstantOverride("separation", 10);
		AddChild(box);

		var header = new HBoxContainer();
		_title = new Label { ThemeTypeVariation = "HeaderLabel", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		header.AddChild(_title);
		if (OS.IsDebugBuild())
		{
			var debugInfluence = new Button { Text = "+25 influence (debug)", FocusMode = FocusModeEnum.None };
			debugInfluence.Pressed += () => _village?.AddInfluence(25);
			header.AddChild(debugInfluence);
			_layoutButton = new Button { Text = "Edit layout", FocusMode = FocusModeEnum.None, TooltipText = "Drag the buildings and plots, mouse wheel to resize (or F9)" };
			_layoutButton.Pressed += ToggleLayoutMode;
			header.AddChild(_layoutButton);
		}
		var close = new Button { Text = "Close", FocusMode = FocusModeEnum.None };
		close.Pressed += Close;
		header.AddChild(close);
		box.AddChild(header);

		var influenceRow = new HBoxContainer();
		influenceRow.AddThemeConstantOverride("separation", 10);
		influenceRow.AddChild(new Label { Text = "Influence", CustomMinimumSize = new Vector2(80, 0) });
		_influenceBar = new InfluenceBar { CustomMinimumSize = new Vector2(0, 16), SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
		influenceRow.AddChild(_influenceBar);
		_influenceText = new Label { CustomMinimumSize = new Vector2(330, 0) };
		influenceRow.AddChild(_influenceText);
		box.AddChild(influenceRow);
		box.AddChild(new HSeparator());

		var main = new HBoxContainer();
		main.AddThemeConstantOverride("separation", 12);
		box.AddChild(main);
		_scene = new Control { MouseFilter = MouseFilterEnum.Stop, ClipContents = true, SizeFlagsVertical = SizeFlags.ShrinkBegin };
		_scene.GuiInput += e =>
		{
			if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } && !_layoutMode)
				Select(-1);
		};
		main.AddChild(_scene);

		var text = new VBoxContainer { CustomMinimumSize = new Vector2(DetailsWidth, 0) };
		text.AddThemeConstantOverride("separation", 8);
		main.AddChild(text);
		_detailName = new Label { ThemeTypeVariation = "HeaderLabel", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(DetailsWidth, 0) };
		_detailInfo = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(DetailsWidth, 0) };
		_detailEffects = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(DetailsWidth, 0) };
		_detailEffects.AddThemeColorOverride("font_color", BrightGold);
		_detailStatus = new Label { ThemeTypeVariation = "MutedLabel", AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(DetailsWidth, 0) };
		text.AddChild(_detailName);
		text.AddChild(_detailInfo);
		text.AddChild(_detailEffects);
		text.AddChild(_detailStatus);
		_workButton = new Button { Text = "Open work", FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(150, 36), SizeFlagsHorizontal = SizeFlags.ShrinkBegin };
		_workButton.Pressed += () =>
		{
			var work = SelectedWork();
			if (work != null)
				QuestRequested?.Invoke(work);
		};
		text.AddChild(_workButton);
	}

	public override void _ExitTree() => Unsubscribe();

	public void Open(Village village, QuestManager quests)
	{
		if (village == null)
		{
			Close();
			return;
		}
		if (village != _village)
		{
			Unsubscribe();
			_village = village;
			_quests = quests;
			_pick = -1;
			_village.Changed += Refresh;
			_village.Field.ContentsChanged += Refresh;
			if (_quests != null)
			{
				_quests.QuestAdded += OnQuest;
				_quests.QuestRemoved += OnQuest;
				_quests.QuestChanged += OnQuest;
			}
		}
		_title.Text = $"{_village.Name} - {(_village.Size == VillageSize.Small ? "small" : "large")} village";
		BuildScene();
		Refresh();
		Visible = true;
		ResetSize();
		SetAnchorsAndOffsetsPreset(LayoutPreset.Center, LayoutPresetMode.KeepSize);
	}

	public void Close()
	{
		Visible = false;
		Unsubscribe();
		_village = null;
		_quests = null;
	}

	private void Unsubscribe()
	{
		if (_village != null)
		{
			_village.Changed -= Refresh;
			if (IsInstanceValid(_village.Field))
				_village.Field.ContentsChanged -= Refresh;
		}
		if (_quests != null)
		{
			_quests.QuestAdded -= OnQuest;
			_quests.QuestRemoved -= OnQuest;
			_quests.QuestChanged -= OnQuest;
		}
	}

	private void OnQuest(Quest quest)
	{
		if (_village != null && quest.Field == _village.Field)
			Refresh();
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		if (Visible && @event.IsActionPressed("ui_cancel"))
		{
			Close();
			GetViewport().SetInputAsHandled();
		}
		else if (Visible && OS.IsDebugBuild() && @event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F9 })
		{
			ToggleLayoutMode();
			GetViewport().SetInputAsHandled();
		}
	}

	// --- Scene -----------------------------------------------------------------------------------

	private static Texture2D LoadArt(string path) => ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : null;

	private static string LayoutPath(VillageSize size) =>
		$"res://resources/village/village_{(size == VillageSize.Small ? "small" : "large")}_layout.json";

	private static string SlotKey(int space) => $"slot{space + 1}";

	private Vector2 SceneSize()
	{
		var view = GetViewportRect().Size;
		float aspect = _backgroundArt == null ? 16f / 9f : (float)_backgroundArt.GetWidth() / _backgroundArt.GetHeight();
		float width = Mathf.Min(view.X - DetailsWidth - 70, (view.Y - 250) * aspect);
		width = Mathf.Max(width, 480);
		return new Vector2(width, width / aspect);
	}

	private void BuildScene()
	{
		UIText.ClearChildren(_scene);
		_spots.Clear();
		_layout = CastleLayout.Load(LayoutPath(_village.Size));
		_backgroundArt = LoadArt(_layout.Background);
		var size = SceneSize();
		_scene.CustomMinimumSize = size;
		_scene.Size = size;
		if (_backgroundArt != null)
			_scene.AddChild(new TextureRect
			{
				Texture = _backgroundArt,
				ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
				StretchMode = TextureRect.StretchModeEnum.Scale,
				Size = size,
				MouseFilter = MouseFilterEnum.Ignore,
			});
		else // no painting yet: a plain field of grass
			_scene.AddChild(new ColorRect { Color = new Color(0.28f, 0.33f, 0.2f), Size = size, MouseFilter = MouseFilterEnum.Ignore });
		for (int i = 0; i < _village.Spaces.Length; i++)
		{
			int space = i;
			var spot = new CastleSpot { Key = SlotKey(i) };
			spot.Clicked += () => Select(space);
			spot.Dragged += feet => MoveSpot(spot, feet);
			spot.Scaled += factor => ScaleSpot(spot, factor);
			_scene.AddChild(spot);
			_spots.Add(spot);
		}
		// Spots lower on the screen stand in front
		foreach (var spot in _spots.OrderBy(s => _layout.Get(s.Key).Y))
			_scene.MoveChild(spot, -1);
	}

	private void Place(CastleSpot spot, Texture2D picture)
	{
		var at = _layout.Get(spot.Key);
		var size = _scene.Size;
		spot.Place(picture, new Vector2(at.X * size.X, at.Y * size.Y), at.Width * size.X);
	}

	private void UpdateSpot(int space)
	{
		var spot = _spots[space];
		var building = _village.Spaces[space];
		var work = building == null ? null : _quests?.WorkOf(_village, building);
		spot.Caption = building?.Name ?? "Empty plot";
		spot.Detail = work != null ? $"! {work.Title}" + (work.IsStarted ? " (in progress)" : "") : "";
		spot.AlwaysCaption = work != null;
		spot.Selected = _pick == space;
		spot.Dim = building == null;
		spot.Editing = _layoutMode;
		// A missing building or missing art shows nothing (the plot only while editing the layout)
		var picture = building == null ? null : _village.PictureAt(space);
		spot.Visible = picture != null || _layoutMode;
		Place(spot, picture ?? _plotArt);
	}

	// --- Layout mode (debug builds) --------------------------------------------------------------

	private void ToggleLayoutMode()
	{
		_layoutMode = !_layoutMode;
		if (!_layoutMode)
			_layout.Save();
		if (_layoutButton != null)
			_layoutButton.Text = _layoutMode ? "Save layout" : "Edit layout";
		Refresh();
	}

	private void MoveSpot(CastleSpot spot, Vector2 feet)
	{
		var at = _layout.Get(spot.Key);
		at.X = Mathf.Clamp(feet.X / _scene.Size.X, 0, 1);
		at.Y = Mathf.Clamp(feet.Y / _scene.Size.Y, 0, 1);
		_layout.Spots[spot.Key] = at;
		Place(spot, spot.Picture);
	}

	private void ScaleSpot(CastleSpot spot, float factor)
	{
		var at = _layout.Get(spot.Key);
		at.Width = Mathf.Clamp(at.Width * factor, 0.02f, 0.6f);
		_layout.Spots[spot.Key] = at;
		Place(spot, spot.Picture);
	}

	// --- Details ---------------------------------------------------------------------------------

	private void Select(int space)
	{
		_pick = space;
		Refresh();
	}

	private Quest SelectedWork()
	{
		if (_village == null || _pick < 0 || _pick >= _village.Spaces.Length || _village.Spaces[_pick] == null)
			return null;
		return _quests?.WorkOf(_village, _village.Spaces[_pick]);
	}

	private void Refresh()
	{
		if (_village == null || !Visible && _spots.Count == 0)
			return;
		_influenceBar.Value = _village.Influence;
		_influenceText.Text = $"{_village.InfluenceShown} / 100  "
			+ (_village.GuardsStandDown ? "- the guards stand down" : $"- guards stand down at {Village.GuardsStandDownAt:0}")
			+ (_village.DecayPerMinute > 0 ? $"  (-{_village.DecayPerMinute:0.#}/min)" : "");
		_influenceText.AddThemeColorOverride("font_color", _village.GuardsStandDown ? StandDownColor : Colors.White);
		for (int i = 0; i < _spots.Count; i++)
			UpdateSpot(i);
		if (_layoutMode)
		{
			ShowText("Layout mode", "Drag the buildings and plots, mouse wheel to resize, then Save layout (or F9).", "", "");
			_workButton.Visible = false;
			return;
		}
		if (_pick < 0 || _pick >= _village.Spaces.Length)
			ShowOverview();
		else if (_village.Spaces[_pick] == null)
		{
			ShowText("Empty plot", "Nothing stands here. One day the Dark Lord may build here.", "", "Building in villages comes later.");
			_workButton.Visible = false;
		}
		else
			ShowBuilding(_village.Spaces[_pick]);
	}

	private void ShowText(string name, string info, string effects, string status)
	{
		_detailName.Text = name;
		_detailInfo.Text = info;
		_detailInfo.Visible = info != "";
		_detailEffects.Text = effects;
		_detailEffects.Visible = effects != "";
		_detailStatus.Text = status;
		_detailStatus.Visible = status != "";
	}

	private void ShowOverview()
	{
		var counts = _village.Buildings.GroupBy(b => b.Name).Select(g => g.Count() > 1 ? $"{g.Count()} {g.Key}s" : g.Key);
		int empty = _village.Spaces.Count(b => b == null);
		string buildings = string.Join(", ", counts) + (empty > 0 ? $", {empty} empty plot{(empty == 1 ? "" : "s")}" : "");
		var guards = _village.Field.presentNeutralUnits.Select(n => n.Template?.Name ?? "?").GroupBy(n => n)
			.Select(g => g.Count() > 1 ? $"{g.Count()} {g.Key}" : g.Key).ToList();
		var effects = new List<string> { $"Buildings: {buildings}" };
		effects.Add(guards.Count > 0 ? $"Guards: {string.Join(", ", guards)}" + (_village.GuardsStandDown ? " (stand down)" : "") : "No guards left");
		var works = _quests == null ? new List<Quest>() : _village.WorkBuildings.Select(b => _quests.WorkOf(_village, b)).Where(q => q != null).ToList();
		effects.Add(works.Count > 0 ? "Works: " + string.Join(", ", works.Select(w => w.Title)) : _village.WorkBuildings.Any() ? "No works right now" : "No building here offers works");
		ShowText(_village.Name,
			"Do works in the village to raise your influence. Failed works cost influence"
			+ (_village.DecayPerMinute > 0 ? ", and the church slowly turns the villagers against you." : "."),
			string.Join("\n", effects),
			"Click a building to see what it does.");
		_workButton.Visible = false;
	}

	private void ShowBuilding(VillageBuildingDefinition building)
	{
		var work = _quests?.WorkOf(_village, building);
		string status = !building.GivesWorks ? ""
			: work == null ? "No work offered right now - a new one comes soon."
			: $"Work: {work.Title} (Lv {work.Definition.Level})" + (work.IsStarted ? " - in progress" : " - send agents standing in the village");
		ShowText(building.Name, building.Description, string.Join("\n", building.EffectLines()), status);
		_workButton.Visible = work != null;
	}

	// The influence bar: purple fill over a dark track with a gold mark at GuardsStandDownAt
	private partial class InfluenceBar : Control
	{
		private float _value;
		public float Value
		{
			get => _value;
			set
			{
				_value = value;
				QueueRedraw();
			}
		}

		public override void _Draw()
		{
			var rect = new Rect2(Vector2.Zero, Size);
			DrawRect(rect, new Color(0.12f, 0.1f, 0.12f));
			float fill = Mathf.Clamp(_value / Village.MaxInfluence, 0, 1);
			if (fill > 0)
				DrawRect(new Rect2(0, 0, Size.X * fill, Size.Y), _value >= Village.GuardsStandDownAt ? StandDownColor.Darkened(0.1f) : InfluenceColor);
			float mark = Size.X * Village.GuardsStandDownAt / Village.MaxInfluence;
			DrawLine(new Vector2(mark, -2), new Vector2(mark, Size.Y + 2), StandDownColor, 2);
			DrawRect(rect, new Color(0.45f, 0.35f, 0.5f), false, 1);
		}
	}
}
