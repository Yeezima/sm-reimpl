using Godot;

namespace SmClient;

/// <summary>
/// Player feel item 2: the characters pose before the networked view's <c>_Process</c> (priority -10, M24), and the view then moves each character to this frame's place, so a boot pinned in
/// world space during the pose was drawn one frame of body motion off its pin (2 to 9 cm a frame while a marine brakes at 30 m/s squared). After every character is placed (priority 1000, before the
/// <c>--feel-trace</c> row at 1002) this pass solves the held and landed boots of a stop settle again against the transform the character is drawn with
/// (<see cref="CharacterViewer.LateFootPins"/>). One node at the root, added the first time a stop settle begins; it does nothing for a character without a stop settle.
/// </summary>
public partial class FootPinLatePass : Node
{
    static FootPinLatePass? _instance;

    public static void EnsureStarted(Node from)
    {
        if (_instance is not null && GodotObject.IsInstanceValid(_instance)) return;
        if (!GodotObject.IsInstanceValid(from) || !from.IsInsideTree()) return;
        _instance = new FootPinLatePass { Name = "FootPinLatePass", ProcessPriority = 1000 };
        from.GetTree().Root.CallDeferred(Node.MethodName.AddChild, _instance);
    }

    public override void _Process(double delta)
    {
        foreach (var c in CharacterViewer.Live) if (GodotObject.IsInstanceValid(c)) c.LateFootPins();
    }

    public override void _ExitTree() { if (ReferenceEquals(_instance, this)) _instance = null; }
}
