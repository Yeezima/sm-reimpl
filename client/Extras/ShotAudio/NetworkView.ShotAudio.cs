using System.Linq;
using Godot;
using SmContent;
using SmContent.Extras.ShotAudio;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// audio-1220 W1 (c), added content (Classic Extended only, <see cref="ShotAudioRules.On"/>): the bolt fly-by and the armour crack, built at run time from SM1's own events (rules and values in
/// <see cref="ShotAudioRules"/>). The hook returns at once outside Classic Extended, so Faithful, Musou Mode and Warfront play exactly what the core plays. Core call: <c>SoundShot</c> in
/// <c>client/NetworkView.Sound.cs</c>. Rollback: <c>--old-bolt-flyby</c>, <c>--old-armour-crack</c>. Log: <c>--log-sound shotaudio</c> (a <c>FLYBY</c> / <c>CRACK</c> line per sound).
/// </summary>
public partial class NetworkView
{
    bool OldBoltFlyBy => _oldBoltFlyBy ??= CmdFlag("old-bolt-flyby");
    bool? _oldBoltFlyBy;
    bool OldArmourCrack => _oldArmourCrack ??= CmdFlag("old-armour-crack");
    bool? _oldArmourCrack;

    readonly ShotAudioRules.Cooldown _flyByGate = new(ShotAudioRules.FlyByCooldown), _crackGate = new(ShotAudioRules.CrackCooldown);
    int _flyBys, _cracks;

    partial void ExtrasShotHeard(ShotView shot, int victim, bool ownVictim)
    {
        if (!ShotAudioRules.On(MatchExtras) || _client is null || _config is null || _soundTriggers is null || _sound is null || _audio is null) return;
        if (shot.Weapon < 0 || shot.Weapon >= _config.Weapons.Count) return;
        var me = _client.Predicted;
        var shooter = _lastOthers.FirstOrDefault(o => o.PlayerId == shot.Shooter);
        bool shooterKnown = shooter.PlayerId == shot.Shooter && shot.Shooter > 0;
        if (!OldBoltFlyBy && !ownVictim && me.Alive && shooterKnown) BoltFlyBy(shot, me, shooter);
        if (!OldArmourCrack) ArmourCrack(shot, victim, ownVictim, me);
    }

    void BoltFlyBy(ShotView shot, PlayerState me, PlayerState shooter)
    {
        var spec = _config!.Weapons[shot.Weapon];
        if (spec.Delivery != DeliveryKind.Raycast || !ShotAudioRules.IsBolt(_soundTriggers!.HitSound(spec.Name))) return;
        bool ally = shooter.Team == me.Team && me.Team != Team.None;
        if (ShotAudioRules.FlyBy(Combat.EyePosition(shooter, _config), shot.End, Combat.EyePosition(me, _config), ally) is not { } f) return;
        if (!_flyByGate.Admit(shot.Shooter, _connectedFor) || !_audio!.HasEvent(ShotAudioRules.FlyByEvent)) return;
        var at = ToGodot(f.Closest);
        var main = new SoundEmitter { Position = at, Label = $"bolt fly-by of P{shot.Shooter}", OneShot = true };
        var layer = new SoundEmitter { Position = at, Label = $"bolt fly-by of P{shot.Shooter} (zip layer)", OneShot = true };
        var gain = new VoiceOffset(f.GainDb);
        var play = _sound!.Post(ShotAudioRules.FlyByEvent, main, offset: ShotAudioRules.FlyByShape.Plus(gain));
        _sound.Post(ShotAudioRules.FlyByEvent, layer, offset: ShotAudioRules.FlyByLayer.Plus(gain));
        _flyBys++;
        CountSound("bolt fly-by");
        if (LogSound("shotaudio"))
            GD.Print($"FLYBY t {_connectedFor:F3} shooter P{shot.Shooter} {(ally ? "ally" : "enemy")} passed {f.Distance:F2} m gain {f.GainDb:F1} dB | {VoiceMixText(play, main, ShotAudioRules.FlyByShape.Plus(gain))}");
    }

    void ArmourCrack(ShotView shot, int victim, bool ownVictim, PlayerState me)
    {
        bool body = shot.Hit is ShotHit.Body or ShotHit.Head;
        if (!body) return;
        var v = _lastOthers.FirstOrDefault(o => o.PlayerId == victim);
        bool ally = !ownVictim && victim > 0 && v.PlayerId == victim && v.Team == me.Team && me.Team != Team.None;
        float distance = ally ? System.Numerics.Vector3.Distance(v.Position, me.Position) : float.PositiveInfinity;
        if (!ShotAudioRules.Cracks(body, shot.Armoured, ownVictim, ally, distance)) return;
        int key = ownVictim ? _client!.PlayerId : victim;
        if (!_crackGate.Admit(key, _connectedFor) || !_audio!.HasEvent(ShotAudioRules.CrackEvent)) return;
        var where = ToGodot(shot.End);
        var main = new SoundEmitter { Position = where, Label = $"armour crack on P{key}", OneShot = true };
        // The own player's crack is placed toward his shooter, as his impact (no behind cue); an ally's at the hit.
        using var scope = ownVictim ? OwnVictimHit(main, key, shot.Shooter, ref where) : default;
        var layer = new SoundEmitter { Position = main.Position, Label = $"armour crack on P{key} (body layer)", OneShot = true };
        // Only the break's one-shot layer: the event's own-player warning loop is a switched action, and these emitters are not the own player's.
        main.Switches.Set(AudioCatalog.ActionFilterGroup, AudioCatalog.UnswitchedOnly);
        layer.Switches.Set(AudioCatalog.ActionFilterGroup, AudioCatalog.UnswitchedOnly);
        var mix = SoundMixPass.Hit(SoundSystem.MixClassic).Plus(new VoiceOffset(ShotAudioRules.CrackGainDb(ownVictim, distance)));   // an ally's crack falls off with his distance (the break plays flat)
        var play = _sound!.Post(ShotAudioRules.CrackEvent, main, offset: ShotAudioRules.CrackShape.Plus(mix));
        _sound.Post(ShotAudioRules.CrackEvent, layer, offset: ShotAudioRules.CrackLayer.Plus(mix));
        _cracks++;
        CountSound("armour crack");
        if (LogSound("shotaudio"))
            GD.Print($"CRACK t {_connectedFor:F3} on P{key} ({(ownVictim ? "own" : $"ally at {distance:F1} m")}) shooter P{shot.Shooter} | {VoiceMixText(play, main, ShotAudioRules.CrackShape.Plus(mix))}");
    }
}
