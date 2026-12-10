using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;
using SmMapmaker;
using Num = System.Numerics;

namespace SmMapmakerEditor;

/// <summary>
/// Test aid (agents, never the owner's editor): <c>godot.cmd [--windowed] --editor --path mapmaker -- --mm-cover --mm-out &lt;dir&gt; --mm-lib &lt;dir&gt;</c> (set SM_MAPMAKER_CONTROL to a scratch
/// folder), mapmaker-cover-mark-1210: Shift+C through the editor's input marks a selection shoot-through and takes the mark off, mixed selections mark all, markers are skipped with the reason,
/// a focused text field, freelook and Edit mode keep the key, Ctrl+Z and redo, save and reopen, Ctrl+D, a group's members, a prefab made of a marked object, the dock's section texts, the orange
/// outline (edge counts, depth test, follows the node, hidden in Edit mode), and a scan of Godot's editor menus for another Shift+C. Windowed it saves stills of the editor, the dock section and the
/// outline. cover-result.txt; prints <c>COVER RESULT PASS|FAIL</c>.
/// </summary>
public sealed class CoverTest(MapmakerPlugin plugin)
{
    public static bool Wanted => OS.GetCmdlineUserArgs().Contains("--mm-cover");
    static string Arg(string name, string fallback) { var a = OS.GetCmdlineUserArgs(); int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : fallback; }
    SceneTree Tree => (SceneTree)Engine.GetMainLoop();
    async Task Frames(int n) { for (int i = 0; i < n; i++) await plugin.ToSignal(Tree, SceneTree.SignalName.ProcessFrame); }
    bool _failed;
    readonly List<string> _lines = [];
    string _out = "";
    void Check(bool ok, string what) { var line = $"COVER {(ok ? "ok  " : "FAIL")} {what}"; GD.Print(line); _lines.Add(line); if (!ok) _failed = true; }
    void Note(string what) { var line = "COVER note " + what; GD.Print(line); _lines.Add(line); }

    MapDocument Doc => plugin.Session!.Document;
    bool Marked(string id) => Doc.Find(id)?.ShootThrough == true;

    /// <summary>Waits until the decoration (the imported wall) is compiled and the outlines are redrawn from it (the background build lands a moment after an edit that changes it).</summary>
    async Task Settle()
    {
        await Frames(3);
        for (int i = 0; i < 240 && (plugin.DecorPending || plugin.Checking || plugin.ShootOutlinesPending); i++) await Frames(5);
        await Frames(6);
    }

    static InputEventKey ShiftC(bool pressed = true, bool echo = false) => new() { Keycode = Key.C, PhysicalKeycode = Key.C, ShiftPressed = true, Pressed = pressed, Echo = echo };

    /// <summary>Shift+C through the window, as a key press reaches the editor (then its release).</summary>
    async Task PressShiftC()
    {
        Tree.Root.PushInput(ShiftC());
        await Frames(2);
        Tree.Root.PushInput(ShiftC(pressed: false));
        await Frames(3);
    }

    string Place(string name, JsonObject piece, Num.Vector3 at, Num.Vector3 scale, float yaw = 0f)
    {
        var r = plugin.Do("Place " + name, MapmakerPlugin.Op("place", ("piece", piece), ("name", name),
            ("transform", new JsonObject { ["position"] = MapmakerPlugin.Vec(at), ["rotation"] = MapmakerPlugin.Vec(new Num.Vector3(0, 0, yaw)), ["scale"] = MapmakerPlugin.Vec(scale) })));
        Check(r.Ok && r.Created.Count == 1, $"placed {name}");
        return r.Created.FirstOrDefault() ?? "";
    }

    static JsonObject Piece(string kind, string? side = null) { var o = new JsonObject { ["kind"] = kind }; if (side is not null) o["side"] = side; return o; }

    /// <summary>An L-shaped ruin wall as a glTF (glTF frame, Y up): a long low wall and a taller side wing, two boxes sharing no faces; its own triangles are what the outline follows.</summary>
    string WriteRuinWall()
    {
        var boxes = new (Num.Vector3 Lo, Num.Vector3 Hi)[] { (new(-3f, 0f, -0.4f), new(2.2f, 2.4f, 0.4f)), (new(2.2f, 0f, -0.4f), new(3f, 3.2f, 2.6f)), (new(-1.2f, 2.4f, -0.4f), new(0.6f, 3f, 0.4f)) };
        var pos = new List<float>(); var idx = new List<ushort>();
        ushort[] tri = [0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5];
        foreach (var (lo, hi) in boxes)
        {
            ushort first = (ushort)(pos.Count / 3);
            for (int i = 0; i < 8; i++) { pos.Add((i & 1) == 0 ? lo.X : hi.X); pos.Add((i & 2) == 0 ? lo.Y : hi.Y); pos.Add((i & 4) == 0 ? lo.Z : hi.Z); }
            foreach (var t in tri) idx.Add((ushort)(first + t));
        }
        var bytes = new byte[pos.Count * 4 + idx.Count * 2 + 2];
        Buffer.BlockCopy(pos.ToArray(), 0, bytes, 0, pos.Count * 4);
        Buffer.BlockCopy(idx.ToArray(), 0, bytes, pos.Count * 4, idx.Count * 2);
        int vlen = pos.Count * 4, ilen = idx.Count * 2;
        string path = Path.Combine(_out, "ruin-wall.gltf");
        File.WriteAllText(path, "{\"asset\":{\"version\":\"2.0\"},\"scene\":0,\"scenes\":[{\"nodes\":[0]}],\"nodes\":[{\"mesh\":0}],\"meshes\":[{\"primitives\":[{\"attributes\":{\"POSITION\":0},\"indices\":1}]}],"
            + $"\"accessors\":[{{\"bufferView\":0,\"componentType\":5126,\"count\":{pos.Count / 3},\"type\":\"VEC3\",\"min\":[-3,0,-0.4],\"max\":[3,3.2,2.6]}},{{\"bufferView\":1,\"componentType\":5123,\"count\":{idx.Count},\"type\":\"SCALAR\"}}],"
            + $"\"bufferViews\":[{{\"buffer\":0,\"byteLength\":{vlen}}},{{\"buffer\":0,\"byteOffset\":{vlen},\"byteLength\":{ilen}}}],"
            + $"\"buffers\":[{{\"byteLength\":{bytes.Length},\"uri\":\"data:application/octet-stream;base64,{Convert.ToBase64String(bytes)}\"}}]}}");
        return path;
    }

    void Shot(string name, Rect2? crop = null)
    {
        if (!Thumbnails.CanRender) { Note($"shot {name}: headless, skipped"); return; }
        var img = Tree.Root.GetTexture().GetImage();
        if (crop is { } r) img = img.GetRegion(new Rect2I((Vector2I)r.Position, (Vector2I)r.Size));
        var path = Path.Combine(_out, name + ".png");
        img.SavePng(path);
        Note("shot " + path);
    }

    void ViewShot(string name)
    {
        if (!Thumbnails.CanRender || plugin.Viewport3D is not { } vp) { Note($"shot {name}: headless, skipped"); return; }
        var path = Path.Combine(_out, name + ".png");
        vp.GetTexture().GetImage().SavePng(path);
        Note("shot " + path);
    }

    public async Task Run()
    {
        try
        {
            _out = Arg("--mm-out", Path.Combine(Path.GetTempPath(), "mm-cover-" + System.Environment.ProcessId));
            Directory.CreateDirectory(_out);
            await Frames(30);
            for (int wait = 0; MapHost.Root is null; wait++) { plugin.EnsureSceneRoot(); await Frames(20); if (wait > 60) break; }
            MapHost.Library = new MapLibrary(Arg("--mm-lib", Path.Combine(Path.GetTempPath(), "mm-cover-lib-" + System.Environment.ProcessId)));
            var dock = plugin.Dock!;
            plugin.NewMap("shoot-through-demo");
            await Frames(5);
            ScanShortcuts();

            // The scene of mockups 1 and 3: a floor, a ruin wall (an imported L-shaped model), two crates, a column, a ramp and a spawn area.
            string floor = Place("Floor", Piece("box"), new(0, 0, -1), new(40, 40, 1));
            var imp = plugin.Do("Import asset", MapmakerPlugin.Op("import-asset", ("path", WriteRuinWall()), ("id", "ruin-wall"), ("name", "Ruin wall")));
            Check(imp.Ok, "imported the L-shaped ruin wall model (" + string.Join("; ", imp.Errors.Select(e => e.Message)) + ")");
            var wallPut = plugin.PlaceAt(new LibraryItem(LibraryKind.Asset, "ruin-wall", "Ruin wall"), new Vector3(-5, 6, 0));   // a document-frame point (Z up)
            string wall = wallPut.Created.FirstOrDefault() ?? "";
            Check(wallPut.Ok && wall.Length > 0, "placed the ruin wall");
            string crate = Place("Crate", Piece("box"), new(3, 4, 0), new(3f, 1.2f, 1.5f), 15f);
            string crateB = Place("Crate", Piece("box"), new(7.5f, 6, 0), new(3f, 1.2f, 1.5f), -10f);
            string column = Place("Column", Piece("column"), new(-1, 12, 0), new(1.5f, 1.5f, 4f));
            string spawn = Place("Marine spawn area", Piece("spawn-area", "marines"), new(0, -12, 0), new(10, 10, 3));
            await Settle();   // the wall's decoration compiles once in the background; toggling a mark never rebuilds it

            // ---- the key ----
            plugin.ShootKeysAnywhere = true;   // a test window's mouse is not over the 3D view
            plugin.Select([wall, crate]);
            await Frames(3);
            dock.ShowTab((int)DockTab.Object);
            await Frames(3);
            Check(dock.ShootStateText == "None of the 2 selected objects is shoot-through." && dock.ShootButtonText == "Make all 2 shoot-through" && !dock.ShootButtonDisabled,
                $"dock: two unmarked selected ('{dock.ShootStateText}' / '{dock.ShootButtonText}')");
            await PressShiftC();
            bool realKey = Marked(wall) && Marked(crate);
            if (!realKey)
            {
                Note("Shift+C pushed through the window did not reach the plugin's _Input here; the same handler is driven directly");
                plugin.TestObjectKey(ShiftC());
                await Frames(3);
            }
            Check(Marked(wall) && Marked(crate) && !Marked(crateB), $"Shift+C marks both selected objects ({(realKey ? "through the window's input" : "through the handler")})");
            Check(plugin.Status.StartsWith($"Shoot-through on: Ruin wall_{wall}, Crate_{crate}. Ctrl+Z undoes."), $"status line: '{plugin.Status}'");
            Check(dock.ShootStateText == "Both selected objects are shoot-through." && dock.ShootButtonText == "Remove shoot-through", $"dock: both marked ('{dock.ShootStateText}' / '{dock.ShootButtonText}')");
            Check(dock.ShootMapText == "In this map: 2 shoot-through objects.", $"dock map line: '{dock.ShootMapText}'");
            Check(Doc.ToJson().Contains("\"formatVersion\": 5"), "the map is format 5 once marked");
            await Settle();
            var (wallEdges, wallShown) = plugin.ShootOutline(wall);
            var (crateEdges, crateShown) = plugin.ShootOutline(crate);
            Check(crateEdges == 12 && crateShown, $"the crate's outline: its 12 box edges ({crateEdges}, shown {crateShown})");
            Check(wallEdges > 12 && wallShown, $"the ruin wall's outline follows its own L shape ({wallEdges} edges)");
            Check(plugin.ShootOutline(crateB).Edges < 0, "the unmarked crate has no outline");
            Check(MapmakerPlugin.OutlineMaterialForTest is ShaderMaterial { Shader: { } sh } && !sh.Code.Contains("depth_test_disabled") && sh.Code.Contains("unshaded"), "the outline is unshaded and depth-tested (hidden behind geometry)");

            // a held key's repeats do not toggle again
            plugin.TestObjectKey(ShiftC(echo: true));
            Check(Marked(wall) && Marked(crate), "a held Shift+C's repeats change nothing");

            // all marked: the key unmarks; mixed: marks all
            await PressShiftC(); if (!realKey) { plugin.TestObjectKey(ShiftC()); await Frames(3); }
            Check(!Marked(wall) && !Marked(crate), "Shift+C on an all-marked selection takes the mark off");
            Check(plugin.ShootOutline(wall).Edges < 0 && plugin.ShootOutline(crate).Edges < 0, "their outlines are gone");
            plugin.Select([crate]); await Frames(2);
            dock.TestPressShootButton(); await Frames(3);
            Check(Marked(crate) && dock.ShootStateText == "The selected object is shoot-through.", "the dock's button marks the selection");
            plugin.Select([wall, crate, crateB]); await Frames(2);
            Check(dock.ShootStateText == "1 of 3 selected objects is shoot-through." && dock.ShootButtonText == "Make all 3 shoot-through", $"dock: mixed ('{dock.ShootStateText}' / '{dock.ShootButtonText}')");
            await PressShiftC(); if (!realKey) { plugin.TestObjectKey(ShiftC()); await Frames(3); }
            Check(Marked(wall) && Marked(crate) && Marked(crateB), "Shift+C on a mixed selection marks all");

            // undo and redo (the editor's own history, as Ctrl+Z and Ctrl+Shift+Z)
            var ur = plugin.History;
            var history = ur.GetHistoryUndoRedo(ur.GetObjectHistoryId(MapHost.Root!));
            history.Undo(); await Settle();
            Check(Marked(crate) && !Marked(wall) && !Marked(crateB), "Ctrl+Z undoes the last toggle in one step");
            Check(plugin.ShootOutline(wall).Edges < 0 && plugin.ShootOutline(crate).Edges == 12, "the undo takes the outlines it marked away");
            history.Redo(); await Settle();
            Check(Marked(wall) && Marked(crate) && Marked(crateB), "Ctrl+Shift+Z redoes it");
            Check(plugin.ShootOutline(crateB).Edges == 12, "the redo brings the outline back");

            // markers are skipped with the reason; a floor can be marked (owner: "mark anything")
            plugin.Select([spawn]); await Frames(2);
            string before = Doc.ToJson();
            await PressShiftC(); if (!realKey) { plugin.TestObjectKey(ShiftC()); await Frames(3); }
            Check(Doc.ToJson() == before && plugin.Status.Contains("nothing for shots to meet"), $"a spawn area is skipped with the reason ('{plugin.Status}')");
            Check(dock.ShootButtonDisabled && dock.ShootStateText.Contains("cannot be: a spawn area has nothing for shots to meet"), $"dock: the button is off for a spawn area ('{dock.ShootStateText}')");
            plugin.Select([floor, spawn]); await Frames(2);
            plugin.TestObjectKey(ShiftC()); await Frames(3);
            Check(Marked(floor) && !Marked(spawn) && plugin.Status.Contains("Skipped Marine spawn area"), $"floor marked, spawn area skipped in one press ('{plugin.Status}')");
            history.Undo(); await Frames(4);
            Check(!Marked(floor), "and undone");

            // the hidden warning (review S4): a hidden marked block still collides, so no warning; a hidden marked model has no collision, so the dock warns
            var hideCrate = plugin.Do("Visibility", MapmakerPlugin.Op("set-visible", ("id", crate), ("visible", false)));
            plugin.Select([crate]); await Frames(3);
            Check(hideCrate.Ok && dock.ShootWarningText == "", $"a hidden marked block gives no warning: it still collides ('{dock.ShootWarningText}')");
            var hideWall = plugin.Do("Visibility", MapmakerPlugin.Op("set-visible", ("id", wall), ("visible", false)));
            plugin.Select([crate, wall]); await Frames(3);
            Check(hideWall.Ok && dock.ShootWarningText == $"Ruin wall_{wall} is hidden, so the mark does nothing until it is shown.", $"a hidden marked model is warned about ('{dock.ShootWarningText}')");
            history.Undo(); history.Undo(); await Settle();
            Check(Doc.Find(wall)!.Visible && Doc.Find(crate)!.Visible && Marked(wall) && Marked(crate), "both shown again by two undos, still marked");

            // the keyboard in a text field, freelook, nothing selected
            plugin.Select([column]); await Frames(2);
            dock.TestFocusName(true); await Frames(2);
            before = Doc.ToJson();
            Check(!plugin.TestObjectKey(ShiftC()) && Doc.ToJson() == before, "typing in the Name field keeps Shift+C (no toggle)");
            dock.TestFocusName(false); await Frames(2);
            plugin.FreelookForTest = true;
            Check(!plugin.TestObjectKey(ShiftC()) && Doc.ToJson() == before, "freelook keeps Shift+C");
            plugin.FreelookForTest = false;
            plugin.Select([]); await Frames(2);
            Check(dock.ShootStateText == "Select objects, then press Shift+C over the 3D view or use this button." && dock.ShootButtonDisabled, "dock: nothing selected");

            // Edit mode: the key says why it does nothing; the outline hides on the object being reshaped
            plugin.Select([crate]); await Frames(2);
            if (plugin.SetEditMode(true))
            {
                await Frames(4);
                Check(plugin.HandleEditKey(ShiftC()) && plugin.Status == "Shoot-through marks whole objects: press Tab for Object mode." && Marked(crate), $"Edit mode refuses with its message ('{plugin.Status}')");
                Check(!plugin.ShootOutline(crate).Shown && plugin.ShootOutline(wall).Shown, "the outline hides on the object in Edit mode, others keep theirs");
                plugin.SetEditMode(false); await Frames(4);
                Check(plugin.ShootOutline(crate).Shown, "and comes back in Object mode");
            }
            else Check(false, "Edit mode did not start for a block");

            // the outline rides on the node during a gizmo drag, and is redrawn at the stored place after it
            var node = plugin.NodeOf(crateB)!;
            var from = node.Position;
            ur.CreateAction("Gizmo move", UndoRedo.MergeMode.Disable, MapHost.Root);
            ur.AddDoProperty(node, Node3D.PropertyName.Position, from + new Vector3(2, 0, 0));
            ur.AddUndoProperty(node, Node3D.PropertyName.Position, from);
            ur.CommitAction();
            await Settle();
            var holder = node.FindChild("ShootThroughOutline", false, false) as Node3D;
            Check(holder is not null && plugin.ShootOutline(crateB) is { Edges: 12, Shown: true } && MathF.Abs(Doc.Get(crateB).Transform.Position.X - 9.5f) < 1e-3f, "after a gizmo move the outline is on the moved crate");

            // Ctrl+D keeps the mark; a group's members; a prefab of a marked object
            plugin.Select([crate]); await Frames(2);
            var dup = plugin.DuplicateSelected(); await Settle();
            Check(dup.Ok && dup.Created.Count == 1 && Marked(dup.Created[0]) && plugin.ShootOutline(dup.Created[0]).Edges == 12, "Ctrl+D copies the mark and the copy has its outline");
            history.Undo(); await Settle();
            plugin.Select([wall, column]);
            Check(plugin.GroupSelected("Pair").Ok, "grouped the wall and the column");
            plugin.SelectMembers([Doc.Groups.Last().Id]); await Frames(2);
            Check(plugin.SelectedIds().Count() == 2 && dock.ShootStateText == "1 of 2 selected objects is shoot-through.", $"selecting the group selects its members ('{dock.ShootStateText}')");
            plugin.TestObjectKey(ShiftC()); await Frames(3);
            Check(Marked(wall) && Marked(column), "Shift+C on a group marks every member");
            int wallOutline = plugin.ShootOutline(wall).Edges;
            plugin.Select([wall]); await Frames(2);   // prefabs are made of models, SM1 pieces and prefabs (pieces stay pieces)
            var pre = dock.DoGroupToPrefab("Ruin piece", "ruin-piece"); await Frames(6);
            Check(pre is { Ok: true } && pre.Created.Count == 1 && Marked(pre.Created[0]) && plugin.Status.Contains("whole prefab is shoot-through"), $"a prefab of a marked wall is one marked instance ('{plugin.Status}')");
            await Settle();
            Check(pre is { Ok: true } && pre.Created.Count == 1 && plugin.ShootOutline(pre.Created[0]).Edges == wallOutline, $"the prefab instance has the wall's outline ({(pre?.Created.Count > 0 ? plugin.ShootOutline(pre.Created[0]).Edges : -1)} of {wallOutline} edges)");
            history.Undo(); await Settle();   // back to the wall for the pictures

            // save and reopen
            string file = Path.Combine(_out, "shoot-through-demo.smmap");
            Check(plugin.SaveMap(file), "saved");
            var marks = Doc.Objects.Where(o => o.ShootThrough).Select(o => o.Id).OrderBy(x => x).ToList();
            plugin.OpenMap(file); await Settle();
            Check(Doc.Objects.Where(o => o.ShootThrough).Select(o => o.Id).OrderBy(x => x).SequenceEqual(marks) && MapUpgrade.VersionOfFile(file) == 5, $"reopened: the same objects are marked ({string.Join(",", marks)}), file format 5");
            Check(plugin.ShootOutline(crate).Edges == 12 && plugin.ShootOutline(wall).Edges > 12, "reopened: the outlines are drawn again");

            // ---- the pictures (mockup 1: the editor with the dock section; mockup 3: the outline beside an unmarked crate) ----
            // the state of mockup 1: crate B unmarked, the wall and crate A marked, all three selected
            plugin.Select([crateB]); await Frames(2);
            if (Marked(crateB)) { plugin.TestObjectKey(ShiftC()); await Frames(3); }
            if (Marked(column)) { plugin.Select([column]); await Frames(2); plugin.TestObjectKey(ShiftC()); await Frames(3); }
            await plugin.Frame3D(new Num.Vector3(-9, 2, -0.5f), new Num.Vector3(10, 8, 3.5f));
            await Frames(30);
            plugin.Select([wall, crate, crateB]);
            await Frames(3);
            dock.ShowTab((int)DockTab.Object);
            dock.TestScrollToShoot();
            await Frames(20);
            Check(dock.ShootStateText == "2 of 3 selected objects are shoot-through." && dock.ShootButtonText == "Make all 3 shoot-through", $"the picture's state: '{dock.ShootStateText}' / '{dock.ShootButtonText}'");
            plugin.SetStatus($"Shoot-through on: Ruin wall_{wall}, Crate_{crate}. Ctrl+Z undoes.");
            await Frames(5);
            Shot("cover-editor");
            if (Thumbnails.CanRender)
            {
                var r = dock.GetGlobalRect();
                Shot("cover-dock", r);
            }
            plugin.Select([]);
            await Frames(20);
            ViewShot("cover-outline");
            await plugin.Frame3D(new Num.Vector3(-8, 3, 0), new Num.Vector3(9, 8, 2.5f));
            await Frames(30);
            ViewShot("cover-outline-close");
        }
        catch (Exception e) { Check(false, "exception " + e); }
        var result = _failed ? "COVER RESULT FAIL" : "COVER RESULT PASS";
        GD.Print(result);
        _lines.Add(result);
        try { File.WriteAllLines(Path.Combine(_out, "cover-result.txt"), _lines); } catch (Exception) { }
        Tree.Quit(_failed ? 1 : 0);
    }

    /// <summary>
    /// Godot 4.7.2's own Shift+C (the brief: check once, fallback Shift+T): every shortcut on the editor's buttons and menu items is matched against Shift+C. Shortcuts the editor checks in code only
    /// (EditorSettings does not list them to plugins) are not seen here; Shift+C over the 3D view is used by the Mapmaker first (_Input) either way.
    /// </summary>
    void ScanShortcuts()
    {
        var probe = ShiftC();
        var hits = new List<string>();
        int scanned = 0;
        foreach (var n in EditorInterface.Singleton.GetBaseControl().FindChildren("*", "", true, false))
        {
            if (n is BaseButton { Shortcut: { } sc } bb) { scanned++; if (sc.MatchesEvent(probe)) hits.Add($"button '{bb.Name}' ({bb.TooltipText})"); }
            if (n is PopupMenu pm)
                for (int i = 0; i < pm.ItemCount; i++)
                    if (pm.GetItemShortcut(i) is { } s) { scanned++; if (s.MatchesEvent(probe)) hits.Add($"menu '{pm.GetItemText(i)}'"); }
        }
        var shiftT = new InputEventKey { Keycode = Key.T, PhysicalKeycode = Key.T, ShiftPressed = true, Pressed = true };
        var tHits = new List<string>();
        foreach (var n in EditorInterface.Singleton.GetBaseControl().FindChildren("*", "", true, false))
        {
            if (n is BaseButton { Shortcut: { } sc } bb && sc.MatchesEvent(shiftT)) tHits.Add($"button '{bb.Name}'");
            if (n is PopupMenu pm) for (int i = 0; i < pm.ItemCount; i++) if (pm.GetItemShortcut(i) is { } s && s.MatchesEvent(shiftT)) tHits.Add($"menu '{pm.GetItemText(i)}'");
        }
        Note($"Godot editor shortcuts scanned: {scanned}; on Shift+C: {(hits.Count == 0 ? "none" : string.Join(", ", hits))}; on Shift+T (the fallback): {(tHits.Count == 0 ? "none" : string.Join(", ", tHits))}");
        // the GridMap editor's Edit Z Axis is the one known user (GridMap nodes only: the key is left to it while one is selected); anything else is a conflict to report
        Check(hits.All(h => h == "menu 'Edit Z Axis'"), "no Godot editor menu or button uses Shift+C but the GridMap editor's Edit Z Axis (left to it while a GridMap is selected)");
    }
}
