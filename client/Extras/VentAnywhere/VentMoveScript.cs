using System;
using System.Collections.Generic;
using System.Globalization;
using SmSim;

namespace SmClient.Extras.VentAnywhere;

/// <summary>One step of a scripted input track: the buttons and the stick (camera frame: x right, y forward) held for <see cref="Seconds"/>.</summary>
public readonly record struct MoveStep(InputButtons Buttons, float MoveX, float MoveY, float Seconds);

/// <summary>
/// Vent-anywhere capture aid (plasma-vent-1206 pass 3; client only, test aid, no simulation or protocol change): --dev-script words that drive the own player's moves and vent presses in an F6
/// developer-tools session. Each word becomes a track; tracks started by later words run beside earlier ones (buttons OR, sticks add and clamp), so
/// `--dev-script-step 0.3` with `mvjump:0.8,mvvent:10:0.1` vents while the jump runs.
///   mv:<keys>@<s>/<keys>@<s>/...   keys joined by '+': jump sprint fire reload|vent melee heavy aim grenade fwd back left right none; a step may end in *N.
///   mvvent[:n[:gap[:delay]]]       n Reload taps (default 1) every gap s (0.2) after delay s (0). mvvent:12:0.1 = rapid presses.
///   mvheat[:n[:gap]]               n Fire taps (6, 0.25 s).
///   mvjump[:hold[:dir]]            Jump held hold s (one tap by default): hop, jump-pack take-off (e.g. 0.8), Devastator heavy hop.
///   mvroll[:dir]                   Jump tap with the stick (fwd) held 0.6 s: Tactical roll.
///   mvcharge[:run]                 sprint forward run s (0.8), heavy press (bull rush), forward 1.5 s: off a ledge ahead, the ledge charge.
///   mvledge[:vent]                 handled by the view: plans the nearest ledge run (the ledge bot's planner), faces it and runs it as a ledge charge; with vent, Reload taps
///                                  every 0.2 s from the charge press for 3 s (the rule 6 check: rapid vent presses through the ledge charge).
///   mvface:<deg>, mvstop           handled by the view (yaw 0 = +y, positive turns toward -x; every track ends).
/// </summary>
public static class VentMoveScript
{
    public const float Tap = 0.07f;

    public static bool IsWord(string name) => name is "mv" or "mvvent" or "mvheat" or "mvjump" or "mvroll" or "mvcharge" or "mvledge" or "mvface" or "mvstop";

    public static bool TryTrack(string name, string arg, out List<MoveStep> steps, out string error)
    {
        steps = new List<MoveStep>();
        error = "";
        var parts = arg.Length == 0 ? Array.Empty<string>() : arg.Split(':', StringSplitOptions.TrimEntries);
        switch (name)
        {
            case "mv":
                return TryTimeline(arg, steps, out error);
            case "mvvent":
            case "mvheat":
            {
                bool vent = name == "mvvent";
                if (!Count(parts, 0, vent ? 1 : 6, out int n) || !Seconds(parts, 1, vent ? 0.2f : 0.25f, out float gap) || !Seconds(parts, 2, 0f, out float delay)) { error = $"'{name}:{arg}': want {name}[:count[:gap s[:delay s]]]"; return false; }
                if (gap < Tap + 0.01f) { error = $"'{name}:{arg}': the gap must be at least {Tap + 0.01f:0.00} s"; return false; }
                if (delay > 0f) steps.Add(new(InputButtons.None, 0f, 0f, delay));
                var key = vent ? InputButtons.Reload : InputButtons.Fire;
                for (int i = 0; i < n; i++) { steps.Add(new(key, 0f, 0f, Tap)); steps.Add(new(InputButtons.None, 0f, 0f, gap - Tap)); }
                return true;
            }
            case "mvjump":
            {
                if (!Seconds(parts, 0, Tap, out float hold) || hold < Tap) { error = $"'{name}:{arg}': want mvjump[:hold s[:dir]]"; return false; }
                var (x, y) = (0f, 0f);
                if (parts.Length > 1 && parts[1].Length > 0 && !Direction(parts[1], out x, out y)) { error = $"'{name}:{arg}': '{parts[1]}' is not fwd, back, left or right"; return false; }
                steps.Add(new(InputButtons.Jump, x, y, hold));
                if (x != 0f || y != 0f) steps.Add(new(InputButtons.None, x, y, 0.5f));
                return true;
            }
            case "mvroll":
            {
                string dir = parts.Length > 0 && parts[0].Length > 0 ? parts[0] : "fwd";
                if (!Direction(dir, out float x, out float y)) { error = $"'{name}:{arg}': '{dir}' is not fwd, back, left or right"; return false; }
                steps.Add(new(InputButtons.Jump, x, y, Tap));
                steps.Add(new(InputButtons.None, x, y, 0.6f - Tap));
                return true;
            }
            case "mvcharge":
            {
                if (!Seconds(parts, 0, 0.8f, out float run)) { error = $"'{name}:{arg}': want mvcharge[:run s]"; return false; }
                if (run > 0f) steps.Add(new(InputButtons.Sprint, 0f, 1f, run));
                steps.Add(new(InputButtons.Sprint | InputButtons.MeleeHeavy, 0f, 1f, Tap));
                steps.Add(new(InputButtons.None, 0f, 1f, 1.5f));
                return true;
            }
            default:
                error = $"'{name}' is not a track word";
                return false;
        }
    }

    /// <summary>
    /// <c>mvledge</c>'s track for a planned run that leaves the ground after <paramref name="leavesAfter"/> s: sprint ahead, the heavy press (the charge) shortly before the edge (the ledge
    /// bot's timing: 0.65 of the run less 0.5 s, at least 0.5 s), then ahead until well after the landing; with <paramref name="vent"/> a second track of Reload taps every 0.2 s for 3 s from the press.
    /// </summary>
    public static (List<MoveStep> Run, List<MoveStep>? Vent) LedgeTracks(float leavesAfter, bool vent)
    {
        float chargeAt = MathF.Max(0.5f, 0.65f * leavesAfter - 0.5f);
        var run = new List<MoveStep>
        {
            new(InputButtons.Sprint, 0f, 1f, chargeAt),
            new(InputButtons.Sprint | InputButtons.MeleeHeavy, 0f, 1f, Tap),
            new(InputButtons.None, 0f, 1f, MathF.Max(0f, leavesAfter - chargeAt) + 2.5f),
        };
        if (!vent) return (run, null);
        TryTrack("mvvent", $"15:0.2:{(chargeAt + Tap).ToString(CultureInfo.InvariantCulture)}", out var taps, out _);
        return (run, taps);
    }

    static bool TryTimeline(string arg, List<MoveStep> steps, out string error)
    {
        error = "";
        if (arg.Trim().Length == 0) { error = "'mv:' wants at least one step (keys@seconds)"; return false; }
        foreach (string raw in arg.Split('/', StringSplitOptions.TrimEntries))
        {
            if (raw.Length == 0) { error = $"'mv:{arg}': an empty step"; return false; }
            string step = raw;
            int repeat = 1;
            int star = step.LastIndexOf('*');
            if (star >= 0)
            {
                if (!int.TryParse(step[(star + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out repeat) || repeat < 1 || repeat > 200) { error = $"'mv:{arg}': '{raw}' repeats 1 to 200 times"; return false; }
                step = step[..star];
            }
            int at = step.IndexOf('@');
            if (at < 0) { error = $"'mv:{arg}': '{raw}' wants keys@seconds"; return false; }
            if (!float.TryParse(step[(at + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out float seconds) || !float.IsFinite(seconds) || seconds <= 0f || seconds > 30f) { error = $"'mv:{arg}': '{raw}' holds 0 to 30 s"; return false; }
            if (!TryKeys(step[..at], out var buttons, out float x, out float y, out string bad)) { error = $"'mv:{arg}': '{bad}' is not a key"; return false; }
            for (int i = 0; i < repeat; i++) steps.Add(new(buttons, x, y, seconds));
        }
        if (steps.Count > 400) { error = $"'mv:{arg}': at most 400 steps"; return false; }
        return true;
    }

    public static bool TryKeys(string keys, out InputButtons buttons, out float x, out float y, out string bad)
    {
        buttons = InputButtons.None; x = 0f; y = 0f; bad = "";
        foreach (string k in keys.Split('+', StringSplitOptions.TrimEntries))
        {
            switch (k.ToLowerInvariant())
            {
                case "none": break;
                case "jump": buttons |= InputButtons.Jump; break;
                case "sprint": buttons |= InputButtons.Sprint; break;
                case "fire": buttons |= InputButtons.Fire; break;
                case "reload": case "vent": buttons |= InputButtons.Reload; break;
                case "melee": buttons |= InputButtons.Melee; break;
                case "heavy": buttons |= InputButtons.MeleeHeavy; break;
                case "aim": buttons |= InputButtons.Aim; break;
                case "grenade": buttons |= InputButtons.Grenade; break;
                default:
                    if (!Direction(k, out float dx, out float dy)) { bad = k; return false; }
                    x = Math.Clamp(x + dx, -1f, 1f); y = Math.Clamp(y + dy, -1f, 1f);
                    break;
            }
        }
        return true;
    }

    static bool Direction(string word, out float x, out float y)
    {
        (x, y) = word.ToLowerInvariant() switch { "fwd" or "forward" => (0f, 1f), "back" => (0f, -1f), "left" => (-1f, 0f), "right" => (1f, 0f), _ => (float.NaN, float.NaN) };
        if (float.IsNaN(x)) { x = y = 0f; return false; }
        return true;
    }

    static bool Count(string[] parts, int i, int fallback, out int n)
    {
        n = fallback;
        if (i >= parts.Length || parts[i].Length == 0) return true;
        return int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n is >= 1 and <= 100;
    }

    static bool Seconds(string[] parts, int i, float fallback, out float s)
    {
        s = fallback;
        if (i >= parts.Length || parts[i].Length == 0) return true;
        return float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out s) && float.IsFinite(s) && s is >= 0f and <= 30f;
    }

    public static float? Face(string arg) =>
        float.TryParse(arg.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float deg) && float.IsFinite(deg) ? deg * MathF.PI / 180f : null;

    public static (InputButtons Buttons, float X, float Y) At(IReadOnlyList<(List<MoveStep> Steps, double Start)> tracks, double now, List<int>? done = null)
    {
        var b = InputButtons.None;
        float x = 0f, y = 0f;
        for (int t = 0; t < tracks.Count; t++)
        {
            double into = now - tracks[t].Start;
            if (into < 0) continue;
            bool found = false;
            foreach (var s in tracks[t].Steps)
            {
                if (into < s.Seconds) { b |= s.Buttons; x += s.MoveX; y += s.MoveY; found = true; break; }
                into -= s.Seconds;
            }
            if (!found) done?.Add(t);
        }
        return (b, Math.Clamp(x, -1f, 1f), Math.Clamp(y, -1f, 1f));
    }
}
