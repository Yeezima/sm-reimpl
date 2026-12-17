using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmContent;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// perks/inert-2: combat stims in the networked view. The use is the simulation's throw with the stim's own times (<see cref="ThrownSpec.ReleaseAt"/>):
/// no toss clip and nothing thrown; the stim's clip (the player graph's "Equip - StimPack" sequencer, <see cref="StimSpec.Animation"/>) is laid over the
/// upper body while the use lasts, and at the release the wargear's <c>actn_stims_activated</c> plays its sound and its effects at their markers (the
/// default entry's, or the Master-Crafted entry's for the own player). In Classic, own release effects follow the full record's confirmed cooldown;
/// others' are timed from their slim Throwing flag, as their throws.
/// </summary>
public partial class NetworkView
{
    /// <summary>Per player: whether a use was seen under way, when it was seen to start (connected time) and whether its release was played.</summary>
    sealed class StimTrack
    {
        public bool Using;
        public double Since;
        public bool Released;
        public double Until;
        public ClassicStimActivation? ClassicRelease;
        public readonly List<(FxEffect Effect, ClassicStimActivation? ClassicRelease)> Effects = new();
    }
    readonly Dictionary<int, StimTrack> _stimTracks = new();
    int _stimUsesSeen, _stimRemoteUses, _stimFx, _stimSounds;

    bool NoStims => _noStims ??= OS.GetCmdlineUserArgs().Contains("--no-stim-fx");
    bool? _noStims;

    /// <summary>
    /// The player's equipment item as this client knows it: the own record's (perks included); another player's from the scoreboard (protocol 40;
    /// its perks are not sent, so the base item), or null while unknown. Slim snapshot records carry no equipment, so <c>Loadouts.Equipment</c> on a
    /// remote state would name the class default (review, perks/inert-2).
    /// </summary>
    ThrownSpec? ItemOf(PlayerState s)
    {
        if (_config is null) return null;
        if (_client is null || s.PlayerId == _client.PlayerId) return Loadouts.Equipment(_config, s);
        int index = _client.EquipmentOf(s.PlayerId);
        return index >= 0 && Loadouts.ValidEquipment(_config, s.Class, index) ? Loadouts.Equipment(_config, s with { Equipment = index }) : null;
    }

    /// <summary>The player's equipment when it is a stim, else null (unknown: null).</summary>
    StimSpec? StimOf(PlayerState s) => ItemOf(s)?.Stim;

    /// <summary>Whether a throw under way may be drawn with the toss clip: the item is known and launches something (no stim, no self-use item; an unknown remote item shows no toss).</summary>
    bool TossShown(PlayerState s) => ItemOf(s) is { LaunchesNothing: false };

    /// <summary>stims-1213 T2: the upper-body clip of an item used on oneself (a stim's, else a self-use item's: added content's stealth field and overshield borrow the stim's), or null.</summary>
    string? UseClipOf(PlayerState s) => ItemOf(s) is { } item ? item.Stim?.Animation ?? item.SelfUse?.Animation : null;


    /// <summary>The stim's clip (or a self-use item's, stims-1213 T2) over the upper body at the use's time (the brace's leg mask: the legs keep the locomotion).</summary>
    void StimPose(CharacterViewer character, PlayerState state, float? throwTime)
    {
        if (throwTime is not { } tt || UseClipOf(state) is not { Length: > 0 } clip || !state.Alive) return;
        if (_assets?.Animation(clip) is null) return;
        character.SetPoseLayer(clip, tt, 1f, false, _braceUpperBody);
    }

    /// <summary>Once per frame: own Classic releases from full snapshots, and other releases from the observed wind-up.</summary>
    void UpdateStims(PlayerState me, IReadOnlyList<PlayerState> others)
    {
        if (_config is null) return;
        StimPlayer(me, own: true);
        foreach (var o in others) StimPlayer(o, own: false);
        if (_client is { } client) { _stimOne[0] = me; foreach (var line in _stimLog.Observe(_config, client.Tick, _stimOne, complete: false)) GD.Print(line); }   // release-aids-61 (E2 test aid): the own stim effect's start and end (the predicted StimLeft; others' is not on the wire)
    }
    readonly StimEffectLog _stimLog = new();
    readonly PlayerState[] _stimOne = new PlayerState[1];

    /// <summary>Cap each Classic batch at its own release deadline before the FX player advances and draws it.</summary>
    void ClampClassicStimEffectsBeforeDraw(PlayerState me, double fxDelta)
    {
        if (_client is not { } client || _config is not { } config || config.Extras.HasFlag(ContentExtras.Musou)
            || !_stimTracks.TryGetValue(me.PlayerId, out var track) || track.ClassicRelease is not { } latest) return;

        uint tick = client.Tick;
        float tickSeconds = config.TickSeconds;
        bool inactive = me.Alive && me.StimLeft <= 0f;
        track.Until = _connectedFor + (inactive ? 0f : latest.RemainingAt(tick, tickSeconds));
        for (int i = track.Effects.Count - 1; i >= 0; i--)
        {
            var (effect, activation) = track.Effects[i];
            if (activation is not { } release) continue;
            effect.Life = inactive ? double.NegativeInfinity : release.EffectLifeBeforeDraw(tick, tickSeconds, effect.Age + fxDelta, effect.Life);
            if (effect.Dead || effect.Age > effect.Life) track.Effects.RemoveAt(i);
        }
    }

    void StimPlayer(PlayerState s, bool own)
    {
        if (!_stimTracks.TryGetValue(s.PlayerId, out var t)) _stimTracks[s.PlayerId] = t = new StimTrack();
        if (!s.Alive) { t.Until = 0; t.Released = false; t.Using = false; StimEndEffects(t); }   // fx/visuals-2: a death ends the glow (a respawn must not show the rest of the old stim)
        if (own && _config is { } c && !c.Extras.HasFlag(ContentExtras.Musou) && _client is { } client)
        {
            if (client.ConfirmedClassicStim is not { } release || ItemOf(s) is not { } item) return;
            float remaining = release.RemainingFor(s, client.Tick, c.TickSeconds, t.ClassicRelease?.Tick);
            if (remaining <= 0f) return;
            t.ClassicRelease = release;
            t.Until = _connectedFor + remaining;
            _stimUsesSeen++;
            GD.Print($"t {_connectedFor:F1} s: stim release of P{s.PlayerId} (own, {item.Name}; toss clip not shown)");
            StimRelease(s, own, item.Name, release.Lifetime - remaining, release);
            return;
        }
        var stim = StimOf(s);
        bool usingNow = s.Alive && s.Throwing && stim is not null;
        if (usingNow && !t.Using) { t.Since = _connectedFor - (own ? s.ThrowTime : 0f); t.Released = false; _stimUsesSeen++; if (!own) _stimRemoteUses++; }
        t.Using = usingNow;
        if (!usingNow || t.Released || stim is null) return;
        if (_connectedFor - t.Since + 1e-3 < stim.UseRelease) return;
        t.Released = true;
        t.Until = _connectedFor + stim.Lifetime;   // fx/visuals-2 (item 48): the glow and the cross last the stim's duration (the data's), for the others too (StimLeft is not on the wire)
        GD.Print($"t {_connectedFor:F1} s: stim release of P{s.PlayerId} ({(own ? "own" : "remote")}, {ItemOf(s)!.Name}; toss clip {(TossShown(s) ? "SHOWN" : "not shown")})");
        StimRelease(s, own, ItemOf(s)!.Name);
    }

    /// <summary>fx/stim-original (owner, 2026-11-14): the procedural red aura and cross (ours, fx/visuals-2) are off; the stim shows the data's own effects only. <c>--old-stim-glow</c> restores them (before / after aid).</summary>
    bool NoStimGlow => _noStimGlow ??= CmdFlag("no-stim-glow") || !CmdFlag("old-stim-glow");
    bool? _noStimGlow;
    /// <summary><c>--stim-glow-demo</c> (test aid): the own model shows the stim glow all the time.</summary>
    bool StimGlowDemo => _stimGlowDemo ??= CmdFlag("stim-glow-demo");
    bool? _stimGlowDemo;
    const double StimGlowFade = 0.35;

    /// <summary>The stim glow's strength for a player now: 1 through the stim, fading out over <see cref="StimGlowFade"/> s at its end (0: none). Own: also the prediction's StimLeft.</summary>
    float StimGlowOf(PlayerState s, bool own)
    {
        if (NoStimGlow || !s.Alive) return 0f;
        if (own && StimGlowDemo) return 1f;
        double left = own ? s.StimLeft : 0.0;
        if (_stimTracks.TryGetValue(s.PlayerId, out var t)) left = Math.Max(left, t.Until - _connectedFor);
        return (float)Math.Clamp(left / StimGlowFade, 0.0, 1.0);
    }

    /// <summary>Per frame: the stim glow of the own model and of every other drawn model.</summary>
    void StimGlowFrame()
    {
        if (_client is null || _config is null || _client.Status != ClientStatus.Connected) return;
        _local?.SetStimGlow(StimGlowOf(_client.Predicted, true));
        foreach (var state in _lastOthers)
            if (_remotes.TryGetValue(state.PlayerId, out var character)) character.SetStimGlow(StimGlowOf(state, false));
    }

    /// <summary>The release: the action's sound and effects.</summary>
    void StimRelease(PlayerState s, bool own, string wargear, float elapsed = 0f, ClassicStimActivation? classicRelease = null)
    {
        if (_sound is not null && _soundTriggers?.File(wargear) is { } f)
        {
            var bindings = f.Tag(StimTuning.Action);
            if (bindings.Count > 0) { PostAll(bindings, Track(s.PlayerId, own).Emitter, own, "stim"); _stimSounds++; }
        }
        if (NoStims || _fx is null || _catalogue?.Thrown.GetValueOrDefault(wargear) is not { } fx) return;
        int id = s.PlayerId;
        float stimLife = StimOf(s)?.Lifetime ?? 0f;
        foreach (var p in StimPlays(fx, own ? s : null))
        {
            if (StimPlace(id, p.Marker) is not { } place) continue;
            string marker = p.Marker;
            // stims-1213: the data's play_fx lifetime is 5 s (Master-Crafted 7 s); Classic Extended's stims last 10 s / 12 s, so the effects last the stim's lifetime when it is longer
            // (the faithful profile, Musou and Warfront: the data's lifetime equals the stim's, unchanged; Musou's x3 is not applied here, as before).
            float remaining = MathF.Max(p.Lifetime, stimLife) - elapsed;
            if (remaining > 0f && _fx.Play(p.Name, place.Position, place.Axes, p.Scale <= 0f ? 1f : p.Scale, null, p.Attached ? () => StimPlace(id, marker) : null, remaining) is { } played)
            {
                _stimFx++;
                if (_stimTracks.TryGetValue(id, out var track))
                {
                    track.Effects.RemoveAll(entry => entry.Effect.Age > entry.Effect.Life);
                    track.Effects.Add((played, classicRelease));
                }
            }
        }
    }

    /// <summary>A death ends the stim's effects (they stop emitting, as the data's <c>on_stop_policy</c> says) instead of burning on over the body for the rest of the lifetime.</summary>
    static void StimEndEffects(StimTrack t)
    {
        foreach (var (e, _) in t.Effects) e.Life = Math.Min(e.Life, e.Age + 0.4);
        t.Effects.Clear();
    }

    /// <summary>
    /// fx/stim-original: the effects of the action's entry the player's upgrades choose (<c>actions_by_upgrade</c>: the default entry's five effects; Master-Crafted Wargear
    /// (<c>mp_perk_equipment_effectiveness</c>) has bigger ones and 7 s). <paramref name="own"/> is the own state (its perks are known); another player's perks are not on the wire, so the default entry.
    /// </summary>
    IReadOnlyList<FxPlay> StimPlays(ThrownEffects fx, PlayerState? own)
    {
        var have = new List<string>();
        if (own is { } me && _config is not null && Loadouts.Upgrades(_config, me) is var up) { if (up.First is { } a) have.Add(a); if (up.Second is { } b) have.Add(b); }
        return StimTuning.Effects(fx, have);
    }

    /// <summary>
    /// A stim effect's place: the data's marker on the body (a catalogue marker such as <c>fx_torso</c> or <c>fx_head</c>, or a bone such as <c>rig_r_clavicle</c>); <c>fx_cntr</c>, the
    /// entity's centre, is the model's origin at the feet (the icon's own offset lifts it 2.6 m x its scale). Upright axes (the effects are camera-facing). Null when the model is not there.
    /// </summary>
    (Vector3 Position, Basis Axes)? StimPlace(int id, string marker)
    {
        CharacterViewer? c = _client is not null && id == _client.PlayerId ? _local : _remotes.GetValueOrDefault(id);
        if (c is null || !GodotObject.IsInstanceValid(c) || !c.IsInsideTree()) return null;
        if (marker.Length == 0 || marker.Equals(StimTuning.CentreMarker, StringComparison.OrdinalIgnoreCase)) return (c.GlobalPosition, Basis.Identity);
        if (BodyMarkerWorld(c, marker) is { } at) return (at, Basis.Identity);
        if (c.Skeleton is { } skeleton && skeleton.FindBone(_weaponAssets?.CanonicalBone(marker) ?? marker) is var bone and >= 0)
            return ((skeleton.GlobalTransform * skeleton.GetBoneGlobalPose(bone)).Origin, Basis.Identity);
        return null;
    }

    /// <summary>
    /// Test aid (perks/inert-2): <c>--perks a[,b]</c> asks for the requested class's perks by file name (<c>mp_perk_equipment_double</c>, the
    /// <c>mp_perk_</c> prefix may be left out) or English name, over what the front end's profile asked for. An unknown name is noted and skipped.
    /// </summary>
    SmNet.ClientOptions WithPerkArgs(SmNet.ClientOptions options)
    {
        var args = OS.GetCmdlineUserArgs();
        options = WithSecondArg(options, args);
        int at = Array.IndexOf(args, "--perks");
        if (at < 0 || at + 1 >= args.Length || _config is null) return options;
        int playerClass = options.RequestedClass != SmNet.Protocol.ServerDefaultClass ? options.RequestedClass : 0;
        var choices = Loadouts.PerkChoices(_config, playerClass);
        var picked = new List<byte>();
        foreach (var raw in args[at + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string want = raw.StartsWith("mp_perk_", StringComparison.OrdinalIgnoreCase) ? raw : "mp_perk_" + raw;
            int k = -1;
            for (int i = 0; i < choices.Count && k < 0; i++)
            {
                var perk = _config.Perks[choices[i]];
                if (perk.Name.Equals(want, StringComparison.OrdinalIgnoreCase) || Perks.NameOf(perk).Equals(raw, StringComparison.OrdinalIgnoreCase)) k = i;
            }
            if (k < 0) { _notes.Add($"--perks '{raw}' is no perk of class {playerClass}; skipped"); continue; }
            picked.Add((byte)k);
            GD.Print($"--perks '{raw}': requesting perk choice {k} '{_config.Perks[choices[k]].Name}' (class {playerClass})");
        }
        return picked.Count switch
        {
            0 => options,
            1 => options with { RequestedPerk1 = picked[0] },
            _ => options with { RequestedPerk1 = picked[0], RequestedPerk2 = picked[1] },
        };
    }

    /// <summary>
    /// Test aid (fx/character-visuals): <c>--second &lt;primary&gt;</c> asks for Weapon Versatility's second primary (a name from the class's primary choices; needs the perk, e.g.
    /// <c>--perks secondary_weapon</c>, and a Tactical class).
    /// </summary>
    SmNet.ClientOptions WithSecondArg(SmNet.ClientOptions options, string[] args)
    {
        int at = Array.IndexOf(args, "--second");
        if (at < 0 || at + 1 >= args.Length || _config is null) return options;
        int playerClass = options.RequestedClass != SmNet.Protocol.ServerDefaultClass ? options.RequestedClass : 0;
        var labels = ChoiceLabels(playerClass, WeaponSlot.Ranged);
        int index = ResolveChoice(args[at + 1], labels, "ranged");
        if (index < 0 || index >= SmNet.Protocol.DefaultChoice) { _notes.Add($"--second '{args[at + 1]}' matches no primary of class {playerClass}; skipped"); return options; }
        GD.Print($"--second '{args[at + 1]}': requesting second primary choice {index} '{labels[index]}' (class {playerClass})");
        return options with { RequestedSecond = (byte)index };
    }

    /// <summary><c>--bot-stim-every &lt;s&gt;</c> (test aid, stim-original captures): a standing bot with stims presses the item key 3 s after joining and again every that many seconds (at least the 6 s cooldown).</summary>
    double BotStimDemoEvery => _botStimEvery ??= OS.GetCmdlineUserArgs() is var a && Array.IndexOf(a, "--bot-stim-every") is var i and >= 0 && i + 1 < a.Length
        && double.TryParse(a[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0.0;
    double? _botStimEvery;
    double _botStimLast = double.NegativeInfinity;

    PlayerInput BotStimDemoInput(uint tick)
    {
        bool press = _connectedFor >= 3.0 && _connectedFor - _botStimLast >= Math.Max(BotStimDemoEvery, 6.5);
        if (press) _botStimLast = _connectedFor;
        return new PlayerInput(tick, 0f, 0f, _yaw, press ? InputButtons.Grenade : InputButtons.None, _pitch);
    }

    /// <summary>The bot log's stim counters.</summary>
    string StimStats() => $"stims: uses seen {_stimUsesSeen} (remote {_stimRemoteUses}), sounds {_stimSounds}, effects {_stimFx}";
}
