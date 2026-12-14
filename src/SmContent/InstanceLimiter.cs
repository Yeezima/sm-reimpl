namespace SmContent;

/// <summary>
/// A node's "limit sound instances to N" (the advanced settings of a sound, container or actor-mixer in the Wwise banks, v56):
/// <see cref="Max"/> instances at once (0: none, the node may still ignore its parents' limits); the oldest is killed when a new one starts, or the new one is dropped
/// with <see cref="KillNewest"/>; counted per emitter (game object), or across all emitters with <see cref="Global"/>; <see cref="IgnoreParent"/> stops the search
/// for limits at this node (the limits of its parents do not apply to what plays below it). The byte order of the flags is an interpretation of the bank layout
/// (docs/discovery.md, "Footsteps").
/// </summary>
public sealed record InstanceLimit(int Max, bool KillNewest, bool Global, bool IgnoreParent);

/// <summary>
/// What <see cref="InstanceLimiter.Decide"/> asks for: drop the new voice (then <see cref="Kill"/> is empty), or kill these playing voices. <see cref="Instances"/> names
/// the (post, node) pairs that were killed, so the caller can also cancel those posts' delayed voices below the node.
/// </summary>
public sealed record LimitDecision(bool DropNew, IReadOnlyList<int> Kill, string Reason, IReadOnlyList<(long Post, uint Node)> Instances)
{
    public static readonly LimitDecision None = new(false, [], "", []);
}

/// <summary>
/// The "limit sound instances" rule (engine-free so it is tested without Godot). **Interpretation** of Wwise's model, values from the banks:
/// a node's instance is one play of it (the voices a single post started below it count as one instance, so a layer container with two sounds and a
/// limit of 1 plays both and is replaced as a whole by the next post: the authors' evident intent; counting each sound would let a layer kill itself).
/// For a new voice, every node of its chain (the sound first, then each parent) that has a limit is checked, up to and including the first node that
/// ignores its parents' limits: the instances of that node still playing (voices of other posts whose chain holds the node; the same emitter unless the
/// limit is global) are counted. At the limit the oldest instance is killed (all of its voices below the node). Age is the post's number (posts are numbered in the
/// order they were made, not the order their voices start: a voice that decoded late must not kill a newer post's instance): when the new voice's own post is older than
/// the oldest instance it is the one to go, so it is dropped. Kill-newest drops the new voice instead. A drop cancels every kill chosen for it.
/// </summary>
public static class InstanceLimiter
{
    /// <summary>
    /// One voice that is playing (or waiting as a virtual voice): its identity for the caller, emitter, post and chain; <paramref name="Level"/> its effective level at the listener (dB;
    /// read only by the audibility ranking of <see cref="Decide(IReadOnlyList{VoiceNode}, ulong, long, IReadOnlyList{Playing}, float?)"/>).
    /// </summary>
    /// <paramref name="Age"/>: seconds since the voice started (read only by the ranking's young shield, <see cref="ShieldSeconds"/>; 0 when unknown).
    public readonly record struct Playing(int Handle, ulong Emitter, long Post, IReadOnlyList<VoiceNode> Chain, float Level = float.NaN, float Age = 0f);

    /// <summary>
    /// sounds-bubble-1213 round 3 (Fable recheck 2; ours): at a kill-oldest node only instances younger than this many seconds take part in the audibility ranking; an instance that has sounded
    /// this long follows the data's rule (the oldest such instance ends and the new voice starts), so a limit full of long tails turns over as in the data, while a fresh near hit is still not cut
    /// by a quieter newcomer in its first moments (past the coverage audit's 0.15 s bar). An instance's age is its oldest voice's.
    /// </summary>
    public const float ShieldSeconds = 0.25f;

    /// <summary>
    /// sounds-bubble-1213 A1 (ours; interpretation of Wwise's priority with its distance offset): levels within this many dB of each other count as equally audible, and the data's own rule
    /// (oldest killed, or the new one dropped with kill-newest) decides between them.
    /// </summary>
    public const float TieDb = 2f;

    /// <summary>
    /// The decision with the audibility ranking (sounds-bubble-1213 A1, client default; <c>--old-instance-limits</c> passes no level and gets the data's age rule alone): at a node's limit the least
    /// audible of the playing instances and the new voice goes (an instance's level is its loudest voice's, dB at the listener): a newcomer more than <see cref="TieDb"/> quieter than every instance is
    /// dropped, else the least audible instance is killed, not the oldest, so a far impact no longer cuts a near one; among instances within the tie of the quietest the oldest goes (the data's rule). A kill-newest node drops the new voice as the data says unless it is louder
    /// than the quietest instance by more than the tie (<paramref name="newLevel"/>), which is then killed instead. Null <paramref name="newLevel"/>: exactly <see cref="Decide(IReadOnlyList{VoiceNode}, ulong, long, IReadOnlyList{Playing})"/>.
    /// </summary>
    public static LimitDecision Decide(IReadOnlyList<VoiceNode> chain, ulong emitter, long post, IReadOnlyList<Playing> playing, float? newLevel)
    {
        if (newLevel is not float level) return Decide(chain, emitter, post, playing);
        if (!float.IsFinite(level)) level = -200f;
        List<int>? kill = null;
        List<(long, uint)>? killed = null;
        string reason = "";
        foreach (var node in chain)
        {
            if (node.Limit is { Max: > 0 } limit)
            {
                var instances = playing
                    .Where(p => p.Post != post && (limit.Global || p.Emitter == emitter) && !(kill?.Contains(p.Handle) ?? false) && p.Chain.Any(n => n.Id == node.Id))
                    .GroupBy(p => p.Post)
                    .OrderBy(g => g.Key)
                    .Select(g => (Post: g.Key, Voices: g.ToList(), Level: g.Max(v => float.IsFinite(v.Level) ? v.Level : -200f), Age: g.Max(v => v.Age)))
                    .ToList();
                while (instances.Count >= limit.Max && instances.Count > 0)
                {
                    if (!limit.KillNewest && instances.Where(i => i.Age >= ShieldSeconds).OrderBy(i => i.Post).FirstOrDefault() is { Voices: not null } spent)
                    {
                        // Round 3 (Fable recheck 2): the oldest instance past the young shield goes, by the data's rule (when the new voice's post is older still, it is the one dropped).
                        if (post < spent.Post)
                            return new LimitDecision(true, [], $"limit {limit.Max} of node {node.Id:x8}: this voice's post {post} is older than the oldest instance past the shield (post {spent.Post}): dropped", []);
                        (kill ??= []).AddRange(spent.Voices.Select(v => v.Handle));
                        (killed ??= []).Add((spent.Post, node.Id));
                        reason = $"limit {limit.Max} of node {node.Id:x8}{(limit.Global ? " (global)" : "")}: oldest instance past {ShieldSeconds:0.00} s killed ({spent.Age:0.00} s old)";
                        instances.Remove(spent);
                        continue;
                    }
                    float quietest = instances.Min(i => i.Level);
                    if (level < quietest - TieDb)   // Fable S2: a newcomer clearly quieter than every instance does not cut a louder one: it is the one to go
                        return new LimitDecision(true, [], $"limit {limit.Max} of node {node.Id:x8}: the new voice ({level:0} dB) is the least audible (quietest instance {quietest:0} dB): dropped", []);
                    if (limit.KillNewest && level <= quietest + TieDb)
                        return new LimitDecision(true, [], $"limit {limit.Max} of node {node.Id:x8} reached (kill newest, tie at {level:0} dB): new voice dropped", []);
                    // The oldest of the instances as quiet as the quietest (within the tie) goes; when the new voice ties with them and is older still, it is the one dropped (the age rule).
                    var victim = instances.Where(i => i.Level <= quietest + TieDb).OrderBy(i => i.Post).First();
                    if (!limit.KillNewest && level <= quietest + TieDb && post < victim.Post)
                        return new LimitDecision(true, [], $"limit {limit.Max} of node {node.Id:x8}: this voice's post {post} is older than the oldest equally audible instance (post {victim.Post}): dropped", []);
                    (kill ??= []).AddRange(victim.Voices.Select(v => v.Handle));
                    (killed ??= []).Add((victim.Post, node.Id));
                    reason = $"limit {limit.Max} of node {node.Id:x8}{(limit.Global ? " (global)" : "")}: least audible instance killed ({victim.Level:0} dB for a new voice at {level:0} dB)";
                    instances.Remove(victim);
                }
            }
            if (node.Limit is { IgnoreParent: true }) break;
        }
        return kill is null ? LimitDecision.None : new LimitDecision(false, kill, reason, killed!);
    }

    /// <param name="chain">The new voice's chain (<see cref="SoundVoice.Chain"/>).</param>
    /// <param name="emitter">The emitter the voice plays for.</param>
    /// <param name="post">The post (or continuation) that made the voice, numbered in posting order: voices of one post never count against each other.</param>
    /// <param name="playing">The voices playing now, those fading out already left out.</param>
    public static LimitDecision Decide(IReadOnlyList<VoiceNode> chain, ulong emitter, long post, IReadOnlyList<Playing> playing)
    {
        List<int>? kill = null;
        List<(long, uint)>? killed = null;
        string reason = "";
        foreach (var node in chain)
        {
            if (node.Limit is { Max: > 0 } limit)
            {
                // The instances of this node: voices of other posts below it, grouped by post (one instance each), skipping those already chosen to die; oldest post first.
                var instances = playing
                    .Where(p => p.Post != post && (limit.Global || p.Emitter == emitter) && !(kill?.Contains(p.Handle) ?? false) && p.Chain.Any(n => n.Id == node.Id))
                    .GroupBy(p => p.Post)
                    .OrderBy(g => g.Key)
                    .Select(g => (Post: g.Key, Voices: g.ToList()))
                    .ToList();
                int count = instances.Count, next = 0;
                while (count >= limit.Max && next < instances.Count)
                {
                    if (limit.KillNewest)
                        return new LimitDecision(true, [], $"limit {limit.Max} of node {node.Id:x8} reached (kill newest): new voice dropped", []);
                    if (post < instances[next].Post)
                        return new LimitDecision(true, [], $"limit {limit.Max} of node {node.Id:x8}: this voice's post {post} is older than the oldest instance (post {instances[next].Post}): dropped", []);
                    (kill ??= []).AddRange(instances[next].Voices.Select(v => v.Handle));
                    (killed ??= []).Add((instances[next].Post, node.Id));
                    reason = $"limit {limit.Max} of node {node.Id:x8}{(limit.Global ? " (global)" : "")}: oldest instance killed";
                    next++;
                    count--;
                }
            }
            if (node.Limit is { IgnoreParent: true }) break;
        }
        return kill is null ? LimitDecision.None : new LimitDecision(false, kill, reason, killed!);
    }
}
