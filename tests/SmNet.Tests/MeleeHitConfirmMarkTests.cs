using SmClient.ImpactRules;

namespace SmNet.Tests;

/// <summary>hit-signatures (owner "Include, with a clip"): another player's inferred melee hit is confirmed by his damage mark, as the own player's by a fall.</summary>
public class MeleeHitConfirmMarkTests
{
    static MeleeHitConfirm Seen(params int[] ids)
    {
        var c = new MeleeHitConfirm();
        foreach (var id in ids) c.Observe(id, true, 0f, 0.0);   // slim records: health + shield 0
        return c;
    }

    [Fact]
    public void A_mark_change_inside_the_window_confirms_once()
    {
        var c = Seen(2, 7);
        c.Add(2, 7, charge: false, dash: false, now: 1.0);
        c.Observe(7, true, 0f, 1.1);
        c.ObserveMark(7, changed: true, now: 1.1);
        var confirmed = new List<MeleeHitConfirm.Hit>();
        c.Drain(1.1, confirmed);
        Assert.Single(confirmed);
        // A death right after does not confirm it again.
        c.Observe(7, false, 0f, 1.2);
        c.Drain(1.2, confirmed);
        Assert.Single(confirmed);
        Assert.Equal(0, c.Pending);
    }

    [Fact]
    public void A_mark_outside_the_window_does_not_confirm()
    {
        var c = Seen(2, 7);
        c.ObserveMark(7, true, 0.5);   // more than Before ahead of the candidate
        c.Add(2, 7, false, false, 1.0);
        var confirmed = new List<MeleeHitConfirm.Hit>();
        c.Drain(1.0, confirmed);
        Assert.Empty(confirmed);
        c.Drain(1.0 + MeleeHitConfirm.After + 0.01, confirmed);
        Assert.Empty(confirmed);
        Assert.Equal(0, c.Pending);
    }

    [Fact]
    public void An_unchanged_mark_or_an_unseen_player_confirms_nothing()
    {
        var c = Seen(2);
        c.Add(2, 7, false, false, 1.0);
        c.ObserveMark(7, true, 1.05);    // never observed: ignored
        c.Observe(2, true, 0f, 1.05);
        var confirmed = new List<MeleeHitConfirm.Hit>();
        c.Drain(1.05, confirmed);
        Assert.Empty(confirmed);
        var d = Seen(2, 7);
        d.Add(2, 7, false, false, 1.0);
        d.ObserveMark(7, false, 1.05);
        d.Drain(1.05, confirmed);
        Assert.Empty(confirmed);
    }

    [Fact]
    public void The_health_drop_still_confirms_the_own_victim()
    {
        var c = new MeleeHitConfirm();
        c.Observe(1, true, 300f, 0.0);
        c.Add(2, 1, false, false, 1.0);
        c.Observe(1, true, 280f, 1.1);
        var confirmed = new List<MeleeHitConfirm.Hit>();
        c.Drain(1.1, confirmed);
        Assert.Single(confirmed);
    }
}
