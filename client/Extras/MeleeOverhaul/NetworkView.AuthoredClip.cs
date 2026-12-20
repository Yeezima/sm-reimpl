using System;
using System.Globalization;
using System.IO;
using Godot;
using SmContent.Extras.MeleeOverhaul;

namespace SmClient;

/// <summary>
/// Melee overhaul M0 spike 3 (test aid; ours): <c>--authored-clip &lt;file.json&gt;</c> plays an authored full-body clip (<c>sm-authored-body-clip/1</c>, from
/// <c>tools/blender/melee_m0_strike.py</c>) on the own character, from its start every <c>--authored-clip-every</c> seconds (default <see cref="DefaultEverySeconds"/>), turned by
/// <c>--authored-clip-yaw</c> degrees about the up axis (default 0; 90 shows the strike from the side behind the usual camera). Only on a server that announced its developer tools
/// (<c>--dev-tools</c>, loopback only); elsewhere it logs one line and does nothing. Drawing only: the simulation, the input and the network are untouched. Logs
/// <c>authored-clip: ...</c> and, once per play, the play's start and contact.
/// </summary>
public partial class NetworkView
{
    /// <summary>Default seconds between two plays of the authored clip (ours, a test aid's choice).</summary>
    public const float DefaultEverySeconds = 2.5f;

    // Read on first use, not in a static initialiser: DevArgs lives in another part of this partial class, whose initialiser may not have run yet.
    static string? _authoredClipFile;
    static bool _authoredClipRead;
    static string? AuthoredClipFile
    {
        get
        {
            if (!_authoredClipRead) { _authoredClipFile = DevArg("--authored-clip"); _authoredClipRead = true; }
            return _authoredClipFile;
        }
    }
    bool _authoredDone, _authoredWaitLogged;
    int _authoredPlays;
    float _authoredLast;

    partial void ExtrasAuthoredClip()
    {
        if (AuthoredClipFile is null) return;
        if (_authoredDone)
        {
            if (_local?.AuthoredClip is { } clip)
            {
                _local.AdvanceAuthoredClip(GetProcessDeltaTime());
                float t = _local.AuthoredClipTime;
                if (t < _authoredLast) { _authoredPlays++; GD.Print($"authored-clip: play {_authoredPlays + 1} ({clip.Name}, contact at {clip.Contact:0.###} s)"); }
                _authoredLast = t;
            }
            return;
        }
        if (_local is null) return;
        if (_client?.Dev is null)
        {
            if (!_authoredWaitLogged) { _authoredWaitLogged = true; GD.Print("authored-clip: waiting for the server's developer tools (start it with --dev-tools on 127.0.0.1); nothing plays without them"); }
            return;
        }
        _authoredDone = true;
        AuthoredBodyClip parsed;
        try { parsed = AuthoredBodyClip.Parse(File.ReadAllText(AuthoredClipFile)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
        { GD.PrintErr($"authored-clip: {AuthoredClipFile} not played: {e.Message}"); return; }
        _authoredEvery = AuthoredArg("--authored-clip-every", DefaultEverySeconds);
        float yaw = AuthoredArg("--authored-clip-yaw", 0f);
        int found = _local.PlayAuthoredClip(parsed, _authoredEvery, yaw);
        _authoredEvery = Math.Max(_authoredEvery, parsed.Length);
        GD.Print($"authored-clip: play 1; {parsed} on the own character, {found} of {parsed.Bones.Count} bones found, every {_authoredEvery:0.##} s, yaw {yaw:0.#} degrees");
    }

    float _authoredEvery;

    static float AuthoredArg(string name, float fallback) =>
        DevArg(name) is { } v && float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && float.IsFinite(f) ? f : fallback;
}
