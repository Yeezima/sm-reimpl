using System;
using System.Collections.Generic;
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
    string ArmourCrunchArg => _armourCrunchArg ??= HitSignatureRules.CrunchFor(CmdArg("armour-crunch"), CmdFlag("old-armour-crunch"));   // review finding 4: an unknown name plays off, as the start line says
    string? _armourCrunchArg;

    /// <summary><c>--old-crunch-whole-hit</c> (restore switch, sounds-bubble-1213 A2): the crunch's shape on the whole armour post (every layer), as before.</summary>
    bool OldCrunchWholeHit => _oldCrunchWholeHit ??= CmdFlag("old-crunch-whole-hit");
    bool? _oldCrunchWholeHit;

    /// <summary>Treatment B is live: asked for, in Classic Extended.</summary>
    bool ReadableSignature => HitSignatureExtended && HitSignatureArg == "b";

    partial void ExtrasHitSignatureOn(ref bool readable, ref string crunch)
    {
        readable = ReadableSignature;
        if (readable) FlashPoolBuild();   // review F3: the pool and its material at load, not at the first hit
        string asked = CmdArg("armour-crunch") ?? "";
        if (!HitSignatureExtended)
        {
            crunch = asked.Length > 0 || CmdFlag("old-armour-crunch") ? $"off (--armour-crunch {asked} ignored: added content, Classic Extended only)" : "off";
            return;
        }
        crunch = !string.IsNullOrWhiteSpace(asked) && !CmdFlag("old-armour-crunch") && !HitSignatureRules.CrunchNames.Contains(asked.Trim().ToLowerInvariant())
            ? $"off ('{asked}' is not one of {string.Join(", ", HitSignatureRules.CrunchNames)})" : ArmourCrunchArg;   // the line and the sound both from HitSignatureRules.CrunchFor (review finding 4)
    }

    partial void ExtrasArmourHitSound(string hitEvent, bool melee, ref VoiceOffset shape, ref string? layerEvent, ref VoiceOffset layerOffset, ref bool originalSwitched)
    {
        if (!HitSignatureExtended || HitSignatureRules.Crunch(ArmourCrunchArg, melee) is not { IsOff: false } whole) return;
        var set = HitSignatureRules.ClangOnly(whole, hitEvent, OldCrunchWholeHit);   // sounds-bubble-1213 A2: the clang only, the hit's body at full length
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

    partial void ExtrasHitSignatureDefault(ref string treatment)
    {
        if (HitSignatureExtended) treatment = HitSignatureRules.DefaultTreatment;   // off since the owner's 2026-12-06 "old look default" (the 2026-12-02 pick was B)
    }

    // ---- borrowed sparks (Classic Extended, owner 2026-12-02) ----

    readonly HitSignatureRules.BorrowedContacts _borrowedContact = new();

    partial void ExtrasMeleeContactBorrow(string wargear, bool heavy, int step, ref string? system)
    {
        if (!HitSignatureExtended || _meleeContactTables is null) return;   // before the melee hit containers are in, nothing is known yet (and nothing is cached)
        // Fix 6 (QA 2026-12-02): a "none" is kept only once the melee contact effects are built (MeleeContactSystemOf finds a step's contact only then); before that it is asked again.
        bool ready = _contactMeleeBuilt && _catalogue is not null && _soundTriggers is not null;
        var borrowed = _borrowedContact.Get(wargear, heavy, step, ready, (h, s) => MeleeContactSystemOf(wargear, h, s), out bool computed);
        if (computed && LogHitSignature) GD.Print($"HITSIG borrowed contact {wargear} {(heavy ? "heavy" : "light")} step {step}: {borrowed ?? "none"}{(borrowed is null && !ready ? " (contact effects not built yet: asked again next strike)" : "")}");
        system = borrowed;
    }

    // ---- treatment B's contact flash: a pool (review F3, 2026-12-02) ----

    sealed class FlashSlot
    {
        public required MeshInstance3D Mesh;
        public required StandardMaterial3D Material;
        public double Start;
        public HitStruck Struck;
        public bool Live;
    }

    FlashSlot[]? _flashPool;
    int _flashNext, _flashWarmFrames;
    int _contactFlashes;

    /// <summary>Builds the pool once (at the start line, while treatment B is live): one shared unit sphere, <see cref="HitSignatureRules.FlashPoolSize"/> nodes, a material each, warmed by one draw.</summary>
    void FlashPoolBuild()
    {
        if (_flashPool is not null) return;
        var sphere = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 12, Rings = 6 };
        _flashPool = new FlashSlot[HitSignatureRules.FlashPoolSize];
        for (int i = 0; i < _flashPool.Length; i++)
        {
            var material = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add, NoDepthTest = false, AlbedoColor = new Color(1f, 1f, 1f, 0f), RenderPriority = 10,
            };
            var mesh = new MeshInstance3D { Name = $"HitSignatureFlash{i}", Mesh = sphere, MaterialOverride = material, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(mesh);
            _flashPool[i] = new FlashSlot { Mesh = mesh, Material = material };
        }
        _flashWarmFrames = 3;   // the first slot draws (transparent, additive: nothing shows) in front of the camera for two frames, so the first hit does not compile the material
    }

    partial void ExtrasHitContact(int victim, int attacker, Vector3 contact, Vector3 dir, HitStruck struck, bool melee, bool own, double delay)
    {
        if (!ReadableSignature || !own || GetViewport()?.GetCamera3D() is not { } camera) return;
        FlashPoolBuild();
        float distance = camera.GlobalPosition.DistanceTo(contact);
        float radius = HitSignatureRules.FlashWorldRadius(distance, camera.Fov);
        var slot = _flashPool![_flashNext];
        _flashNext = (_flashNext + 1) % _flashPool.Length;
        _flashWarmFrames = 0;
        slot.Start = _connectedFor + delay;
        slot.Struck = struck;
        slot.Live = true;
        slot.Mesh.GlobalPosition = contact;
        slot.Mesh.Scale = new Vector3(radius, radius, radius);
        FlashSlotShow(slot, 0.0);
        _contactFlashes++;
        if (LogHitSignature) GD.Print($"HITSIG t {_connectedFor:F3} ms {Time.GetTicksMsec()} flash P{victim} struck {HitStruckRules.Name(struck)} radius {radius:F3} m at {distance:F1} m (fov {camera.Fov:F0}) delay {delay * 1000:F0} ms (total {_contactFlashes}, pool {_flashPool.Length})");
    }

    /// <summary>A live slot <paramref name="age"/> s after its contact: hidden before it (the tracer's travel), the colour and fade of the rules during it, freed after it.</summary>
    static void FlashSlotShow(FlashSlot slot, double age)
    {
        if (age < 0.0) { slot.Mesh.Visible = false; return; }
        if (age >= HitSignatureRules.FlashSeconds) { slot.Live = false; slot.Mesh.Visible = false; return; }
        var (r, g, b) = HitSignatureRules.FlashColourBlend(slot.Struck, age);
        slot.Material.AlbedoColor = Color.Color8(r, g, b, (byte)MathF.Round(255f * HitSignatureRules.FlashAlpha(age)));
        slot.Mesh.Visible = true;
    }

    /// <summary>Per frame (the Extras dispatcher): the live flashes' fade, and the pool's warm-up draw.</summary>
    void HitSignatureFlashFrame()
    {
        if (_flashPool is null) return;
        if (_flashWarmFrames > 0 && GetViewport()?.GetCamera3D() is { } camera)
        {
            var warm = _flashPool[0];
            warm.Material.AlbedoColor = new Color(1f, 1f, 1f, 0f);
            warm.Mesh.Scale = new Vector3(0.05f, 0.05f, 0.05f);
            warm.Mesh.GlobalPosition = camera.GlobalPosition - camera.GlobalBasis.Z * 2f;
            warm.Mesh.Visible = --_flashWarmFrames > 0;
            return;
        }
        foreach (var slot in _flashPool)
            if (slot.Live) FlashSlotShow(slot, _connectedFor - slot.Start);
    }
}
