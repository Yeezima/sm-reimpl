using System.Numerics;
using SmBots;
using SmNet;
using SmSim;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// barrel-shots-1213 (owner 2026-12-13, "Bots hold fire when barrel blocked"): a Classic bot whose barrel is blocked by cover holds its trigger and steps sideways; with the barrel clear,
/// the rule off or <c>--bot-old-barrel-fire</c> it fires as before. Also the aim ray's own origin cut (owner "Raise the limit", <see cref="BarrelShots.AimOriginLimit"/>). Synthetic worlds only.
/// In the Extras test folder (review repair, lead 58): it runs on the move-fire test kit (<c>MoveFireKit</c>), which the faithful build (<c>-p:SmExtras=false</c>) leaves out.
/// </summary>
public class BotBarrelHoldTests
{
    static StaticMesh Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) => new([a, b, c, d], [0, 1, 2, 0, 2, 3]);

    /// <summary>A thin post across +Y at y 1.5 from x 0.2 to 0.6 (tall): off the bot's eye line to an enemy straight ahead, on the line from its right-hand muzzle.</summary>
    static CollisionWorld Post() { var m = Quad(new(0.2f, 1.5f, -1f), new(0.6f, 1.5f, -1f), new(0.6f, 1.5f, 4f), new(0.2f, 1.5f, 4f)); return new(m, m); }

    sealed class World(SimConfig c, CollisionWorld? level) : IBotWorldView
    {
        public PlayerState Me, Enemy;
        public int PlayerId => 1;
        public PlayerState Predicted => Me;
        public IReadOnlyList<PlayerState> Others => [Enemy];
        public double ConnectedFor { get; set; }
        public SimConfig? Config => c;
        public CollisionWorld? Collision => level;
        public MatchView Match => new(MatchState.Playing, Team.None, 1000, 0, 0);
        public IReadOnlyList<ControlPointView> Points => [];
        public SeizeGroundInfo? SeizeLayout => null;
        public bool SeizeGround => false;
        public string MapName => "";
        public TimeSpan CurrentInterpolationDelay => TimeSpan.Zero;
        public IEnumerable<ProjectileView> NewestProjectiles() => [];
        public IReadOnlyList<ProjectileView> Projectiles() => [];
        public float Yaw { get; set; }
        public float Pitch { get; set; }
        public float GrenadesOutFor => 0f;
        public int OwnShotsFired => 0;
        public ContentExtras MatchExtras => c.Extras;
        public StimSpec? StimOf(PlayerState s) => null;
        public float AimHeightOf(PlayerState target) => ClassicBotBrain.BotTargetHeight;
        public BotWork Work { get; } = new();
    }

    /// <summary>3 s of a Tactical bot (bolter) against an enemy 14 m straight ahead, kept still and healthy: the ticks it sent Fire, and the brain.</summary>
    static (int Fired, int Sideways, ClassicBotBrain Brain) Run(SimConfig c, CollisionWorld? level, params string[] args)
    {
        var w = new World(c, level) { Me = Fresh(c, Tactical, WeaponSlot.Ranged) with { Team = Team.SpaceMarines } };
        w.Enemy = Fresh(c, Tactical, WeaponSlot.Ranged) with { PlayerId = 2, Team = Team.Chaos, Position = new Vector3(0f, 14f, 0f), Yaw = MathF.PI };
        var brain = new ClassicBotBrain(w, new BotArgs(["--bot-accuracy", "1", .. args]), new ClassicBotOptions(), BotLog.None) { BusyOverride = true };
        int fired = 0, sideways = 0;
        for (int k = 0; k < 90; k++)
        {
            w.ConnectedFor = k * Dt;
            var sent = brain.Hold(brain.Step((uint)k));
            if ((sent.Buttons & InputButtons.Fire) != 0) fired++;
            if (sent.MoveX != 0f) sideways++;
            w.Me = Combat.StepPlayer(w.Me, sent, c, out _) with { Position = Vector3.Zero };   // kept on the spot: the post stays in the way
            w.Enemy = w.Enemy with { Health = 100f, Shield = 100f };
        }
        return (fired, sideways, brain);
    }

    [Fact]
    public void A_bot_holds_fire_while_its_barrel_is_blocked_and_steps_sideways()
    {
        var c = Faithful;
        Assert.True(BarrelShots.Active(c));
        var open = Run(c, null);
        var blocked = Run(c, Post());
        Assert.True(open.Fired > 10, $"open ground: {open.Fired} firing ticks");
        Assert.Equal(0, open.Brain.BarrelFireHeld);
        Assert.Equal(0, blocked.Fired);
        Assert.True(blocked.Brain.BarrelFireHeld > 10, $"held {blocked.Brain.BarrelFireHeld} ticks");
        Assert.True(blocked.Sideways > 10, $"{blocked.Sideways} sideways ticks");
        // The test aid and the restore switch: it fires into the post as before.
        Assert.True(Run(c, Post(), "--bot-old-barrel-fire").Fired > 10);
        Assert.True(Run(c with { BarrelShots = false }, Post()).Fired > 10);
    }

    /// <summary>Review S1 (lead 58): a bot that no step frees (here kept on the spot) gives the target's line up after <see cref="ClassicBotBrain.BarrelNoLineAfterSeconds"/>, so it stops holding on it.</summary>
    [Fact]
    public void A_bot_held_by_a_blocked_barrel_gives_the_line_up_and_logs_its_longest_hold()
    {
        var c = Faithful;
        var blocked = Run(c, Post());
        Assert.Equal(0, blocked.Fired);
        Assert.True(blocked.Brain.BarrelLinesGivenUp >= 1, $"{blocked.Brain.BarrelLinesGivenUp} lines given up");
        Assert.InRange(blocked.Brain.BarrelLongestHold, ClassicBotBrain.BarrelNoLineAfterSeconds - 0.05f, ClassicBotBrain.BarrelNoLineAfterSeconds + 0.1f);
        // Ticks held stop once the line is given up: fewer than the whole 3 s (90 ticks) of fire it was asked for.
        Assert.True(blocked.Brain.BarrelFireHeld < 80, $"held {blocked.Brain.BarrelFireHeld} ticks");
        var open = Run(c, null);
        Assert.Equal(0, open.Brain.BarrelLinesGivenUp);
        Assert.Equal(0f, open.Brain.BarrelLongestHold);
    }

    [Fact]
    public void The_aim_ray_s_origin_cut_is_wider_only_where_a_muzzle_row_applies()
    {
        var c = Faithful;
        var me = Fresh(c, Tactical, WeaponSlot.Ranged) with { Team = Team.SpaceMarines };
        Assert.Equal(2.0f, BarrelShots.MaxAimOriginOffset);
        Assert.Equal(BarrelShots.MaxAimOriginOffset, BarrelShots.AimOriginLimit(me, c));
        Assert.Equal(c.MaxShotOriginOffset, BarrelShots.AimOriginLimit(me, c with { BarrelShots = false }));
        // A 1.8 m camera offset to the right: the aim ray keeps it under the rule (no wall), the restore switch cuts it to 1.5 m.
        var eye = Combat.EyePosition(me, c);
        var input = new PlayerInput(0, 0, 0, 0f, InputButtons.Fire, 0f).WithShot(eye + new Vector3(1.8f, 0f, 0f), Vector3.UnitY, eye);
        Assert.Equal(1.8f, Vector3.Distance(eye, BarrelShots.AimOrigin(me, input, c, null)), 2);
        Assert.Equal(1.5f, Vector3.Distance(eye, BarrelShots.AimOrigin(me, input, c with { BarrelShots = false }, null)), 2);
        // The eye-to-origin wall check stays: a wall 1 m to the right puts the origin back at the eye.
        var wall = Quad(new(1f, -5f, -1f), new(1f, 5f, -1f), new(1f, 5f, 4f), new(1f, -5f, 4f));
        Assert.Equal(eye, BarrelShots.AimOrigin(me, input, c, new CollisionWorld(wall, wall)));
        // The core cut is unchanged.
        Assert.Equal(1.5f, new SimConfig().MaxShotOriginOffset);
    }
}
