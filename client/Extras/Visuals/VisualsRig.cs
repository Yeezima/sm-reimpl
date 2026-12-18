using System;
using System.Collections.Generic;
using Godot;
using SmContent;

namespace SmClient.Extras.Visuals;

/// <summary>
/// visuals-overhaul-1213: the enhanced look's per-map nodes under the camera (the far haze, the grain and vignette quad) and its frame work: the players'
/// feet for the haze's exclusion every frame, and the rim light on new character models twice a second. Built at each map load by
/// <c>NetworkView.ExtrasMapLooked</c> from the live parts; freed with the next map or the view.
/// </summary>
public sealed partial class VisualsRig : Node
{
    readonly Func<List<CharacterViewer>, int> _models;
    readonly Action? _tick;
    readonly List<CharacterViewer> _list = new();
    readonly Vector3[] _feet = new Vector3[FarHaze.MaxPlayers];
    double _rimClock;

    public FarHaze? Haze { get; }
    public VisualPost? Post { get; }
    public RimLight? Rim { get; private set; }
    bool _rimOn;

    /// <param name="models">Fills the list with the drawn character models (the own and the others) and returns their count.</param>
    /// <param name="tick">Called once a frame (the perf A/B's restart check).</param>
    public VisualsRig(Camera3D camera, Godot.Environment? environment, DirectionalLight3D? sun, string map, VisualToggles live, Func<List<CharacterViewer>, int> models, Action? tick = null)
    {
        Name = "VisualsRig";
        _models = models;
        _tick = tick;
        if (live[VisualPart.DistanceHaze])
        {
            Haze = new FarHaze(environment, sun, map);
            camera.AddChild(Haze);
        }
        if (live[VisualPart.FilmGrain] || live[VisualPart.Vignette])
        {
            Post = new VisualPost(live[VisualPart.FilmGrain], live[VisualPart.Vignette]);
            camera.AddChild(Post);
        }
        if (live[VisualPart.RimLight]) { Rim = new RimLight(); _rimOn = true; }
    }

    /// <summary>Starts the footprint build (the haze shows once it is done).</summary>
    public void Begin(MapContent map, SmSim.CollisionWorld world) => Haze?.Begin(map, world);

    /// <summary>The perf A/B: every node of the rig on or off.</summary>
    public void SetOn(bool on)
    {
        if (Haze is not null)
        {
            Haze.Visible = on;
            if (!on) Haze.RestoreCharacterCutouts();
        }
        if (Post is not null) Post.Visible = on;
        if (Rim is not null)
        {
            _rimOn = on;
            if (!on) Rim.Clear();
            else _rimClock = 1.0;
        }
    }

    bool _started;

    public override void _Process(double delta)
    {
        if (!_started) { _started = true; GD.Print($"visuals rig: running (haze {Haze is not null}, grain/vignette {Post is not null}, rim {Rim is not null})"); }
        _tick?.Invoke();
        _list.Clear();
        int n = _models(_list);
        if (Haze is not null)
        {
            int k = 0;
            if (!RenderQuality.AlphaToCoverage) Haze.RestoreCharacterCutouts();
            for (int i = 0; i < n; i++)
                if (GodotObject.IsInstanceValid(_list[i]) && _list[i].IsVisibleInTree())
                {
                    if (k < _feet.Length) _feet[k++] = _list[i].GlobalPosition;
                    Haze.KeepCharacterCutoutsClear(_list[i]);
                }
            Haze.SetPlayers(_feet.AsSpan(0, k));
        }
        if (Rim is not null && _rimOn && (_rimClock += delta) >= 0.5)
        {
            _rimClock = 0;
            int before = Rim.Covered;
            for (int i = 0; i < n; i++) if (GodotObject.IsInstanceValid(_list[i])) Rim.Cover(_list[i]);
            if (Rim.Covered != before) GD.Print($"visuals rim light: {Rim.Covered} armour materials covered");
        }
    }

    public override void _ExitTree()
    {
        Rim?.Clear();
        if (GodotObject.IsInstanceValid(Haze))
        {
            Haze!.RestoreCharacterCutouts();
            Haze.QueueFree();
        }
        if (GodotObject.IsInstanceValid(Post)) Post!.QueueFree();
    }
}
