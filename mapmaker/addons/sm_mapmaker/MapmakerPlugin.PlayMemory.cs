using System;
using System.Collections.Generic;
using System.Runtime;
using System.Runtime.InteropServices;
using Godot;
using SmMapmaker;

namespace SmMapmakerEditor;

/// <summary>
/// Play test memory (docs/mapmaker.md "Play test memory", batch mapmaker-memory-1208): while a play test runs and the editor is not the window in front, the editor gives back what it
/// can rebuild. Its 3D views stop drawing and their render targets shrink to 2 x 2 pixels (the colour, depth and effect buffers of every editor 3D view leave the graphics card), and the
/// caches the next edit rebuilds are dropped (the map's compiled copy, the SM1 decoration, the placement collision), then the managed heap is collected and compacted. Clicking back into
/// the editor during the play test brings the views back at once (and leaving it again pauses them); the end of the play test always brings them back. The document, the undo history,
/// the selection and every drawn object stay as they were. Test aid: <c>--mm-mem-old</c> keeps the editor as it was before (for the before numbers).
/// </summary>
public partial class MapmakerPlugin
{
    /// <summary>Test aid (the memory measurement's before run): the play test leaves the editor's views and caches alone, as before 2026-12-08.</summary>
    public static bool OldPlayMemory => OS.GetCmdlineUserArgs().Contains("--mm-mem-old");

    sealed record HeldView(SubViewport View, SubViewportContainer? Container, bool Stretch, Vector2I Size, SubViewport.UpdateMode Mode, int ShadowAtlas);
    readonly List<HeldView> _heldViews = new();
    int _pauseGeneration;

    /// <summary>The editor's 3D views are paused for the play test (shrunk, not drawing).</summary>
    public bool ViewsPaused => _heldViews.Count > 0;

    /// <summary>The play test's memory saving is on: from the start of a play test to its end (the views may be shown meanwhile while the editor is in front).</summary>
    public bool PlayMemorySaving { get; private set; }

    /// <summary>
    /// A play test started: drop the rebuildable caches; the 3D views pause when the game window takes the focus. Started from the file dialog or the low-memory dialog,
    /// the editor's window may not report the focus yet, so the views are not paused at once (they went blank with the editor still in front): half a second later, a
    /// window that still has no focus (the game took it before any focus notification came) pauses them.
    /// </summary>
    void EnterPlayMemorySaving()
    {
        if (OldPlayMemory || PlayMemorySaving) return;
        PlayMemorySaving = true;
        DropRebuildableCaches();
        GetTree().CreateTimer(0.5).Timeout += () => { if (PlayMemorySaving && PlayRunning && !DisplayServer.WindowIsFocused()) PauseViews(); };
    }

    /// <summary>The play test ended (or the plugin is closing): every view back as it was.</summary>
    void LeavePlayMemorySaving()
    {
        if (!PlayMemorySaving) return;
        PlayMemorySaving = false;
        ResumeViews();
    }

    public override void _Notification(int what) => EditorFocus(what == (int)NotificationApplicationFocusIn ? true : what == (int)NotificationApplicationFocusOut ? false : null);

    void EditorFocus(bool? focused)
    {
        if (!PlayMemorySaving || focused is null) return;
        if (focused.Value) ResumeViews();          // back in the editor during the play test: the user sees and edits the map as usual
        else if (PlayRunning) PauseViews();        // the game window took the focus: the editor gives its views' memory back again
    }

    /// <summary>
    /// Test aid (the memory test on the private desktop, where the editor's window keeps the focus because no game window opens there): the same as the editor losing
    /// (<paramref name="focused"/> false) or getting the focus.
    /// </summary>
    public void TestEditorFocus(bool focused) => EditorFocus(focused);

    /// <summary>
    /// Stops every editor 3D view from drawing and shrinks its render target to 2 x 2 (the container's stretch is switched off first: a stretched container owns its view's size),
    /// with no shadow atlas for its lamps; the editor's sun shadow map shrinks to its smallest. The renderer frees the buffers when the sizes change; nothing in the scene is touched.
    /// </summary>
    void PauseViews()
    {
        if (ViewsPaused) return;
        for (int i = 0; i < 4; i++)
        {
            if (EditorInterface.Singleton.GetEditorViewport3D(i) is not { } vp || !GodotObject.IsInstanceValid(vp)) continue;
            var container = vp.GetParent() as SubViewportContainer;
            _heldViews.Add(new HeldView(vp, container, container?.Stretch ?? false, vp.Size, vp.RenderTargetUpdateMode, vp.PositionalShadowAtlasSize));
            if (container is not null) container.Stretch = false;
            vp.Size = new Vector2I(2, 2);
            vp.PositionalShadowAtlasSize = 0;
            vp.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;   // one draw at the new size makes the renderer reallocate (free) its buffers; then it stops (below)
        }
        int generation = ++_pauseGeneration;
        GetTree().CreateTimer(0.5).Timeout += () => { if (generation == _pauseGeneration && ViewsPaused) foreach (var h in _heldViews) if (GodotObject.IsInstanceValid(h.View)) h.View.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled; };
        if (_heldViews.Count > 0) RenderingServer.DirectionalShadowAtlasSetSize(256, true);   // the editor process's own sun shadow map (the game has its own)
        if (_heldViews.Count > 0) GD.Print($"Mapmaker: play test running, {_heldViews.Count} editor 3D view(s) paused to save memory");
    }

    /// <summary>Every paused view back: its update mode, and its container's stretch (which sizes it to the container again) or its own size.</summary>
    void ResumeViews()
    {
        if (!ViewsPaused) return;
        _pauseGeneration++;
        foreach (var h in _heldViews)
        {
            if (!GodotObject.IsInstanceValid(h.View)) continue;
            if (h.Container is not null && GodotObject.IsInstanceValid(h.Container) && h.Stretch) h.Container.Stretch = true;   // sizes the view to the container as it is now
            else h.View.Size = h.Size;
            h.View.PositionalShadowAtlasSize = h.ShadowAtlas;
            h.View.RenderTargetUpdateMode = h.Mode;
        }
        _heldViews.Clear();
        // the sun shadow map as the project sets it (the editor reads the same settings)
        RenderingServer.DirectionalShadowAtlasSetSize((int)ProjectSettings.GetSetting("rendering/lights_and_shadows/directional_shadow/size", 4096),
            (bool)ProjectSettings.GetSetting("rendering/lights_and_shadows/directional_shadow/16_bits", true));
        GD.Print("Mapmaker: editor 3D views back");
    }

    /// <summary>
    /// Drops what the next edit builds again by itself: the compiled copy of the open map, the SM1 decoration cache, the placement collision. Then a full, compacting collection that
    /// returns the freed managed memory to Windows. The check's result and the document stay.
    /// </summary>
    void DropRebuildableCaches()
    {
        _compiled = null; _compiledJson = ""; _compiledSession = null; _compiledVersion = -1; _compiledPiecesOnly = false;
        EditorScenes.Cache.Clear();
        ForgetSolidWorld();
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

    // ---- free memory before a play test ---------------------------------------------------------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    /// <summary>
    /// The RAM Windows reports as available and the memory that can still be committed (commit limit minus charge), in bytes; -1 for a value not known.
    /// Test aid: <c>--mm-mem-free-mb N</c> reports N MB for both (the warning's screenshot).
    /// </summary>
    public static (long Physical, long Commit) FreeMemory()
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, "--mm-mem-free-mb");
        if (i >= 0 && i + 1 < a.Length && long.TryParse(a[i + 1], out var mb)) return (mb * 1024 * 1024, mb * 1024 * 1024);
        if (!OperatingSystem.IsWindows()) return (-1, -1);
        var s = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref s) ? ((long)s.AvailPhys, (long)s.AvailPageFile) : (-1, -1);
    }

    /// <summary>The low-memory warning for a play test with <paramref name="botsPerSide"/> bots a side, or null when this PC has room (<see cref="PlaytestMemory.Warning"/>).</summary>
    public static string? PlayMemoryWarning(int botsPerSide)
    {
        var (phys, commit) = FreeMemory();
        return PlaytestMemory.Warning(phys, commit, botsPerSide);
    }
}
