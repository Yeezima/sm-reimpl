using Godot;

namespace SmClient;

/// <summary>
/// lighting-1130 timing harness, test aid (<c>--present-trace-split</c>; harness branch only, never shipped): a node that runs first (or last) of all nodes
/// in the engine's process order and in its physics order and reports the moment to <see cref="PresentTrace"/>. Two of them bracket every node's
/// <c>_Process</c> and <c>_PhysicsProcess</c>. Only created with the switch.
/// </summary>
public sealed partial class PresentTraceStamp : Node
{
    readonly bool _first;

    public PresentTraceStamp() : this(true) { }

    public PresentTraceStamp(bool first)
    {
        _first = first;
        Name = first ? "PresentTraceStampFirst" : "PresentTraceStampLast";
        ProcessMode = ProcessModeEnum.Always;
        ProcessPriority = first ? int.MinValue : int.MaxValue;
        ProcessPhysicsPriority = first ? int.MinValue : int.MaxValue;
    }

    public override void _Process(double delta) => PresentTrace.SplitProcess(_first);

    public override void _PhysicsProcess(double delta) => PresentTrace.SplitPhysics(_first);
}
