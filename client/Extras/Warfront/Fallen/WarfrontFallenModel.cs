using System;
using System.Collections.Generic;
using System.Globalization;
using SmClient.Looks;
using SmSim.Extras.Warfront;
using SmSim.Extras.Warfront.Campaign;

namespace SmClient.Extras.Warfront.Fallen;

/// <summary>How a value segment of the fallen panel is coloured: off-white text, the light-red warning (the cost of a wipe), the kit's gold (what is kept).</summary>
public enum WarfrontFallenTone { Text, Warn, Gold }

/// <summary>One piece of a row's value ("VARRO STANDING"): pieces stay whole on a line and wrap as units.</summary>
public readonly record struct WarfrontFallenSegment(string Text, WarfrontFallenTone Tone = WarfrontFallenTone.Text);

/// <summary>One row of the fallen panel: a dim caption ("NEAREST AID") over its value pieces.</summary>
public sealed record WarfrontFallenRow(string Caption, IReadOnlyList<WarfrontFallenSegment> Segments);

/// <summary>Someone who could revive the fallen player: a standing human of the squad or a standing retainer, with the flat distance to the fallen body.</summary>
public readonly record struct WarfrontFallenAid(string Name, float Metres);

/// <summary>Another human of the battle and whether he stands.</summary>
public readonly record struct WarfrontFallenBrother(string Name, bool Standing);

/// <summary>
/// The battle the player fell in, as the client knows it: the Hub's current target (kind and lane; null when the Hub has not named one), the lane's front (node 1 to 3) and whether the lane was ever
/// advanced, and the Battle section's waves (the HQ defence only; 0 when none).
/// </summary>
public sealed record WarfrontFallenBattle(WarfrontTargetKind? Kind, int Lane, int Front, bool LaneAdvanced, int Wave, int Waves, string FortressName = "ORK FORTRESS");

/// <summary>Everything the fallen screen shows this frame (all from data the client already has; no wire change).</summary>
public sealed record WarfrontFallenInputs
{
    public WarfrontDownPhase Phase { get; init; }
    /// <summary>Seconds left of the phase (the revive window while downed, the wait for the return while spectating), run on between the Down sections.</summary>
    public float SecondsLeft { get; init; }
    /// <summary>The nearest standing helper (null: nobody stands).</summary>
    public WarfrontFallenAid? Aid { get; init; }
    /// <summary>The own retainers in this battle: standing, down, and out of it (all 0: the player has no retainers in this battle).</summary>
    public int SquadStanding { get; init; }
    public int SquadDown { get; init; }
    public int SquadOut { get; init; }
    public IReadOnlyList<WarfrontFallenBrother> Brothers { get; init; } = [];
    public WarfrontFallenBattle? Battle { get; init; }
    /// <summary>Whom the spectator camera follows (empty: the server has not named one yet).</summary>
    public string WatchName { get; init; } = "";
    /// <summary>The key cap of the next view (the spectator's F).</summary>
    public string NextViewKey { get; init; } = "F";
}

/// <summary>
/// Death screen redesign M5 (lead 43; owner-approved 2026-12-01): Warfront's own fallen screen in the Classic death screen's style (the same frame, fonts, 75 % scale and zones). Engine-free: the words,
/// the six rows and the footer from what the client already has. The centre says FALLEN and the phase's countdown ("REVIVE WINDOW 0:18" while downed, "BACK IN THE FIGHT IN 0:47" while spectating); the panel
/// holds NEAREST AID, SQUAD, BROTHERS, BATTLE, IF ALL FALL and KEPT; the footer "A BROTHER CAN REVIVE YOU" while downed, "WATCHING &lt;NAME&gt;" and the key cap F + "NEXT VIEW" while spectating.
/// "FELLED BY &lt;enemy type&gt;" is a later step (the client does not know which enemy struck). <b>Added content; kind ours.</b>
/// </summary>
public static class WarfrontFallenModel
{
    public const string Title = "FALLEN";
    public const string AidCaption = "NEAREST AID", SquadCaption = "SQUAD", BrothersCaption = "BROTHERS", BattleCaption = "BATTLE", CostCaption = "IF ALL FALL", KeptCaption = "KEPT";
    public const string Kept = "XP AND RETAINERS ARE KEPT";
    public const string NobodyStands = "NOBODY STANDS", NoRetainers = "NO RETAINERS", NoBrothers = "NONE";
    public const string ReviveHint = "A BROTHER CAN REVIVE YOU", Watching = "WATCHING", WatchingSquad = "THE SQUAD", NextView = "NEXT VIEW";
    public const string FrontFallsBack = "THE FRONT FALLS BACK", CampaignEnds = "THE CAMPAIGN ENDS", LaneFallsBack = "THE LANE FALLS BACK", BackToShip = "BACK TO THE THUNDERHAWK";

    /// <summary>Whether the screen applies: a fallen phase (downed or spectating as a fallen player).</summary>
    public static bool Shows(WarfrontDownPhase phase) => phase is WarfrontDownPhase.Downed or WarfrontDownPhase.Spectator;

    /// <summary>"0:18": whole seconds rounded up, as the spectator HUD's clock.</summary>
    public static string Clock(double seconds)
    {
        int s = Math.Max(0, (int)Math.Ceiling(seconds - 1e-4));
        return $"{s / 60}:{s % 60:00}";
    }

    /// <summary>The centre countdown: "REVIVE WINDOW 0:18" while downed, "BACK IN THE FIGHT IN 0:47" while spectating; empty otherwise.</summary>
    public static string Countdown(WarfrontDownPhase phase, float seconds) => phase switch
    {
        WarfrontDownPhase.Downed => "REVIVE WINDOW " + Clock(seconds),
        WarfrontDownPhase.Spectator => "BACK IN THE FIGHT IN " + Clock(seconds),
        _ => "",
    };

    /// <summary>"14 M": whole flat metres, at least 1.</summary>
    public static string Metres(float m) => Math.Max(1, (int)MathF.Round(m)).ToString(CultureInfo.InvariantCulture) + " M";

    /// <summary>The six rows, in the approved order.</summary>
    public static List<WarfrontFallenRow> Rows(WarfrontFallenInputs input) =>
    [
        new(AidCaption, input.Aid is { } aid ? [new(Upper(aid.Name)), new(Metres(aid.Metres))] : [new(NobodyStands, WarfrontFallenTone.Warn)]),
        new(SquadCaption, Squad(input)),
        new(BrothersCaption, Brothers(input.Brothers)),
        new(BattleCaption, Battle(input.Battle)),
        new(CostCaption, [new(WipeCost(input.Battle), WarfrontFallenTone.Warn)]),
        new(KeptCaption, [new(Kept, WarfrontFallenTone.Gold)]),
    ];

    /// <summary>"3 STAND", then "1 DOWN" and "2 OUT" when not zero; "NO RETAINERS" when the player has none in this battle.</summary>
    public static List<WarfrontFallenSegment> Squad(WarfrontFallenInputs input)
    {
        if (input.SquadStanding + input.SquadDown + input.SquadOut <= 0) return [new(NoRetainers)];
        var list = new List<WarfrontFallenSegment> { new($"{input.SquadStanding} STAND") };
        if (input.SquadDown > 0) list.Add(new($"{input.SquadDown} DOWN"));
        if (input.SquadOut > 0) list.Add(new($"{input.SquadOut} OUT"));
        return list;
    }

    /// <summary>Each other human, "VARRO STANDING" or "TIBERON FALLEN", in the order given; "NONE" when the player fights alone.</summary>
    public static List<WarfrontFallenSegment> Brothers(IReadOnlyList<WarfrontFallenBrother> brothers)
    {
        if (brothers.Count == 0) return [new(NoBrothers)];
        var list = new List<WarfrontFallenSegment>(brothers.Count);
        foreach (var b in brothers) list.Add(new($"{Upper(b.Name)} {(b.Standing ? "STANDING" : "FALLEN")}"));
        return list;
    }

    /// <summary>
    /// The battle: "LANE B" and "NODE 2" for a lane node, "HQ DEFENSE" (the Hub's own spelling) and "WAVE 3/5" for the HQ defence, "LANE A" and the fortress's name for the fortress. The waves only where the
    /// battle has waves (the HQ defence).
    /// </summary>
    public static List<WarfrontFallenSegment> Battle(WarfrontFallenBattle? battle)
    {
        if (battle?.Kind is not { } kind) return [new("IN BATTLE")];
        var list = new List<WarfrontFallenSegment>();
        switch (kind)
        {
            case WarfrontTargetKind.Hq:
                list.Add(new("HQ DEFENSE"));
                break;
            case WarfrontTargetKind.Fortress:
                if (battle.Lane is >= 0 and < 3) list.Add(new(LaneName(battle.Lane)));
                list.Add(new(battle.FortressName));
                break;
            default:
                if (battle.Lane is >= 0 and < 3) list.Add(new(LaneName(battle.Lane)));
                if (battle.Front is >= 1 and <= 3) list.Add(new($"NODE {battle.Front}"));
                break;
        }
        if (battle.Waves > 0) list.Add(new($"WAVE {Math.Clamp(battle.Wave, 0, battle.Waves)}/{battle.Waves}"));
        return list;
    }

    /// <summary>"LANE A" (the Hub's lane names).</summary>
    public static string LaneName(int lane) => "LANE " + (char)('A' + lane);

    /// <summary>
    /// The cost of a wipe by battle kind (docs/warfront.md "Fronts", "HQ defence", "Fortress"): a lane node's front falls back one node, except a lane at node 1 that was never advanced (the floor: the squad only
    /// returns to the Thunderhawk); a lost HQ defence ends the campaign; a wiped fortress drops the cleared lane back.
    /// </summary>
    public static string WipeCost(WarfrontFallenBattle? battle) => battle?.Kind switch
    {
        WarfrontTargetKind.Hq => CampaignEnds,
        WarfrontTargetKind.Fortress => LaneFallsBack,
        WarfrontTargetKind.Node when battle is { Front: 1, LaneAdvanced: false } => BackToShip,
        _ => FrontFallsBack,
    };

    /// <summary>The footer: the revive hint while downed; "WATCHING &lt;NAME&gt;" (the name in the kit's value colour) and the key cap of the next view while spectating.</summary>
    public static DeathHint[] Hints(WarfrontFallenInputs input) => input.Phase switch
    {
        WarfrontDownPhase.Downed => [new DeathHint("", ReviveHint)],
        WarfrontDownPhase.Spectator => [new DeathHint("", Watching, input.WatchName.Length > 0 ? Upper(input.WatchName) : WatchingSquad), new DeathHint(input.NextViewKey, NextView)],
        _ => [],
    };

    /// <summary>The nearest standing candidate to <paramref name="x"/>, <paramref name="y"/> (flat metres, the revive's own measure); null when none stands.</summary>
    public static WarfrontFallenAid? NearestAid(float x, float y, IEnumerable<(string Name, float X, float Y, bool Standing)> candidates)
    {
        WarfrontFallenAid? best = null;
        foreach (var c in candidates)
        {
            if (!c.Standing) continue;
            float d = MathF.Sqrt((c.X - x) * (c.X - x) + (c.Y - y) * (c.Y - y));
            if (best is null || d < best.Value.Metres) best = new WarfrontFallenAid(c.Name, d);
        }
        return best;
    }

    static string Upper(string s) => s.ToUpperInvariant();

    // ---- the fade (owner 2026-12-01: "Warfront fade before the landing-zone return; none for a revive in place") ----

    /// <summary>
    /// What the shared <see cref="DeathFadeRules"/> is fed in Warfront: off while downed (a revive brings the player back where he lies: no fade); while spectating, dead with the seconds to the return at the landing
    /// zone (so it fades out over the last 2 s and is black at the return); after the return, alive (it fades in over 1 s). <paramref name="on"/> false (the switches, a bot, the old fallen screen) keeps it off.
    /// </summary>
    public static (bool Enabled, bool Dead, float Left) FadeStep(bool on, bool alive, WarfrontDownPhase phase, float secondsLeft) => phase switch
    {
        WarfrontDownPhase.Downed => (false, !alive, 0f),
        WarfrontDownPhase.Spectator => (on, !alive, MathF.Max(0f, secondsLeft)),
        _ => (on, !alive, 0f),
    };
}

/// <summary>One laid-out piece of the fallen panel's body: a caption or a value piece, its box (relative to the body's top left), its text, its tone and its row.</summary>
public readonly record struct WarfrontFallenItem(bool Caption, DeathBox Box, string Text, WarfrontFallenTone Tone, int Row, int Level = DeathScreenLayout.Small);

/// <summary>
/// The fallen panel's body laid out in the HUD's virtual units, engine-free (the frame, the title and the footer are <see cref="DeathScreenLayout"/>'s; this is the custom body inside it). Each row is a dim caption
/// line over its value line(s), all Small 18 (the plan's 75 % scale: captions and body text both Small, told apart by colour). Value pieces sit left to right 14 apart and wrap as whole pieces; a piece wider than
/// the line is broken by <see cref="DeathScreenLayout.Wrap"/>. At most <see cref="MaxValueLines"/> value lines a row (no ellipsis; the 32-character name limit keeps one brother to one line). <b>Layout: ours.</b>
/// </summary>
public static class WarfrontFallenLayout
{
    public const float PieceGap = 14f, RowGap = 2f, BodyTail = 6f;
    public const int MaxValueLines = 3;

    /// <summary>Lays the rows out from (0, 0) in <paramref name="width"/>; returns the items and the body's height (the value for <see cref="DeathScreenInputs.CustomBodyHeight"/>).</summary>
    public static (List<WarfrontFallenItem> Items, float Height) Compute(IReadOnlyList<WarfrontFallenRow> rows, float width, DeathScreenLayout.Measure measure)
    {
        var items = new List<WarfrontFallenItem>();
        int level = DeathScreenLayout.Small;
        float lh = DeathScreenLayout.LineHeight(level), y = 0f;
        for (int r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            if (r > 0) y += RowGap;
            items.Add(new(true, Box(0f, y, row.Caption, level, width, measure), row.Caption, WarfrontFallenTone.Text, r));
            y += lh;
            float x = 0f;
            int line = 0;
            foreach (var seg in row.Segments)
            {
                if (seg.Text.Length == 0) continue;
                float w = measure(seg.Text, level);
                if (x > 0f && x + w > width)
                {
                    if (line + 1 >= MaxValueLines) break;   // no room: the rest of the pieces are left out (never reached by the game's names)
                    line++; x = 0f;
                }
                if (w <= width - x)
                {
                    items.Add(new(false, Box(x, y + line * lh, seg.Text, level, width, measure), seg.Text, seg.Tone, r));
                    x += w + PieceGap;
                    continue;
                }
                // A piece wider than a line: broken by characters onto the lines left.
                var parts = DeathScreenLayout.Wrap(seg.Text, width, level, MaxValueLines - line, measure);
                for (int i = 0; i < parts.Count; i++)
                {
                    if (i > 0) line++;
                    items.Add(new(false, Box(0f, y + line * lh, parts[i], level, width, measure), parts[i], seg.Tone, r));
                }
                x = measure(parts[^1], level) + PieceGap;
            }
            y += (line + 1) * lh;
        }
        return (items, y + BodyTail);
    }

    static DeathBox Box(float x, float top, string text, int level, float right, DeathScreenLayout.Measure measure) =>
        new(x, top, MathF.Min(right, x + measure(text, level)), top + DeathScreenLayout.LineHeight(level));
}
