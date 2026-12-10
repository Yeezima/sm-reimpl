using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// knife-grip-1210 test aids (not original behaviour; client only).
/// <para><c>--log-knife-grip</c>: one <c>KNIFEGRIP</c> line whenever a drawn player's combat knife changes between hidden, in hand (a strike's grip) and the reverse grip, with the strike, the
/// charge, the evade and the slot shown, to find frames of a melee move where the knife is missing.</para>
/// <para><c>--knife-grip-capture &lt;dir&gt;</c> (with <c>--bot</c>, a windowed client; a knife carrier): the bot runs a fixed script (the primary at rest, the pistol drawn, idle, run, sprint and its
/// stop, aim, aim walk, fire, reload, roll, grenade; then the light chain, the stun strike, F + F, X + X + F and the charge with the pistol in hand, and again with the primary in hand) and saves stills at set
/// moments: <c>&lt;nn&gt;-&lt;step&gt;-&lt;ms&gt;.png</c> (the character, cropped round him) and <c>..._hand.png</c> (the right hand, 2x), each with a <c>KNIFEGRIP still</c> line. <c>--knife-grip-view
/// side|game</c>: a fixed camera ahead and to the right of the body (default) or the game's own follow camera. <c>--knife-grip-passive</c>: no script, a still every 0.25 s from 3 s to 15 s (an
/// execution demo).</para>
/// </summary>
public partial class NetworkView
{
    static readonly string? KnifeGripDir = CmdArg("knife-grip-capture");
    static readonly bool KnifeGripSideView = CmdArg("knife-grip-view") is not "game";
    static readonly bool KnifeGripLog = CmdFlag("log-knife-grip") || KnifeGripDir is not null;

    sealed record KgStep(string Name, float Seconds, float YawOffset, float[] Shots, float ShotEvery = 0f, float ShotFrom = 0f);

    static readonly KgStep[] KgScript =
    [
        new("primary-idle", 2.0f, 0f, [1.6f]),
        new("pistol-draw", 1.4f, 0f, [], 0.15f),
        new("pistol-idle", 1.6f, 0f, [1.0f]),
        new("pistol-run", 1.6f, 0f, [0.9f, 1.2f, 1.45f]),
        new("pistol-sprint", 1.8f, 180f, [1.0f, 1.3f, 1.6f]),
        new("pistol-sprint-stop", 1.4f, 180f, [0.25f, 0.6f, 1.0f]),
        new("pistol-aim", 1.5f, 0f, [1.0f]),
        new("pistol-aim-walk", 1.2f, 0f, [0.8f]),
        new("pistol-fire", 1.2f, 0f, [0.5f, 0.9f]),
        new("pistol-reload", 1.6f, 0f, [0.15f, 0.35f, 0.55f, 0.8f]),
        new("pistol-roll", 1.5f, 180f, [0.15f, 0.35f, 0.55f, 0.8f, 1.1f]),
        new("pistol-grenade", 1.6f, 0f, [0.2f, 0.4f, 0.6f, 0.9f, 1.3f]),
        new("pistol-light", 3.4f, 0f, [], 0.2f, 0.05f),
        new("pistol-heavy", 2.6f, 0f, [], 0.2f, 0.05f),
        new("pistol-slam", 3.0f, 0f, [], 0.2f, 0.05f),
        new("pistol-xxf", 3.6f, 0f, [], 0.2f, 0.05f),
        new("pistol-charge", 2.9f, 180f, [], 0.15f, 0.55f),
        new("pistol-after", 1.2f, 180f, [0.8f]),
        new("primary-draw", 1.4f, 0f, [], 0.2f),
        new("primary-light", 3.4f, 0f, [], 0.2f, 0.05f),
        new("primary-heavy", 2.6f, 0f, [], 0.2f, 0.05f),
        new("primary-slam", 3.0f, 0f, [], 0.2f, 0.05f),
        new("primary-charge", 2.9f, 180f, [], 0.15f, 0.55f),
        new("primary-after", 1.2f, 180f, [0.8f]),
    ];

    double _kgStart = double.NaN, _kgStepStart;
    int _kgStep = -1, _kgShotIndex, _kgShots, _kgPresses, _kgPressedStep = -1;
    double _kgNextEvery;
    float _kgYaw, _kgBodyYaw;
    bool _kgDone, _kgCamLogged;
    readonly Dictionary<int, string> _kgLast = new();

    /// <summary>The bot's input while <c>--knife-grip-capture</c> runs its script (null otherwise; from the bot brain's test aids).</summary>
    PlayerInput? KnifeGripCaptureInput(PlayerState me, uint tick)
    {
        if (KnifeGripDir is null || CmdFlag("knife-grip-passive") || _config is null || !me.Alive) return null;
        _kgBodyYaw = me.Yaw;
        if (double.IsNaN(_kgStart)) { _kgStart = _connectedFor + 2.5; _kgYaw = _yaw; GD.Print($"KNIFEGRIP capture: script of {KgScript.Length} steps from t {_kgStart:F1} s, view {(KnifeGripSideView ? "side" : "game")}, old grip {WeaponRig.OldKnifeGrip}"); }
        double t = _connectedFor - _kgStart;
        if (t < 0 || _kgDone) return new PlayerInput(tick, 0f, 0f, _kgYaw, InputButtons.None, 0f);
        // Which step: each runs its own length after the previous one.
        double at = 0; int step = KgScript.Length;
        for (int k = 0; k < KgScript.Length; k++) { if (t < at + KgScript[k].Seconds) { step = k; break; } at += KgScript[k].Seconds; }
        if (step >= KgScript.Length) { _kgDone = true; GD.Print($"KNIFEGRIP capture done: {_kgShots} stills in {KnifeGripDir}"); return new PlayerInput(tick, 0f, 0f, _kgYaw, InputButtons.None, 0f); }
        if (step != _kgStep) { _kgStep = step; _kgStepStart = at; _kgShotIndex = 0; _kgPresses = 0; _kgPressedStep = -1; _kgNextEvery = KgScript[step].ShotFrom; GD.Print($"KNIFEGRIP step {step:D2} {KgScript[step].Name} at t {_connectedFor:F2}"); }
        var s = KgScript[step];
        double p = t - _kgStepStart;
        float yaw = ViewSmoothing.WrapPi(_kgYaw + s.YawOffset * MathF.PI / 180f);
        _yaw = yaw; _pitch = 0f;
        float fwd = 0f;
        var b = InputButtons.None;
        bool first = _kgPresses == 0;
        string n = s.Name;
        string move = n[(n.IndexOf('-') + 1)..];
        if (move == "draw" && first) { b |= n.StartsWith("pistol") ? InputButtons.SlotPistol : InputButtons.SlotPrimary; _kgPresses++; }
        else if (n == "primary-idle" && first) { b |= InputButtons.SlotPrimary; _kgPresses++; }
        switch (move)
        {
            case "run": fwd = 1f; break;
            case "sprint": fwd = 1f; b |= InputButtons.Sprint; break;
            case "aim": b |= InputButtons.Aim; break;
            case "aim-walk": b |= InputButtons.Aim; fwd = 1f; break;
            case "fire": b |= InputButtons.Aim; if ((int)(p / 0.3) % 2 == 0 && p % 0.3 < _config.TickSeconds * 1.5) b |= InputButtons.Fire; break;
            case "reload": if (first) { b |= InputButtons.Reload; _kgPresses++; } break;
            case "grenade": if (first && p > 0.05) { b |= InputButtons.Grenade; _kgPresses++; } break;
            case "roll": if (first && p > 0.05) { b |= InputButtons.Jump; fwd = 1f; _kgPresses++; } else if (!first && p < 0.3) fwd = 1f; break;
            case "light": b |= KgChain(me, p, [false, false, false]); break;
            case "heavy": b |= KgChain(me, p, [true]); break;
            case "slam": b |= KgChain(me, p, [true, true]); break;
            case "xxf": b |= KgChain(me, p, [false, false, true]); break;
            case "charge": fwd = 1f; b |= InputButtons.Sprint; if (first && p >= 0.6) { b |= InputButtons.MeleeHeavy; _kgPresses++; GD.Print($"KNIFEGRIP t {_connectedFor:F2}: Shift + W + F (charge)"); } break;
        }
        return new PlayerInput(tick, 0f, fwd, yaw, b, 0f);
    }

    /// <summary>The chain's presses (true: F, the heavy strike; false: X): the first at once, each next one as the strike's combo window opens.</summary>
    InputButtons KgChain(PlayerState me, double p, bool[] heavy)
    {
        if (_kgPresses >= heavy.Length || me.MeleeHeld || me.MeleeHeavyHeld || me.MeleeQueued) return InputButtons.None;
        var press = heavy[_kgPresses] ? InputButtons.MeleeHeavy : InputButtons.Melee;
        if (_kgPresses == 0)
        {
            if (p < 0.05 || me.MeleeStep != 0) return InputButtons.None;
        }
        else
        {
            if (me.MeleeStep == 0 || me.MeleeStep == _kgPressedStep || Combat.MeleeStepOf(_config!, me) is not { } now) return InputButtons.None;
            float open = me.MeleeHeavy ? (now.YNext > 0 ? now.YComboOpen : float.MaxValue) : now.ComboOpen;
            if (me.MeleeTime < open + 0.03f) return InputButtons.None;
        }
        _kgPressedStep = me.MeleeStep; _kgPresses++;
        GD.Print($"KNIFEGRIP t {_connectedFor:F2}: press {_kgPresses} {(press == InputButtons.MeleeHeavy ? "F" : "X")} after step {me.MeleeStep}{(me.MeleeHeavy ? " (heavy)" : "")} at strike time {me.MeleeTime:F2}");
        return press;
    }

    /// <summary><c>--knife-grip-view side</c>: the fixed camera ahead and to the right of the own body while the capture runs (null otherwise; from <see cref="SpectateCamera"/>).</summary>
    (Vector3 Eye, Vector3 Target)? KnifeGripCameraView()
    {
        if (KnifeGripDir is null || !KnifeGripSideView || _local is null || !GodotObject.IsInstanceValid(_local) || _gameSpace is null) return null;
        var pos = _local.GlobalPosition;
        var ahead = _gameSpace.Basis * new Vector3(-MathF.Sin(_kgBodyYaw), MathF.Cos(_kgBodyYaw), 0f); ahead.Y = 0f;   // the body's facing (game yaw; the character node itself is not turned)
        if (ahead.LengthSquared() < 1e-6f) return null;
        ahead = ahead.Normalized();
        var right = ahead.Cross(Vector3.Up).Normalized();
        var view = (pos + ahead * 1.9f + right * 1.6f + Vector3.Up * 1.6f, pos + right * 0.3f + Vector3.Up * 1.15f);
        if (!_kgCamLogged) { _kgCamLogged = true; GD.Print($"KNIFEGRIP camera: side view ahead right of the body, body yaw {_kgBodyYaw:F2}"); }
        _spectateMode = "cam:knife-grip"; _spectateFixedParsed = true; _spectateFixed = view;   // the "cam:" exact pose (no springs, cast or push-out)
        return view;
    }

    /// <summary>Per frame (every drawn player): the <c>--log-knife-grip</c> lines, and the capture's stills of the own player.</summary>
    void KnifeGripFrame(IReadOnlyList<PlayerState> all)
    {
        if (!KnifeGripLog || _client is null) return;
        foreach (var s in all)
        {
            var c = s.PlayerId == _client.PlayerId ? _local : _remotes.GetValueOrDefault(s.PlayerId);
            if (c?.Weapons is not { CarriesKnife: true } rig) continue;
            string state = !s.Alive ? "dead" : rig.KnifeReversed ? "reverse grip" : rig.MeleeHeld ? "in hand (strike grip)" : "hidden";
            if (_kgLast.TryGetValue(s.PlayerId, out var last) && last == state) continue;
            _kgLast[s.PlayerId] = state;
            GD.Print($"KNIFEGRIP t {_connectedFor:F2}: P{s.PlayerId} knife {state}; {KgSituation(s, rig)}");
        }
        if (KnifeGripDir is null || _local?.Weapons is not { } own) return;
        PlayerState? mine = null;
        foreach (var s in all) if (s.PlayerId == _client.PlayerId) { mine = s; break; }
        if (mine is not { } me) return;
        if (CmdFlag("knife-grip-passive"))
        {
            if (_connectedFor < 3 || _connectedFor > 15 || _connectedFor < _kgNextEvery) return;
            _kgNextEvery = _connectedFor + 0.25;
            KgStill("passive", me, own);
            return;
        }
        if (_kgStep < 0 || _kgDone) return;
        var step = KgScript[_kgStep];
        double p = _connectedFor - _kgStart - _kgStepStart;
        bool shoot = false;
        if (_kgShotIndex < step.Shots.Length && p >= step.Shots[_kgShotIndex]) { shoot = true; _kgShotIndex++; }
        if (step.ShotEvery > 0f && p >= _kgNextEvery && p < step.Seconds) { shoot = true; _kgNextEvery = Math.Max(_kgNextEvery + step.ShotEvery, p + step.ShotEvery * 0.5); }
        if (shoot) KgStill($"{_kgStep:D2}-{step.Name}-{(int)Math.Round(p * 1000):D4}", me, own);
    }

    string KgSituation(PlayerState s, WeaponRig rig)
    {
        string strike = s.MeleeStep > 0 ? $"strike {s.MeleeStep}{(s.MeleeHeavy ? " heavy" : "")} at {s.MeleeTime:F2} s, upper weight {(_loco.TryGetValue(s.PlayerId, out var l) ? l.MeleeWeight : 1f):F2}" : "no strike";
        return $"{strike}; charge {s.Rush}; evade {(Evade.Evading(s) ? "yes" : "no")}; slot {s.Slot}; pistol {(rig.PistolInHand ? "in hand" : "away")}{(s.Throwing ? "; throwing" : "")}";
    }

    void KgStill(string name, PlayerState me, WeaponRig rig)
    {
        if (_camera is null || _local?.Skeleton is not { } sk) return;
        var image = GetViewport().GetTexture().GetImage();
        if (image is null || image.IsEmpty()) return;
        int w = image.GetWidth(), h = image.GetHeight();
        var vp = GetViewport().GetVisibleRect().Size;
        float sx = w / Math.Max(1f, vp.X), sy = h / Math.Max(1f, vp.Y);
        Vector2 Screen(Vector3 world) { var q = _camera.UnprojectPosition(world); return new Vector2(q.X * sx, q.Y * sy); }
        int hand = sk.FindBone("RIG_R_Hand");
        var handWorld = hand >= 0 ? (sk.GlobalTransform * sk.GetBoneGlobalPose(hand)).Origin : _local.GlobalPosition + Vector3.Up;
        // The character: a box round the head and the feet on screen.
        var head = Screen(_local.GlobalPosition + Vector3.Up * 2.6f); var feet = Screen(_local.GlobalPosition);
        float tall = Math.Clamp(Math.Abs(feet.Y - head.Y) * 1.25f, 200f, h);
        var mid = (head + feet) * 0.5f;
        var body = new Rect2I((int)(mid.X - tall * 0.5f), (int)(mid.Y - tall * 0.5f), (int)tall, (int)tall).Intersection(new Rect2I(0, 0, w, h));
        var handAt = Screen(handWorld);
        int side = (int)Math.Clamp(tall * 0.42f, 120f, 420f);
        var handBox = new Rect2I((int)handAt.X - side / 2, (int)handAt.Y - side / 2, side, side).Intersection(new Rect2I(0, 0, w, h));
        string dir = KnifeGripDir!;
        System.IO.Directory.CreateDirectory(dir);
        var bodyImage = body.Size.X > 16 && body.Size.Y > 16 ? image.GetRegion(body) : image;
        Image? handImage = null;
        if (handBox.Size.X > 16 && handBox.Size.Y > 16) { handImage = image.GetRegion(handBox); handImage.Resize(handBox.Size.X * 2, handBox.Size.Y * 2, Image.Interpolation.Lanczos); }
        string bodyPath = System.IO.Path.Combine(dir, name + ".png"), handPath = System.IO.Path.Combine(dir, name + "_hand.png");
        Task.Run(() => { bodyImage.SavePng(bodyPath); handImage?.SavePng(handPath); });   // off the frame: saving a PNG takes longer than a frame
        _kgShots++;
        string state = rig.KnifeReversed ? "reverse grip" : rig.MeleeHeld ? "in hand (strike grip)" : "hidden";
        GD.Print($"KNIFEGRIP still {name}: knife {state}; {KgSituation(me, rig)}");
    }
}
