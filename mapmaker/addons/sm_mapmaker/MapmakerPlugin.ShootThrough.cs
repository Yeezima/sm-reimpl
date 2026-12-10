using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmMapmaker;
using Num = System.Numerics;

namespace SmMapmakerEditor;

/// <summary>
/// Shoot-through objects in the editor (mapmaker-cover-mark-1210, added content; docs/mapmaker.md "Shoot-through objects"; mockups approved by the owner 2026-12-10): Shift+C over the 3D view or the
/// Mapmaker dock (or the Object tab's button) marks the selection shoot-through, or takes the mark off when every selected object carries it; one undo step. Each marked object gets a thin orange
/// outline of its own shape (editor only, hidden behind other geometry); the game looks the same.
/// </summary>
public partial class MapmakerPlugin
{
    /// <summary>
    /// The key: Shift+C (no Ctrl, Alt or Meta). In Godot 4.7.2's editor only the GridMap editor's "Edit Z Axis" uses it (found by the cover test's scan of every menu and button; Ctrl+Shift+C is the
    /// Scene dock's Copy Node Path), so the key is left to Godot while a GridMap node is selected. The fallback the owner named, Shift+T, would be this one line.
    /// </summary>
    public static bool IsShootThroughKey(InputEventKey k) => k is { Keycode: Key.C, ShiftPressed: true, CtrlPressed: false, AltPressed: false, MetaPressed: false };

    /// <summary>Test aid: Shift+C acts wherever the mouse is (a test window's mouse is not over the 3D view).</summary>
    public bool ShootKeysAnywhere { get; set; }

    /// <summary>The selection as Shift+C sees it (selected objects and everything below them; <see cref="ShootThrough.Expand"/>).</summary>
    public ShootThrough.Selection ShootSelection() => Session is null ? new ShootThrough.Selection([], []) : ShootThrough.Expand(Session.Document, SelectedIds());

    /// <summary>Shift+C and the dock's button: marks the selection or takes the mark off (one undo step), with the status line naming what changed and what was skipped and why.</summary>
    public OpResult? ToggleShootThrough()
    {
        if (Session is null) { SetStatus("No map is open: use New or Open first."); return null; }
        if (EditMode) { SetStatus("Shoot-through marks whole objects: press Tab for Object mode."); return null; }
        var selection = ShootSelection();
        if (ShootThrough.Op(selection) is not { } op) { SetStatus(ShootThrough.Status(selection, applied: false)); return null; }
        var r = Do(selection.TurnsOn ? "Shoot-through on" : "Shoot-through off", op);
        if (r.Ok)
        {
            SetStatus(ShootThrough.Status(selection, applied: true) + (r.Warnings.Count > 0 ? " " + string.Join(" ", r.Warnings) : ""));
            RefreshShootOutlines();   // the key's answer shows at once (one compile, which the check then reuses); other edits redraw on the check's beat
        }
        return r;
    }

    bool OverDock() => _dock is { } d && GodotObject.IsInstanceValid(d) && d.IsVisibleInTree() && d.GetGlobalRect().HasPoint(d.GetGlobalMousePosition());

    /// <summary>
    /// Shift+C in Object mode (from <see cref="_Input"/>): used when the mouse is over the 3D view or the Mapmaker dock, no text field has the keyboard (typing a capital C stays typing) and
    /// freelook is off; a held key's repeats are swallowed without toggling again. True when used.
    /// </summary>
    bool ShootThroughKey(InputEventKey key, bool overView)
    {
        if (!IsShootThroughKey(key)) return false;
        if (!(overView || ShootKeysAnywhere || OverDock()) || TextHasFocus() || FreelookActive()) return false;
        if (EditorInterface.Singleton.GetSelection().GetSelectedNodes().Any(n => n is GridMap)) return false;   // the GridMap editor's own Shift+C (Edit Z Axis)
        if (!key.Echo) ToggleShootThrough();
        GetViewport().SetInputAsHandled();
        return true;
    }

    /// <summary>Test aid: a key event through Object mode's handler, as <see cref="_Input"/> passes it (true when Shift+C was used).</summary>
    public bool TestObjectKey(InputEventKey key) => ShootThroughKey(key, false);

    // ---- the outline ----

    const string OutlineName = "ShootThroughOutline";
    /// <summary>The outline's colour: the orange of the Cover (shoot-through) piece (<see cref="PieceViews.Cover"/>).</summary>
    public static readonly Color OutlineColour = PieceViews.Cover;
    readonly Dictionary<string, (string Key, Node3D Node, int Edges)> _shootOutlines = new();
    CustomMap? _shootCompiled;
    string _shootEditKey = "";
    bool _shootQueued;

    /// <summary>Test aid: the outline of object <paramref name="id"/>: drawn edges, or -1 when it has none; and whether it is shown.</summary>
    public (int Edges, bool Shown) ShootOutline(string id) => _shootOutlines.TryGetValue(id, out var o) && GodotObject.IsInstanceValid(o.Node) ? (o.Edges, o.Node.Visible && o.Node.IsVisibleInTree()) : (-1, false);

    /// <summary>Test aid: the outline's material (its depth test is checked).</summary>
    public static Material OutlineMaterialForTest => OutlineMaterial;

    /// <summary>Test aid: an outline redraw is waiting for its moment.</summary>
    public bool ShootOutlinesPending => _shootQueued;

    /// <summary>
    /// Redraws the outlines a moment after an edit, on the check's beat (0.4 s; edits within it are one redraw, and the compile it needs is the one the check makes anyway: a held spin arrow or
    /// a stream of edits on a big imported map never compiles more often than before). A map with no mark and no outline does nothing here.
    /// </summary>
    void QueueShootOutlines()
    {
        if (_shootQueued || !IsInsideTree() || Session is null) return;
        if (_shootOutlines.Count == 0 && !ShootThrough.Any(Session.Document)) return;
        _shootQueued = true;
        GetTree().CreateTimer(0.4).Timeout += () => { _shootQueued = false; if (!_closing && GodotObject.IsInstanceValid(this)) RefreshShootOutlines(); };
    }

    /// <summary>Edit mode came on or off, or its objects changed: the outlines of the objects it reshapes hide (no compile).</summary>
    void ShootOutlinesForEditMode()
    {
        var editing = EditMode ? EditIds.ToHashSet() : new HashSet<string>();
        foreach (var (id, o) in _shootOutlines) if (GodotObject.IsInstanceValid(o.Node)) o.Node.Visible = !editing.Contains(id);
        _shootEditKey = EditMode ? string.Join(",", EditIds) : "";
    }

    /// <summary>
    /// Makes the outlines match the marks: one per marked object that has a shape here, drawn from the compiled map's prop (the triangles the shots meet), as a child of the object's node so a gizmo
    /// drag carries it. While the decoration is still compiling (an SM1 piece just marked), a marked piece of decoration keeps the outline it had. Hidden for the objects being edited in Edit mode.
    /// </summary>
    public void RefreshShootOutlines()
    {
        if (Session is null || MapHost.Root is null) { ClearShootOutlines(); return; }
        var doc = Session.Document;
        if (_shootOutlines.Count == 0 && !ShootThrough.Any(doc)) return;   // nothing marked, nothing drawn: no compile for it
        string editKey = EditMode ? string.Join(",", EditIds) : "";
        var map = Compiled();
        if (map is null) return;
        if (ReferenceEquals(map, _shootCompiled) && editKey == _shootEditKey && _shootOutlines.Values.All(o => GodotObject.IsInstanceValid(o.Node) && o.Node.IsInsideTree())) return;
        _shootCompiled = map; _shootEditKey = editKey;
        var editing = EditMode ? EditIds.ToHashSet() : new HashSet<string>();
        var seen = new HashSet<string>();
        var props = map.Content.Props.ToDictionary(p => p.Name, StringComparer.Ordinal);
        foreach (var (propName, id) in map.ShootThroughIds)
        {
            if (!props.TryGetValue(propName, out var prop) || doc.Find(id) is not { } o || !_nodes.TryGetValue(id, out var node) || !GodotObject.IsInstanceValid(node)) continue;
            seen.Add(id);
            Num.Matrix4x4 world;
            try { world = doc.World(id); } catch (MapException) { continue; }
            string key = OutlineKey(prop.Vertices, prop.Indices, world);
            if (!_shootOutlines.TryGetValue(id, out var have) || have.Key != key || !GodotObject.IsInstanceValid(have.Node) || have.Node.GetParent() != node)
            {
                if (_shootOutlines.TryGetValue(id, out var old) && GodotObject.IsInstanceValid(old.Node)) { old.Node.GetParent()?.RemoveChild(old.Node); old.Node.QueueFree(); }
                var (holder, edges) = BuildOutline(prop.Vertices, prop.Indices, world);
                node.AddChild(holder);   // no owner: never saved with the scene
                _shootOutlines[id] = (key, holder, edges);
                have = _shootOutlines[id];
            }
            have.Node.Visible = !editing.Contains(id);
        }
        foreach (var id in _shootOutlines.Keys.ToList())
        {
            if (seen.Contains(id)) continue;
            var o = doc.Find(id);
            // the decoration is still compiling: a marked SM1 piece, model or prefab keeps its outline until its prop lands
            bool waiting = DecorPending && o is { ShootThrough: true, Piece: null } && _nodes.TryGetValue(id, out var n) && GodotObject.IsInstanceValid(_shootOutlines[id].Node) && _shootOutlines[id].Node.GetParent() == n;
            if (waiting) { _shootOutlines[id].Node.Visible = !editing.Contains(id); continue; }
            if (GodotObject.IsInstanceValid(_shootOutlines[id].Node)) { _shootOutlines[id].Node.GetParent()?.RemoveChild(_shootOutlines[id].Node); _shootOutlines[id].Node.QueueFree(); }
            _shootOutlines.Remove(id);
        }
    }

    void ClearShootOutlines()
    {
        foreach (var (_, o) in _shootOutlines) if (GodotObject.IsInstanceValid(o.Node)) { o.Node.GetParent()?.RemoveChild(o.Node); o.Node.QueueFree(); }
        _shootOutlines.Clear();
        _shootCompiled = null;
    }

    /// <summary>What an outline was drawn from: the prop's triangles (FNV-1a of their bits) and the object's world matrix (the outline is stored in the object's own frame).</summary>
    static string OutlineKey(Num.Vector3[] vertices, int[] indices, Num.Matrix4x4 world)
    {
        ulong h = 1469598103934665603UL;
        void Add(uint x) { h = (h ^ x) * 1099511628211UL; }
        foreach (var v in vertices) { Add(BitConverter.SingleToUInt32Bits(v.X)); Add(BitConverter.SingleToUInt32Bits(v.Y)); Add(BitConverter.SingleToUInt32Bits(v.Z)); }
        foreach (int i in indices) Add((uint)i);
        return $"{h:X16}|{vertices.Length}|{indices.Length}|{world}";
    }

    /// <summary>The outline node: the prop's outline edges (<see cref="ShootThrough.OutlineEdges"/>, document frame) moved into the object's own frame, under a node whose basis turns Z up into Y up (as every content node).</summary>
    static (Node3D Holder, int Edges) BuildOutline(Num.Vector3[] vertices, int[] indices, Num.Matrix4x4 world)
    {
        var holder = new Node3D { Name = OutlineName, Basis = Frame.C };
        var edges = ShootThrough.OutlineEdges(vertices, indices);
        if (edges.Count == 0 || !Num.Matrix4x4.Invert(world, out var toLocal)) return (holder, 0);
        var lines = new ImmediateMesh();
        lines.SurfaceBegin(Mesh.PrimitiveType.Lines);
        foreach (var (a, b) in edges)
        {
            var la = Num.Vector3.Transform(a, toLocal); var lb = Num.Vector3.Transform(b, toLocal);
            lines.SurfaceAddVertex(new Vector3(la.X, la.Y, la.Z)); lines.SurfaceAddVertex(new Vector3(lb.X, lb.Y, lb.Z));
        }
        lines.SurfaceEnd();
        holder.AddChild(new MeshInstance3D { Name = "Lines", Mesh = lines, MaterialOverride = OutlineMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        return (holder, edges.Count);
    }

    static ShaderMaterial? _outlineMaterial;

    /// <summary>
    /// The outline's look: unshaded orange lines, 1 px (Godot's lines), depth-tested so they hide behind other geometry like any edge. Each line is drawn a hair toward the camera (its depth scaled by
    /// 1.004 in Godot's reversed depth: about 4 mm per metre of distance) so it is not lost in the faces it lies on.
    /// </summary>
    static ShaderMaterial OutlineMaterial
    {
        get
        {
            if (_outlineMaterial is not null && GodotObject.IsInstanceValid(_outlineMaterial)) return _outlineMaterial;
            var shader = new Shader
            {
                Code = """
                    shader_type spatial;
                    render_mode unshaded, cull_disabled, shadows_disabled, fog_disabled;
                    uniform vec4 outline_colour : source_color = vec4(1.0, 0.6, 0.15, 1.0);
                    void vertex() {
                        POSITION = PROJECTION_MATRIX * MODELVIEW_MATRIX * vec4(VERTEX, 1.0);
                        POSITION.z *= 1.004;
                    }
                    void fragment() { ALBEDO = outline_colour.rgb; }
                    """,
            };
            _outlineMaterial = new ShaderMaterial { Shader = shader };
            _outlineMaterial.SetShaderParameter("outline_colour", OutlineColour);
            return _outlineMaterial;
        }
    }
}
