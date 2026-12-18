using Godot;
using System;
using System.Collections.Generic;

// Sound effects (autoload "Sfx"). Play a sound by its key: Sfx.Play(Sfx.UiClick).
// A key is a file name in res://sound/sfx/: "<key>.ogg" (or .wav), and optional variants
// "<key>_1.ogg", "<key>_2.ogg"... of which a random one plays each time (never the same twice in a
// row). Keys with no file are silent, so hooks can exist before their sounds do.
// The list of keys and what each needs is in docs/SOUND_LIST.md.
public partial class Sfx : Node
{
	private const string Folder = "res://sound/sfx";
	private static readonly string[] Extensions = { "ogg", "wav", "mp3" };
	private const int MaxVariants = 8;
	private const int Voices = 16;
	// The same key can't start again within this many seconds (a Volley hitting 5 targets plays once)
	private const double MinRepeatSeconds = 0.05;
	private const float DefaultPitchJitter = 0.05f;

	// --- Interface ---
	public const string UiClick = "ui_click";
	public const string UnitSelect = "unit_select";
	public const string UnitMove = "unit_move";
	public const string LevelUp = "level_up";
	public const string ItemFound = "item_found";
	public const string BuildComplete = "build_complete";
	public const string RecruitComplete = "recruit_complete";
	public const string QuestNew = "quest_new";
	public const string QuestStagePassed = "quest_stage_passed";
	public const string QuestStageFailed = "quest_stage_failed";
	public const string QuestComplete = "quest_complete";
	public const string QuestFailed = "quest_failed";
	public const string SpellWorld = "spell_world";

	// --- Battle ---
	public const string BattleStart = "battle_start";
	public const string BattleVictory = "battle_victory";
	public const string BattleDefeat = "battle_defeat";
	public const string Step = "step";
	public const string Block = "block";
	public const string ShieldBlock = "shield_block";
	public const string Dodge = "dodge";
	public const string Critical = "critical";
	public const string Stun = "stun";
	public const string Bleed = "bleed";
	public const string Poison = "poison";
	public const string Freeze = "freeze";
	public const string Explosion = "explosion";
	public const string EggCrack = "egg_crack";
	public const string Summon = "summon";
	public const string WarCry = "war_cry";
	public const string Buff = "buff";
	public const string Curse = "curse";
	public const string Heal = "heal";
	public const string Roots = "roots";
	public const string SpellCast = "spell_cast";
	public const string SpellHit = "spell_hit";
	public const string FireCast = "fire_cast";
	public const string FireHit = "fire_hit";
	public const string FrostCast = "frost_cast";
	public const string FrostHit = "frost_hit";
	public const string Spit = "spit";

	private static Sfx _instance;
	private readonly List<AudioStreamPlayer> _players = new();
	private readonly Dictionary<string, List<AudioStream>> _streams = new();
	private readonly Dictionary<string, int> _lastVariant = new();
	private readonly Dictionary<string, double> _lastPlayed = new();
	private int _next;

	public override void _EnterTree()
	{
		_instance = this;
		AudioSettings.EnsureReady();
	}

	public override void _Ready()
	{
		ProcessMode = ProcessModeEnum.Always;
		for (int i = 0; i < Voices; i++)
		{
			var player = new AudioStreamPlayer { Name = $"Voice{i}", Bus = AudioSettings.EffectsBus };
			AddChild(player);
			_players.Add(player);
		}
		// Every button clicks, wherever it is made
		GetTree().NodeAdded += OnNodeAdded;
	}

	public override void _ExitTree()
	{
		if (_instance == this)
			_instance = null;
	}

	private static void OnNodeAdded(Node node)
	{
		if (node is BaseButton button && !button.HasMeta("silent"))
			button.Pressed += () => Play(UiClick, -4f);
	}

	// Plays one of the key's files; volumeDb is added on top of the Effects bus volume
	public static void Play(string key, float volumeDb = 0f, float pitchJitter = DefaultPitchJitter)
	{
		if (_instance == null || string.IsNullOrEmpty(key))
			return;
		double now = Time.GetTicksMsec() / 1000.0;
		if (_instance._lastPlayed.TryGetValue(key, out double last) && now - last < MinRepeatSeconds)
			return;
		var stream = _instance.Pick(key);
		if (stream == null)
			return;
		_instance._lastPlayed[key] = now;
		_instance.Start(stream, volumeDb, pitchJitter);
	}

	// Plays after `seconds` (real time), e.g. a hit sound that lands later than its swing
	public static void PlayLater(string key, double seconds, float volumeDb = 0f)
	{
		if (_instance == null)
			return;
		if (seconds <= 0)
		{
			Play(key, volumeDb);
			return;
		}
		var timer = _instance.GetTree().CreateTimer(seconds, processAlways: true, ignoreTimeScale: true);
		timer.Timeout += () => Play(key, volumeDb);
	}

	// Plays a stream set on a resource (a unit template's voice)
	public static void Play(AudioStream stream, float volumeDb = 0f, float pitchJitter = DefaultPitchJitter)
	{
		if (_instance == null || stream == null)
			return;
		_instance.Start(stream, volumeDb, pitchJitter);
	}

	// True when the key has at least one file
	public static bool Has(string key) => _instance?.Pick(key, peek: true) != null;

	private void Start(AudioStream stream, float volumeDb, float pitchJitter)
	{
		// A free voice, else the one that started longest ago
		AudioStreamPlayer player = null;
		for (int i = 0; i < _players.Count && player == null; i++)
		{
			var candidate = _players[(_next + i) % _players.Count];
			if (!candidate.Playing)
				player = candidate;
		}
		player ??= _players[_next % _players.Count];
		_next = (_players.IndexOf(player) + 1) % _players.Count;
		player.Stream = stream;
		player.VolumeDb = volumeDb;
		player.PitchScale = 1f + (float)GD.RandRange(-pitchJitter, pitchJitter);
		player.Play();
	}

	private AudioStream Pick(string key, bool peek = false)
	{
		if (!_streams.TryGetValue(key, out var list))
			_streams[key] = list = Load(key);
		if (list.Count == 0)
			return null;
		if (peek || list.Count == 1)
			return list[0];
		int last = _lastVariant.GetValueOrDefault(key, -1);
		int index = (int)(GD.Randi() % (uint)(list.Count - 1));
		if (index >= last && last >= 0)
			index++;
		_lastVariant[key] = index;
		return list[index];
	}

	private static List<AudioStream> Load(string key)
	{
		var list = new List<AudioStream>();
		var names = new List<string> { key };
		for (int i = 1; i <= MaxVariants; i++)
			names.Add($"{key}_{i}");
		foreach (var name in names)
			foreach (var extension in Extensions)
			{
				string path = $"{Folder}/{name}.{extension}";
				if (ResourceLoader.Exists(path) && GD.Load<AudioStream>(path) is AudioStream stream)
				{
					list.Add(stream);
					break;
				}
			}
		return list;
	}
}
