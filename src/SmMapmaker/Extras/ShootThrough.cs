using System.Text.Json.Nodes;

namespace SmMapmaker;

/// <summary>
/// Shoot-through objects (mapmaker-cover-mark-1210, added content; docs/mapmaker.md "Shoot-through objects"; owner 2026-12-10: "the user can simply select an object or group of objects and press
/// a button or keybind to make them eligible for penetration"). Any solid object can carry the mark (<see cref="MapObject.ShootThrough"/>): an SM1 placement, an imported model, a prefab instance
/// (as a whole), a block, ramp, column or the solid invisible wall. The compiler turns each marked object's own triangles into one prop (<see cref="CustomMap"/>), which players and ordinary shots
/// meet exactly as before and which the three piercing shots pass for one crate's cost (<c>SmSim.CollisionProp.WholeObject</c>). The rules the editor and <c>set-shoot-through</c> share live here.
/// </summary>
public static class ShootThrough
{
    /// <summary>The operation's name: <c>set-shoot-through {ids: [...], on: true|false}</c>.</summary>
    public const string OpName = "set-shoot-through";

    /// <summary>
    /// Why <paramref name="o"/> can never be shoot-through, in plain words for the status line ("a spawn area has nothing for shots to meet"), or null when it can. Pieces that are not solid have
    /// nothing for shots to meet (a mark there would do nothing, owner 2026-12-10); the orange cover box is shoot-through already; an empty group draws nothing (the editor marks what is in it).
    /// Size is never a reason (owner 2026-12-10: "mark anything", floors included).
    /// </summary>
    public static string? WhyNot(MapObject o)
    {
        if (o.Piece is { } p)
        {
            if (p.Kind == PieceKind.Cover) return "it is an orange cover box, which is shoot-through already";
            if (p.Kind == PieceKind.MoveWall) return "an invisible wall (players only) lets every shot through already";
            if (PieceKind.Find(p.Kind) is not { Solid: true }) return $"a {(PieceKind.Find(p.Kind)?.Label ?? p.Kind).ToLowerInvariant()} has nothing for shots to meet";
            return null;
        }
        if (o.Asset is null && o.Prefab is null) return "it is a group with nothing of its own to shoot through (its objects can be marked)";
        return null;
    }

    public static bool CanMark(MapObject o) => WhyNot(o) is null;

    /// <summary>
    /// What Shift+C or the dock's button acts on for a selection: every selected object and everything below it (a selected group or parent covers its children), in document order without
    /// repeats. <see cref="Selection.Targets"/>: the ones that can carry the mark; <see cref="Selection.Skipped"/>: the others with their reason (empty groups are left out silently: they only hold).
    /// </summary>
    public static Selection Expand(MapDocument doc, IEnumerable<string> ids)
    {
        var wanted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in ids)
        {
            if (doc.Find(id) is null) continue;
            foreach (var o in doc.Subtree(id)) wanted.Add(o.Id);
        }
        var targets = new List<MapObject>();
        var skipped = new List<(MapObject Object, string Reason)>();
        foreach (var o in doc.Objects)
        {
            if (!wanted.Contains(o.Id)) continue;
            if (WhyNot(o) is not { } why) targets.Add(o);
            else if (o.Piece is not null) skipped.Add((o, why));
        }
        return new Selection(targets, skipped);
    }

    /// <summary>A selection as Shift+C sees it.</summary>
    public sealed record Selection(IReadOnlyList<MapObject> Targets, IReadOnlyList<(MapObject Object, string Reason)> Skipped)
    {
        public int Marked => Targets.Count(t => t.ShootThrough);
        /// <summary>What the key does: a selection with any unmarked object marks them all; one whose objects are all marked unmarks them all (owner 2026-12-10).</summary>
        public bool TurnsOn => Targets.Any(t => !t.ShootThrough);
        public bool Empty => Targets.Count == 0;
    }

    /// <summary>The operation that applies the key to <paramref name="selection"/> (null when nothing in it can be marked).</summary>
    public static JsonObject? Op(Selection selection) => selection.Empty ? null : new JsonObject
    {
        ["op"] = OpName, ["ids"] = new JsonArray(selection.Targets.Select(t => (JsonNode)JsonValue.Create(t.Id)!).ToArray()), ["on"] = selection.TurnsOn,
    };

    /// <summary>The map's totals for the dock's last line: marked objects and orange cover boxes.</summary>
    public static (int Marked, int CoverBoxes) Totals(MapDocument doc) =>
        (doc.Objects.Count(o => o.ShootThrough), doc.Objects.Count(o => o.Piece?.Kind == PieceKind.Cover));

    /// <summary>Whether the document has any shoot-through object (the map then needs compiler version 8 and file format 5).</summary>
    public static bool Any(MapDocument doc) => doc.Objects.Any(o => o.ShootThrough);

    /// <summary>"Ruin wall_o2, Crate_o3 +2 more": up to <paramref name="max"/> names, then a count (the status line).</summary>
    public static string Names(IEnumerable<MapObject> objects, int max = 3)
    {
        var list = objects.ToList();
        var shown = string.Join(", ", list.Take(max).Select(o => o.Name.Length > 0 ? o.Name : o.Id));
        return list.Count > max ? $"{shown} +{list.Count - max} more" : shown;
    }

    /// <summary>
    /// The status line after the key or the button (mockup 1: "Shoot-through on: Ruin wall_o2, Crate_o3. Ctrl+Z undoes."), with the skipped objects and why. <paramref name="applied"/> false: nothing
    /// in the selection could be marked.
    /// </summary>
    public static string Status(Selection selection, bool applied)
    {
        string skipped = selection.Skipped.Count == 0 ? ""
            : selection.Skipped.Count == 1 ? $" Skipped {Names([selection.Skipped[0].Object])}: {selection.Skipped[0].Reason}."
            : $" Skipped {selection.Skipped.Count} that have nothing for shots to meet ({Names(selection.Skipped.Select(s => s.Object))}).";
        if (!applied)
            return selection.Skipped.Count == 0 ? "Select objects, then press Shift+C over the 3D view or use the button on the Object tab."
                : "Nothing to mark shoot-through." + skipped;
        return $"Shoot-through {(selection.TurnsOn ? "on" : "off")}: {Names(selection.Targets)}. Ctrl+Z undoes." + skipped;
    }
}
