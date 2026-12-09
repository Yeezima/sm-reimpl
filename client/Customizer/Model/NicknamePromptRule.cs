using System;
using System.Collections.Generic;
using System.Linq;

namespace SmClient.Customizer.Model;

/// <summary>
/// When the first-start NICKNAME prompt shows over the main menu (batch 11, owner cards 38 and 39, 2026-12-09, plate 3; ours). Asked once: the asked flag (<see cref="GameOptions.NicknameAsked"/>) is saved
/// when the prompt opens, so it never comes back, whatever was answered. Never in a run nobody plays by hand: headless, a test bot, a <c>--connect</c> or demo launch, the UI self-test, a windowed
/// test run (<c>godot.cmd --windowed</c> adds <c>--test-window</c>) or any screenshot or scripted run, unless <see cref="ForceFlag"/> forces it (self-test and captures). Engine-free.
/// </summary>
public static class NicknamePromptRule
{
    /// <summary><c>--nickname-prompt</c>: show the prompt even when it was asked or the run is a test (screenshots and captures of plate 3).</summary>
    public const string ForceFlag = "nickname-prompt";

    /// <summary>Launch flags of runs nobody plays by hand (test aids, bots, joins and replays, scripted screens): the prompt stays away.</summary>
    public static readonly IReadOnlySet<string> QuietFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "bot", "connect", "play-demo", "observe", "spectate", "ui-selftest", "test-window", "screenshot", "screenshot-every", "quit-after", "menu-screen", "auto-join", "controls-screen",
        "hud-demo", "aim-test", "demo-profile", "demo-look", "arm-back-prompt", "arm-tab", "show-tooltip", "hover-at", "options-toast", "preview-switch-to", "warfront-selftest",
    };

    /// <summary>
    /// Whether the prompt shows now: forced by <see cref="ForceFlag"/>, else only when it was never asked, the run draws a window (<paramref name="headless"/> false) and no
    /// <see cref="QuietFlags">quiet flag</see> was given (<paramref name="flags"/>: the launch's flag names without the dashes).
    /// </summary>
    public static bool ShouldAsk(bool asked, bool headless, IEnumerable<string> flags)
    {
        var names = flags as ICollection<string> ?? flags.ToList();
        if (names.Any(f => f.Equals(ForceFlag, StringComparison.OrdinalIgnoreCase))) return true;
        return !asked && !headless && !names.Any(QuietFlags.Contains);
    }
}
