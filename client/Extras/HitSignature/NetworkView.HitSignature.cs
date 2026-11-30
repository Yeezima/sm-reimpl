using System.Linq;
using Godot;
using SmClient.Extras.HitSignature;
using SmContent;

namespace SmClient;

/// <summary>
/// hit-signatures, added content (Classic Extended only, <see cref="HitSignatureRules.On"/>): the armour crunch (<c>--armour-crunch a1|a2|a3|b1|b2|off</c>, <c>--old-armour-crunch</c> = off)
/// and treatment B, "readable signature" (<c>--hit-signature b</c>): the contact flash at an own hit's contact and the break tick. Every hook returns at once outside Classic Extended, so
/// Faithful, Musou Mode and Warfront play exactly what the core plays. Core: <c>client/NetworkView.HitSignatureCore.cs</c>.
/// </summary>
public partial class NetworkView
{
    bool HitSignatureExtended => HitSignatureRules.On(MatchExtras);

    /// <summary>The crunch asked for (<c>--old-armour-crunch</c> wins); an unknown name is off with a line at the start.</summary>
    string ArmourCrunchArg => _armourCrunchArg ??= CmdFlag("old-armour-crunch") ? "off" : CmdArg("armour-crunch")?.Trim().ToLowerInvariant() is { } c && HitSignatureRules.CrunchNames.Contains(c) ? c : HitSignatureRules.DefaultCrunch;
    string? _armourCrunchArg;

    /// <summary>Treatment B is live: asked for, in Classic Extended.</summary>
    bool ReadableSignature => HitSignatureExtended && HitSignatureArg == "b";

    partial void ExtrasHitSignatureOn(ref bool readable, ref string crunch)
    {
        readable = ReadableSignature;
        string asked = CmdArg("armour-crunch") ?? "";
        if (!HitSignatureExtended)
        {
            crunch = asked.Length > 0 || CmdFlag("old-armour-crunch") ? $"off (--armour-crunch {asked} ignored: added content, Classic Extended only)" : "off";
            return;
        }
        crunch = asked.Length > 0 && !HitSignatureRules.CrunchNames.Contains(asked.Trim().ToLowerInvariant()) ? $"off ('{asked}' is not one of {string.Join(", ", HitSignatureRules.CrunchNames)})" : ArmourCrunchArg;
    }

    partial void ExtrasArmourHitSound(string hitEvent, bool melee, ref VoiceOffset shape, ref string? layerEvent, ref VoiceOffset layerOffset, ref bool originalSwitched)
    {
        if (!HitSignatureExtended || HitSignatureRules.Crunch(ArmourCrunchArg, melee) is not { IsOff: false } set) return;
        shape = set.Shape;
        if (set.Layer is { } layer && _audio is not null && _audio.HasEvent(layer))
        {
            layerEvent = layer;
            layerOffset = set.LayerOffset;
            originalSwitched = set.OriginalSwitched;
        }
    }

    partial void ExtrasHitBroke(int victim, bool own)
    {
        if (!ReadableSignature || !own || _sound is null || _client is null) return;
        int ownId = _client.PlayerId;
        var at = new SoundEmitter { Own = true, Follow = () => PlayerSoundPoint(ownId), Label = "break tick", OneShot = true };
        var play = _sound.Post(HitSignatureRules.BreakEvent, at, offset: new VoiceOffset(HitSignatureRules.BreakTickDb));
        if (LogHitSignature) GD.Print($"HITSIG t {_connectedFor:F3} ms {Time.GetTicksMsec()} break tick P{victim} event {HitSignatureRules.BreakEvent} {HitSignatureRules.BreakTickDb:0} dB voices {play?.Voices.Count ?? 0}");
    }

    int _contactFlashes;

    partial void ExtrasHitContact(int victim, int attacker, Vector3 contact, Vector3 dir, HitStruck struck, bool melee, bool own, double delay)
    {
        if (!ReadableSignature || !own || GetViewport()?.GetCamera3D() is not { } camera) return;
        float distance = camera.GlobalPosition.DistanceTo(contact);
        float radius = HitSignatureRules.FlashWorldRadius(distance, camera.Fov);
        var (r, g, b) = HitSignatureRules.FlashColour(struck, 0);
        var material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add, NoDepthTest = false, AlbedoColor = Color.Color8(r, g, b, 255), RenderPriority = 10,
        };
        var mesh = new MeshInstance3D { Name = "HitSignatureFlash", Mesh = new SphereMesh { Radius = radius, Height = radius * 2f, RadialSegments = 12, Rings = 6 }, MaterialOverride = material, Visible = delay <= 0.0, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(mesh);
        mesh.GlobalPosition = contact;
        var tween = mesh.CreateTween();
        if (delay > 0.0) { tween.TweenInterval(delay); tween.TweenCallback(Callable.From(() => mesh.Visible = true)); }
        tween.TweenInterval(HitSignatureRules.FlashFullSeconds);
        var (r2, g2, b2) = HitSignatureRules.FlashColour(struck, HitSignatureRules.FlashSeconds);
        tween.TweenProperty(material, "albedo_color", Color.Color8(r2, g2, b2, 0), HitSignatureRules.FlashFadeSeconds);
        tween.TweenCallback(Callable.From(mesh.QueueFree));
        _contactFlashes++;
        if (LogHitSignature) GD.Print($"HITSIG t {_connectedFor:F3} ms {Time.GetTicksMsec()} flash P{victim} struck {HitStruckRules.Name(struck)} radius {radius:F3} m at {distance:F1} m (fov {camera.Fov:F0}) delay {delay * 1000:F0} ms (total {_contactFlashes})");
    }
}
