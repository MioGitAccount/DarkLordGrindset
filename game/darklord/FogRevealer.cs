using Godot;

// A spot the fog of war treats like a unit's eyes (Eye of the Lord). Lives until freed.
public partial class FogRevealer : Node2D
{
	public float Radius = 300f;

	public override void _Ready()
	{
		AddToGroup(FogOfWar.ViewerGroup);
	}
}
