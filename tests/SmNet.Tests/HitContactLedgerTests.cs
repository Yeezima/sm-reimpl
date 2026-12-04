using SmClient.ImpactRules;

namespace SmNet.Tests;

/// <summary>hit-signatures treatment A, review F5 (2026-12-02): the contact effects hold back only the generic sparks of the same victim, attacker and kind (engine-free).</summary>
public class HitContactLedgerTests
{
    [Fact]
    public void Another_attackers_sparks_are_not_held_back()
    {
        var l = new HitContactLedger();
        l.Drawn(victim: 7, attacker: 3, melee: false, at: 1.0);
        Assert.True(l.Fresh(7, 3, false, 1.2));    // the same shooter's sparks: this hit's, held back
        Assert.False(l.Fresh(7, 4, false, 1.2));   // another shooter's bolter sparks on him: drawn
        Assert.False(l.Fresh(8, 3, false, 1.2));   // another victim
    }

    [Fact]
    public void A_shots_contact_does_not_hold_back_a_strikes_sparks()
    {
        var l = new HitContactLedger();
        l.Drawn(7, 3, melee: false, 1.0);
        Assert.False(l.Fresh(7, 3, melee: true, 1.1));   // the same attacker's chainsword right after his bolter: its own sparks
        l.Drawn(7, 3, melee: true, 1.1);
        Assert.True(l.Fresh(7, 3, true, 1.2));
    }

    [Fact]
    public void An_unknown_attacker_matches_any_contact_of_its_kind_and_the_window_ends()
    {
        var l = new HitContactLedger();
        l.Drawn(7, 3, melee: true, 1.0);
        Assert.True(l.Fresh(7, -1, true, 1.3));     // an unpaired mark on him: may be that hit's own
        Assert.False(l.Fresh(7, -1, false, 1.3));
        Assert.False(l.Fresh(7, 3, true, 1.0 + HitContactLedger.Window));
        Assert.True(l.Fresh(7, 3, true, 0.9));      // a contact still in flight (drawn with a delay) counts
        Assert.False(l.Fresh(0, -1, true, 1.0));
        l.Drawn(0, 3, true, 1.0);                   // no victim: not kept
        Assert.Equal(1, l.Count);
    }
}
