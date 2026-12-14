using System.Numerics;
using SmContent;
using SmNet;
using SmSim;

namespace SmServer;

// grenade-reliability-1214 (owner 2026-12-14: "i should also be able to see and hear the explosion as the grenade goes off always"; brief item 4): a thrown item's detonation stays
// on the wire for ThrownDetonationWireSeconds instead of the simulation's 3-tick memory, so a client that loses the snapshots of those 3 ticks still gets it (the client draws each id
// once: GameClient's seen-detonation set). No wire format change: the record is the same detonation record, sent in more snapshots. Spec "Grenade reliability".

public sealed partial record ServerOptions
{
    /// <summary>Default of <see cref="ThrownDetonationWireSeconds"/> (ours / estimate: at the 30 Hz snapshot rate 15 snapshots carry it, at the lowest rate of 10 Hz five).</summary>
    public const float DefaultThrownDetonationWireSeconds = 0.5f;

    /// <summary>
    /// grenade-reliability-1214: seconds a thrown item's detonation record stays in the snapshots (newest first, before every projectile in flight). 0 (<c>--old-grenade-reliability</c>):
    /// the simulation's <see cref="World.DetonationMemoryTicks"/> only, as before.
    /// </summary>
    public float ThrownDetonationWireSeconds { get; init; } = DefaultThrownDetonationWireSeconds;
}

public sealed partial class GameServer
{
    /// <summary>Thrown items' detonations kept for the wire past the simulation's memory, oldest first (grenade-reliability-1214).</summary>
    readonly List<DetonationEvent> _keptDetonations = new();
    readonly List<DetonationEvent> _wireDetonations = new();

    /// <summary>Ticks a thrown item's detonation stays on the wire (at least the simulation's own memory).</summary>
    public static int ThrownDetonationWireTicks(float seconds, int tickRate) =>
        Math.Max(World.DetonationMemoryTicks, (int)MathF.Round(Math.Max(0f, seconds) * tickRate));

    /// <summary>
    /// After every world tick: adds this tick's thrown detonations (from <paramref name="recent"/>, not yet kept) to <paramref name="kept"/> and drops those
    /// <paramref name="keepTicks"/> or more ticks old. Nothing is kept when <paramref name="keepTicks"/> is not above the simulation's own memory. Engine-free; tested.
    /// </summary>
    public static void KeepThrownDetonations(List<DetonationEvent> kept, IReadOnlyList<DetonationEvent> recent, uint tick, int keepTicks)
    {
        if (keepTicks <= World.DetonationMemoryTicks) { kept.Clear(); return; }
        kept.RemoveAll(d => tick - d.Tick >= keepTicks);
        foreach (var d in recent)
        {
            if (!d.Thrown) continue;
            bool known = false;
            foreach (var k in kept) if (k.Projectile == d.Projectile && k.Tick == d.Tick) { known = true; break; }
            if (!known) kept.Add(d);
        }
    }

    /// <summary>
    /// The detonations a snapshot lists (oldest first): the kept thrown ones, then the simulation's recent ones. An id in both is listed once by <see cref="ProjectilesFor(IReadOnlyList{ProjectileState}, IReadOnlyList{DetonationEvent}, Vector3)"/>
    /// (it keeps the newest copy). Engine-free; tested.
    /// </summary>
    public static IReadOnlyList<DetonationEvent> WireDetonations(IReadOnlyList<DetonationEvent> kept, IReadOnlyList<DetonationEvent> recent, List<DetonationEvent> scratch)
    {
        if (kept.Count == 0) return recent;
        scratch.Clear();
        scratch.AddRange(kept);
        scratch.AddRange(recent);
        return scratch;
    }

    void KeepThrownDetonationsTick() =>
        KeepThrownDetonations(_keptDetonations, World.RecentDetonations, World.Tick, ThrownDetonationWireTicks(_options.ThrownDetonationWireSeconds, World.Config.TickRate));

    /// <summary>The projectile records for one recipient with the kept thrown detonations (grenade-reliability-1214); as <see cref="ProjectilesFor(World, Vector3)"/> without them.</summary>
    ProjectileView[] WireProjectilesFor(Vector3 viewer) => _keptDetonations.Count == 0
        ? ProjectilesFor(World.Projectiles, World.RecentDetonations, viewer)
        : ProjectilesFor(World.Projectiles, WireDetonations(_keptDetonations, World.RecentDetonations, _wireDetonations), viewer, World.Tick, _nearGrenade ??= NearGrenadeReach);

    Func<ProjectileState, float>? _nearGrenade;

    /// <summary>
    /// Review R1: how near a live projectile must be to a recipient to rank above the older kept detonations: a grenade's blast radius (times the mode's thrown-blast scale) plus
    /// <see cref="GrenadeReliability.IconMargin"/>, the distance at which the client shows its icon; 0 for anything else.
    /// </summary>
    float NearGrenadeReach(ProjectileState q)
    {
        var config = World.Config;
        if (!q.Thrown || q.Weapon < 0 || q.Weapon >= config.Thrown.Count || !GrenadeReliability.IsGrenade(config.Thrown[q.Weapon].Name)) return 0f;
        float radius = Shots.ProjectileOf(config, q.Weapon, q.Stage, true, q.Upgraded)?.Splash?.Radius ?? 0f;
        return radius <= 0f ? 0f : radius * config.ThrownBlastScale(config.Thrown[q.Weapon]) + GrenadeReliability.IconMargin;
    }
}
