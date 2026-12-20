using System.Numerics;
using SmClient;
using SmNet.Extras.AddedEquipment;
using SmSim;
using SmSim.Extras.AddedEquipment;

namespace SmNet.Tests.Extras.AddedEquipment;

public sealed class AddedEquipmentTimelineTests
{
    const int Rate = 30;
    const int Player = 2;
    const uint LiveTick = 300;

    [Theory]
    [InlineData(AddedEquipmentWire.StealthKind)]
    [InlineData(AddedEquipmentWire.SmokeKind)]
    [InlineData(AddedEquipmentWire.OvershieldKind)]
    public void A_delayed_nonempty_list_cannot_replace_any_of_the_three_empty_repeats(byte kind)
    {
        var view = new AddedEquipmentTimeline();
        Assert.True(view.AcceptList(kind, LiveTick));
        for (uint tick = 310; tick <= 312; tick++) Assert.True(view.AcceptList(kind, tick));
        Assert.False(view.AcceptList(kind, LiveTick + 1));
        Assert.False(view.AcceptList(kind, 312));
        Assert.True(view.AcceptList(kind, 313));
    }

    [Fact]
    public void Each_kind_and_each_players_flash_can_arrive_at_the_same_tick()
    {
        var view = new AddedEquipmentTimeline();
        view.Advance(LiveTick, Rate);
        Assert.True(view.AcceptList(AddedEquipmentWire.SmokeKind, LiveTick + 1));
        Assert.True(view.AcceptList(AddedEquipmentWire.StealthKind, LiveTick));
        Assert.True(view.AcceptList(AddedEquipmentWire.OvershieldKind, LiveTick));
        var first = new StealthFlash(2, Vector3.One, LiveTick);
        var second = first with { Player = 3 };
        Assert.True(view.AcceptFlash(first));
        Assert.True(view.AcceptFlash(second));
        Assert.False(view.AcceptFlash(first));
        Assert.False(view.AcceptFlash(first with { Tick = LiveTick - 1 }));
        view.Advance(LiveTick + AddedEquipmentTimeline.FlashSeconds * Rate, Rate);
        Assert.True(view.FlashAge(first) >= AddedEquipmentTimeline.FlashSeconds);
        Assert.True(view.KeepAbsent(first.Player));
        view.Advance(LiveTick + (AddedEquipmentRules.DefaultStealthSeconds + 1) * Rate, Rate);
        Assert.False(view.KeepAbsent(first.Player));
        Assert.False(view.AcceptFlash(first with { Player = 4 }));
    }

    [Fact]
    public void Smoke_and_stealth_drop_at_their_end_ticks_even_without_the_clear()
    {
        var view = new AddedEquipmentTimeline();
        var cloud = new SmokeCloud(3, Vector3.One, 0, LiveTick + 2);
        Assert.True(view.AcceptList(AddedEquipmentWire.StealthKind, LiveTick));
        Assert.True(view.AcceptList(AddedEquipmentWire.SmokeKind, LiveTick));
        view.Advance(LiveTick + 1.9, Rate);
        Assert.True(view.StealthActive(Player, LiveTick + 2));
        Assert.True(view.SmokeActive(cloud));
        view.Advance(LiveTick + 2, Rate);
        Assert.False(view.StealthActive(Player, LiveTick + 2));
        Assert.False(view.SmokeActive(cloud));

        view.Advance(LiveTick + 1, Rate); // snapshot timing variation cannot rewind an expired effect
        Assert.False(view.StealthActive(Player, LiveTick + 2));
        Assert.False(view.SmokeActive(cloud));
    }

    [Fact]
    public void Stealth_and_shield_expire_2_point_5_seconds_after_the_last_live_tick_if_every_clear_is_lost()
    {
        var view = new AddedEquipmentTimeline();
        var cloud = new SmokeCloud(3, Vector3.One, 0, LiveTick + 200);
        Assert.True(view.AcceptList(AddedEquipmentWire.OvershieldKind, LiveTick));
        Assert.True(view.AcceptList(AddedEquipmentWire.SmokeKind, LiveTick));
        Assert.True(view.AcceptList(AddedEquipmentWire.StealthKind, LiveTick));
        view.Advance(374.99, Rate);
        Assert.Equal(0.4f, view.ShieldShare(Player, 0.4f));
        Assert.True(view.SmokeActive(cloud));
        Assert.True(view.StealthActive(Player, LiveTick + 200));

        view.Advance(375, Rate);
        Assert.Equal(0f, view.ShieldShare(Player, 0.4f));
        Assert.True(view.SmokeActive(cloud)); // a cloud with its own end tick lasts through missed refreshes
        Assert.False(view.StealthActive(Player, LiveTick + 200));
        Assert.False(view.AcceptList(AddedEquipmentWire.OvershieldKind, LiveTick));
        Assert.Equal(0f, view.ShieldShare(Player, 0.4f));
    }

    [Fact]
    public void An_inactive_snapshot_retires_earlier_lists_for_that_player_only()
    {
        var view = new AddedEquipmentTimeline();
        view.AcceptList(AddedEquipmentWire.OvershieldKind, LiveTick);
        view.AcceptList(AddedEquipmentWire.StealthKind, LiveTick);
        view.Advance(LiveTick + 2, Rate);
        view.MarkInactive(Player, LiveTick + 2);
        Assert.Equal(0f, view.ShieldShare(Player, 1f));
        Assert.False(view.StealthActive(Player, LiveTick + 60));
        Assert.Equal(1f, view.ShieldShare(3, 1f));
        Assert.True(view.StealthActive(3, LiveTick + 60));
        Assert.True(view.AcceptList(AddedEquipmentWire.OvershieldKind, LiveTick + 1));
        Assert.Equal(0f, view.ShieldShare(Player, 1f));
        Assert.True(view.AcceptList(AddedEquipmentWire.OvershieldKind, LiveTick + 3));
        Assert.Equal(1f, view.ShieldShare(Player, 1f));
    }

    [Fact]
    public void A_new_session_accepts_low_ticks_and_has_no_old_flash_or_life_markers()
    {
        var view = new AddedEquipmentTimeline();
        view.Advance(LiveTick, Rate);
        view.AcceptList(AddedEquipmentWire.OvershieldKind, LiveTick);
        view.AcceptFlash(new StealthFlash((ushort)Player, Vector3.Zero, LiveTick));
        view.MarkInactive(Player, LiveTick);
        view.Reset();
        Assert.False(view.KeepAbsent(Player));
        Assert.Equal(0f, view.ShieldShare(Player, 1f));
        view.Advance(10, Rate);
        Assert.True(view.AcceptList(AddedEquipmentWire.OvershieldKind, 10));
        Assert.True(view.AcceptFlash(new StealthFlash((ushort)Player, Vector3.Zero, 10)));
        Assert.Equal(1f, view.ShieldShare(Player, 1f));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(50f)]
    [InlineData(100f)]
    public void Own_shell_and_tint_follow_the_share_at_any_base_armour(float armour)
    {
        var me = new PlayerState(Player, Vector3.Zero, Vector3.Zero, 0f, true)
        {
            Alive = true, Shield = armour + 100f, Throwing = true, GrenadeCooldown = 10f,
        };
        Assert.Equal(1f, AddedEquipmentTimeline.OwnShieldShare(1f, me));
        Assert.Equal(0.4f, AddedEquipmentTimeline.OwnShieldShare(0.4f, me));
        Assert.Equal(0f, AddedEquipmentTimeline.OwnShieldShare(0f, me)); // shot off
        Assert.Equal(0f, AddedEquipmentTimeline.OwnShieldShare(1f, me with { GrenadeCooldown = 0f }));
        Assert.Equal(0f, AddedEquipmentTimeline.OwnShieldShare(1f, me with { Grenades = 1 }));
        Assert.Equal(0f, AddedEquipmentTimeline.OwnShieldShare(1f, me with { Alive = false }));
    }

    [Fact]
    public void Own_stealth_rejects_a_reset_or_ended_field_and_caps_time_at_the_end_tick()
    {
        var me = new PlayerState(Player, Vector3.Zero, Vector3.Zero, 0f, true) { Alive = true, GrenadeCooldown = 28f };
        Assert.Equal(3f, AddedEquipmentTimeline.OwnStealthSeconds(true, 3f, me, AddedEquipmentRules.StealthCooldown, AddedEquipmentRules.DefaultStealthSeconds));
        Assert.Equal(6f, AddedEquipmentTimeline.OwnStealthSeconds(true, 8f, me, AddedEquipmentRules.StealthCooldown, AddedEquipmentRules.DefaultStealthSeconds));
        Assert.Equal(0f, AddedEquipmentTimeline.OwnStealthSeconds(false, 3f, me, AddedEquipmentRules.StealthCooldown, AddedEquipmentRules.DefaultStealthSeconds));
        Assert.Equal(0f, AddedEquipmentTimeline.OwnStealthSeconds(true, 3f, me with { Grenades = 1, GrenadeCooldown = 0f }, AddedEquipmentRules.StealthCooldown, AddedEquipmentRules.DefaultStealthSeconds));
        Assert.Equal(0f, AddedEquipmentTimeline.OwnStealthSeconds(true, 3f, me with { GrenadeCooldown = 22f }, AddedEquipmentRules.StealthCooldown, AddedEquipmentRules.DefaultStealthSeconds));
    }
}
