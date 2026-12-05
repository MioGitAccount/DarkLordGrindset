using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// The Quests view: a big centred window like the village and tower views. On the left every open
// quest on an explored field (In progress first, then Available) with its painting as a thumbnail;
// on the right the picked quest: its painting (QuestArt), story, gates, stages with each one's
// odds, rewards and the agents. Pick agents standing on the field and press Start; while it runs,
// Abandon frees them and Fight! opens a battle stage. Opened from the top bar (Quests, or Q), and
// from a field panel, map marker, toast or village work with that quest picked. Built in code.
public partial class QuestWindow : PanelContainer
{
	private const float ListWidth = 340;
	private const float ArtSize = 270;
	private const float ThumbSize = 56;

	private static readonly Color BrightGold = new Color(1f, 0.82f, 0.4f);
	private static readonly Color Good = new Color(0.55f, 1f, 0.55f);
	private static readonly Color Bad = new Color(1f, 0.5f, 0.45f);
	private static readonly Color Current = new Color(0.55f, 0.78f, 1f);
	private static readonly Color PlateColor = new Color(0.12f, 0.09f, 0.1f);

	// The player pressed Fight! on a battle stage
	public event Action<Quest> FightRequested;

	private Label _counts;
	private VBoxContainer _list;
	private Control _detail;
	private Control _right;
	private Label _empty;
	private TextureRect _art;
	private Label _artPlate;
	private Label _title;
	private RichTextLabel _subtitle;
	private Label _story;
	private VBoxContainer _content;
	private RichTextLabel _status;
	private Button _startButton;
	private Button _abandonButton;
	private Button _fightButton;

	private QuestManager _quests;
	private Quest _quest;
	// The quest picked when the view was last closed, shown again by OpenList
	private Quest _lastQuest;
	// Agents ticked for a quest that hasn't started yet
	private readonly HashSet<unit> _picked = new();
	private bool _refreshQueued, _listQueued;
	// The list rows, to update their timers without rebuilding the list every second
	private readonly Dictionary<Quest, (Button Row, Label Info, QuestState State)> _rows = new();

	public override void _Ready()
	{
		Visible = false;
		var box = new VBoxContainer();
		box.AddThemeConstantOverride("separation", 8);
		AddChild(box);

		var header = new HBoxContainer();
		header.AddThemeConstantOverride("separation", 12);
		header.AddChild(new Label { Text = "Quests", ThemeTypeVariation = "HeaderLabel" });
		_counts = new Label { ThemeTypeVariation = "MutedLabel", SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter };
		header.AddChild(_counts);
		var close = new Button { Text = "Close", FocusMode = FocusModeEnum.None };
		close.Pressed += Close;
		header.AddChild(close);
		box.AddChild(header);
		box.AddChild(new HSeparator());

		var main = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
		main.AddThemeConstantOverride("separation", 12);
		box.AddChild(main);

		var listScroll = new ScrollContainer
		{
			CustomMinimumSize = new Vector2(ListWidth, 0),
			HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
		};
		_list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_list.AddThemeConstantOverride("separation", 4);
		listScroll.AddChild(_list);
		main.AddChild(listScroll);
		main.AddChild(new VSeparator());

		var right = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
		_right = right;
		right.AddThemeConstantOverride("separation", 8);
		main.AddChild(right);
		_empty = new Label
		{
			Text = "No quests on the fields you have explored. New ones appear over time - explore to find more.",
			ThemeTypeVariation = "MutedLabel",
			AutowrapMode = TextServer.AutowrapMode.WordSmart,
			SizeFlagsVertical = SizeFlags.ExpandFill,
		};
		right.AddChild(_empty);
		_detail = BuildDetail();
		right.AddChild(_detail);
	}

	private Control BuildDetail()
	{
		var column = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
		column.AddThemeConstantOverride("separation", 8);

		var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
		column.AddChild(scroll);
		var body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
		body.AddThemeConstantOverride("separation", 6);
		scroll.AddChild(body);

		// Painting on the left, title and story beside it
		var top = new HBoxContainer();
		top.AddThemeConstantOverride("separation", 14);
		body.AddChild(top);
		var frame = new PanelContainer { CustomMinimumSize = new Vector2(ArtSize, ArtSize), SizeFlagsVertical = SizeFlags.ShrinkBegin };
		frame.AddThemeStyleboxOverride("panel", new StyleBoxFlat
		{
			BgColor = PlateColor,
			BorderColor = new Color(0.55f, 0.42f, 0.22f),
			BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
			CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4,
		});
		_art = new TextureRect
		{
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
			StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
			CustomMinimumSize = new Vector2(ArtSize - 4, ArtSize - 4),
			ClipContents = true,
		};
		frame.AddChild(_art);
		_artPlate = new Label { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, ThemeTypeVariation = "HeaderLabel" };
		frame.AddChild(_artPlate);
		top.AddChild(frame);

		var heading = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
		heading.AddThemeConstantOverride("separation", 6);
		top.AddChild(heading);
		_title = new Label { ThemeTypeVariation = "HeaderLabel", AutowrapMode = TextServer.AutowrapMode.WordSmart };
		_title.AddThemeColorOverride("font_color", BrightGold);
		heading.AddChild(_title);
		// Rich: the attribute gates show as stat icons
		_subtitle = StatIcons.MakeLabel(13, StatIcons.MutedColor);
		heading.AddChild(_subtitle);
		heading.AddChild(new HSeparator());
		_story = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
		heading.AddChild(_story);

		_content = new VBoxContainer();
		_content.AddThemeConstantOverride("separation", 6);
		body.AddChild(_content);

		column.AddChild(new HSeparator());
		var footer = new HBoxContainer();
		footer.AddThemeConstantOverride("separation", 8);
		// One line that clips: a growing label outside the scroll area would stretch the window.
		// Rich, since a blocked start can name an attribute (icon)
		_status = StatIcons.MakeLabel(13, StatIcons.MutedColor);
		_status.FitContent = false;
		_status.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_status.CustomMinimumSize = new Vector2(200, 20);
		footer.AddChild(_status);
		_startButton = MakeButton("Start", StartQuest);
		_fightButton = MakeButton("Fight!", () => FightRequested?.Invoke(_quest));
		_abandonButton = MakeButton("Abandon", () => _quest?.Abandon());
		footer.AddChild(_fightButton);
		footer.AddChild(_startButton);
		footer.AddChild(_abandonButton);
		column.AddChild(footer);
		return column;
	}

	private static Button MakeButton(string text, Action pressed)
	{
		var button = new Button { Text = text, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(110, 36) };
		button.Pressed += pressed;
		return button;
	}

	// Called once by UIManager with the map's quests
	public void SetQuests(QuestManager quests)
	{
		_quests = quests;
		_quests.QuestAdded += _ => QueueList();
		_quests.QuestRemoved += _ => QueueList();
		_quests.QuestChanged += OnAnyQuestChanged;
	}

	public override void _ExitTree() => Unsubscribe();

	public Quest Shown => Visible ? _quest : null;

	// Open quests the player can see: on explored fields
	public IEnumerable<Quest> Listed => _quests == null ? Enumerable.Empty<Quest>()
		: _quests.Quests.Where(q => q.IsOpen && IsInstanceValid(q.Field) && q.Field.Fog != FogState.Unexplored);

	// The view with the last picked quest (or the most urgent one)
	public void OpenList() => Open(_lastQuest is { IsOpen: true } && Listed.Contains(_lastQuest) ? _lastQuest : Ordered().FirstOrDefault());

	public void Toggle()
	{
		if (Visible)
			Close();
		else
			OpenList();
	}

	public void Open(Quest quest)
	{
		Select(quest);
		RebuildList();
		FitToScreen();
		Visible = true;
	}

	public void Close()
	{
		Visible = false;
		Unsubscribe();
		_lastQuest = _quest;
		_quest = null;
		_picked.Clear();
	}

	private void Select(Quest quest)
	{
		if (quest != _quest)
		{
			Unsubscribe();
			_quest = quest;
			_picked.Clear();
			if (_quest != null)
			{
				_quest.Changed += OnQuestChanged;
				_quest.Field.ContentsChanged += QueueRefresh;
				// One agent standing there is picked for you when the quest takes only one
				var ready = _quest.Field.presentPlayerUnits.Where(u => _quest.BlockedReason(u) == null).ToList();
				if (_quest.Definition.MaxAgents == 1 && ready.Count > 0)
					_picked.Add(BestOverall(ready));
			}
		}
		Refresh();
		foreach (var (listed, row) in _rows)
			row.Row.ButtonPressed = listed == _quest;
	}

	private void FitToScreen()
	{
		var view = GetViewportRect().Size;
		var size = new Vector2(Mathf.Min(1320, view.X - 60), Mathf.Min(840, view.Y - 110));
		CustomMinimumSize = size;
		// Wrapped labels need a width up front, or they measure one word per line and stretch the window
		_right.CustomMinimumSize = new Vector2(size.X - ListWidth - 70, 0);
		ResetSize();
		SetAnchorsAndOffsetsPreset(LayoutPreset.Center, LayoutPresetMode.KeepSize);
	}

	private void Unsubscribe()
	{
		if (_quest == null)
			return;
		_quest.Changed -= OnQuestChanged;
		if (IsInstanceValid(_quest.Field))
			_quest.Field.ContentsChanged -= QueueRefresh;
	}

	private void OnQuestChanged(Quest quest) => QueueRefresh();

	// Rebuilding from inside a checkbox's signal would free the checkbox mid-signal
	private void QueueRefresh()
	{
		if (_refreshQueued)
			return;
		_refreshQueued = true;
		CallDeferred(MethodName.Refresh);
	}

	// --- The list ------------------------------------------------------------------------------

	private IEnumerable<Quest> Ordered() => Listed
		.OrderByDescending(q => q.IsStarted)
		.ThenByDescending(q => q.State == QuestState.WaitingForBattle || q.IsExpiringSoon)
		.ThenBy(q => q.Definition.Level)
		.ThenBy(q => q.Title);

	private void OnAnyQuestChanged(Quest quest)
	{
		if (!Visible)
			return;
		if (!_rows.TryGetValue(quest, out var row) || row.State != quest.State || !quest.IsOpen)
			QueueList();
		else
			row.Info.Text = RowInfo(quest);
	}

	private void QueueList()
	{
		if (_listQueued || !Visible)
			return;
		_listQueued = true;
		CallDeferred(MethodName.RebuildList);
	}

	private void RebuildList()
	{
		_listQueued = false;
		UIText.ClearChildren(_list);
		_rows.Clear();
		var quests = Ordered().ToList();
		int running = quests.Count(q => q.IsStarted);
		_counts.Text = $"{quests.Count - running} available  ·  {running} in progress";
		AddSection("In progress", quests.Where(q => q.IsStarted));
		AddSection("Available", quests.Where(q => !q.IsStarted));
		bool any = quests.Count > 0 || _quest != null;
		_empty.Visible = !any;
		_detail.Visible = any;
	}

	private void AddSection(string name, IEnumerable<Quest> quests)
	{
		var list = quests.ToList();
		if (list.Count == 0)
			return;
		_list.AddChild(new Label { Text = name, ThemeTypeVariation = "HeaderLabel" });
		foreach (var quest in list)
			_list.AddChild(MakeRow(quest));
	}

	private Button MakeRow(Quest quest)
	{
		var row = new Button
		{
			ToggleMode = true,
			ButtonPressed = quest == _quest,
			FocusMode = FocusModeEnum.None,
			CustomMinimumSize = new Vector2(0, ThumbSize + 10),
			SizeFlagsHorizontal = SizeFlags.ExpandFill,
		};
		var line = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
		line.AddThemeConstantOverride("separation", 10);
		line.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		line.OffsetLeft = 5;
		line.OffsetRight = -5;
		row.AddChild(line);

		var art = QuestArt.For(quest.Definition);
		if (art != null)
			line.AddChild(new TextureRect
			{
				Texture = art,
				ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
				StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
				CustomMinimumSize = new Vector2(ThumbSize, ThumbSize),
				SizeFlagsVertical = SizeFlags.ShrinkCenter,
				ClipContents = true,
				MouseFilter = MouseFilterEnum.Ignore,
			});
		else
			line.AddChild(new ColorRect { Color = PlateColor, CustomMinimumSize = new Vector2(ThumbSize, ThumbSize), SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore });

		var text = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ShrinkCenter, MouseFilter = MouseFilterEnum.Ignore };
		text.AddThemeConstantOverride("separation", 0);
		line.AddChild(text);
		text.AddChild(new Label { Text = quest.Title, ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, MouseFilter = MouseFilterEnum.Ignore });
		var info = new Label { Text = RowInfo(quest), ThemeTypeVariation = "MutedLabel", ClipText = true, MouseFilter = MouseFilterEnum.Ignore };
		info.AddThemeColorOverride("font_color", RowColor(quest));
		text.AddChild(info);

		var picked = quest;
		row.Pressed += () => Callable.From(() => Select(picked)).CallDeferred();
		_rows[quest] = (row, info, quest.State);
		return row;
	}

	private static string PlaceName(Quest quest) => quest.Field.Village?.Name ?? quest.Field.type?.Name ?? quest.Field.Name;

	private static string RowInfo(Quest quest)
	{
		var parts = new List<string> { $"Lv {quest.Definition.Level}", PlaceName(quest) };
		if (quest.State == QuestState.WaitingForBattle)
			parts.Add("fight waiting!");
		else if (quest.IsStarted)
			parts.Add($"stage {quest.StageIndex + 1}/{quest.Definition.Stages.Count}");
		if (quest.HasDeadline)
			parts.Add(quest.TimeLeftText);
		return string.Join("  ·  ", parts);
	}

	private static Color RowColor(Quest quest) =>
		quest.State == QuestState.WaitingForBattle || quest.IsExpiringSoon ? Bad : quest.IsStarted ? Current : new Color(0.75f, 0.72f, 0.68f);

	// --- The picked quest ----------------------------------------------------------------------

	private unit BestOverall(IEnumerable<unit> agents) =>
		agents.OrderByDescending(a => _quest.Definition.Stages.Where(s => s.Kind == QuestStageKind.Roll).Sum(s => s.Chance(a.Attributes))).First();

	// Whose odds the stages show: the agents on the quest, else the picked ones, else everyone who could go
	private List<unit> OddsAgents()
	{
		if (_quest.IsStarted)
			return _quest.Agents.Where(IsInstanceValid).ToList();
		var picked = _picked.Where(IsInstanceValid).ToList();
		if (picked.Count > 0)
			return picked;
		return _quest.Field.presentPlayerUnits.Where(u => _quest.BlockedReason(u) == null).ToList();
	}

	private void Refresh()
	{
		_refreshQueued = false;
		if (_quest == null)
			return;
		_picked.RemoveWhere(u => !IsInstanceValid(u) || _quest.BlockedReason(u) != null);
		var definition = _quest.Definition;
		var art = QuestArt.For(definition);
		_art.Texture = art;
		_art.Visible = art != null;
		_artPlate.Visible = art == null;
		_artPlate.Text = $"Level {definition.Level}";
		_title.Text = _quest.Title;
		string time = _quest.HasDeadline ? $"{_quest.TimeLeftText} left" : _quest.IsStory ? "story quest, no timer" : "no timer";
		_subtitle.Text = $"Level {definition.Level}  ·  {PlaceName(_quest)}  ·  {time}\n{Capitalised(definition.GatesText())}";
		_story.Text = definition.Story;
		_story.Visible = !string.IsNullOrEmpty(definition.Story);

		UIText.ClearChildren(_content);
		_content.AddChild(new Label { Text = "Stages", ThemeTypeVariation = "HeaderLabel" });
		var oddsAgents = OddsAgents();
		for (int i = 0; i < definition.Stages.Count; i++)
			AddStage(i, definition.Stages[i], oddsAgents);

		if (definition.Reward != null)
		{
			_content.AddChild(new Label { Text = "Reward", ThemeTypeVariation = "HeaderLabel" });
			_content.AddChild(StatIcons.MakeLabel(string.Join("\n", definition.Reward.Lines(definition.RewardMultiplier, definition.Stages.Count)),
				14, BrightGold, wrap: true));
		}

		_content.AddChild(new Label { Text = "Agents", ThemeTypeVariation = "HeaderLabel" });
		if (_quest.IsStarted)
			foreach (var agent in _quest.Agents.Where(IsInstanceValid))
				_content.AddChild(StatIcons.MakeLabel(AgentLine(agent), 14));
		else if (_quest.IsOpen)
			AddAgentPicker();
		RefreshFooter();
	}

	private static string Capitalised(string text) => string.IsNullOrEmpty(text) ? text : char.ToUpper(text[0]) + text[1..];

	private void AddStage(int index, QuestStage stage, List<unit> agents)
	{
		bool done = _quest.IsStarted && index < _quest.StageIndex || _quest.State == QuestState.Succeeded;
		bool current = _quest.IsStarted && index == _quest.StageIndex;
		var row = new HBoxContainer();
		var name = new Label { Text = $"{index + 1}. {stage.Name}", SizeFlagsHorizontal = SizeFlags.ExpandFill };
		if (current)
			name.AddThemeColorOverride("font_color", Current);
		else if (done)
			name.Modulate = new Color(1, 1, 1, 0.5f);
		row.AddChild(name);
		row.AddChild(StatIcons.MakeLabel(stage.CheckText(), 13, StatIcons.MutedColor));
		var odds = new Label { CustomMinimumSize = new Vector2(170, 0), HorizontalAlignment = HorizontalAlignment.Right };
		if (done)
			odds.Text = "done";
		else if (stage.Kind == QuestStageKind.Battle)
			odds.Text = string.Join(", ", stage.Enemies.Where(e => e != null).GroupBy(e => e.Name).Select(g => g.Count() > 1 ? $"{g.Count()} {g.Key}" : g.Key));
		else
		{
			var best = _quest.BestAgent(stage, agents);
			float chance = stage.Chance(best?.Attributes);
			odds.Text = best != null ? $"{best.Template?.Name ?? best.Name} {chance * 100:0}%" : "no agent";
			odds.AddThemeColorOverride("font_color", chance >= 0.65f ? Good : chance < 0.4f ? Bad : BrightGold);
		}
		row.AddChild(odds);
		_content.AddChild(row);

		string details = stage.Description;
		if (!done)
			details = (string.IsNullOrEmpty(details) ? "" : details + "  ") + stage.FailureText();
		if (!string.IsNullOrEmpty(details))
		{
			var label = Wrapped(details);
			label.ThemeTypeVariation = "MutedLabel";
			_content.AddChild(label);
		}

		if (current && stage.Kind == QuestStageKind.Roll)
		{
			bool retrying = _quest.RetryTicks > 0;
			_content.AddChild(new ProgressBar
			{
				MaxValue = retrying ? stage.RetryDelay : stage.Duration,
				Value = retrying ? stage.RetryDelay - _quest.RetryTicks : _quest.StageTicks,
				ShowPercentage = false,
				CustomMinimumSize = new Vector2(0, 8),
			});
			_content.AddChild(new Label
			{
				Text = retrying ? $"Trying again in {_quest.RetryTicks}s" : $"Working... {_quest.StageTicks}/{stage.Duration}s",
				ThemeTypeVariation = "MutedLabel",
			});
		}
		else if (current && _quest.State == QuestState.WaitingForBattle)
		{
			var label = new Label { Text = "The enemy is here - press Fight! when you are ready" };
			label.AddThemeColorOverride("font_color", Bad);
			_content.AddChild(label);
		}
	}

	private void AddAgentPicker()
	{
		var units = _quest.Field.presentPlayerUnits.Where(IsInstanceValid).ToList();
		if (units.Count == 0)
		{
			_content.AddChild(Wrapped($"None of your units stand in {PlaceName(_quest)}. Move agents onto that field to take the quest."));
			return;
		}
		foreach (var agent in units)
		{
			string reason = _quest.BlockedReason(agent);
			// The check box has no text of its own: the agent line next to it shows stat icons
			var line = new HBoxContainer();
			line.AddThemeConstantOverride("separation", 2);
			var check = new CheckBox
			{
				ButtonPressed = _picked.Contains(agent),
				Disabled = reason != null,
				FocusMode = FocusModeEnum.None,
			};
			line.AddChild(check);
			var text = StatIcons.MakeLabel(AgentLine(agent) + (reason != null ? $"  ({reason})" : ""), 14,
				reason != null ? StatIcons.MutedColor : null);
			text.MouseFilter = MouseFilterEnum.Stop;
			text.GuiInput += e =>
			{
				if (!check.Disabled && e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
					check.ButtonPressed = !check.ButtonPressed;
			};
			line.AddChild(text);
			var picked = agent;
			check.Toggled += on =>
			{
				if (on)
				{
					// A one-agent quest swaps the pick instead of ticking a second one
					if (_quest.Definition.MaxAgents == 1)
						_picked.Clear();
					_picked.Add(picked);
				}
				else
					_picked.Remove(picked);
				QueueRefresh();
			};
			_content.AddChild(line);
		}
	}

	private static string AgentLine(unit agent)
	{
		var stats = agent.battleStats;
		return $"{agent.Template?.Name ?? agent.Name}  Lv {agent.Progression.Level}  {StatIcons.Bb(Stat.Health, $"{stats?.health}/{stats?.maxHealth}")}   {UIText.Attributes(agent.Attributes)}";
	}

	private void RefreshFooter()
	{
		bool available = _quest.State == QuestState.Available;
		_startButton.Visible = available;
		_abandonButton.Visible = _quest.IsStarted;
		_fightButton.Visible = _quest.State == QuestState.WaitingForBattle;
		string reason = available ? _quest.StartBlockedReason(_picked) : null;
		_startButton.Disabled = reason != null;
		_status.Text = _quest.State switch
		{
			QuestState.Available => reason ?? "Ready - the agents stay there until the quest ends",
			QuestState.Active => _quest.RetryTicks > 0 ? "Recovering from a failed attempt" : "In progress - Abandon frees the agents, the quest is lost",
			QuestState.WaitingForBattle => "A fight is waiting",
			QuestState.Succeeded => "Quest complete!",
			QuestState.Failed => "Quest failed",
			QuestState.Expired => "Too late - the chance is gone",
			QuestState.Abandoned => "Abandoned",
			_ => "",
		};
		// Keep the window at its size and centred whatever the content did
		if (Visible)
			Callable.From(FitToScreen).CallDeferred();
	}

	private void StartQuest()
	{
		if (_quest != null && _quest.Start(_picked.ToList()))
			_picked.Clear();
	}

	private static Label Wrapped(string text) => new Label
	{
		Text = text,
		AutowrapMode = TextServer.AutowrapMode.WordSmart,
		SizeFlagsHorizontal = SizeFlags.ExpandFill,
	};
}
