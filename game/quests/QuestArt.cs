using Godot;
using System.Collections.Generic;

// The painting of a quest: res://images/quests/<quest file name>.webp (e.g. steal_the_ring.webp
// for resources/quests/steal_the_ring.tres), cut from ChatGPT sheets by tools/sprites/cut_icon_grid.py.
// Null when a quest has no painting yet; the Quests view then draws a plain plate.
public static class QuestArt
{
	private static readonly Dictionary<string, Texture2D> _cache = new();

	public static Texture2D For(QuestDefinition definition)
	{
		string id = definition?.ResourcePath.GetFile().GetBaseName();
		if (string.IsNullOrEmpty(id))
			return null;
		if (_cache.TryGetValue(id, out var cached))
			return cached;
		string path = $"res://images/quests/{id}.webp";
		var art = ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : null;
		_cache[id] = art;
		return art;
	}
}
