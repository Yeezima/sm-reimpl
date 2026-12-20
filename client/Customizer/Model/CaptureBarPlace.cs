using System;
using System.Collections.Generic;

namespace SmClient.Customizer.Model;

/// <summary>
/// capture-feedback-1220 (QA defect 1, ours): where the capture group above the score box goes when the HUD editor has moved parts. Engine-free; the HUD calls it in its virtual space (units of a
/// 1080-high screen). The group keeps the approved place (over the score frame, or under it when it would leave the screen's top) whenever that place is clear; when another HUD part's box covers it,
/// the group steps past that part (up from the place over the frame, down from the place under it) and the clear place nearer its own wins. With no clear place it keeps the old rule.
/// </summary>
public static class CaptureBarPlace
{
    /// <summary>At most this many parts are stepped past in one direction.</summary>
    const int MaxSteps = 8;

    /// <summary>
    /// The bar centre's height (virtual units). <paramref name="above"/> / <paramref name="below"/>: the bar centre over and under the score frame; <paramref name="centreX"/>,
    /// <paramref name="halfWidth"/>: the group's centre and half width; <paramref name="up"/> / <paramref name="down"/>: the group's extent over and under the bar centre; <paramref name="gap"/>: the clear space
    /// kept over and under another part's box (side by side, touching is clear); <paramref name="edge"/>: the margin kept to the screen's top and bottom; <paramref name="screenHeight"/>: the virtual height; <paramref name="parts"/>: the other parts' boxes.
    /// </summary>
    public static float CentreY(float above, float below, float centreX, float halfWidth, float up, float down, float gap, float edge, float screenHeight, IReadOnlyList<HudRect> parts)
    {
        float? overFrame = Clear(above, -1, centreX, halfWidth, up, down, gap, edge, screenHeight, parts);
        float? underFrame = Clear(below, +1, centreX, halfWidth, up, down, gap, edge, screenHeight, parts);
        if (overFrame == above) return above;
        if (underFrame == below) return below;
        if (overFrame is { } a && underFrame is { } b) return Math.Abs(a - above) <= Math.Abs(b - below) ? a : b;
        if (overFrame is { } o) return o;
        if (underFrame is { } u) return u;
        return above - up - edge >= 0f ? above : below;   // nothing clear: the approved rule (over the frame, under it at the top edge)
    }

    /// <summary>The first clear bar centre from <paramref name="cy"/> stepping past covering parts in <paramref name="dir"/> (-1 up, +1 down); null when it leaves the screen.</summary>
    static float? Clear(float cy, int dir, float cx, float halfWidth, float up, float down, float gap, float edge, float screenHeight, IReadOnlyList<HudRect> parts)
    {
        HudRect? passed = null;
        for (int step = 0; step <= MaxSteps; step++)
        {
            float top = cy - up, bottom = cy + down;
            if (top - edge < 0f || bottom + edge > screenHeight) return null;
            HudRect? hit = null;
            foreach (var p in parts)
                // trust-first-1220 G2 (review-2 R2-1): the part just stepped past is not tested again: the float sums of the step need not cancel exactly, and one unit in the last place would
                // count it as still covering, repeat the same step and give up
                if (p != passed && p.W > 0f && p.H > 0f && p.X < cx + halfWidth && p.Right > cx - halfWidth && p.Y < bottom + gap && p.Bottom > top - gap)
                {
                    hit = dir < 0 ? (hit is { } h && h.Y <= p.Y ? h : p) : (hit is { } h2 && h2.Bottom >= p.Bottom ? h2 : p);
                }
            if (hit is not { } r) return cy;
            cy = dir < 0 ? r.Y - gap - down : r.Bottom + gap + up;
            passed = r;
        }
        return null;
    }
}
