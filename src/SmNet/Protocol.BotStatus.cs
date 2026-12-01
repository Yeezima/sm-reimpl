using System.Text;

namespace SmNet;

/// <summary>
/// Client to server (protocol 96, the Classic bot overhaul M0; ours): a test bot's loadout key and skill step. <paramref name="Key"/>: the key of its Classic PvP bot preset
/// (<see cref="SmSim.BotLoadouts"/>: <c>sniper</c>, <c>breacher</c>, ...; "" none), from which the server names the bot after its loadout on the side it plays (the owner, 2026-12-01: "a bot is named
/// after its loadout"), numbering duplicates with capital Roman numerals; a changed key renames the bot at its next respawn. <paramref name="Step"/>: the bot's skill step
/// (<see cref="SmSim.BotSkillSteps"/>, 1..5; 0 none), shown as a pip by its name on every scoreboard (<see cref="ScoreEntry.SkillStep"/>). The server takes it only from a client whose Hello
/// marked a test bot (<see cref="Hello.BotFlag"/>) in a Classic PvP match, and only a key of a preset the match offers. Idempotent and unacknowledged: the client sends a change at once and
/// repeats its current one every second; <paramref name="Revision"/> numbers changes (wrapping) so a late datagram never undoes a newer one. Kind u8, session u32, revision u16, step u8,
/// key length u8 and that many ASCII bytes (at most <see cref="Protocol.MaxBotKey"/>): 9 to 33 bytes.
/// </summary>
public sealed record BotStatus(uint Session, ushort Revision, byte Step, string Key) : Message
{
    /// <summary>Whether <paramref name="key"/> is a preset key the wire carries: "" or 1..<see cref="Protocol.MaxBotKey"/> lowercase ASCII letters.</summary>
    public static bool ValidKey(string? key) => key is not null && key.Length <= Protocol.MaxBotKey && key.All(ch => ch is >= 'a' and <= 'z');
}

public static partial class Protocol
{
    /// <summary>The longest preset key a <see cref="BotStatus"/> carries (characters).</summary>
    public const int MaxBotKey = 24;
    /// <summary>The highest skill step a <see cref="BotStatus"/> and a scoreboard row carry (<see cref="SmSim.BotSkillSteps.Max"/>).</summary>
    public const int MaxSkillStep = 5;

    static void WriteBotStatus(Writer w, BotStatus b)
    {
        if (!BotStatus.ValidKey(b.Key)) throw new ArgumentException($"A bot's preset key is 0 to {MaxBotKey} lowercase letters.");
        if (b.Step > MaxSkillStep) throw new ArgumentException($"A skill step is 0 to {MaxSkillStep}.");
        w.U8((byte)Kind.BotStatus); w.U32(b.Session); w.U16(b.Revision); w.U8(b.Step);
        var key = Encoding.ASCII.GetBytes(b.Key);
        w.U8((byte)key.Length); w.Bytes(key);
    }

    static BotStatus? ReadBotStatus(ref Reader r)
    {
        uint session = r.U32();
        ushort revision = r.U16();
        byte step = r.U8();
        int length = r.U8();
        if (step > MaxSkillStep || length > MaxBotKey) return null;
        string key = Encoding.ASCII.GetString(r.Bytes(length));
        return BotStatus.ValidKey(key) ? new BotStatus(session, revision, step, key) : null;
    }
}
