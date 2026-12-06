using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Extras.VentAnywhere;
using SmSim;

namespace SmClient;

/// <summary>
/// Vent-anywhere capture aid (plasma-vent-1206 pass 3; client only, test aid, never in normal play; no simulation, wire or protocol change):
/// <list type="bullet">
/// <item>The <c>mv*</c> words of <c>--dev-script</c> or the F6 panel (<see cref="VentMoveScript"/>) drive the own player's moves and vent presses: jump, jump-pack take-off, Tactical roll, heavy
/// hop, a charge, a planned ledge charge (<c>mvledge</c>, the ledge bot's planner) and Reload taps, rapid ones included. They act only in an F6 developer-tools session of a human client
/// (a <c>--dev-tools</c> server on loopback), like weather's <c>wxmove</c>, and stop at once when that session lapses. The human path keeps the melee-mode camera (bots have none).</item>
/// <item><c>--ledge-vent</c> (with <c>--bot --bot-gait --bot-ledge --ledge-charge</c>): the ledge bot taps Reload every <c>--ledge-vent-every</c> ticks (default 6, 0.2 s) while its charge runs,
/// on the ground and in the air. <c>--ledge-heat f</c>: before each run the bot stands and taps Fire until the in-hand weapon's heat is at least f of its overheat (0 to 1).</item>
/// <item><c>--log-vent-move</c>: <c>VENTMOVE</c> lines each tick a move, a vent or a track runs (buttons, charge, evade, jump, ground, vent, heat, height, the body's heading) and <c>VENTCLIP</c> lines
/// each frame of it with the own drawn clip and its clock (a <c>restart</c> mark when the same clip goes back), the drawn body's and the camera's heading and the melee mode: the rule 6 check
/// (a vent press must never restart the ledge charge's animation). Pair with <c>--log-sound jump,bark,tag</c> for the start sounds.</item>
/// </list>
/// </summary>
public partial class NetworkView
{
    static readonly bool LedgeVent = OS.GetCmdlineUserArgs().Contains("--ledge-vent");
    static readonly int LedgeVentEvery = Math.Clamp((int)(FloatArg("ledge-vent-every") ?? 6f), 2, 60);
    static readonly float LedgeHeat = Math.Clamp(FloatArg("ledge-heat") ?? 0f, 0f, 1f);
    static readonly bool LogVentMove = OS.GetCmdlineUserArgs().Contains("--log-vent-move");

    readonly List<(List<MoveStep> Steps, double Start)> _vmTracks = new();
    readonly List<int> _vmDone = new();
    int _vmRushTicks;
    bool _vmHeatReady, _vmWasAir;
    string? _vmClip;
    float _vmClipTime;
    Func<string, string, bool>? _vmWord;   // the cached delegate for VentMoveLink (review F10: no new delegate every frame)

    /// <summary>The words are allowed now: a connected human client in an F6 developer-tools session.</summary>
    bool VentMoveGate => !_bot && _client is { Status: SmNet.ClientStatus.Connected, Dev: not null };

    static double VentMoveNow => Time.GetTicksMsec() / 1000.0;

    /// <summary>A word from the F6 panel or <c>--dev-script</c> (through <see cref="VentMoveLink.Word"/>); false when not one of the aid's words.</summary>
    bool VentMoveWord(string name, string arg)
    {
        if (!VentMoveScript.IsWord(name)) return false;
        if (!VentMoveGate || _client is null || _config is null) { GD.Print($"vent move: '{name}:{arg}' ignored (no developer-tools session)"); return true; }
        switch (name)
        {
            case "mvstop":
                _vmTracks.Clear();
                GD.Print("vent move: stopped");
                return true;
            case "mvface":
                if (VentMoveScript.Face(arg) is { } yaw) { _yaw = yaw; GD.Print($"vent move: facing {arg} degrees"); }
                else GD.Print($"vent move: '{arg}' is not a heading in degrees");
                return true;
            case "mvledge":
            {
                var me = _client.Predicted;
                if (_client.Collision is null || !me.Grounded) { GD.Print("vent move: mvledge needs the player on the ground and a loaded map"); return true; }
                if (PlanLedge(me) is not { } p) { GD.Print($"vent move: mvledge found no ledge of {LedgeMinDrop:0.#} m within 8 s of running from here"); return true; }
                bool vent = arg.Split(':').Contains("vent");
                var (run, taps) = VentMoveScript.LedgeTracks(p.Seconds, vent);
                _yaw = p.Yaw;
                double now = VentMoveNow;
                _vmTracks.Add((run, now));
                if (taps is not null) _vmTracks.Add((taps, now));
                GD.Print($"t {_connectedFor:F2} s: VENTMOVE ledge plan: heading {p.Yaw * 180f / MathF.PI:F0} deg, leaves the ground after {p.Seconds:F1} s, lands {p.Drop:F1} m lower after {p.AirSeconds:F2} s{(vent ? ", Reload every 0.2 s from the charge press" : "")}");
                return true;
            }
            default:
                if (!VentMoveScript.TryTrack(name, arg, out var steps, out string error)) { GD.Print("vent move: " + error); return true; }
                _vmTracks.Add((steps, VentMoveNow));
                GD.Print($"t {_connectedFor:F2} s: VENTMOVE track {name}:{arg} ({steps.Count} steps, {steps.Sum(s => s.Seconds):F2} s)");
                return true;
        }
    }

    /// <summary>On every live input (the input hook): the tracks' buttons and stick, and the ledge bot's vent taps and heat-up.</summary>
    void VentMoveInput(ref PlayerInput input)
    {
        if (_client is null || _config is null) return;
        var me = _client.Predicted;
        if (_vmTracks.Count > 0)
        {
            if (!VentMoveGate) _vmTracks.Clear();
            else
            {
                _vmDone.Clear();
                var (b, x, y) = VentMoveScript.At(_vmTracks, VentMoveNow, _vmDone);
                for (int i = _vmDone.Count - 1; i >= 0; i--) _vmTracks.RemoveAt(_vmDone[i]);
                input = input with { Buttons = input.Buttons | b, MoveX = Math.Clamp(input.MoveX + x, -1f, 1f), MoveY = Math.Clamp(input.MoveY + y, -1f, 1f) };
            }
        }
        if (_bot && LedgeWalk) VentLedgeBotInput(me, ref input);
        if (LogVentMove && (_vmTracks.Count > 0 || me.Rush != RushPhase.None || Evade.Evading(me) || !me.Grounded || me.Venting))
            GD.Print($"VENTMOVE t {_connectedFor:F3} tick {input.Tick} buttons {input.Buttons} rush {me.Rush} evade {(Evade.Evading(me) ? me.EvadeTicks : 0)} jump {me.Jump} grounded {me.Grounded} venting {me.Venting} heat {me.Heat:F1} z {me.Position.Z:F2} body yaw {me.Yaw * 180f / MathF.PI:F1}");
    }

    void VentLedgeBotInput(PlayerState me, ref PlayerInput input)
    {
        if (!me.Alive) return;
        // --ledge-heat: stand and tap Fire before each run until the in-hand weapon is hot enough (reset at each landing).
        if (!me.Grounded) _vmWasAir = true;
        else if (_vmWasAir) { _vmWasAir = false; _vmHeatReady = false; }
        if (LedgeHeat > 0f && !_vmHeatReady && me.Grounded && me.Rush == RushPhase.None)
        {
            float overheat = Loadouts.InHand(_config!, me)?.Heat?.Overheat ?? 0f;
            if (overheat <= 0f || me.Heat >= LedgeHeat * overheat || me.Overheated)
            {
                _vmHeatReady = true;
                GD.Print($"t {_connectedFor:F2} s: LEDGE heat {me.Heat:F1} of {overheat:F0} ready{(me.Overheated ? " (overheated)" : "")}");
            }
            else { input = input with { MoveX = 0f, MoveY = 0f, Buttons = input.Tick % 2 == 0 ? InputButtons.Fire : InputButtons.None }; return; }
        }
        // --ledge-vent: Reload taps through the charge, grounded and airborne.
        if (!LedgeVent || me.Rush == RushPhase.None) { _vmRushTicks = 0; return; }
        if (_vmRushTicks++ % LedgeVentEvery == 0)
        {
            input = input with { Buttons = input.Buttons | InputButtons.Reload };
            GD.Print($"t {_connectedFor:F3} s: LEDGE vent press {_vmRushTicks / LedgeVentEvery + 1} (charge {me.Rush}, {(me.Grounded ? "on the ground" : "in the air")}, heat {me.Heat:F1}, venting {me.Venting})");
        }
    }

    /// <summary>Once a frame: the panel link, and with <c>--log-vent-move</c> the own drawn clip's clock while a move or a vent runs.</summary>
    void VentMoveFrame(PlayerState me)
    {
        VentMoveLink.Word = _vmWord ??= VentMoveWord;   // assigned each frame (never a stale view's delegate), built once per view
        if (!LogVentMove || _local is null) return;
        bool busy = _vmTracks.Count > 0 || me.Rush != RushPhase.None || Evade.Evading(me) || !me.Grounded || me.Venting;
        var ct = _local.ClipTime;
        string clip = ct?.Clip ?? "-";
        float time = ct?.Time ?? 0f;
        bool restart = ct is { Looping: false } && string.Equals(clip, _vmClip, StringComparison.OrdinalIgnoreCase) && time + 1e-3f < _vmClipTime;
        if (busy || restart)
            GD.Print($"VENTCLIP t {_connectedFor:F3} clip {clip} {time:F3}/{ct?.Duration ?? 0f:F3}{(restart ? " restart" : "")}{(!string.Equals(clip, _vmClip, StringComparison.OrdinalIgnoreCase) ? " new" : "")} drawn yaw {_local.GlobalRotation.Y * 180f / MathF.PI:F1} camera yaw {_yaw * 180f / MathF.PI:F1} melee mode {_meleeMode.Active} rush {me.Rush} venting {me.Venting} layers {_local.LayerDebug()}");
        _vmClip = clip;
        _vmClipTime = time;
    }

    void VentMoveExit()
    {
        if (VentMoveLink.Word is { } w && ReferenceEquals(w.Target, this)) VentMoveLink.Word = null;
        _vmTracks.Clear();
    }
}
