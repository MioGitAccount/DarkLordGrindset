using Godot;
using System;
using System.Threading.Tasks;

// One combatant on the battle screen: its sprite (or icon), health and mana bars, status and
// selection rings. Bars show ShownHealth, which the screen updates when a hit lands on screen,
// so the bar doesn't drop before the attack animation reaches the target.
public partial class BattleFighterView : Control
{
	public static readonly Vector2 ViewSize = new Vector2(150, 160);
	// Where the unit's feet are inside the view
	public static readonly Vector2 Feet = new Vector2(75, 152);
	private const float SpriteScale = 1.5f;
	private const float IconSize = 72;
	// Painted battle sprites are scaled to this height
	private const float PaintedHeight = 116;

	private static readonly Color HealthColor = new Color(0.78f, 0.2f, 0.18f);
	private static readonly Color HealthBack = new Color(0.12f, 0.08f, 0.08f, 0.9f);
	private static readonly Color ManaColor = new Color(0.3f, 0.5f, 0.95f);
	private static readonly Color SelectedColor = new Color(1f, 0.82f, 0.35f);
	private static readonly Color TargetableColor = new Color(1f, 0.35f, 0.3f);
	private static readonly Color ActiveColor = new Color(1f, 1f, 1f);
	private static readonly Color PlayerColor = new Color(0.45f, 0.7f, 1f);
	private static readonly Color EnemyColor = new Color(1f, 0.45f, 0.4f);

	public event Action<BattleFighterView, MouseButton> Clicked;

	public Combatant Combatant { get; private set; }
	public int ShownHealth;
	public bool Selected;
	public bool Targetable;
	public bool Active;
	public bool Dead { get; private set; }
	// Extra line under the unit, e.g. "+2 ATK" or the planned order
	public string Status = "";
	// The Dark Lord casting from his tower: drawn without rings or health bar
	public bool Ghost;

	private AnimatedSprite2D _sprite;
	// Painted sprite: a feet-anchored node animated with tweens (breathing, swings, knockback, falling)
	private Node2D _rig;
	// Top of the health bar in the view; lower for short units (see HeaderAbove)
	private const float DefaultHeaderY = 14;
	private float _headerY = DefaultHeaderY;
	private Sprite2D _painted; // the painted cutout inside _rig
	private Tween _motion;
	private float _speed = 1;
	private bool _breathing; // idle breathing keeps its own pace, whatever the battle speed
	private TextureRect _icon;
	private Control _body; // the sprite or the icon; flashes and fades
	private Control _overlay; // bars and text, drawn over the sprite

	public BattleFighterView(Combatant combatant)
	{
		Combatant = combatant;
		ShownHealth = combatant.Health;
	}

	public BattleFighterView() { }

	public Vector2 Chest => Position + Feet + new Vector2(0, _rig != null ? -60 * Combatant.SpriteScale : -45);

	public override void _Ready()
	{
		Size = ViewSize;
		CustomMinimumSize = ViewSize;
		PivotOffset = Feet;
		// Views overlap when the rows are close, so the screen picks the clicked unit (see HitDistance)
		MouseFilter = MouseFilterEnum.Ignore;
		// The body is a plain Control so flashing/fading never tints the bars
		_body = new Control { MouseFilter = MouseFilterEnum.Ignore, Size = ViewSize };
		AddChild(_body);
		if (Combatant.BattleSprite != null)
		{
			// The attack pose shares this scale, so it may be a different size
			float scale = PaintedHeight * Combatant.SpriteScale / Combatant.BattleSprite.GetHeight();
			_rig = new Node2D { Position = Feet };
			_painted = new Sprite2D
			{
				Centered = false,
				Scale = new Vector2(scale, scale),
				// Sprawling legs end below the body, so some art stands lower on its ring
				Position = new Vector2(0, Combatant.BattleSink * Combatant.SpriteScale),
				TextureFilter = TextureFilterEnum.LinearWithMipmaps,
				// Art faces right; enemies stand on the right and face left
				FlipH = !Combatant.IsPlayer,
			};
			ShowPose(Combatant.BattleSprite);
			_headerY = HeaderAbove(Combatant.BattleSprite, scale, _painted.Position.Y);
			_rig.AddChild(_painted);
			_body.AddChild(_rig);
			PlayIdle();
		}
		else if (Combatant.Sprite != null)
		{
			_sprite = new AnimatedSprite2D
			{
				SpriteFrames = Combatant.Sprite,
				Scale = new Vector2(SpriteScale, SpriteScale),
				Position = Feet + new Vector2(0, -32 * SpriteScale + 4),
				TextureFilter = TextureFilterEnum.Nearest,
				// Sprites face right; enemies stand on the right and face left
				FlipH = !Combatant.IsPlayer,
			};
			_body.AddChild(_sprite);
			PlayIdle();
		}
		else
		{
			_icon = new TextureRect
			{
				Texture = Combatant.Icon,
				ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
				StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
				Size = new Vector2(IconSize, IconSize),
				Position = Feet - new Vector2(IconSize / 2, IconSize),
				MouseFilter = MouseFilterEnum.Ignore,
			};
			_body.AddChild(_icon);
		}
		_overlay = new Control { MouseFilter = MouseFilterEnum.Ignore, Size = ViewSize };
		_overlay.Draw += DrawOverlay;
		AddChild(_overlay);
	}

	// Height of the drawn unit above its feet
	private float BodyHeight => _rig != null ? PaintedHeight * Combatant.SpriteScale : _sprite != null ? 32 * SpriteScale * 2 : IconSize;

	// How far `point` (in the parent's coordinates) is from the middle of this unit's body, or
	// null when it misses the body and its bars. The screen gives the click to the nearest unit.
	public float? HitDistance(Vector2 point)
	{
		if (!Visible)
			return null;
		var local = point - Position;
		float top = Mathf.Min(Feet.Y - BodyHeight, 10);
		if (Mathf.Abs(local.X - Feet.X) > 50 || local.Y < top || local.Y > Feet.Y + 8)
			return null;
		return local.DistanceTo(Feet - new Vector2(0, BodyHeight / 2));
	}

	public void Click(MouseButton button) => Clicked?.Invoke(this, button);

	public void SetAnimationSpeed(float speed)
	{
		_speed = speed;
		if (_sprite != null)
			_sprite.SpeedScale = speed;
		if (!_breathing)
			_motion?.SetSpeedScale(speed);
	}

	public void PlayIdle()
	{
		if (_rig != null && !Dead)
			Breathe();
		if (_sprite != null && _sprite.SpriteFrames.HasAnimation("idle"))
			_sprite.Play("idle");
	}

	// Plays the attack animation once; returns its length in seconds at speed 1 (0 without one)
	public float PlayAttack()
	{
		if (_rig != null)
			return Swing();
		if (_sprite == null || !_sprite.SpriteFrames.HasAnimation("attack"))
			return 0;
		_sprite.Play("attack");
		var frames = _sprite.SpriteFrames;
		double fps = frames.GetAnimationSpeed("attack");
		return fps > 0 ? (float)(frames.GetFrameCount("attack") / fps) : 0;
	}

	public void Flash(Color color)
	{
		var tween = CreateTween();
		// Painted art is lit up past white so the flash reads on dark sprites
		_body.Modulate = _rig != null ? new Color(color.R * 2.2f, color.G * 2.2f, color.B * 2.2f) : color;
		tween.TweenProperty(_body, "modulate", Dead ? DeadModulate : Colors.White, 0.3);
		if (_rig != null && !Dead)
			Recoil();
	}

	// --- Painted sprite motion ------------------------------------------------
	// Everything pivots on the feet. Facing: +1 for player units (face right), -1 for enemies.

	private float Facing => Combatant.IsPlayer ? 1 : -1;

	private Tween NewMotion()
	{
		_motion?.Kill();
		_breathing = false;
		_motion = CreateTween();
		_motion.SetSpeedScale(_speed);
		return _motion;
	}

	// Top of the health bar: just above the top of the painted figure, so short units (dwarves) keep it
	// close and tall ones (the crocodile) keep it clear of their heads
	private float HeaderAbove(Texture2D texture, float scale, float sink)
	{
		var image = texture.GetImage();
		if (image == null)
			return DefaultHeaderY;
		float figureTop = Feet.Y + sink - (texture.GetHeight() * 0.976f - image.GetUsedRect().Position.Y) * scale;
		return figureTop - 24;
	}

	private void ShowPose(Texture2D texture)
	{
		if (_painted.Texture == texture)
			return;
		_painted.Texture = texture;
		// The cutout's bottom edge has a small margin under the feet
		_painted.Offset = new Vector2(-texture.GetWidth() / 2f, -texture.GetHeight() * 0.976f);
	}

	private void ResetRig()
	{
		ShowPose(Combatant.BattleSprite);
		_rig.Position = Feet;
		_rig.Rotation = 0;
		_rig.Scale = Vector2.One;
		_rig.Skew = 0;
	}

	// Slow breathing: the body rises and leans a little, out of step with the others
	private void Breathe()
	{
		ResetRig();
		var tween = NewMotion().SetLoops().SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
		tween.SetSpeedScale(1);
		_breathing = true;
		tween.TweenInterval(GD.Randf() * 0.8);
		tween.TweenProperty(_rig, "scale", new Vector2(1.012f, 1.035f), 1.2);
		tween.Parallel().TweenProperty(_rig, "skew", Mathf.DegToRad(-1.2f) * Facing, 1.2);
		tween.TweenProperty(_rig, "scale", Vector2.One, 1.2);
		tween.Parallel().TweenProperty(_rig, "skew", 0f, 1.2);
	}

	// Wind-up (lean back, crouch), strike (lunge forward, squash), recover. The blow lands at about half.
	// With an attack pose the strike snaps to it (it already leans, so the tilt is smaller) and holds it
	private float Swing()
	{
		ResetRig();
		float f = Facing;
		var pose = Combatant.BattleAttackSprite;
		float lean = Combatant.AttackLean ? f : 0;
		var tween = NewMotion();
		tween.SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
		tween.TweenProperty(_rig, "rotation", Mathf.DegToRad(-7) * lean, 0.24);
		tween.Parallel().TweenProperty(_rig, "scale", new Vector2(0.96f, 1.04f), 0.24);
		tween.Parallel().TweenProperty(_rig, "position", Feet + new Vector2(-8 * f, 0), 0.24);
		if (pose != null)
			tween.TweenCallback(Callable.From(() => ShowPose(pose)));
		tween.SetTrans(Tween.TransitionType.Back);
		tween.TweenProperty(_rig, "rotation", Mathf.DegToRad(pose != null ? 3 : 9) * lean, 0.12);
		tween.Parallel().TweenProperty(_rig, "scale", new Vector2(1.08f, 0.93f), 0.12);
		tween.Parallel().TweenProperty(_rig, "position", Feet + new Vector2(16 * f, 0), 0.12);
		tween.TweenInterval(pose != null ? 0.22 : 0.12);
		if (pose != null)
			tween.TweenCallback(Callable.From(() => ShowPose(Combatant.BattleSprite)));
		tween.SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
		tween.TweenProperty(_rig, "rotation", 0f, 0.26);
		tween.Parallel().TweenProperty(_rig, "scale", Vector2.One, 0.26);
		tween.Parallel().TweenProperty(_rig, "position", Feet, 0.26);
		return pose != null ? 0.84f : 0.74f;
	}

	// Knocked back by a hit, then settles
	private void Recoil()
	{
		ResetRig();
		float f = Facing;
		var tween = NewMotion();
		tween.SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
		tween.TweenProperty(_rig, "position", Feet + new Vector2(-14 * f, 0), 0.08);
		tween.Parallel().TweenProperty(_rig, "rotation", Mathf.DegToRad(-6) * f, 0.08);
		tween.Parallel().TweenProperty(_rig, "scale", new Vector2(1.04f, 0.96f), 0.08);
		tween.SetTrans(Tween.TransitionType.Elastic);
		tween.TweenProperty(_rig, "position", Feet, 0.45);
		tween.Parallel().TweenProperty(_rig, "rotation", 0f, 0.45);
		tween.Parallel().TweenProperty(_rig, "scale", Vector2.One, 0.45);
		tween.TweenCallback(Callable.From(Breathe));
	}

	// Staggers, then falls over backwards
	private void Fall(bool animate)
	{
		float f = Facing;
		if (!animate)
		{
			_motion?.Kill();
			ResetRig();
			_rig.Rotation = Mathf.DegToRad(-80) * f;
			return;
		}
		ResetRig();
		var tween = NewMotion();
		tween.SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
		tween.TweenProperty(_rig, "rotation", Mathf.DegToRad(-10) * f, 0.15);
		tween.Parallel().TweenProperty(_rig, "position", Feet + new Vector2(-10 * f, 0), 0.15);
		tween.SetTrans(Tween.TransitionType.Bounce).SetEase(Tween.EaseType.Out);
		tween.TweenProperty(_rig, "rotation", Mathf.DegToRad(-80) * f, 0.6);
		tween.Parallel().TweenProperty(_rig, "position", Feet + new Vector2(-24 * f, 0), 0.6);
	}

	private static readonly Color DeadModulate = new Color(0.45f, 0.45f, 0.45f, 0.45f);

	public void SetDead(bool animate = true)
	{
		Dead = true;
		Selected = Targetable = Active = false;
		Status = "";
		MouseFilter = MouseFilterEnum.Ignore;
		if (_rig != null)
			Fall(animate);
		if (animate)
		{
			var tween = CreateTween().SetParallel();
			tween.TweenProperty(_body, "modulate", DeadModulate, 0.5);
			tween.TweenProperty(_body, "position:y", 10f, 0.5);
		}
		else
		{
			_body.Modulate = DeadModulate;
		}
		_sprite?.Stop();
		QueueRedraw();
		_overlay.QueueRedraw();
	}

	public void Refresh()
	{
		TooltipText = Dead ? "" : Tooltip();
		QueueRedraw();
		_overlay.QueueRedraw();
	}

	// BBCode with stat icons: BattleScreen shows it as a rich tooltip
	private string Tooltip()
	{
		var c = Combatant;
		string text = $"{c.Name}\n{CombatStats(c)}";
		foreach (var passive in c.Passives)
			text += $"\n{passive.Name}: {passive.Description}";
		foreach (var ability in c.Abilities)
			text += $"\n{ability.Name}: {ability.Description}";
		return text;
	}

	// Health, attack, defence and mana as icons (BBCode); `attack` overrides the base attack
	public static string CombatStats(Combatant c, int? attack = null)
	{
		string text = $"{StatIcons.Bb(Stat.Health, $"{c.Health}/{c.MaxHealth}")}   {StatIcons.Bb(Stat.Attack, attack ?? c.Attack)}   {StatIcons.Bb(Stat.Defence, c.Defence)}";
		if (c.MaxMana > 0)
			text += $"   {StatIcons.Bb(Stat.Mana, $"{c.Mana}/{c.MaxMana}")}";
		if (c.Ranged)
			text += $"   {StatIcons.Bb(Stat.Ranged)}";
		return text;
	}

	public override void _Draw()
	{
		if (Ghost)
			return;
		var font = ThemeDB.FallbackFont;
		var c = Combatant;

		// Shadow and rings at the feet
		DrawSetTransform(Feet, 0, new Vector2(1, 0.32f));
		DrawCircle(Vector2.Zero, 34, new Color(0, 0, 0, 0.35f));
		if (!Dead)
		{
			DrawArc(Vector2.Zero, 38, 0, Mathf.Tau, 48, (c.IsPlayer ? PlayerColor : EnemyColor) with { A = 0.55f }, 2f, true);
			if (Active)
				DrawArc(Vector2.Zero, 44, 0, Mathf.Tau, 48, ActiveColor, 3f, true);
			if (Targetable)
				DrawArc(Vector2.Zero, 50, 0, Mathf.Tau, 48, TargetableColor, 3f, true);
			if (Selected)
				DrawArc(Vector2.Zero, 50, 0, Mathf.Tau, 48, SelectedColor, 4f, true);
		}
		DrawSetTransform(Vector2.Zero, 0, Vector2.One);
	}

	private void DrawOverlay()
	{
		if (Dead || Ghost)
			return;
		var font = ThemeDB.FallbackFont;
		var c = Combatant;

		// Name and health inside one bar, mana under it: a short header, so rows don't overlap
		const float barWidth = 112;
		float x = (ViewSize.X - barWidth) / 2;
		var healthRect = new Rect2(x, _headerY, barWidth, 14);
		_overlay.DrawRect(healthRect.Grow(1), HealthBack);
		_overlay.DrawRect(new Rect2(x, _headerY, barWidth * Mathf.Clamp(ShownHealth / (float)c.MaxHealth, 0, 1), 14), HealthColor);
		var label = $"{c.Name}  {ShownHealth}/{c.MaxHealth}";
		var labelAt = new Vector2(0, _headerY + 11.5f);
		// Long names shrink to fit the bar
		int labelSize = 11;
		while (labelSize > 8 && font.GetStringSize(label, HorizontalAlignment.Left, -1, labelSize).X > barWidth - 4)
			labelSize--;
		_overlay.DrawStringOutline(font, labelAt, label, HorizontalAlignment.Center, ViewSize.X, labelSize, 3, HealthBack);
		_overlay.DrawString(font, labelAt, label, HorizontalAlignment.Center, ViewSize.X, labelSize, Colors.White);
		if (c.MaxMana > 0)
		{
			_overlay.DrawRect(new Rect2(x, _headerY + 16, barWidth, 3).Grow(1), HealthBack);
			_overlay.DrawRect(new Rect2(x, _headerY + 16, barWidth * Mathf.Clamp(c.Mana / (float)c.MaxMana, 0, 1), 3), ManaColor);
		}

		// Effects just under the bars, outlined so they read over the sprite; stat buffs as icons
		var parts = new System.Collections.Generic.List<(Stat? Icon, string Text)>();
		if (c.StunnedTurns > 0)
			parts.Add((null, "STUNNED"));
		if (c.RootedTurns > 0)
			parts.Add((null, c.RootName.Contains("web") ? "WEBBED" : "ROOTED"));
		if (c.BleedTurns > 0)
			parts.Add((null, c.Poisoned ? "POISONED" : "BLEEDING"));
		if (c.TauntTurns > 0 && c.TauntedBy?.IsAlive == true)
			parts.Add((null, "TAUNTED"));
		if (c.BuffAttack > 0)
			parts.Add((Stat.Attack, $"+{c.BuffAttack}"));
		if (c.BuffInitiative > 0)
			parts.Add((Stat.Initiative, $"+{c.BuffInitiative}"));
		if (c.BuffDefence != 0)
			parts.Add((Stat.Defence, $"{c.BuffDefence:+0;-0}"));
		if (c.HasChampionBonus)
			parts.Add((null, "CHAMPION"));
		if (BattleSimulation.IsBerserk(c))
			parts.Add((null, "BERSERK"));
		if (Status != "")
			parts.Add((null, Status));
		if (parts.Count == 0)
			return;

		const int fontSize = 12;
		const float iconSize = 16, gap = 8;
		float width = -gap;
		foreach (var (icon, text) in parts)
			width += gap + (icon != null ? iconSize + 1 : 0) + font.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize).X;
		float px = (ViewSize.X - width) / 2;
		float baseline = _headerY + 41;
		foreach (var (icon, text) in parts)
		{
			var texture = icon != null ? StatIcons.Icon(icon.Value) : null;
			if (texture != null)
			{
				_overlay.DrawTextureRect(texture, new Rect2(px, baseline - 13, iconSize, iconSize), false);
				px += iconSize + 1;
			}
			var at = new Vector2(px, baseline);
			_overlay.DrawStringOutline(font, at, text, HorizontalAlignment.Left, -1, fontSize, 4, Colors.Black);
			_overlay.DrawString(font, at, text, HorizontalAlignment.Left, -1, fontSize, SelectedColor);
			px += font.GetStringSize(text, HorizontalAlignment.Left, -1, fontSize).X + gap;
		}
	}

	// Moves the view to `target` (its top-left), for melee lunges
	public async Task MoveTo(Vector2 target, double seconds, float speed)
	{
		var tween = CreateTween().SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.InOut);
		tween.SetSpeedScale(speed);
		tween.TweenProperty(this, "position", target, seconds);
		await ToSignal(tween, Tween.SignalName.Finished);
	}

	public async Task Pulse(float speed)
	{
		var tween = CreateTween();
		tween.SetSpeedScale(speed);
		tween.TweenProperty(this, "scale", new Vector2(1.15f, 1.15f), 0.15);
		tween.TweenProperty(this, "scale", Vector2.One, 0.2);
		await ToSignal(tween, Tween.SignalName.Finished);
	}
}
