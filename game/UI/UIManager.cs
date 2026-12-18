using Godot;
using System;
using System.Linq;

// Root of the in-game HUD. The rest of the game talks to the UI only through this class.
public partial class UIManager : CanvasLayer
{
	// Raised when the player picks a unit from the UI (e.g. from the field panel)
	public event Action<unit> UnitSelected;
	// Raised when the battle screen opens (true) or closes (false); game.cs switches the music
	public event Action<bool> BattleShownChanged;

	[Export] private FieldInfoPanel FieldInfo;
	[Export] private SelectedUnitPanel SelectedUnit;
	[Export] private ResourceCounter PlayerGold;
	[Export] private ResourceCounter PlayerWood;
	// Starts a battle on the selected field (see BattleScreen)
	[Export] private BaseButton BattleButton;
	// Created in code (it builds its own contents), so it doesn't depend on UI.tscn
	private FieldHoverCard FieldHoverCard;
	// Top bar counter for every ResourceType; the player always sees all of them
	private readonly System.Collections.Generic.Dictionary<ResourceType, ResourceCounter> _playerCounters = new();
	// Agents icon + "4/6" after the resource counters; the tooltip lists each unit type
	private Label _agentsLabel;
	// Agents icon + count; carries the tooltip
	private HBoxContainer _agentsBox;
	private UnitInspectWindow UnitInspect;
	private SkillTreeWindow SkillTree;
	private BuildWindow Build;
	private VillageWindow VillageView;
	private QuestManager _quests;
	private QuestWindow QuestView;
	private QuestToasts Toasts;
	private BattleScreen Battle;
	private InventoryWindow Inventory;
	private Button _itemsButton;
	private Button _questsButton;
	// The unit shown in the unit panel; right-clicking an item gives it to this one
	private unit _selectedUnit;
	// The field shown in the field panel; the Battle button fights there
	private field _shownField;

	public override void _Ready()
	{
		CreatePlayerResourceCounters();
		CreateAgentsCounter();
		FieldHoverCard = new FieldHoverCard { Name = "FieldHoverCard" };
		FieldInfo.GetParent().AddChild(FieldHoverCard);
		FieldInfo.UnitClicked += selected => UnitSelected?.Invoke(selected);
		UnitInspect = new UnitInspectWindow { Name = "UnitInspect" };
		FieldInfo.GetParent().AddChild(UnitInspect);
		SkillTree = new SkillTreeWindow { Name = "SkillTree" };
		FieldInfo.GetParent().AddChild(SkillTree);
		Build = new BuildWindow { Name = "Build" };
		FieldInfo.GetParent().AddChild(Build);
		// The windows share the centre of the screen, so only one is open at a time
		SelectedUnit.InspectRequested += selected => { CloseWindows(); UnitInspect.Open(selected); };
		SelectedUnit.SkillsRequested += selected => { CloseWindows(); SkillTree.Open(selected); };
		FieldInfo.CastleRequested += castle => { CloseWindows(); Build.Open(castle); };
		VillageView = new VillageWindow { Name = "Village" };
		FieldInfo.GetParent().AddChild(VillageView);
		FieldInfo.VillageRequested += village => { CloseWindows(); VillageView.Open(village, _quests); };
		VillageView.QuestRequested += ShowQuest;
		QuestView = new QuestWindow { Name = "Quest" };
		FieldInfo.GetParent().AddChild(QuestView);
		FieldInfo.QuestRequested += ShowQuest;
		Toasts = new QuestToasts { Name = "QuestToasts" };
		FieldInfo.GetParent().AddChild(Toasts);
		Toasts.QuestClicked += ShowQuest;
		// The inventory isn't one of the centre windows: it stays open beside the Inspect window
		Inventory = new InventoryWindow { Name = "Inventory" };
		FieldInfo.GetParent().AddChild(Inventory);
		FieldInfo.GetParent().MoveChild(Inventory, Toasts.GetIndex()); // toasts stay on top
		Inventory.TargetAgent = () => IsInstanceValid(_selectedUnit) ? _selectedUnit : null;
		Inventory.Beside = UnitInspect;
		UnitInspect.ItemsRequested += Inventory.Toggle;
		CreateItemsButton();
		CreateQuestsButton();
		CreateSoundButton();
		PlayerInventory.ItemFound += OnItemFound;
		// The Dark Lord's portrait and world spells, bottom right
		var lordPanel = new DarkLordPanel();
		FieldInfo.GetParent().AddChild(lordPanel);
		FieldInfo.GetParent().MoveChild(lordPanel, SelectedUnit.GetIndex() + 1); // under the centre windows
		lordPanel.LordClicked += lord => UnitSelected?.Invoke(lord);
		lordPanel.SkillsRequested += lord => { CloseWindows(); SkillTree.Open(lord); };
		DarkLord.Notice += Toasts.AddMessage;
		DarkLord.Fallen += ShowGameOver;
		// Last child, so the full-screen battle covers the rest of the HUD
		Battle = new BattleScreen { Name = "Battle" };
		FieldInfo.GetParent().AddChild(Battle);
		Battle.VisibilityChanged += () => BattleShownChanged?.Invoke(Battle.Visible);
		if (BattleButton is Button battle)
		{
			// Icon only (crossed axes); the tooltip names it
			battle.Text = "";
			battle.Icon = StatIcons.Icon(Stat.Battle);
			battle.ExpandIcon = true;
			battle.IconAlignment = HorizontalAlignment.Center;
			battle.CustomMinimumSize = new Vector2(36, 36);
		}
		BattleButton.Pressed += () => { CloseWindows(); Battle.Open(_shownField); };
		QuestView.FightRequested += quest =>
		{
			CloseWindows();
			Battle.OpenQuestBattle(quest, won => quest.BattleFinished(won));
		};
		UpdateBattleButton();
	}

	private void CloseWindows()
	{
		UnitInspect.Close();
		SkillTree.Close();
		Build.Close();
		VillageView.Close();
		QuestView.Close();
	}

	// Called once by game.cs with the map's quests
	public void SetQuests(QuestManager quests)
	{
		FieldInfo.Quests = quests;
		_quests = quests;
		FieldHoverCard.Quests = quests;
		QuestView.SetQuests(quests);
		quests.QuestAdded += _ => UpdateQuestsButton();
		quests.QuestRemoved += _ => UpdateQuestsButton();
		quests.QuestChanged += _ => UpdateQuestsButton();
		UpdateQuestsButton();
		quests.Notified += Toasts.AddToast;
	}

	public void ShowQuest(Quest quest)
	{
		CloseWindows();
		QuestView.Open(quest);
	}

	public void ShowField(field selectedField)
	{
		FieldInfo.ShowField(selectedField);
		if (_shownField != null)
			_shownField.ContentsChanged -= UpdateBattleButton;
		_shownField = selectedField;
		if (_shownField != null)
			_shownField.ContentsChanged += UpdateBattleButton;
		UpdateBattleButton();
	}

	public override void _ExitTree()
	{
		PlayerAgents.Changed -= UpdateAgentsCounter;
		PlayerInventory.Changed -= UpdateItemsButton;
		PlayerInventory.ItemFound -= OnItemFound;
		DarkLord.Notice -= Toasts.AddMessage;
		DarkLord.Fallen -= ShowGameOver;
		if (_shownField != null)
			_shownField.ContentsChanged -= UpdateBattleButton;
	}

	private void UpdateBattleButton()
	{
		bool canFight = BattleScreen.CanFightOn(_shownField, out string reason);
		BattleButton.Disabled = !canFight;
		BattleButton.TooltipText = "Battle - " + (canFight ? "fight the enemies on the selected field with your units there" : reason);
	}

	public void ShowFieldHover(field hoveredField)
	{
		FieldHoverCard.ShowFor(hoveredField);
	}

	// True when the mouse is over a visible HUD panel (the map shouldn't react then)
	public bool IsMouseOverPanel()
	{
		Vector2 mouse = GetViewport().GetMousePosition();
		foreach (var child in FieldInfo.GetParent().GetChildren())
		{
			if (child is Control panel && panel.Visible && panel.MouseFilter != Control.MouseFilterEnum.Ignore
					&& panel.GetGlobalRect().HasPoint(mouse))
				return true;
		}
		return false;
	}

	public void ShowUnit(unit selectedUnit)
	{
		_selectedUnit = selectedUnit;
		SelectedUnit.ShowUnit(selectedUnit);
		// An open inspect window follows the selection
		if (UnitInspect.Visible)
			UnitInspect.Open(selectedUnit);
		if (SkillTree.Visible)
			SkillTree.Open(selectedUnit);
	}

	// The scene has Gold and Wood counters; the other resource types get a copy of them,
	// placed right after the last counter, so new ResourceType values show up automatically
	private void CreatePlayerResourceCounters()
	{
		var bar = PlayerGold.GetParent();
		foreach (var child in bar.GetChildren())
			if (child is ResourceCounter counter)
				_playerCounters[counter.Type] = counter;

		int insertAt = PlayerWood.GetIndex() + 1;
		foreach (ResourceType type in Enum.GetValues(typeof(ResourceType)))
		{
			if (_playerCounters.ContainsKey(type))
				continue;
			var counter = (ResourceCounter)PlayerGold.Duplicate();
			counter.Name = $"Player{type}";
			counter.Type = type;
			counter.Amount = 0;
			bar.AddChild(counter);
			bar.MoveChild(counter, insertAt++);
			_playerCounters[type] = counter;
		}
	}

	private void CreateAgentsCounter()
	{
		_agentsBox = new HBoxContainer { Name = "PlayerAgents", MouseFilter = Control.MouseFilterEnum.Stop };
		_agentsBox.AddThemeConstantOverride("separation", 6);
		_agentsBox.AddChild(new TextureRect
		{
			Texture = StatIcons.Icon(Stat.Agents),
			CustomMinimumSize = new Vector2(26, 26),
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
			StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
			MouseFilter = Control.MouseFilterEnum.Ignore,
		});
		_agentsLabel = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
		_agentsBox.AddChild(_agentsLabel);
		var bar = PlayerGold.GetParent();
		bar.AddChild(_agentsBox);
		bar.MoveChild(_agentsBox, _playerCounters.Values.Max(c => c.GetIndex()) + 1);
		PlayerAgents.Changed += UpdateAgentsCounter;
		UpdateAgentsCounter();
	}

	// Items icon (with the item count) after the agents counter; opens the inventory
	private void CreateItemsButton()
	{
		_itemsButton = StatIcons.MakeIconButton(Stat.Items, null, 36);
		_itemsButton.Name = "ItemsButton";
		_itemsButton.Pressed += Inventory.Toggle;
		var bar = PlayerGold.GetParent();
		bar.AddChild(_itemsButton);
		bar.MoveChild(_itemsButton, _agentsBox.GetIndex() + 1);
		PlayerInventory.Changed += UpdateItemsButton;
		UpdateItemsButton();
	}

	// Quests icon (with the count still to start) after the items button; opens the Quests view
	private void CreateQuestsButton()
	{
		_questsButton = StatIcons.MakeIconButton(Stat.Quests, null, 36);
		_questsButton.Name = "QuestsButton";
		_questsButton.Pressed += ToggleQuests;
		var bar = PlayerGold.GetParent();
		bar.AddChild(_questsButton);
		bar.MoveChild(_questsButton, _itemsButton.GetIndex() + 1);
		UpdateQuestsButton();
	}

	// Speaker icon after the quests button; opens the volume sliders
	private void CreateSoundButton()
	{
		var button = VolumePanel.MakeButton();
		var bar = PlayerGold.GetParent();
		bar.AddChild(button);
		bar.MoveChild(button, _questsButton.GetIndex() + 1);
	}

	// The count is what can still be started
	private void UpdateQuestsButton()
	{
		if (_questsButton == null)
			return;
		int available = QuestView.Listed.Count(q => !q.IsStarted);
		StatIcons.SetBadge(_questsButton, available); // quests that can still be started
	}

	private void ToggleQuests()
	{
		if (QuestView.Visible)
			QuestView.Close();
		else
		{
			CloseWindows();
			QuestView.OpenList();
		}
	}

	private void UpdateItemsButton() => StatIcons.SetBadge(_itemsButton, PlayerInventory.Count);

	private void OnItemFound(Item item, string source)
	{
		Toasts.AddMessage($"Found {item.Name} ({item.Definition.StatsText()}) - {source}");
		Sfx.Play(Sfx.ItemFound);
	}

	public override void _UnhandledKeyInput(InputEvent @event)
	{
		if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.I } && !Battle.Visible)
		{
			Inventory.Toggle();
			GetViewport().SetInputAsHandled();
		}
		else if (@event is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Q } && !Battle.Visible)
		{
			ToggleQuests();
			GetViewport().SetInputAsHandled();
		}
	}

	private void UpdateAgentsCounter()
	{
		int count = PlayerAgents.Count, cap = PlayerAgents.Cap;
		_agentsLabel.Text = $"{count}/{cap}";
		_agentsBox.Modulate = count >= cap ? new Color(1f, 0.55f, 0.45f) : Colors.White;
		var lines = new System.Collections.Generic.List<string> { $"Agents: {count} of {cap} (raise the cap by upgrading the Tower)" };
		foreach (var type in PlayerAgents.Types.OrderBy(t => t.Name))
			lines.Add($"{type.Name}: {PlayerAgents.CountOf(type)}/{PlayerAgents.CapFor(type)}");
		_agentsBox.TooltipText = string.Join("\n", lines);
	}

	// The Dark Lord died: the game is lost. Covers everything (the battle screen too) and pauses the world.
	private void ShowGameOver()
	{
		var screen = new ColorRect { Name = "GameOver", Color = new Color(0.05f, 0, 0, 0.85f), MouseFilter = Control.MouseFilterEnum.Stop };
		screen.ProcessMode = ProcessModeEnum.Always;
		screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		var box = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
		box.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		box.AddThemeConstantOverride("separation", 18);
		screen.AddChild(box);
		var title = new Label { Text = "The Dark Lord has fallen", HorizontalAlignment = HorizontalAlignment.Center };
		title.LabelSettings = new LabelSettings { FontSize = 48, FontColor = new Color(1f, 0.35f, 0.2f), OutlineSize = 8, OutlineColor = Colors.Black };
		box.AddChild(title);
		box.AddChild(new Label { Text = "His tower stands empty. The land forgets his name.", HorizontalAlignment = HorizontalAlignment.Center, ThemeTypeVariation = "MutedLabel" });
		var again = new Button { Text = "Rise again (restart)", FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(240, 40), SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter };
		again.Pressed += () =>
		{
			GetTree().Paused = false;
			GetTree().ReloadCurrentScene();
		};
		box.AddChild(again);
		// Above the battle screen: shown once its result closes it, or right away on the map
		var hud = FieldInfo.GetParent();
		hud.AddChild(screen);
		hud.MoveChild(screen, -1);
		Callable.From(() => GetTree().Paused = true).CallDeferred();
	}

	public void SetPlayerResource(ResourceType type, float amount)
	{
		if (_playerCounters.TryGetValue(type, out var counter))
			counter.SetAmount(amount);
	}

}
