using System.Globalization;

namespace SmNet;

/// <summary>
/// The QA input script (<c>--input-script</c>, a classified test aid, off by default; owner 2026-12-08 item 8, kept from the pistol hop arm QA of 2026-12-06; docs/commands.md
/// "Input script"): a scripted own-player route a human client plays through Godot's own input queue, so a capture shows the local player's predicted view with real inputs.
/// Engine-free so it can be tested: the Godot client (<c>NetworkView.InputScript.cs</c>) parses the script here and turns each step into input events. The simulation, the
/// protocol and the server never use it, and a client without <c>--input-script</c> never reads it.
/// </summary>
public static class InputScriptPlan
{
    /// <summary>The switch that turns the aid on (its value is the script).</summary>
    public const string Flag = "--input-script";

    /// <summary>Seconds after the client is connected and alive before the script's time 0, unless <c>--input-script-start</c> says otherwise.</summary>
    public const double DefaultStartSeconds = 3.0;

    /// <summary>How long a <c>tapLMB</c> / <c>tapRMB</c> holds the button, seconds (<c>tapLMB0</c>: pressed and released in the same frame).</summary>
    public const double TapSeconds = 0.06;

    public enum Kind { Mark, Quit, Turn, Pan, Tap, Press, Release, Unknown }

    public enum Mouse { None, Left, Right }

    /// <summary>
    /// One step: when (seconds from the script's start), the text as written, and what it does. <see cref="Value"/> is the pixels of a <see cref="Kind.Turn"/> or the degrees a second of a
    /// <see cref="Kind.Pan"/>; <see cref="Button"/> the mouse button of a tap, press or release (none: <see cref="KeyName"/>, a Godot key name the client resolves); <see cref="SameFrame"/> a tap released at once.
    /// </summary>
    public readonly record struct Step(double At, string Op, Kind Kind, float Value = 0f, Mouse Button = Mouse.None, string KeyName = "", bool SameFrame = false);

    /// <summary>
    /// Reads a script <c>"t:op;t:op;..."</c>: steps in time order (equal times keep their written order), and one line for each part that has no readable time (it is left out).
    /// </summary>
    public static (IReadOnlyList<Step> Steps, IReadOnlyList<string> Errors) Parse(string? script)
    {
        var steps = new List<Step>();
        var errors = new List<string>();
        foreach (var part in (script ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int colon = part.IndexOf(':');
            if (colon > 0 && double.TryParse(part[..colon], NumberStyles.Float, CultureInfo.InvariantCulture, out var at) && double.IsFinite(at) && at >= 0)
                steps.Add(Classify(at, part[(colon + 1)..].Trim()));
            else errors.Add($"cannot read step '{part}'");
        }
        return (steps.OrderBy(s => s.At).ToList(), errors);   // OrderBy is stable
    }

    /// <summary>What one op does (case-insensitive): <c>mark=name</c>, <c>quit</c>, <c>turn=px</c>, <c>pan=deg_per_s</c> (0 stops), <c>tapLMB</c>/<c>tapRMB</c>[<c>0</c>], <c>+KEY</c>/<c>-KEY</c>, <c>+LMB</c>/<c>-RMB</c>.</summary>
    public static Step Classify(double at, string op)
    {
        string o = op.ToLowerInvariant();
        if (o.StartsWith("mark=", StringComparison.Ordinal)) return new(at, op, Kind.Mark);
        if (o == "quit") return new(at, op, Kind.Quit);
        if (o.StartsWith("turn=", StringComparison.Ordinal) && Number(o[5..]) is { } px) return new(at, op, Kind.Turn, px);
        if (o.StartsWith("pan=", StringComparison.Ordinal) && Number(o[4..]) is { } dps) return new(at, op, Kind.Pan, dps);
        if (o.StartsWith("tap", StringComparison.Ordinal) && o[3..] is "lmb" or "rmb" or "lmb0" or "rmb0")
            return new(at, op, Kind.Tap, Button: o[3] == 'l' ? Mouse.Left : Mouse.Right, SameFrame: o.EndsWith('0'));
        if (o.Length > 1 && o[0] is '+' or '-')
        {
            var kind = o[0] == '+' ? Kind.Press : Kind.Release;
            string name = o[1..];
            if (name is "lmb" or "rmb") return new(at, op, kind, Button: name == "lmb" ? Mouse.Left : Mouse.Right);
            // A digit is Godot's "Key1" (a bare number would parse as the key enum's raw value); any other name must start with a letter and is resolved by the client.
            if (name.Length == 1 && char.IsAsciiDigit(name[0])) return new(at, op, kind, KeyName: "Key" + name);
            if (char.IsAsciiLetter(name[0]) && name.All(char.IsAsciiLetterOrDigit)) return new(at, op, kind, KeyName: op[1..]);
        }
        return new(at, op, Kind.Unknown);
    }

    static float? Number(string s) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && float.IsFinite(v) ? v : null;
}
