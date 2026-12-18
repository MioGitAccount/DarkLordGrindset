using Godot;
using System;

// The top bar's Sound button and the little panel it opens: Master, Music and Effects sliders and
// a mute box (AudioSettings saves them).
public static class VolumePanel
{
	public static Button MakeButton()
	{
		var button = StatIcons.MakeIconButton(Stat.Sound, null, 36);
		button.Name = "SoundButton";
		var popup = Build();
		button.AddChild(popup);
		button.Pressed += () =>
		{
			if (popup.Visible)
			{
				popup.Hide();
				return;
			}
			var rect = button.GetGlobalRect();
			// Right edge under the button's right edge (the button sits near the screen's right side)
			popup.Position = new Vector2I((int)(rect.End.X - popup.Size.X), (int)rect.End.Y + 4);
			popup.Popup();
		};
		return button;
	}

	private static PopupPanel Build()
	{
		AudioSettings.EnsureReady();
		var popup = new PopupPanel { Name = "VolumePopup", Size = new Vector2I(260, 10) };
		var box = new VBoxContainer();
		box.AddThemeConstantOverride("separation", 6);
		popup.AddChild(box);

		var title = new Label { Text = "Sound" };
		title.AddThemeFontSizeOverride("font_size", 16);
		box.AddChild(title);
		box.AddChild(Slider("Master", AudioSettings.Master, AudioSettings.SetMaster, null));
		box.AddChild(Slider("Music", AudioSettings.Music, AudioSettings.SetMusic, null));
		// Releasing the Effects slider plays a click at the new level
		box.AddChild(Slider("Effects", AudioSettings.Effects, AudioSettings.SetEffects, () => Sfx.Play(Sfx.UiClick)));

		var mute = new CheckBox { Text = "Mute everything", ButtonPressed = AudioSettings.Muted, FocusMode = Control.FocusModeEnum.None };
		mute.Toggled += AudioSettings.SetMuted;
		box.AddChild(mute);
		return popup;
	}

	private static Control Slider(string name, float value, Action<float> set, Action released)
	{
		var row = new HBoxContainer();
		row.AddThemeConstantOverride("separation", 8);
		var label = new Label { Text = name, CustomMinimumSize = new Vector2(60, 0) };
		var slider = new HSlider
		{
			MinValue = 0,
			MaxValue = 1,
			Step = 0.01,
			Value = value,
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
			CustomMinimumSize = new Vector2(140, 0),
			FocusMode = Control.FocusModeEnum.None,
		};
		var percent = new Label { Text = Percent(value), CustomMinimumSize = new Vector2(40, 0), HorizontalAlignment = HorizontalAlignment.Right };
		slider.ValueChanged += v =>
		{
			set((float)v);
			percent.Text = Percent(v);
		};
		if (released != null)
			slider.DragEnded += _ => released();
		row.AddChild(label);
		row.AddChild(slider);
		row.AddChild(percent);
		return row;
	}

	private static string Percent(double value) => $"{Math.Round(value * 100)}%";
}
