using Godot;
using System;

// Short quest messages under the top bar ("New quest in Village: Steal the Ring", "Imp took 4
// damage", ...). Each fades out after a few seconds; clicking one opens its quest.
public partial class QuestToasts : VBoxContainer
{
	private const double ShowSeconds = 6;
	private const double FadeSeconds = 1;
	private const int MaxToasts = 5;

	public event Action<Quest> QuestClicked;

	public override void _Ready()
	{
		MouseFilter = MouseFilterEnum.Ignore;
		AddThemeConstantOverride("separation", 4);
		Position = new Vector2(8, 60);
	}

	// A message not tied to a quest (e.g. an item found)
	public void AddMessage(string message) => AddToast(null, message);

	public void AddToast(Quest quest, string message)
	{
		bool rich = message.Contains("[img") || message.Contains("[hint");
		var toast = new Button
		{
			Text = rich ? "" : message,
			FocusMode = FocusModeEnum.None,
			Alignment = HorizontalAlignment.Left,
			TooltipText = quest?.IsOpen == true ? "Click to open the quest" : "",
		};
		if (rich)
		{
			// Stat icons (e.g. a found item's bonuses): a rich label inside, the button sized to it
			var label = StatIcons.MakeLabel(message, 14);
			label.MouseFilter = MouseFilterEnum.Ignore;
			label.Position = new Vector2(8, 4);
			toast.AddChild(label);
			label.MinimumSizeChanged += () => toast.CustomMinimumSize = label.GetCombinedMinimumSize() + new Vector2(16, 8);
		}
		toast.Pressed += () =>
		{
			if (quest?.IsOpen == true)
				QuestClicked?.Invoke(quest);
			toast.QueueFree();
		};
		AddChild(toast);
		while (GetChildCount() > MaxToasts)
		{
			var oldest = GetChild(0);
			RemoveChild(oldest);
			oldest.QueueFree();
		}
		var tween = toast.CreateTween();
		tween.TweenInterval(ShowSeconds);
		tween.TweenProperty(toast, "modulate:a", 0f, FadeSeconds);
		tween.TweenCallback(Callable.From(toast.QueueFree));
		ResetSize();
	}
}
