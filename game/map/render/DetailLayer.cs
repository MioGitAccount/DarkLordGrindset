using Godot;
using System;
using System.Collections.Generic;

// Draws the ground details (flat map objects, DetailCatalog) between the terrain and the other
// objects, and fills areas with details that suit the terrain (the editor's Details brush).
// Filling is repeatable: every scatter cell always gets the same detail for the same terrain and
// seed, so brushing over an area twice gives the same result.
public partial class DetailLayer : Node2D
{
	private const float Cell = 12f;        // terrain lookup grid, world px
	private const float ScatterCell = 24f; // one possible detail per square this size
	private const float FieldClearance = 22f;

	private MapData _data;
	private TerrainGrid _grid;

	public override void _Ready()
	{
		TextureFilter = TextureFilterEnum.LinearWithMipmaps;
	}

	public void SetMap(MapData data)
	{
		_data = data;
		_grid = null;
		QueueRedraw();
	}

	// Call after objects changed
	public void Refresh() => QueueRedraw();

	// Call after the terrain changed
	public void TerrainChanged() => _grid = null;

	public override void _Draw()
	{
		if (_data == null)
			return;
		var flat = new List<MapObject>();
		foreach (var obj in _data.Objects)
			if (ObjectLayer.IsFlat(obj))
				flat.Add(obj);
		flat.Sort((a, b) => a.Pos[1].CompareTo(b.Pos[1]));
		foreach (var obj in flat)
			ObjectArt.Draw(this, obj);
	}

	// New details for the ground within radius of center (everywhere with an infinite radius)
	public List<MapObject> Generate(Vector2 center, float radius)
	{
		if (_data == null)
			return new();
		_grid ??= new TerrainGrid(_data);
		return Generate(_data, _grid, center, radius);
	}

	public static List<MapObject> GenerateAll(MapData data) =>
		Generate(data, new TerrainGrid(data), Vector2.Zero, float.PositiveInfinity);

	private static List<MapObject> Generate(MapData data, TerrainGrid grid, Vector2 center, float radius)
	{
		var result = new List<MapObject>();
		var noise = new FastNoiseLite { Seed = data.Seed * 7919 + 13, Frequency = 0.006f, NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex, FractalOctaves = 2 };
		var fields = new List<Vector2>();
		foreach (var f in data.Fields)
			fields.Add(MapData.V(f.Pos));

		int cols = (int)(data.Width / ScatterCell), rows = (int)(data.Height / ScatterCell);
		int x0 = 0, x1 = cols - 1, y0 = 0, y1 = rows - 1;
		if (!float.IsInfinity(radius))
		{
			x0 = Math.Max(0, (int)((center.X - radius) / ScatterCell) - 1);
			x1 = Math.Min(cols - 1, (int)((center.X + radius) / ScatterCell) + 1);
			y0 = Math.Max(0, (int)((center.Y - radius) / ScatterCell) - 1);
			y1 = Math.Min(rows - 1, (int)((center.Y + radius) / ScatterCell) + 1);
		}
		for (int cy = y0; cy <= y1; cy++)
		{
			for (int cx = x0; cx <= x1; cx++)
			{
				// Random numbers of this cell only, so a brush gives what a whole-map fill would
				ulong h = Hash((ulong)(uint)data.Seed, (ulong)cx, (ulong)cy);
				float R() { h = Hash(h, 0x9E3779B97F4A7C15UL, 1); return (h >> 40) / (float)(1UL << 24); }
				var pos = new Vector2((cx + R()) * ScatterCell, (cy + R()) * ScatterCell);
				float roll = R(), pick = R(), size = 0.85f + R() * 0.3f;
				bool flip = R() < 0.5f;
				if (!float.IsInfinity(radius) && pos.DistanceTo(center) > radius)
					continue;

				string zoneId = grid.ZoneAt(pos);
				if (zoneId == null || !DetailCatalog.Zones.TryGetValue(zoneId, out var zone))
					continue;
				// Clumps: plenty in some places, none in others
				float clump = Mathf.SmoothStep(-0.35f, 0.45f, noise.GetNoise2Dv(pos)) * 1.7f;
				if (roll >= zone.Chance * clump)
					continue;
				string id = Pick(zone.Items, pick);
				if (!MapCatalog.ObjectTypes.TryGetValue(id, out var type))
					continue;
				var obj = new MapObject { Type = id, Pos = MapData.P(pos), Scale = MathF.Round(size, 2), Flip = flip };
				var bounds = ObjectArt.Bounds(obj);
				// The whole detail must sit on the same ground, so it doesn't hang over a coast or edge
				float rx = bounds.Size.X * 0.5f, ry = Mathf.Max(bounds.Size.Y * 0.35f, 4f);
				if (grid.ZoneAt(pos + new Vector2(-rx, 0)) != zoneId || grid.ZoneAt(pos + new Vector2(rx, 0)) != zoneId
					|| grid.ZoneAt(pos + new Vector2(0, -ry)) != zoneId || grid.ZoneAt(pos + new Vector2(0, ry)) != zoneId)
					continue;
				if (NearField(fields, pos, FieldClearance + rx))
					continue;
				result.Add(obj);
			}
		}
		return result;
	}

	private static ulong Hash(ulong a, ulong b, ulong c)
	{
		ulong h = a * 0x9E3779B97F4A7C15UL ^ (b + 0x632BE59BD9B4E019UL) * 0xBF58476D1CE4E5B9UL ^ (c + 0x85EBCA77C2B2AE63UL) * 0x94D049BB133111EBUL;
		h ^= h >> 31;
		h *= 0xD6E8FEB86659FD93UL;
		h ^= h >> 32;
		return h;
	}

	private static string Pick((string id, float weight)[] items, float t)
	{
		float total = 0;
		foreach (var i in items)
			total += i.weight;
		t *= total;
		foreach (var i in items)
		{
			t -= i.weight;
			if (t < 0)
				return i.id;
		}
		return items[^1].id;
	}

	private static bool NearField(List<Vector2> fields, Vector2 pos, float distance)
	{
		foreach (var f in fields)
			if (f.DistanceSquaredTo(pos) < distance * distance)
				return true;
		return false;
	}

	// Which terrain is where, on a coarse grid, from the map's shapes (without their wobbly edges;
	// details keep a margin from edges so that doesn't show)
	private class TerrainGrid
	{
		private const int ShoreCells = 3;  // lakes/rivers: details up to this many cells from the bank
		private const int CoastCells = 6;  // sea

		private readonly int _w, _h;
		private readonly byte[] _type;     // index into _ids
		private readonly bool[] _blight;
		private readonly byte[] _toLand;   // cells to the nearest land (capped)
		private readonly List<string> _ids = new();
		private readonly bool[] _isSea;

		public TerrainGrid(MapData data)
		{
			_w = (int)Mathf.Ceil(data.Width / Cell);
			_h = (int)Mathf.Ceil(data.Height / Cell);
			_type = new byte[_w * _h];
			_blight = new bool[_w * _h];
			_toLand = new byte[_w * _h];

			foreach (var id in MapCatalog.TerrainTypes.Keys)
				_ids.Add(id);
			_isSea = new bool[_ids.Count];
			for (int i = 0; i < _ids.Count; i++)
				_isSea[i] = MapCatalog.TerrainTypes[_ids[i]].Kind == MapCatalog.TerrainKind.Sea;

			byte baseIndex = (byte)Math.Max(0, _ids.IndexOf(data.Base));
			Array.Fill(_type, baseIndex);
			foreach (var shape in data.Terrain)
			{
				if (!MapCatalog.TerrainTypes.TryGetValue(shape.Type ?? "", out var type))
					continue;
				var prepared = Prepared.Of(shape);
				if (prepared == null)
					continue;
				bool overlay = type.Kind == MapCatalog.TerrainKind.Overlay;
				byte index = (byte)_ids.IndexOf(type.Id);
				var b = prepared.Bounds;
				int x0 = Math.Max(0, (int)(b.Position.X / Cell)), x1 = Math.Min(_w - 1, (int)(b.End.X / Cell));
				int y0 = Math.Max(0, (int)(b.Position.Y / Cell)), y1 = Math.Min(_h - 1, (int)(b.End.Y / Cell));
				for (int y = y0; y <= y1; y++)
				{
					for (int x = x0; x <= x1; x++)
					{
						if (!prepared.Contains(new Vector2((x + 0.5f) * Cell, (y + 0.5f) * Cell)))
							continue;
						if (overlay)
							_blight[y * _w + x] = true;
						else
							_type[y * _w + x] = index;
					}
				}
			}

			// Distance to land in cells (two-pass chamfer), only needed near coasts
			const byte far = 255;
			for (int i = 0; i < _type.Length; i++)
				_toLand[i] = _isSea[_type[i]] ? far : (byte)0;
			for (int y = 0; y < _h; y++)
				for (int x = 0; x < _w; x++)
				{
					int i = y * _w + x;
					int v = _toLand[i];
					if (x > 0) v = Math.Min(v, _toLand[i - 1] + 1);
					if (y > 0) v = Math.Min(v, _toLand[i - _w] + 1);
					_toLand[i] = (byte)Math.Min(v, far);
				}
			for (int y = _h - 1; y >= 0; y--)
				for (int x = _w - 1; x >= 0; x--)
				{
					int i = y * _w + x;
					int v = _toLand[i];
					if (x < _w - 1) v = Math.Min(v, _toLand[i + 1] + 1);
					if (y < _h - 1) v = Math.Min(v, _toLand[i + _w] + 1);
					_toLand[i] = (byte)Math.Min(v, far);
				}
		}

		// DetailCatalog zone id at a point, or null where nothing should grow
		public string ZoneAt(Vector2 p)
		{
			int x = (int)(p.X / Cell), y = (int)(p.Y / Cell);
			if (x < 0 || y < 0 || x >= _w || y >= _h)
				return null;
			int i = y * _w + x;
			string id = _ids[_type[i]];
			if (_isSea[_type[i]])
			{
				int d = _toLand[i];
				int max = id == "water" ? ShoreCells : CoastCells;
				// Not right on the bank either: the shore rings are drawn there
				return d >= (id == "water" ? 1 : 2) && d <= max ? "shore:" + id : null;
			}
			if (id == "road")
				return null;
			return _blight[i] ? "blight" : id;
		}
	}

	// A terrain shape ready for many point tests
	private class Prepared
	{
		public Rect2 Bounds;
		private Vector2[] _points;
		private float _radius; // stroke half width or circle radius
		private string _shape;

		public static Prepared Of(TerrainShape s)
		{
			var p = new Prepared { _shape = s.Shape };
			switch (s.Shape)
			{
				case "polygon":
					if (s.Points == null || s.Points.Count < 3)
						return null;
					p._points = TerrainGeometry.ToVectors(s.Points);
					break;
				case "circle":
					if (s.Center == null || s.Radius <= 0)
						return null;
					p._points = new[] { MapData.V(s.Center) };
					p._radius = s.Radius;
					break;
				case "stroke":
					if (s.Points == null || s.Points.Count < 1)
						return null;
					p._points = TerrainGeometry.ToVectors(s.Points);
					p._radius = Math.Max(1f, s.Width) / 2f;
					break;
				default:
					return null;
			}
			var b = new Rect2(p._points[0], Vector2.Zero);
			foreach (var v in p._points)
				b = b.Expand(v);
			p.Bounds = b.Grow(p._radius);
			return p;
		}

		public bool Contains(Vector2 point)
		{
			switch (_shape)
			{
				case "polygon":
					return Geometry2D.IsPointInPolygon(point, _points);
				case "circle":
					return _points[0].DistanceSquaredTo(point) <= _radius * _radius;
				default:
					if (_points.Length == 1)
						return _points[0].DistanceSquaredTo(point) <= _radius * _radius;
					for (int i = 0; i + 1 < _points.Length; i++)
						if (Geometry2D.GetClosestPointToSegment(point, _points[i], _points[i + 1]).DistanceSquaredTo(point) <= _radius * _radius)
							return true;
					return false;
			}
		}
	}
}
