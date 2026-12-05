using Godot;

// A Button whose tooltip may contain stat icons (BBCode from StatIcons)
public partial class RichButton : Button
{
	public override GodotObject _MakeCustomTooltip(string forText) => StatIcons.RichTooltip(forText);
}
