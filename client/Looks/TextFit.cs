using System;

namespace SmClient.Looks;

/// <summary>
/// ui-polish-1212 (plan item 6): the engine-free arithmetic of the UI self-test's drawn-text check (tests link this file; no Godot types here). A wrapping control's box can sit inside a frame while its text
/// runs past it (a word longer than its line; a label or button that neither wraps nor clips grows its box with the text, which a box check already catches); the check places the measured text in the box by the control's alignment and compares that span with the frame. Ours (a test aid).
/// </summary>
public static class TextFit
{
    /// <summary>How the text is placed along one axis of its box (Godot's horizontal or vertical alignment; Fill places as Start).</summary>
    public enum Align { Start, Center, End }

    /// <summary>The tolerance in pixels: <c>GetStringSize</c> and the drawn glyphs differ by about a pixel (kerning, rounding).</summary>
    public const float Tolerance = 1f;

    /// <summary>
    /// The span the text covers along one axis: the box starts at <paramref name="boxStart"/> and is <paramref name="boxSize"/> long, the text needs <paramref name="need"/>. A text longer than its box runs
    /// past both ends when centred, past the far end when placed at the start and past the near end when placed at the end (as Godot draws a label or button that does not clip).
    /// </summary>
    public static (float Start, float End) InkSpan(float boxStart, float boxSize, float need, Align align)
    {
        need = Math.Max(0f, need);
        float start = align switch
        {
            Align.Center => boxStart + (boxSize - need) / 2f,
            Align.End => boxStart + boxSize - need,
            _ => boxStart,
        };
        return (start, start + need);
    }

    /// <summary>Whether a span lies inside the frame's span along the same axis, within <paramref name="tolerance"/> pixels at each end.</summary>
    public static bool Inside(float start, float end, float frameStart, float frameEnd, float tolerance = Tolerance) =>
        start >= frameStart - tolerance && end <= frameEnd + tolerance;

    /// <summary>How far the span runs past the frame (0 when inside): the larger overflow of its two ends, in pixels.</summary>
    public static float Overflow(float start, float end, float frameStart, float frameEnd) =>
        Math.Max(0f, Math.Max(frameStart - start, end - frameEnd));
}
