using Godot;
using System;

// Volume of the Master, Music and Effects audio buses (0..1 each, plus one mute), saved in
// user://audio.cfg. The Music and Effects buses are created here at start, so the project needs no
// bus layout file: MusicPlayer plays on "Music", Sfx and unit select sounds on "Effects".
public static class AudioSettings
{
	public const string MusicBus = "Music";
	public const string EffectsBus = "Effects";
	private const string FilePath = "user://audio.cfg";

	public static float Master { get; private set; } = 1f;
	public static float Music { get; private set; } = 0.8f;
	public static float Effects { get; private set; } = 0.8f;
	public static bool Muted { get; private set; }

	public static event Action Changed;

	private static bool _ready;

	// Creates the buses and applies the saved volumes; safe to call more than once
	public static void EnsureReady()
	{
		if (_ready)
			return;
		_ready = true;
		AddBus(MusicBus);
		AddBus(EffectsBus);
		Load();
		Apply();
	}

	public static void SetMaster(float value) => Set(() => Master = Mathf.Clamp(value, 0f, 1f));
	public static void SetMusic(float value) => Set(() => Music = Mathf.Clamp(value, 0f, 1f));
	public static void SetEffects(float value) => Set(() => Effects = Mathf.Clamp(value, 0f, 1f));
	public static void SetMuted(bool muted) => Set(() => Muted = muted);

	private static void Set(Action change)
	{
		EnsureReady();
		change();
		Apply();
		Save();
		Changed?.Invoke();
	}

	private static void AddBus(string name)
	{
		if (AudioServer.GetBusIndex(name) >= 0)
			return;
		AudioServer.AddBus();
		int index = AudioServer.BusCount - 1;
		AudioServer.SetBusName(index, name);
		AudioServer.SetBusSend(index, "Master");
	}

	private static void Apply()
	{
		SetBus("Master", Master, Muted);
		SetBus(MusicBus, Music, false);
		SetBus(EffectsBus, Effects, false);
	}

	private static void SetBus(string name, float volume, bool mute)
	{
		int index = AudioServer.GetBusIndex(name);
		if (index < 0)
			return;
		AudioServer.SetBusVolumeDb(index, Mathf.LinearToDb(Mathf.Max(volume, 0.0001f)));
		AudioServer.SetBusMute(index, mute || volume <= 0.001f);
	}

	private static void Load()
	{
		var config = new ConfigFile();
		if (config.Load(FilePath) != Error.Ok)
			return;
		Master = (float)config.GetValue("audio", "master", Master);
		Music = (float)config.GetValue("audio", "music", Music);
		Effects = (float)config.GetValue("audio", "effects", Effects);
		Muted = (bool)config.GetValue("audio", "muted", Muted);
	}

	private static void Save()
	{
		var config = new ConfigFile();
		config.SetValue("audio", "master", Master);
		config.SetValue("audio", "music", Music);
		config.SetValue("audio", "effects", Effects);
		config.SetValue("audio", "muted", Muted);
		config.Save(FilePath);
	}
}
