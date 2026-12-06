using System;

namespace SmClient.Extras.VentAnywhere;

/// <summary>The F6 panel's way to the view's vent-move words (<c>NetworkView.VentMoves.cs</c>): set by the live view each frame, cleared when it leaves the tree.</summary>
public static class VentMoveLink
{
    /// <summary>A word and its argument; true when it was one of the aid's words.</summary>
    public static Func<string, string, bool>? Word;
}
