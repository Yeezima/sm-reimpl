namespace SmClient;

/// <summary>
/// First shot (player feel batch 2026-11-29, item 1; client presentation of <c>SimConfig.InstantFirstShot</c>): when the ready posture is entered on the very frame this player's track fired or began a
/// charge, the arms come on target on that frame, so the first shot's flash and recoil never leave a lowered gun. Engine-free so it has a unit test (<c>FirstShotFadeTests</c>).
/// </summary>
public static class FirstShotFade
{
    /// <summary>
    /// The entry fade on a first-shot frame, in seconds (ours; at most one frame: the graphs' pistol nav-to-fire blend is 0 s, the rifle's 0.1 s; spec "Added content: first shot"). 0 snaps the
    /// ready posture in on the fire frame.
    /// </summary>
    public const float Seconds = 0f;

    /// <summary>
    /// The fade that replaces the usual entry blend (the graph's, a hand-over's or the sprint's run-on, <c>_fadeOverride</c>), or null to keep it: only with the first-shot rules on, the posture being
    /// entered, and a shot or charge start seen this frame. <paramref name="oldBlend"/> is the client test aid <c>--old-first-shot-blend</c> (the old entry blend for before/after clips; client only).
    /// </summary>
    public static float? Override(bool instantFirstShot, bool oldBlend, bool entering, bool shotThisFrame) =>
        instantFirstShot && !oldBlend && entering && shotThisFrame ? Seconds : null;
}
