using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Godot;
using SmContent;
using SmContent.Extras.LowPoly;

namespace SmClient.Extras.LowPoly;

/// <summary>
/// lowpoly-shapes-1218 T1, test aid <c>--low-poly-audit [map,map,...|all]</c> (headless through <c>godot.cmd</c>; optional <c>--out file.json</c>,
/// <c>--game-dir</c>): reads every multiplayer map the loader knows (<see cref="MapContent.Available"/>), draws its pieces as the Classic view does
/// (<see cref="MapView.Build"/>, never added to a scene) and works out each piece's low-poly mesh afresh with <see cref="LowPolyMeshes.Audit"/> (no cache read or
/// written, nothing drawn, nothing written in the install). Per map it prints the meshes (simplified, kept exact, left), the triangle share per mesh and over every
/// placement, the fallback steps taken and the failures (a thrown exception, an invalid split or a kept result that failed the shape check: must be 0); pieces the
/// map keeps at their authored geometry (<see cref="LowPolyRules.KeepsAuthoredMapMesh"/>) are reported with what the protected path would make of them. An
/// <c>--out</c> path inside the game install is refused (the report is not written). The exit
/// code is 0 when no map has a failure, 1 otherwise, 2 when the install is missing.
/// </summary>
public sealed partial class LowPolyAudit : Node
{
    /// <summary>Starts the audit when <c>--low-poly-audit</c> was given (the test-aid hook of <see cref="ModelViewer"/>).</summary>
    public static bool TryStart(Node parent, Dictionary<string, string?> args)
    {
        if (!args.ContainsKey("low-poly-audit")) return false;
        parent.AddChild(new LowPolyAudit(args) { Name = "LowPolyAudit" });
        return true;
    }

    readonly Dictionary<string, string?> _args;
    readonly Queue<string> _maps = new();
    readonly List<string> _json = new();
    string _gameDir = "";
    int _failures, _mapsDone;
    long _before, _after, _placedBefore, _placedAfter;
    readonly Dictionary<int, int> _steps = new();
    int _exact;
    readonly Stopwatch _watch = new();

    LowPolyAudit(Dictionary<string, string?> args) => _args = args;

    public override void _Ready()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), ".."));
        var found = GameInstall.TryLocate(_args.GetValueOrDefault("game-dir"), repoRoot);
        if (found is null) { GD.PrintErr("low poly audit: " + GameInstall.NotFoundMessage); GetTree().Quit(2); return; }
        _gameDir = found.Dir;
        var all = MapContent.Available(_gameDir);
        string? only = _args.GetValueOrDefault("low-poly-audit");
        var wanted = string.IsNullOrWhiteSpace(only) || only.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? all
            : only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(m => all.Contains(m, StringComparer.OrdinalIgnoreCase)).ToList();
        foreach (var m in wanted) _maps.Enqueue(m);
        GD.Print($"low poly audit: {_maps.Count} map(s) of {all.Count}; algorithm v{LowPolyRules.AlgorithmVersion}, step ratios map {string.Join("/", LowPolyRules.StepRatios(false))}, skinned {string.Join("/", LowPolyRules.StepRatios(true))}, crease {LowPolyRules.CreaseDegrees} degrees");
        _watch.Start();
    }

    public override void _Process(double delta)
    {
        if (_gameDir == "") return;
        if (_maps.TryDequeue(out var map)) { AuditMap(map); return; }
        SetProcess(false);
        string share(long a, long b) => a > 0 ? $"{100.0 * b / a:F1} %" : "-";
        GD.Print($"low poly audit: TOTAL {_mapsDone} maps, triangles per mesh {_before} -> {_after} ({share(_before, _after)}), over every placement {_placedBefore} -> {_placedAfter} ({share(_placedBefore, _placedAfter)}); steps {Steps(_steps, _exact)}; failures {_failures}; {_watch.Elapsed.TotalSeconds:F1} s");
        GD.Print($"LOWPOLYAUDIT RESULT {(_failures == 0 ? "pass" : "FAIL")}");
        if (_args.GetValueOrDefault("out") is { Length: > 0 } outPath)
        {
            if (LowPolyCache.Inside(outPath, _gameDir)) GD.PrintErr("low poly audit: --out lies inside the game install (read-only): the report is not written");
            else try { File.WriteAllText(outPath, "[\n" + string.Join(",\n", _json) + "\n]\n"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { GD.PrintErr($"low poly audit: could not write the report ({ex.Message})"); }
        }
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    static string Steps(Dictionary<int, int> steps, int exact) =>
        (steps.Count == 0 ? "none past the first" : string.Join(", ", steps.OrderBy(p => p.Key).Select(p => $"step {p.Key}: {p.Value}"))) + $", exact {exact}";

    void AuditMap(string map)
    {
        var watch = Stopwatch.StartNew();
        var notes = new List<string>();
        MapView? view = null;
        int simplified = 0, exactKept = 0, left = 0, failures = 0, exactFallbacks = 0;
        long before = 0, after = 0, placedBefore = 0, placedAfter = 0;
        var steps = new Dictionary<int, int>();
        var failureText = new List<string>();
        var kept = new List<string>();
        try
        {
            var scene = MapScene.Load(_gameDir, map, extendedLighting: false);
            view = MapView.Build(scene, notes);
            foreach (var node in Walk(view))
            {
                if (node is not GeometryInstance3D g || g.CustomAabb.Size.X > 1e5f) continue;   // the sky box: never simplified
                ArrayMesh? mesh = null; int placements = 1;
                if (node is MultiMeshInstance3D mmi && mmi.Multimesh is { Mesh: ArrayMesh am }) { mesh = am; placements = mmi.Multimesh.InstanceCount; }
                else if (node is MeshInstance3D mi && mi.Mesh is ArrayMesh am2) mesh = am2;
                if (mesh is null) continue;
                bool keepAuthored = node.HasMeta(LowPolyRig.KeepAuthoredGeometryMeta);
                var r = LowPolyMeshes.Audit(mesh, skinned: false, simplify: !keepAuthored);
                if (keepAuthored)
                {
                    var would = LowPolyMeshes.Audit(mesh, skinned: false, simplify: true);
                    kept.Add($"'{mesh.ResourceName}' kept authored ({r.Before} triangles); the protected path would make {would.After} at step {would.Step}{(would.Exact ? " (exact)" : "")}{(would.Failure is null ? "" : $", failure {would.Failure}")}; check {would.Check?.ToString() ?? "none"}");
                }
                switch (r.Outcome)
                {
                    case "simplified": simplified++; break;
                    case "exact": exactKept++; break;
                    case "error": break;
                    default: left++; break;
                }
                if (r.Failure is not null) { failures++; if (failureText.Count < 20) failureText.Add($"'{mesh.ResourceName}': {r.Failure}"); }
                if (r.Outcome is "simplified" or "exact")
                {
                    before += r.Before; after += r.After;
                    placedBefore += (long)r.Before * placements; placedAfter += (long)r.After * placements;
                }
                if (r.Outcome == "simplified" && r.Step > 0)
                {
                    if (r.Exact) exactFallbacks++; else steps[r.Step] = steps.GetValueOrDefault(r.Step) + 1;
                }
            }
        }
        catch (Exception ex) when (ex is not (StackOverflowException or AccessViolationException))
        {
            failures++;
            failureText.Add($"the map could not be read or drawn ({ex.GetType().Name}: {ex.Message})");
        }
        finally
        {
            view?.Free();
        }
        _mapsDone++;
        _failures += failures; _before += before; _after += after; _placedBefore += placedBefore; _placedAfter += placedAfter; _exact += exactFallbacks;
        foreach (var (k, v) in steps) _steps[k] = _steps.GetValueOrDefault(k) + v;
        string share(long a, long b) => a > 0 ? $"{100.0 * b / a:F1} %" : "-";
        GD.Print($"low poly audit: {map}: meshes simplified {simplified}, kept exact {exactKept}, left {left}; triangles per mesh {before} -> {after} ({share(before, after)}); over every placement {placedBefore} -> {placedAfter} ({share(placedBefore, placedAfter)}); fallbacks {Steps(steps, exactFallbacks)}; failures {failures}; {watch.ElapsedMilliseconds} ms");
        foreach (var f in failureText) GD.Print($"low poly audit: {map}: FAILURE {f}");
        foreach (var k in kept) GD.Print($"low poly audit: {map}: {k}");
        var json = new StringBuilder();
        json.Append($"  {{\"map\": \"{map}\", \"simplified\": {simplified}, \"keptExact\": {exactKept}, \"left\": {left}, \"trianglesBefore\": {before}, \"trianglesAfter\": {after}, ");
        json.Append($"\"placedBefore\": {placedBefore}, \"placedAfter\": {placedAfter}, \"steps\": {{{string.Join(", ", steps.OrderBy(p => p.Key).Select(p => $"\"{p.Key}\": {p.Value}"))}}}, \"exact\": {exactFallbacks}, \"failures\": {failures}, \"ms\": {watch.ElapsedMilliseconds}}}");
        _json.Add(json.ToString());
    }

    static IEnumerable<Node> Walk(Node root)
    {
        var stack = new Stack<Node>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            yield return n;
            if ((string)n.Name is "MapDecals" or "MapOrthoLights") continue;   // hidden under the low-poly look (its Fx part)
            for (int i = n.GetChildCount() - 1; i >= 0; i--) stack.Push(n.GetChild(i));
        }
    }
}
