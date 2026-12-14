using System.Numerics;
using SmContent.Extras.AddedEquipment;
using SmNet.Extras.AddedEquipment;
using SmSim;
using SmSim.Extras.AddedEquipment;

namespace SmNet.Tests.Extras.AddedEquipment.Overshield;

/// <summary>
/// stims-1213 T5: the overshield (Classic Extended; docs/added-content.md section 21). At the release a layer of the class's full armour goes on top; hits take the layer first, then the armour,
/// then health; it ends after 10 s (what is left goes), when shot off, at death; one per life (no charge back, a respawn refills it); armour above the bar is kept only under the gate; the
/// server lists it to everyone. Synthetic configs only.
/// </summary>
public class OvershieldTests
{
    static readonly ThrownSpec Frag = GrenadeTests.Frag with { Name = AddedEquipmentItems.FragFile };

    /// <summary>Stim 0, frag 1, smoke 2, stealth 3, overshield 4; armour 100 and health 100 that do not regenerate; 1 s respawn.</summary>
    static SimConfig Extended => AddedEquipmentItems.Append(StimTests.Config with { Thrown = [StimTests.Config.Thrown[0], Frag] }, null) with
    {
        Extras = ContentExtras.All, ShieldMax = 100f, HealthMax = 100f, RespawnTime = 1f,
    };

    const int OvershieldItem = 4;

    static World Arena(SimConfig c, float gap = 10f)
    {
        var w = new World(c, null, [new SpawnPoint(Vector3.Zero, 0f), new SpawnPoint(new Vector3(0f, gap, 0f), 0f)]);
        w.Spawn(1, 0, equipmentChoice: OvershieldItem);
        w.Spawn(2, 1, equipmentChoice: 0);
        return w;
    }

    /// <summary>One tick: player 1 presses <paramref name="one"/>, player 2 (facing him) <paramref name="two"/>.</summary>
    static void Step(World w, InputButtons one = InputButtons.None, InputButtons two = InputButtons.None) =>
        w.Step(id => new PlayerInput(0, 0f, 0f, id == 2 ? MathF.PI : 0f, id == 1 ? one : two) with { ViewTick = w.Tick });

    static OvershieldLayer Activate(World w)
    {
        Step(w, InputButtons.Grenade);
        for (int k = 0; k < 15 && w.OvershieldFraction(1) == 0f; k++) Step(w);
        return Assert.Single(w.OvershieldStartedThisTick);
    }

    [Fact]
    public void The_release_puts_a_full_armour_layer_on_top_and_spends_the_item()
    {
        var c = Extended;
        var w = Arena(c);
        var layer = Activate(w);
        Assert.Equal((100f, 100f), (layer.Full, layer.Left));
        Assert.Equal(200f, w.Players[1].Shield);
        Assert.Equal(1f, w.OvershieldFraction(1));
        Assert.Equal(layer.StartTick + 10u * (uint)c.TickRate, layer.EndTick);
        Assert.Equal(0, w.Players[1].Grenades);
        Assert.True(c.KeepsOvershield);
        Assert.False((c with { Extras = ContentExtras.None }).KeepsOvershield);
    }

    [Fact]
    public void Hits_take_the_layer_first_then_the_armour_then_health()
    {
        var w = Arena(Extended);
        Activate(w);
        int k = 0;
        while (w.OvershieldFraction(1) > 0f && k++ < 200) Step(w, two: k % 2 == 0 ? InputButtons.Fire : InputButtons.None);
        Assert.True(w.OvershieldFraction(1) == 0f, "the layer was shot off");
        Assert.Equal("shot off", Assert.Single(w.OvershieldEndedThisTick).Why);
        Assert.Equal(100f, w.Players[1].Health);   // health untouched while armour remained
        Assert.InRange(w.Players[1].Shield, 60f, 100f);   // the bar under it took at most the last hit's rest
        while (w.Players[1].Shield > 0f && k++ < 400) Step(w, two: k % 2 == 0 ? InputButtons.Fire : InputButtons.None);
        Assert.Equal(100f, w.Players[1].Health);   // and armour before health
    }

    [Fact]
    public void After_10_s_what_is_left_of_the_layer_goes()
    {
        var w = Arena(Extended);
        var layer = Activate(w);
        while (w.Tick < layer.EndTick) Step(w);
        Assert.Equal("expired", Assert.Single(w.OvershieldEndedThisTick).Why);
        Assert.Equal(0f, w.OvershieldFraction(1));
        Assert.Equal(100f, w.Players[1].Shield);
        Assert.Empty(w.OvershieldLayers);
    }

    [Theory]
    [InlineData(0f, false)]
    [InlineData(0f, true)]
    [InlineData(0.5f, false)]
    [InlineData(0.5f, true)]
    public void Round_start_removes_only_the_bonus_before_carrying_or_respawning_the_player(float countdown, bool partial)
    {
        var w = new World(Extended, null, [new(Vector3.Zero, 0f), new(new Vector3(0f, 10f, 0f), MathF.PI), new(new Vector3(10f, 0f, 0f), 0f)])
        {
            Rules = new MatchRules { CountdownTime = countdown, FriendlyFire = true },
        };
        w.Spawn(1, 0, equipmentChoice: OvershieldItem);
        w.Spawn(2, 0);
        if (partial) Step(w, two: InputButtons.Fire);
        float baseShield = w.Players[1].Shield;
        if (partial) Assert.InRange(baseShield, 0.01f, 99.99f);
        Activate(w);
        if (partial)
        {
            Step(w, two: InputButtons.Fire);
            Assert.InRange(Assert.Single(w.OvershieldLayers).Left, 0.01f, 99.99f);
        }
        Assert.Equal(MatchState.Warmup, w.State);
        w.Spawn(3, 1);
        Step(w);
        Assert.Equal(countdown > 0f ? MatchState.Countdown : MatchState.Playing, w.State);
        Assert.Equal(countdown > 0f ? 100f : baseShield, w.Players[1].Shield, 3);
        Assert.Equal(countdown > 0f ? 1 : 0, w.Players[1].Grenades);
        Assert.Empty(w.OvershieldLayers);
        Assert.Equal("round", Assert.Single(w.OvershieldEndedThisTick).Why);
        for (int k = 0; k < 330; k++) Step(w);
        Assert.Equal(countdown > 0f ? 100f : baseShield, w.Players[1].Shield, 3);
    }

    [Fact]
    public void One_per_life_no_charge_back_and_a_respawn_refills_it()
    {
        var w = Arena(Extended);
        Activate(w);
        for (int k = 0; k < 20 * 30; k++) Step(w);
        Assert.Equal(0, w.Players[1].Grenades);   // the 10 s cooldown ran out long ago: still spent
        int t = 0;
        while (w.Players[1].Alive && t++ < 600) Step(w, two: t % 2 == 0 ? InputButtons.Fire : InputButtons.None);
        Assert.False(w.Players[1].Alive);
        while (!w.Players[1].Alive && t++ < 900) Step(w);
        Assert.True(w.Players[1].Alive);
        Assert.Equal(1, w.Players[1].Grenades);
    }

    [Fact]
    public void Outside_Classic_Extended_no_layer()
    {
        foreach (var extras in new[] { ContentExtras.None, ContentExtras.All & ~ContentExtras.FirstShot })
        {
            var w = Arena(Extended with { Extras = extras });
            Step(w, InputButtons.Grenade);
            for (int k = 0; k < 20; k++) Step(w);
            Assert.Empty(w.OvershieldLayers);
            Assert.True(w.Players[1].Shield <= 100f);
        }
    }

    [Fact]
    public void The_server_lists_the_layer_to_every_client()
    {
        var c = Extended with { Classes = [.. Extended.Classes.Select(k => k with { EquipmentChoices = [OvershieldItem] })] };
        var h = new Harness(LinkConditions.Perfect, 9, 0, c);
        var user = h.AddClient(nonce: 601, options: new ClientOptions { RequestedClass = 0 });
        var other = h.AddClient(nonce: 602, options: new ClientOptions { RequestedClass = 1 });
        h.Run(TimeSpan.FromSeconds(1));
        h.Run(TimeSpan.FromMilliseconds(70), (i, t) => new PlayerInput(t, 0, 0, 0, i == 0 ? InputButtons.Grenade : InputButtons.None));
        h.Run(TimeSpan.FromMilliseconds(700));
        Assert.Equal(1f, h.Server.World.OvershieldFraction(user.PlayerId));
        foreach (var client in new[] { user, other })
        {
            var lists = client.TakeExtras().Where(s => s.Tag == AddedEquipmentWire.Tag && AddedEquipmentWire.KindOf(s.Payload) == AddedEquipmentWire.OvershieldKind).ToList();
            Assert.NotEmpty(lists);
            Assert.True(AddedEquipmentWire.TryDecode(lists[^1].Payload, out OvershieldShare[] shares));
            Assert.Equal(new OvershieldShare((ushort)user.PlayerId, 255), Assert.Single(shares));
        }
        Assert.True(h.Server.OvershieldListsSent > 0);
    }
}
