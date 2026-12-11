using SmSim;

namespace SmContent;

/// <summary>
/// The values the MATCH RULES page's arrows step through for each effective rule (ours): every value of the small ranges and toggles, and for the wide number ranges the steps a host
/// is likely to want. Every list holds the rule's original default. A value from a share code that is not on the list is kept in the rules until its row is stepped, and the row shows it
/// (<see cref="Shown"/>: classic-ui-1210 M1 review repairs; before, the row showed the nearest step and only W4b's summary line named the real value).
/// </summary>
public static class HostRuleSteps
{
    public static int[] Of(RuleEntry e)
    {
        var list = e.Id switch
        {
            RuleId.ScoreLimit => Range(1, 100, 1).Concat(Range(110, 500, 10)),
            RuleId.SeizeScoreLimit => Range(100, 5000, 50),
            RuleId.TimeLimit => new[] { 0 }.Concat(Range(60, 3600, 60)),
            RuleId.Countdown => Range(0, 300, 10),
            RuleId.RespawnTime => Range(10, 300, 5).Concat(Range(350, 600, 50)),
            _ => Range(e.Min, Math.Min(e.Max, e.EffectiveMax), Math.Max(1, e.Step)),
        };
        var values = list.Where(v => e.Accepts(v) && e.AppliesValue(v)).Append(e.Default).Distinct().OrderBy(v => v).ToArray();
        return values;
    }

    /// <summary>The index of <paramref name="value"/> in <paramref name="values"/>, or of the nearest (the lower on a tie).</summary>
    public static int Nearest(int[] values, int value)
    {
        int best = 0;
        for (int i = 1; i < values.Length; i++) if (Math.Abs(values[i] - value) < Math.Abs(values[best] - value)) best = i;
        return best;
    }

    /// <summary>
    /// The steps a row shows for the rule's current <paramref name="value"/>: the list itself, or for a value off the list (a share code, <c>--host-rules</c>) the list with that value put in its place, so the
    /// row shows the real value ("777 pts") until the player steps it to a neighbouring step. <paramref name="index"/> is the value's position.
    /// </summary>
    public static int[] Shown(int[] values, int value, out int index)
    {
        index = Array.IndexOf(values, value);
        if (index >= 0) return values;
        var shown = values.Append(value).OrderBy(v => v).ToArray();
        index = Array.IndexOf(shown, value);
        return shown;
    }

    static IEnumerable<int> Range(int from, int to, int step)
    {
        for (int v = from; v <= to; v += step) yield return v;
    }
}
