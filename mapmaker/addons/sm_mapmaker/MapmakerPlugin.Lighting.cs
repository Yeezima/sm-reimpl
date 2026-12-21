using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Godot;
using SmMapmaker;

namespace SmMapmakerEditor;

/// <summary>
/// The map's lighting taken from its editor scene (mapmaker-custom-sky-1221, docs/mapmaker.md "Map lighting"): when the map is saved, a scene that holds a WorldEnvironment node gives the
/// map its environment settings and up to two directional lights (the sun: the one named "Sun", else the first that casts shadows, else the first; the fill: the next one), as the
/// <c>set-lighting</c> operation (one undo step, only when they changed). A scene without a WorldEnvironment leaves the map's lighting as it is, so a map is never given lighting by
/// accident. Values outside the game's ranges are clamped and the status line says which.
/// </summary>
public partial class MapmakerPlugin
{
    /// <summary>Puts the active scene's lighting into the open map before a save. Returns a note for the status line ("" when nothing was to do).</summary>
    string TakeSceneLighting()
    {
        if (Session is null || MapHost.Root is not { } root || !GodotObject.IsInstanceValid(root)) return "";
        var notes = new List<string>();
        if (SceneLighting(root, notes) is not { } node) return "";
        if (Session.Document.Look is not null) return " The scene's lighting was not saved: the map uses a Classic look, which brings its own.";
        MapLighting taken;
        try { taken = MapLighting.FromNode(node, "bad-op"); }
        catch (MapException e) { return $" The scene's lighting was not saved ({e.Message})."; }
        if (Session.Document.Lighting?.Canonical() == taken.Canonical()) return notes.Count > 0 ? " Lighting: " + string.Join("; ", notes) + "." : "";
        var r = Do("Lighting from the scene", Op("set-lighting", ("lighting", node)));
        if (!r.Ok) return " The scene's lighting was not saved: " + string.Join("; ", r.Errors.Select(e => e.Message));
        return " The scene's lighting is now the map's" + (notes.Count > 0 ? " (" + string.Join("; ", notes) + ")" : "") + ".";
    }

    /// <summary>The <c>lighting</c> object of the scene under <paramref name="root"/>, or null when the scene has no WorldEnvironment with an environment. Only nodes saved in the scene count.</summary>
    public static JsonObject? SceneLighting(Node root, List<string> notes)
    {
        WorldEnvironment? world = null;
        var lights = new List<DirectionalLight3D>();
        Walk(root, root, n =>
        {
            if (n is WorldEnvironment w && world is null) world = w;
            else if (n is DirectionalLight3D d && d.IsVisibleInTree()) lights.Add(d);   // a light hidden by itself or a parent is not used (review)
        });
        if (world?.Environment is not { } env) return null;

        var o = new JsonObject();
        var clamped = new List<string>();
        var envNode = new JsonObject();
        foreach (var s in MapLighting.EnvironmentSettings) envNode[s.Key] = Value(s, env.Get(s.Key), clamped);
        o["environment"] = envNode;

        var sun = lights.FirstOrDefault(l => l.Name == "Sun") ?? lights.FirstOrDefault(l => l.ShadowEnabled) ?? lights.FirstOrDefault();
        var fill = lights.FirstOrDefault(l => l != sun);
        if (sun is not null) o["sun"] = Light(root, sun, MapLight.MinSunElevation, "sun", clamped, notes);
        if (fill is not null) o["fill"] = Light(root, fill, -90f, "fill", clamped, notes);
        if (lights.Count > 2) notes.Add($"{lights.Count - 2} more directional light(s) are not used in the game (only the sun and one fill)");
        if (clamped.Count > 0) notes.Add("brought into the game's range: " + string.Join(", ", clamped));
        return o;
    }

    static void Walk(Node n, Node root, Action<Node> visit)
    {
        foreach (var c in n.GetChildren())
        {
            if (c is MapmakerObject) continue;
            if (c.Owner == root) visit(c);   // a node saved in the scene (the Mapmaker's own drawing has no owner)
            Walk(c, root, visit);
        }
    }

    static JsonObject Light(Node root, DirectionalLight3D light, float minElevation, string what, List<string> clamped, List<string> notes)
    {
        // A directional light shines along its -Z: its +Z points toward the light. Godot (Y up) to game space (Z up): (x, y, z) -> (x, -z, y).
        var basis = (root is Node3D r3 ? r3.GlobalBasis.Inverse() : Basis.Identity) * light.GlobalBasis;
        var z = basis.Z.Normalized();
        var (az, el) = MapLight.Angles(new System.Numerics.Vector3(z.X, -z.Z, z.Y));
        if (el < minElevation) { notes.Add($"the {what} light shines from below the horizon; it is raised to {minElevation:0} degrees"); el = minElevation; }
        var o = new JsonObject { ["azimuth"] = az, ["elevation"] = el };
        foreach (var s in MapLighting.LightSettings) o[s.Key] = Value(s, light.Get(s.Key), clamped, what + ".");
        return o;
    }

    static JsonNode Value(LightingSetting s, Variant v, List<string> clamped, string prefix = "")
    {
        float[] raw = s.Kind switch
        {
            LightingKind.Bool => [v.VariantType == Variant.Type.Bool && v.AsBool() ? 1f : 0f],
            LightingKind.Int => [v.VariantType is Variant.Type.Int ? v.AsInt64() : 0f],
            LightingKind.Color => v.VariantType == Variant.Type.Color ? [v.AsColor().R, v.AsColor().G, v.AsColor().B] : [0f, 0f, 0f],
            _ => [v.VariantType is Variant.Type.Float or Variant.Type.Int ? v.AsSingle() : s.Min],
        };
        var c = MapLighting.Clamp(s, raw, out bool changed);
        if (changed) clamped.Add(prefix + s.Key);
        return s.Kind switch
        {
            LightingKind.Bool => JsonValue.Create(c[0] != 0f),
            LightingKind.Int => JsonValue.Create((int)c[0]),
            LightingKind.Color => new JsonArray(JsonValue.Create(c[0]), JsonValue.Create(c[1]), JsonValue.Create(c[2])),
            _ => JsonValue.Create(c[0]),
        };
    }
}
