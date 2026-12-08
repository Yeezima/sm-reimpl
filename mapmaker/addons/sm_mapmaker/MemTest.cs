using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using SmMapmaker;

namespace SmMapmakerEditor;

/// <summary>
/// Test aid (agents, never the owner's editor): <c>godot.cmd --windowed --editor --path mapmaker -- --mm-mem --mm-out &lt;dir&gt; --mm-lib &lt;dir&gt; [--mm-mem-bots 1] [--mm-mem-seconds 60]
/// [--mm-mem-old] [--mm-mem-warn --mm-mem-free-mb 1500]</c>, with <c>SM_MAPMAKER_CONTROL</c> and <c>SM_PLAYTEST_STATE_DIR</c> set to scratch folders (batch mapmaker-memory-1208,
/// docs/mapmaker.md "Play test memory"). Makes a new map from the built-in arena layout, then runs a real play test of it (<c>tools/mapmaker-playtest.ps1 -NoBuild -Headless</c>: a server
/// on 127.0.0.1, the bots, the player as a hidden bot) through the dock, and logs the editor's own memory (working set, private bytes, Godot's video memory) before, during and after it.
/// <c>phase.txt</c> in --mm-out names the current phase for an outside sampler of every process. With --mm-mem-old the play test leaves the editor as it was before 2026-12-08 (the before
/// numbers); otherwise it checks that the 3D views pause during the play test and come back after it. --mm-mem-warn first shows the low-memory dialog (with --mm-mem-free-mb faking the
/// free memory) and saves its picture. Prints <c>MEM RESULT PASS|FAIL</c>; mem-result.txt in --mm-out.
/// </summary>
public sealed class MemTest(MapmakerPlugin plugin)
{
    public static bool Wanted => OS.GetCmdlineUserArgs().Contains("--mm-mem");
    static string Arg(string name, string fallback) { var a = OS.GetCmdlineUserArgs(); int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : fallback; }
    static bool Flag(string name) => OS.GetCmdlineUserArgs().Contains(name);
    SceneTree Tree => (SceneTree)Engine.GetMainLoop();
    async Task Frames(int n) { for (int i = 0; i < n; i++) await plugin.ToSignal(Tree, SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) => await plugin.ToSignal(Tree.CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
    string _out = "";
    bool _failed;
    readonly List<string> _lines = new();
    void Log(string s) { GD.Print("MEM " + s); _lines.Add(s); try { File.WriteAllLines(Path.Combine(_out, "mem-result.txt"), _lines); } catch (IOException) { } }
    void Check(bool ok, string what) { Log($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) _failed = true; }
    void Phase(string p) { try { File.WriteAllText(Path.Combine(_out, "phase.txt"), p); } catch (IOException) { } Log($"phase {p} at {DateTime.UtcNow:HH:mm:ss.fff}Z"); }

    static (long Ws, long Priv, long Video, long Tex, long Buf) Sample()
    {
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        me.Refresh();
        return (me.WorkingSet64, me.PrivateMemorySize64,
            (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed),
            (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TextureMemUsed),
            (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.BufferMemUsed));
    }

    static string Mb(long b) => $"{b / (1024.0 * 1024):0}";
    string Line(string label, (long Ws, long Priv, long Video, long Tex, long Buf) s) =>
        $"{label}: editor working set {Mb(s.Ws)} MB, private {Mb(s.Priv)} MB, Godot video memory {Mb(s.Video)} MB (textures {Mb(s.Tex)}, buffers {Mb(s.Buf)})";

    string ViewSizes() => string.Join(" ", Enumerable.Range(0, 4).Select(i => EditorInterface.Singleton.GetEditorViewport3D(i)).Where(v => v is not null).Select(v => $"{v!.Size.X}x{v.Size.Y}/{v.RenderTargetUpdateMode}"));

    public async Task Run()
    {
        _out = Arg("--mm-out", Path.Combine(Path.GetTempPath(), "mm-mem-" + System.Environment.ProcessId));
        Directory.CreateDirectory(_out);
        bool old = MapmakerPlugin.OldPlayMemory;
        int bots = int.TryParse(Arg("--mm-mem-bots", PlaytestMemory.DefaultBotsPerSide.ToString()), out var b) ? b : PlaytestMemory.DefaultBotsPerSide;
        int seconds = int.TryParse(Arg("--mm-mem-seconds", "60"), out var sec) ? sec : 60;
        Log($"run: {(old ? "before (--mm-mem-old: editor left as it was)" : "after (views paused, caches dropped)")}, {bots} bot(s) a side, {seconds} s of play; renderer {RenderingServer.GetVideoAdapterName()}, display {DisplayServer.GetName()}");
        try
        {
            string lib = Arg("--mm-lib", Path.Combine(Path.GetTempPath(), "mm-mem-lib-" + System.Environment.ProcessId));
            MapHost.Library = new MapLibrary(lib);
            var dock = plugin.Dock!;
            await Frames(30);
            Phase("new-map");
            await dock.TestNewFromLayout("Mem Arena", "arena");
            await Frames(10);
            string? path = plugin.Session?.Path;
            Check(path is not null && File.Exists(path), $"new map from the arena layout saved ({plugin.Session?.Document.Objects.Count} objects)");
            if (path is null) return;
            await Seconds(8);   // the view drawn and settled, the check landed
            Phase("idle");
            var idle = Sample();
            Log(Line("idle (map open, no play test)", idle));
            Log($"views: {ViewSizes()}");

            if (Flag("--mm-mem-warn"))
            {
                // the dialog the Play test button shows after its file dialog, with the free memory faked low (--mm-mem-free-mb)
                var (phys, commit) = MapmakerPlugin.FreeMemory();
                dock.TestPickPlayFile(path);
                await Frames(30);
                var dlg = dock.LowMemoryDialogControl;
                Check(dlg is not null && dlg.Visible && dlg.DialogText.Contains("memory free") && !plugin.PlayRunning,
                    $"the low-memory dialog is up and no play test started (free {Mb(phys)} MB / commit {Mb(commit)} MB, needs {Mb(PlaytestMemory.NeededBytes(bots))} MB): \"{dlg?.DialogText}\"");
                if (Thumbnails.CanRender)
                {
                    // the editor draws dialogs in their own window: the dialog's picture is its own viewport's
                    if (dlg is not null) dlg.GetTexture().GetImage().SavePng(Path.Combine(_out, "low-memory-warning.png"));
                    Tree.Root.GetTexture().GetImage().SavePng(Path.Combine(_out, "low-memory-editor.png"));
                    Log("shot low-memory-warning.png (the dialog) and low-memory-editor.png (the editor behind it)");
                }
                dlg?.GetCancelButton().EmitSignal(BaseButton.SignalName.Pressed);
                await Frames(10);
                Check(dlg is null || !dlg.Visible, "Cancel closes the dialog without starting a play test" + (plugin.PlayRunning ? " (but one is running)" : ""));
            }

            Phase("play");
            string? err = dock.TestPlay(path, "annihilation", bots, "marines", ["-NoBuild", "-Headless", "-Seconds", seconds.ToString()]);
            Check(err is null, "play test started" + (err is null ? "" : ": " + err));
            if (err is not null) return;
            // On the owner's desktop the game window takes the focus when it opens; on the private test desktop no window takes it, so the test says so (the same code path).
            if (!old) plugin.TestEditorFocus(false);
            await Seconds(1);
            var peak = Sample();
            bool sawPaused = false, roundTrip = false;
            string pausedSizes = "";
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (plugin.PlayRunning && watch.Elapsed.TotalSeconds < seconds + 150)
            {
                await Seconds(1);
                if (!old && !roundTrip && watch.Elapsed.TotalSeconds > 50 && plugin.PlayRunning)
                {
                    // clicking back into the editor during the play test brings the views back; going back to the game pauses them again
                    roundTrip = true;
                    Phase("focus");
                    plugin.TestEditorFocus(true);
                    await Frames(10);
                    string shown = ViewSizes();
                    Check(!plugin.ViewsPaused && !shown.Contains("2x2"), $"the editor in front during the play test: views back ({shown})");
                    plugin.TestEditorFocus(false);
                    await Seconds(1);   // one draw at 2 x 2, then the views stop (PauseViews)
                    Check(plugin.ViewsPaused && ViewSizes().Contains("2x2/Disabled"), $"the game in front again: views paused ({ViewSizes()})");
                    await Seconds(3);   // the renderer frees the buffers it reallocated
                    Phase("play");
                    continue;
                }
                var s = Sample();
                if (!old && !plugin.ViewsPaused) continue;   // the peak of the paused state only
                peak = (Math.Max(peak.Ws, s.Ws), Math.Max(peak.Priv, s.Priv), Math.Max(peak.Video, s.Video), Math.Max(peak.Tex, s.Tex), Math.Max(peak.Buf, s.Buf));
                if (plugin.ViewsPaused && !sawPaused) { sawPaused = true; pausedSizes = ViewSizes(); Log($"views during the play test: {pausedSizes}"); }
                if ((int)watch.Elapsed.TotalSeconds % 10 == 0) Log(Line($"play +{watch.Elapsed.TotalSeconds:0} s ({plugin.PlayStatus})", s));
            }
            Check(!plugin.PlayRunning, $"the play test ended by itself after {watch.Elapsed.TotalSeconds:0} s; status: {plugin.PlayStatus}");
            Log(Line("during the play test (peak)", peak));
            if (old) Check(!sawPaused, "--mm-mem-old: the views were left alone");
            else Check(sawPaused && pausedSizes.Contains("2x2/Disabled"), $"the 3D views were paused during the play test ({pausedSizes})");

            Phase("after");
            await Seconds(5);
            var after = Sample();
            Log(Line("after the play test", after));
            string sizes = ViewSizes();
            Check(!plugin.ViewsPaused && !plugin.PlayMemorySaving && !sizes.Contains("2x2"), $"the views are back after the play test ({sizes})");
            Check(plugin.Compiled(wait: true) is not null && plugin.Session?.Path == path, "the map is still open and compiles after the play test");
        }
        catch (Exception e)
        {
            Check(false, "exception: " + e);
        }
        finally
        {
            Phase("done");
            string result = _failed ? "MEM RESULT FAIL" : "MEM RESULT PASS";
            Log(result);
            Tree.Quit(_failed ? 1 : 0);
        }
    }
}
