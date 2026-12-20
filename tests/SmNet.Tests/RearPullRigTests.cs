using System.Numerics;
using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// playtest-fixes-1221 (owner 2026-12-21: "remove the zoom for objects from the front or side. also when the camera does pull in for rear obstruction, make the pull in smoother"):
/// the rig camera's rear-only pull-in (<see cref="RearPullRig"/>) and the braked pull of <see cref="CameraBoom.Step"/>, against a synthetic world of boxes. A box world stands in for the
/// level's swept sphere (<c>StaticMesh.SweepSphere</c>): a start closer to a box than the radius uses that distance as the radius, as the real cast does.
/// Frame: X right, Y forward, Z up; the head at (0, 0, 1.6); the camera wanted at (0.7, -3, 1.9).
/// </summary>
public class RearPullRigTests(ITestOutputHelper output)
{
    const float Dt = 1f / 60f;
    const float Soft = 0.28f, Hard = 0.13f;
    static readonly Vector3 Head = new(0f, 0f, 1.6f);
    static readonly Vector3 Wanted = new(0.7f, -3f, 1.9f);
    static readonly Vector3 Rear = new(0f, -3f, 1.6f);   // straight behind the head, at its height

    interface IShape { float Distance(Vector3 p); }

    /// <summary>A shape moved by <c>By</c>.</summary>
    readonly record struct Shifted(IShape Shape, Vector3 By) : IShape { public float Distance(Vector3 p) => Shape.Distance(p - By); }

    /// <summary>A slab: the points within <c>Half</c> of the plane through <c>Point</c> with unit normal <c>Normal</c> (an endless wall at any angle).</summary>
    readonly record struct Slab(Vector3 Point, Vector3 Normal, float Half) : IShape
    {
        public float Distance(Vector3 p) => MathF.Max(0f, MathF.Abs(Vector3.Dot(p - Point, Normal)) - Half);
    }

    /// <summary>A box turned <c>Degrees</c> about the vertical through <c>Centre</c> (review-3 R3-N3: cover not square to the view).</summary>
    readonly record struct TurnedBox(Vector3 Centre, Vector3 Half, float Degrees) : IShape
    {
        public float Distance(Vector3 p)
        {
            float a = -Degrees * MathF.PI / 180f;
            var d = p - Centre;
            var local = new Vector3(d.X * MathF.Cos(a) - d.Y * MathF.Sin(a), d.X * MathF.Sin(a) + d.Y * MathF.Cos(a), d.Z);
            return new Box(-Half, Half).Distance(local);
        }
    }

    readonly record struct Box(Vector3 Min, Vector3 Max) : IShape
    {
        public float Distance(Vector3 p)
        {
            var d = Vector3.Max(Vector3.Max(Min - p, p - Max), Vector3.Zero);
            return d.Length();
        }
    }

    /// <summary>How far a sphere of <paramref name="radius"/> travels from <paramref name="from"/> to <paramref name="to"/> before touching a box (1 mm steps).</summary>
    static RearPullRig.Cast World(params IShape[] boxes) => (from, to, radius) =>
    {
        float length = Vector3.Distance(from, to);
        if (length < 1e-3f) return length;
        float start = boxes.Length == 0 ? float.MaxValue : boxes.Min(b => b.Distance(from));
        if (start < radius) radius = start * 0.99f;
        var dir = (to - from) / length;
        const float step = 0.001f;
        // review-3 R3-N3: a start inside a shape stops where the cast leaves it (the game's faces are two-sided: the cast meets the far face from inside)
        var inside = boxes.Where(b => b.Distance(from) <= 0f).ToArray();
        for (float t = step; t <= length; t += step)
        {
            var at = from + dir * t;
            if (boxes.Any(b => b.Distance(at) < radius) || inside.Any(b => b.Distance(at) > 0f)) return MathF.Max(t - step, 0f);
        }
        return length;
    };

    static float Clearance(Vector3 p, IShape[] boxes) => boxes.Length == 0 ? float.MaxValue : boxes.Min(b => b.Distance(p));

    // ---- the old legs (head up to the pivot's height, out to its side, back to the pivot, back to the camera), as the rig camera chained them ----
    static Vector3 OldLegs(CameraBoom[] booms, RearPullRig.Cast cast, Vector3 head, Vector3 wanted, Vector3 pivot, bool placed, Vector3[]? ahead = null)
    {
        var points = new[] { head, new Vector3(head.X, head.Y, pivot.Z), new Vector3(pivot.X, head.Y, pivot.Z), pivot, wanted };
        var from = head;
        for (int k = 0; k < 4; k++)
        {
            var to = k < 2 ? from + (points[k + 1] - points[k]) : points[k + 1];   // the short legs move with a pulled-in start, the outer two end at their absolute place
            float length = Vector3.Distance(from, to);
            float soft = length < 1e-3f ? 1f : cast(from, to, Soft) / length;
            if (k >= 2 && ahead is not null && length >= 1e-3f)   // the old pivot and outer legs' lookahead: the same leg moved by the player's foreseen move
                foreach (var shift in ahead) soft = MathF.Min(soft, cast(from + shift, to + shift, Soft) / length);
            booms[k].Step(soft, soft, length, Dt, placed, CameraBoom.PullMaxSpeed, hardClamp: false, CameraBoom.PullAccel);
            from += (to - from) * booms[k].Fraction;
        }
        return from;
    }

    [Fact]
    public void Old_legs_pull_in_for_a_crate_at_the_right_shoulder_the_rear_rig_does_not()
    {
        // The owner's clip (2026-12-21): a tall crate just right of the head; the camera's own place, 3 m back, is clear of it.
        var crate = new Box(new Vector3(0.45f, -0.4f, 0f), new Vector3(1.2f, 0.6f, 2.2f));
        var cast = World(crate);
        var pivot = new Vector3(0.7f, -0.5f, 1.9f);
        var old = new[] { new CameraBoom(), new CameraBoom(), new CameraBoom(), new CameraBoom() };
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        Vector3 o = default, n = default;
        for (int i = 0; i < 120; i++)
        {
            o = OldLegs(old, cast, Head, Wanted, pivot, i > 0);
            n = rig.Place(Head, Rear, Wanted, default, default, cast, Soft, Hard, Dt, i > 0, out _);
        }
        output.WriteLine($"old legs: camera {Vector3.Distance(o, Head):F2} m from the head; rear rig: {Vector3.Distance(n, Head):F2} m (wanted {Vector3.Distance(Wanted, Head):F2} m)");
        Assert.True(Vector3.Distance(o, Head) < Vector3.Distance(Wanted, Head) - 1f, "the old legs pull in for a crate beside the shoulder (the reported defect)");
        Assert.Equal(Wanted, n);
    }

    [Fact]
    public void Unobstructed_camera_is_exactly_the_wanted_place()
    {
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        var cast = World();
        for (int i = 0; i < 30; i++)
            Assert.Equal(Wanted, rig.Place(Head, Rear, Wanted, default, default, cast, Soft, Hard, Dt, i > 0, out var rearAt));
    }

    [Fact]
    public void A_crate_in_front_never_moves_the_camera()
    {
        var crate = new Box(new Vector3(-0.6f, 0.35f, 0f), new Vector3(0.6f, 1.4f, 1.9f));   // the player walked into it: its face 0.35 m before the head
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        var cast = World(crate);
        // with a lookahead that ends at the crate (the move cut short by it), as the client casts it
        Span<Vector3> aheadFrom = [Head + new Vector3(0f, 0.05f, 0f)], aheadTo = [Rear + new Vector3(0f, 0.05f, 0f)];
        for (int i = 0; i < 120; i++)
            Assert.Equal(Wanted, rig.Place(Head, Rear, Wanted, aheadFrom, aheadTo, cast, Soft, Hard, Dt, i > 0, out _));
    }

    [Fact]
    public void A_pillar_beside_the_head_never_moves_the_camera_while_strafing()
    {
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        for (int i = 0; i < 180; i++)
        {
            float x = 0.85f + 0.4f * MathF.Sin(i * 0.05f);   // strafing: the pillar from touching the capsule (0.45 m from the head's line) to 1.25 m away
            var pillar = new Box(new Vector3(x, -0.3f, 0f), new Vector3(x + 0.5f, 0.3f, 3f));
            Assert.Equal(Wanted, rig.Place(Head, Rear, Wanted, default, default, World(pillar), Soft, Hard, Dt, i > 0, out _));
        }
    }

    [Fact]
    public void Backing_into_a_wall_pulls_in_smoothly_and_never_enters_the_wall()
    {
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        Vector3 last = default;
        float worstStep = 0f, worstClear = float.MaxValue, nearest = float.MaxValue;
        float wallY = -4.5f;
        for (int i = 0; i < 240; i++)
        {
            // the player backs up at 4 m/s until the wall is 0.4 m behind the head, then stands
            wallY = MathF.Min(wallY + 4f * Dt, -0.4f);
            var walls = new IShape[] { new Box(new Vector3(-5f, wallY - 0.5f, 0f), new Vector3(5f, wallY, 5f)) };
            var cast = World(walls);
            // the head stays at the origin; the wall moves in (the same relative motion), with the lookahead 0.12 and 0.25 s ahead
            Span<Vector3> aheadFrom = [Head + new Vector3(0f, -0.48f, 0f), Head + new Vector3(0f, -1f, 0f)];
            Span<Vector3> aheadTo = [Rear + new Vector3(0f, -0.48f, 0f), Rear + new Vector3(0f, -1f, 0f)];
            for (int k = 0; k < 2; k++)
            {
                float free = cast(Head, aheadFrom[k], Soft);
                aheadFrom[k] = Head + Vector3.Normalize(aheadFrom[k] - Head) * free;
                aheadTo[k] = Rear + (aheadFrom[k] - Head);
            }
            var cam = rig.Place(Head, Rear, Wanted, aheadFrom, aheadTo, cast, Soft, Hard, Dt, i > 0, out _);
            if (i > 0) worstStep = MathF.Max(worstStep, Vector3.Distance(cam, last));
            worstClear = MathF.Min(worstClear, Clearance(cam, walls));
            nearest = MathF.Min(nearest, Vector3.Distance(cam, Head));
            last = cam;
        }
        output.WriteLine($"rear wall: largest step {worstStep * 100f:F1} cm a frame, least clearance {worstClear:F3} m, nearest the head {nearest:F2} m");
        Assert.True(worstClear >= Hard - 2e-3f, $"camera inside the hard radius: {worstClear:F3} m");
        Assert.True(worstStep <= RearPullRig.GuardCutMaxSpeed * Dt + 1e-3f, $"a frame moved {worstStep:F3} m");   // review-2 R2-N4: the stated 0.3 m a frame
        Assert.True(nearest > 0.6f, "a wall right behind keeps the camera at the shoulder, not in the head");
    }

    [Fact]
    public void Braked_pull_never_passes_the_soft_place_and_keeps_its_limits()
    {
        var boom = new CameraBoom();
        const float length = 3f;
        float lastF = 1f, lastSpeed = 0f;
        boom.Step(1f, 1f, length, Dt, false);
        for (int i = 0; i < 120; i++)
        {
            float soft = i < 60 ? 0.3f : 0.1f;
            float f = boom.Step(soft, 1f, length, Dt, true, CameraBoom.RearPullMaxSpeed, hardClamp: true, CameraBoom.RearPullAccel, brake: true);
            Assert.True(f >= soft - 1e-6f, $"frame {i}: {f} below the soft place {soft}");
            Assert.True((lastF - f) * length <= CameraBoom.RearPullMaxSpeed * Dt + 1e-5f, $"frame {i}: moved {(lastF - f) * length:F3} m");
            Assert.True(MathF.Abs(boom.PullSpeed - lastSpeed) <= 2f * CameraBoom.RearPullAccel * Dt + 1e-4f, $"frame {i}: speed changed {boom.PullSpeed - lastSpeed:F3} m/s");
            lastF = f; lastSpeed = boom.PullSpeed;
        }
        Assert.Equal(0.1f, boom.Fraction, 3);
    }

    [Fact]
    public void Hard_cast_still_clamps_at_once()
    {
        var boom = new CameraBoom();
        boom.Step(1f, 1f, 3f, Dt, false);
        float f = boom.Step(0.2f, 0.4f, 3f, Dt, true, CameraBoom.RearPullMaxSpeed, hardClamp: true, CameraBoom.RearPullAccel, brake: true);
        Assert.Equal(0.4f, f, 5);
    }
    // ---- review-1 (pf-int g2): C1-B1 the lateral line must not collapse against a surface nearer on the camera side; C1-B2 no uncapped one-frame pull-in ----

    /// <summary>A wall 2 m behind the head (its face), turned <paramref name="degrees"/> about the vertical so it is nearer on the camera's (right) side for a positive angle.</summary>
    static Slab AngledWall(float degrees)
    {
        float a = degrees * MathF.PI / 180f;
        var n = new Vector3(-MathF.Sin(a), MathF.Cos(a), 0f);   // facing the player; y = -2 + x tan(a) on the face
        return new Slab(new Vector3(0f, -2f, 0f) - n * 0.25f, n, 0.25f);
    }

    static Vector3 Settle(RearPullRig rig, RearPullRig.Cast cast, int frames = 180, bool fresh = true)
    {
        Vector3 cam = default;
        for (int i = 0; i < frames; i++) cam = rig.Place(Head, Rear, Wanted, default, default, cast, Soft, Hard, Dt, i > 0 || !fresh, out _);
        return cam;
    }

    [Theory]
    [InlineData(10f)]
    [InlineData(30f)]
    [InlineData(-10f)]
    [InlineData(-30f)]
    public void An_angled_wall_behind_keeps_the_side_and_height_offset(float degrees)
    {
        var wall = AngledWall(degrees);
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        var cam = Settle(rig, World(wall));
        output.WriteLine($"wall {degrees} degrees: camera {cam.X:F2} right, {cam.Z:F2} up, {Vector3.Distance(cam, Head):F2} m from the head, clearance {wall.Distance(cam):F3} m");
        Assert.True(cam.X >= 0.6f, $"side offset given up: {cam.X:F2} m (wanted 0.70)");
        Assert.True(cam.Z >= 1.85f, $"height offset given up: {cam.Z:F2} m (wanted 1.90)");
        Assert.True(Vector3.Distance(cam, Head) > 1f, "the camera stays out of the head");
        Assert.True(wall.Distance(cam) >= Hard - 2e-3f, "never inside the wall");
        Assert.True(SeesHead(World(wall), cam), "the head hidden");
    }

    [Fact]
    public void A_corner_behind_keeps_the_camera_off_the_head_and_out_of_both_walls()
    {
        // a wall 2 m behind and one on the camera side from 0.5 m back (a corridor's corner): the camera may lose part of its side, never all of it and never its height
        var walls = new IShape[] { AngledWall(0f), new Box(new Vector3(0.62f, -5f, 0f), new Vector3(1.5f, -0.5f, 5f)) };
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        var cam = Settle(rig, World(walls));
        output.WriteLine($"corner: camera {cam.X:F2} right, {cam.Y:F2} back, {cam.Z:F2} up, {Vector3.Distance(cam, Head):F2} m from the head, clearance {Clearance(cam, walls):F3} m");
        Assert.True(Clearance(cam, walls) >= Hard - 2e-3f, "never inside a wall");
        Assert.True(Vector3.Distance(cam, Head) > 1f, "the camera stays out of the head");
        Assert.True(cam.Z >= 1.7f, $"most of the height offset given up: {cam.Z:F2} m (head 1.60, wanted 1.90)");
        Assert.True(SeesHead(World(walls), cam), "the head hidden");
    }

    [Fact]
    public void A_ledge_above_and_behind_keeps_the_height_offset()
    {
        // an overhang behind from 1.8 m up, its face 1.2 m behind the head: nearer at the camera's height than at the head's
        var ledge = new Box(new Vector3(-5f, -4f, 1.8f), new Vector3(5f, -1.2f, 4f));
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        var cam = Settle(rig, World(ledge));
        output.WriteLine($"ledge: camera {cam.X:F2} right, {cam.Y:F2} back, {cam.Z:F2} up, clearance {ledge.Distance(cam):F3} m");
        Assert.True(cam.Z >= 1.85f && cam.X >= 0.6f, $"offset given up: {cam.X:F2} right, {cam.Z:F2} up");
        Assert.True(ledge.Distance(cam) >= Hard - 2e-3f, "never inside the ledge");
        Assert.True(SeesHead(World(ledge), cam), "the head hidden");
    }

    [Fact]
    public void An_edge_that_clips_the_rear_line_at_once_moves_the_camera_at_most_the_guard_cap_a_frame()
    {
        // a box corner slides in from the left 0.6 m behind the head, 6 cm a frame, across the rear line and up to 0.11 m short of the shoulder's line: the hard cast is met before the
        // braked pull can arrive. A near-plane sphere still passes, so the camera is behind no surface and the guard cut is capped.
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        Vector3 last = default; float worst = 0f, least = float.MaxValue;
        for (int i = 0; i < 150; i++)
        {
            float xMax = MathF.Min(-0.6f + 0.06f * i, 0.59f);   // across both routes (the rear line at x 0, the shoulder at x 0.7); it stops 0.11 m short of the shoulder's line
            var box = new Box(new Vector3(-2f, -1.4f, 0f), new Vector3(xMax, -0.6f, 3f));
            var cam = rig.Place(Head, Rear, Wanted, default, default, World(box), Soft, Hard, Dt, i > 0, out _);
            if (i > 0) worst = MathF.Max(worst, Vector3.Distance(cam, last));
            least = MathF.Min(least, box.Distance(cam));
            last = cam;
        }
        output.WriteLine($"edge: largest step {worst:F3} m a frame at 60 fps (cap {RearPullRig.GuardCutMaxSpeed * Dt:F3}), least clearance {least:F3} m");
        Assert.True(worst <= RearPullRig.GuardCutMaxSpeed * Dt + 1e-3f, $"a one-frame pull-in of {worst:F2} m");
        Assert.True(least >= RearPullRig.NearRadius - 2e-3f, $"a capped place {least:F3} m from the box, nearer than the near-plane sphere");
    }

    [Fact]
    public void A_wall_truly_between_head_and_camera_still_moves_the_camera_in_front_of_it()
    {
        // a wall appears 1 m behind the head in one frame (a respawn into a corner, a teleport): the camera is never left behind it
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        Settle(rig, World(), 30);
        var wall = AngledWall(0f) with { Point = new Vector3(0f, -1.25f, 0f) };
        var cam = rig.Place(Head, Rear, Wanted, default, default, World(wall), Soft, Hard, Dt, true, out _);
        Assert.True(cam.Y > -1f, $"camera left behind the wall at {cam.Y:F2}");
    }

    [Fact]
    public void Rear_pull_is_gentler_than_the_old_legs_on_the_same_wall()
    {
        // the same scenario both ways: backing into a square wall at 4 m/s and walking away again, both with their lookahead (the player's move 0.12 s and 0.25 s ahead, stopped 0.1 m short of the wall).
        // Smoother = a smaller frame-to-frame change of the camera's step (its acceleration).
        float Run(Func<Vector3[], RearPullRig.Cast, bool, Vector3> place)
        {
            float wallY = -4.5f, lastStep = float.NaN, worstChange = 0f; Vector3 last = default;
            for (int i = 0; i < 300; i++)
            {
                // backs in at 4 m/s, stands, turns at frame 140, while the camera is still pulling in, and walks away at 4 m/s (a dead stop of the pull would show here)
                bool moving = i < 140 && wallY + 4f * Dt < -0.6f;
                wallY = i >= 140 ? wallY - 4f * Dt : MathF.Min(wallY + 4f * Dt, -0.6f);
                var cast = World(new Box(new Vector3(-5f, wallY - 0.5f, 0f), new Vector3(5f, wallY, 5f)));
                var shifts = new Vector3[2];
                for (int k = 0; k < 2; k++)
                {
                    var step = new Vector3(0f, moving ? -4f * (k == 0 ? 0.12f : 0.25f) : 0f, 0f);
                    float l = step.Length();
                    shifts[k] = l > 0.05f ? step * (MathF.Max(0f, cast(Head, Head + step, Soft) - 0.1f) / l) : Vector3.Zero;
                }
                var cam = place(shifts, cast, i > 0);
                if (i > 0)
                {
                    float step = Vector3.Distance(cam, last);
                    if (!float.IsNaN(lastStep)) worstChange = MathF.Max(worstChange, MathF.Abs(step - lastStep));
                    lastStep = step;
                }
                last = cam;
            }
            return worstChange;
        }
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        var old = new[] { new CameraBoom(), new CameraBoom(), new CameraBoom(), new CameraBoom() };
        var pivot = new Vector3(0.7f, -0.5f, 1.9f);
        float now = Run((shifts, cast, placed) =>
        {
            var from = shifts.Select(sh => Head + sh).ToArray(); var to = shifts.Select(sh => Rear + sh).ToArray();
            return rig.Place(Head, Rear, Wanted, from, to, cast, Soft, Hard, Dt, placed, out _);
        });
        float before = Run((shifts, cast, placed) => OldLegs(old, cast, Head, Wanted, pivot, placed, shifts));
        output.WriteLine($"square wall at 4 m/s: largest change of the step between frames old {before * 100f:F2} cm, new {now * 100f:F2} cm");
        Assert.True(now <= 0.6f * before, "the rear pull is not clearly gentler than the old legs (at most 60 % of their largest change between frames)");
    }

    // ---- review-2 (pf-int g3): R2-B1 the head is never hidden behind geometry between it and the camera; R2-S1 the route does not latch shoulder first; R2-N1 a wall turned past square ----

    // the live rig's shape (g2 CAMTEST, pitch -0.10): the camera 4.29 m back, 0.65 m right and 1.11 m above the head
    static readonly Vector3 LiveRear = new(0f, -4.29f, 1.6f);
    static readonly Vector3 LiveWanted = new(0.65f, -4.29f, 2.71f);

    /// <summary>Whether a thin line from the head reaches the camera: nothing of the level between them (the player is seen).</summary>
    static bool SeesHead(RearPullRig.Cast cast, Vector3 cam) => cast(Head, cam, 0.01f) >= Vector3.Distance(Head, cam) - 2e-3f;

    static Vector3 SettleLive(RearPullRig rig, RearPullRig.Cast cast, int frames = 180)
    {
        Vector3 cam = default;
        for (int i = 0; i < frames; i++) cam = rig.Place(Head, LiveRear, LiveWanted, default, default, cast, Soft, Hard, Dt, i > 0, out _);
        return cam;
    }

    public static IEnumerable<object[]> LiveCover() =>
    [
        ["a 2.2 m crate 1.5 m behind the head", new Box(new Vector3(-1f, -2.5f, 0f), new Vector3(1f, -1.5f, 2.2f))],
        ["a 1.9 m barricade 1 m behind the head", new Box(new Vector3(-3f, -1.4f, 0f), new Vector3(3f, -1f, 1.9f))],
        ["a lintel from 2 m up, 2 m behind the head", new Box(new Vector3(-5f, -2.3f, 2f), new Vector3(5f, -2f, 5f))],
        ["a 2 cm sheet 1.9 m tall at the player's back (review-3 R3-S2)", new Box(new Vector3(-3f, -0.47f, 0f), new Vector3(3f, -0.45f, 1.9f))],
        ["a 2.2 m wall 1 m behind, turned 10 degrees nearer on the camera side (review-3 R3-S1)", new TurnedBox(new Vector3(0f, -1.25f, 1.1f), new Vector3(3f, 0.25f, 1.1f), 10f)],
        ["a 2.2 m wall 1 m behind, turned 10 degrees the other way", new TurnedBox(new Vector3(0f, -1.25f, 1.1f), new Vector3(3f, 0.25f, 1.1f), -10f)],
    ];

    [Theory]
    [MemberData(nameof(LiveCover))]
    public void Cover_or_a_lintel_behind_never_hides_the_head_with_the_live_rig(string what, object shape)
    {
        var box = (IShape)shape;
        var cast = World(box);
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        var cam = SettleLive(rig, cast);
        output.WriteLine($"{what}: camera {cam.X:F2} right, {cam.Y:F2} back, {cam.Z:F2} up, {Vector3.Distance(cam, Head):F2} m from the head, clearance {box.Distance(cam):F3} m, route {(rig.ShoulderFirst ? "shoulder" : "rear")} first, head seen {SeesHead(cast, cam)}");
        Assert.True(SeesHead(cast, cam), "the camera rests behind the geometry with the head hidden");
        Assert.True(box.Distance(cam) >= Hard - 2e-3f, "never inside the geometry");
        Assert.True(Vector3.Distance(cam, Head) > 1f, "the camera stays out of the head");
    }

    [Theory]
    [MemberData(nameof(LiveCover))]
    public void Backing_toward_cover_or_a_lintel_keeps_the_head_in_sight_every_frame(string what, object shape)
    {
        // the player backs up at 4 m/s from 4 m further away until the geometry stands where the settle test has it (the same relative motion: the geometry moves in)
        var box = (IShape)shape;
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        Vector3 last = default; float worst = 0f; int hidden = 0;
        for (int i = 0; i < 180; i++)
        {
            float off = MathF.Max(4f - 4f * Dt * i, 0f);
            IShape moved = new Shifted(box, new Vector3(0f, -off, 0f));
            var cast = World(moved);
            var (from, to) = off > 0f ? LiveAhead(cast, new Vector3(0f, -4f, 0f)) : (Array.Empty<Vector3>(), Array.Empty<Vector3>());   // backing at 4 m/s, with the client's lookahead
            var cam = rig.Place(Head, LiveRear, LiveWanted, from, to, cast, Soft, Hard, Dt, i > 0, out _);
            if (!SeesHead(cast, cam)) hidden++;
            if (i > 0) worst = MathF.Max(worst, Vector3.Distance(cam, last));
            // a capped guard place may lie within the hard radius, never within the near-plane sphere (Depenetrate follows in the client)
            Assert.True(moved.Distance(cam) >= RearPullRig.NearRadius - 2e-3f, $"{what}, frame {i}: inside the geometry ({moved.Distance(cam):F3} m)");
            last = cam;
        }
        output.WriteLine($"{what}: frames with the head hidden {hidden}, largest step {worst:F3} m a frame");
        Assert.Equal(0, hidden);
        Assert.True(worst <= RearPullRig.GuardCutMaxSpeed * Dt + 1e-3f, $"{what}: a frame moved {worst:F3} m");
    }

    [Fact]
    public void After_an_angled_wall_objects_in_front_or_beside_still_move_nothing()
    {
        // R2-S1: settle shoulder first against an angled wall, step into the open, then meet a crate in front and pillars beside (one 0.9 m right, where a latched shoulder-first route
        // would lose part of its lateral leg)
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        Settle(rig, World(AngledWall(10f)));
        Assert.True(rig.ShoulderFirst, "the angled wall takes the shoulder-first route (the scenario's premise)");
        Settle(rig, World(), 60, fresh: false);
        output.WriteLine($"in the open after the angled wall: route {(rig.ShoulderFirst ? "shoulder" : "rear")} first");
        Assert.False(rig.ShoulderFirst, "the route latched shoulder first in the open");
        var shapes = new IShape[][]
        {
            [new Box(new Vector3(0.9f, -0.3f, 0f), new Vector3(1.4f, 0.3f, 3f))],
            [new Box(new Vector3(0.45f, -0.4f, 0f), new Vector3(1.2f, 0.6f, 2.2f))],
            [new Box(new Vector3(-0.6f, 0.35f, 0f), new Vector3(0.6f, 1.4f, 1.9f))],
            [new Box(new Vector3(-3f, -0.4f, 2.18f), new Vector3(3f, 0.4f, 3f))],   // a beam over the head, its underside 0.58 m above it
        };
        for (int k = 0; k < shapes.Length; k++)
        {
            // two rigs with the same history (shoulder first against the wall, then a moment in the open, still releasing): one meets the object, the other stays in the open
            var with = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
            var without = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
            foreach (var r in new[] { with, without }) { Settle(r, World(AngledWall(10f))); Settle(r, World(), 20, fresh: false); }
            var cast = World(shapes[k]);
            for (int i = 0; i < 180; i++)
            {
                var cam = with.Place(Head, Rear, Wanted, default, default, cast, Soft, Hard, Dt, true, out _);
                var open = without.Place(Head, Rear, Wanted, default, default, World(), Soft, Hard, Dt, true, out _);
                Assert.True(cam == open, $"object {k}, frame {i}: the object moved the camera {Vector3.Distance(cam, open):F3} m (route {(with.ShoulderFirst ? "shoulder" : "rear")} first)");
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_wall_turned_through_square_eases_the_camera_across_without_a_dip_or_a_jump(bool live)
    {
        // R2-N1: the view turns at 60 degrees a second so the wall 2 m behind goes from 30 degrees one way to 30 degrees the other (the test rig's shape, and the live rig's)
        var rear = live ? LiveRear : Rear; var wanted = live ? LiveWanted : Wanted;
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        Vector3 last = default; float worst = 0f, lowest = float.MaxValue, leastRight = float.MaxValue; int hidden = 0;
        for (int i = 0; i < 120; i++)
        {
            var wall = AngledWall(30f - i);
            var cast = World(wall);
            var cam = rig.Place(Head, rear, wanted, default, default, cast, Soft, Hard, Dt, i > 0, out _);
            if (i > 0) worst = MathF.Max(worst, Vector3.Distance(cam, last));
            if (i > 30) { lowest = MathF.Min(lowest, cam.Z); leastRight = MathF.Min(leastRight, cam.X); }
            if (!SeesHead(cast, cam)) hidden++;
            Assert.True(wall.Distance(cam) >= Hard - 2e-3f, $"frame {i}: inside the wall");
            last = cam;
        }
        output.WriteLine($"wall turned through square: largest step {worst:F3} m a frame, lowest {lowest:F2} m up, least {leastRight:F2} m right, frames with the head hidden {hidden}");
        Assert.True(worst <= RearPullRig.GuardCutMaxSpeed * Dt + 1e-3f, $"a frame moved {worst:F3} m");
        Assert.True(lowest >= wanted.Z - 0.15f, $"the camera dipped to {lowest:F2} m (wanted {wanted.Z:F2})");
        Assert.Equal(0, hidden);
    }

    // ---- review-3 (pf-int g4): R3-B1 the line-of-sight check reacts only to what hides the head; objects beside the line move nothing ----

    [Fact]
    public void A_crate_at_the_shoulder_reaching_back_never_moves_the_camera()
    {
        // review-3 R3-B1 (a): the shoulder crate reaching 1 m back; a thin line from the head to the wanted camera clears it by 0.22 m
        var crate = new Box(new Vector3(0.45f, -1.0f, 0f), new Vector3(1.2f, 0.6f, 2.2f));
        var cast = World(crate);
        Assert.True(SeesHead(cast, Wanted), "premise: the crate does not hide the head from the wanted place");
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        var cam = Settle(rig, cast);
        output.WriteLine($"shoulder crate reaching back: camera {cam.X:F2} right, {cam.Y:F2} back, {cam.Z:F2} up (wanted 0.70, -3.00, 1.90)");
        Assert.Equal(Wanted, cam);
    }

    [Fact]
    public void A_crate_just_behind_the_shoulder_that_hides_nothing_leaves_the_live_camera_where_it_was()
    {
        // review-3 R3-B1 (b): a 2.2 m crate, its front face 1 m behind the head and its inner face 0.45 m right (brushing the capsule); bbdc2796 left the camera at the wanted place
        var crate = new Box(new Vector3(0.45f, -2.0f, 0f), new Vector3(1.2f, -1.0f, 2.2f));
        var cast = World(crate);
        Assert.True(SeesHead(cast, LiveWanted), "premise: the crate does not hide the head from the wanted place");
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        var cam = SettleLive(rig, cast);
        output.WriteLine($"crate behind the shoulder: camera {Vector3.Distance(cam, Head):F2} m from the head (wanted {Vector3.Distance(LiveWanted, Head):F2} m)");
        Assert.Equal(LiveWanted, cam);
    }

    [Fact]
    public void Walking_past_a_tall_crate_half_a_metre_to_the_right_moves_nothing_until_it_reaches_the_camera()
    {
        // review-3 R3-B1 (3): a 2.2 m crate, its inner face 0.5 m right of the head's line, from 2 m ahead to 6 m behind at 4 m/s (live rig). Until it comes within the soft radius
        // of the camera's own place, or hides the head from it, the camera stays exactly where it was.
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        int checkedFrames = 0;
        for (int i = 0; i < 150; i++)
        {
            float y = 2f - 4f * Dt * i;   // the crate's front face (its far face 1 m further back)
            var crate = new Box(new Vector3(0.5f, y - 1f, 0f), new Vector3(1.3f, y, 2.2f));
            var cast = World(crate);
            var cam = rig.Place(Head, LiveRear, LiveWanted, default, default, cast, Soft, Hard, Dt, i > 0, out _);
            // hides the head: within the near-plane sphere of the line from the head (the rig's sight radius)
            if (crate.Distance(LiveWanted) < Soft + 0.05f || cast(Head, LiveWanted, RearPullRig.NearRadius) < Vector3.Distance(Head, LiveWanted) - 2e-3f) break;
            Assert.True(cam == LiveWanted, $"frame {i}, crate face {y:F2}: the camera moved {Vector3.Distance(cam, LiveWanted):F3} m");
            checkedFrames++;
        }
        output.WriteLine($"walk past: {checkedFrames} frames with the camera unmoved before the crate reached its place");
        Assert.True(checkedFrames > 60, "the scenario ended too early");
    }

    [Theory]
    [InlineData(true)]   // a falling player always has velocity, so the client always casts the lookahead lines here
    public void Walking_off_a_ledge_brings_the_camera_down_without_a_snap(bool lookahead)
    {
        // QA g3 (live, mp_tdm_09 spawn area): the bot walks off a 4 m ledge; the ledge's face rises behind the head at up to 9 m/s and the camera had instant guard moves of up to 4 m.
        // Relative frame (head fixed): the ledge's edge 0.45 m behind the head and going back at 3 m/s, its top rising with the fall (g 9.8 m/s², 4 m), the floor below rising to the feet.
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        var flat = World(new Box(new Vector3(-20f, -20f, -1f), new Vector3(20f, 20f, 0f)));
        Vector3 last = SettleLive(rig, flat, 30);
        float worst = 0f, nearest = float.MaxValue; int hidden = 0, instant = 0, capped = 0;
        for (int i = 0; i < 120; i++)
        {
            float t = i * Dt, drop = MathF.Min(0.5f * 9.8f * t * t, 4f), fall = drop < 4f ? 9.8f * t : 0f, edge = -0.45f - 3f * t;
            var ledge = new Box(new Vector3(-20f, -20f, drop - 10f), new Vector3(20f, edge, drop));
            var floor = new Box(new Vector3(-20f, -20f, drop - 5f), new Vector3(20f, 20f, drop - 4f));
            var cast = World(ledge, floor);
            Vector3[] from = [], to = [];
            if (lookahead)
            {
                var v = new Vector3(0f, 3f, -fall);
                from = new Vector3[2]; to = new Vector3[2];
                for (int k = 0; k < 2; k++)
                {
                    var step = v * (k == 0 ? 0.12f : 0.25f);
                    float l = step.Length();
                    if (l > 0.05f) step *= MathF.Max(0f, cast(Head, Head + step, Soft) - 0.1f) / l;
                    from[k] = Head + step; to[k] = LiveRear + step;
                }
            }
            var cam = rig.Place(Head, LiveRear, LiveWanted, from, to, cast, Soft, Hard, Dt, true, out _);
            worst = MathF.Max(worst, Vector3.Distance(cam, last));
            nearest = MathF.Min(nearest, Vector3.Distance(cam, Head));
            if (!SeesHead(cast, cam)) hidden++;
            if (rig.GuardMove > 0f) { if (rig.GuardInstant) instant++; else capped++; }
            Assert.True(MathF.Min(ledge.Distance(cam), floor.Distance(cam)) >= RearPullRig.NearRadius - 2e-3f, $"frame {i}: inside the ledge");
            if (rig.GuardMove > 0f || Vector3.Distance(cam, last) > 0.2f)
                output.WriteLine($"  frame {i}: drop {drop:F2}, edge {edge:F2}, camera {cam.X:F2} {cam.Y:F2} {cam.Z:F2}, step {Vector3.Distance(cam, last):F3}, guard {rig.GuardMove:F3}{(rig.GuardInstant ? " instant" : "")}, route {(rig.ShoulderFirst ? "shoulder" : "rear")}, back {rig.Back.Fraction:F2} of {rig.Back.LastSoft:F2}, lateral {rig.Side.Fraction:F2} of {rig.Side.LastSoft:F2}");
            last = cam;
        }
        output.WriteLine($"ledge drop (lookahead {lookahead}): largest step {worst:F3} m a frame, guard moves {capped} capped and {instant} instant, frames with the head hidden {hidden}, nearest the head {nearest:F2} m");
        Assert.Equal(0, instant);
        Assert.True(worst <= RearPullRig.GuardCutMaxSpeed * Dt + 1e-3f, $"a frame moved {worst:F3} m");
    }

    /// <summary>The client's lookahead lines for a player moving at <paramref name="velocity"/> (0.12 and 0.25 s ahead, stopped 0.1 m short of a soft contact), live rig.</summary>
    static (Vector3[] From, Vector3[] To) LiveAhead(RearPullRig.Cast cast, Vector3 velocity)
    {
        var from = new Vector3[2]; var to = new Vector3[2];
        for (int k = 0; k < 2; k++)
        {
            var step = velocity * (k == 0 ? 0.12f : 0.25f);
            float l = step.Length();
            if (l > 0.05f) step *= MathF.Max(0f, cast(Head, Head + step, Soft) - 0.1f) / l;
            from[k] = Head + step; to[k] = LiveRear + step;
        }
        return (from, to);
    }

    [Theory]
    [InlineData(0.6f)]
    [InlineData(1.2f)]
    [InlineData(2.0f)]
    public void Strafing_into_a_pillar_at_the_shoulder_moves_nothing(float depth)
    {
        // QA g3's `side` run (live: the new path pulled in at the obstacle): strafing right at 4 m/s into a 0.8 m wide pillar that reaches `depth` m back behind the head, until the
        // capsule stops at it (0.45 m), then pushing on; the client's lookahead included. Unless it comes within the soft radius of the camera's own place or hides the head, nothing moves.
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        int frames = 0;
        for (int i = 0; i < 150; i++)
        {
            float x = MathF.Max(2.45f - 4f * Dt * i, 0.45f);
            var pillar = new Box(new Vector3(x, -depth, 0f), new Vector3(x + 0.8f, 0.4f, 4f));
            var cast = World(pillar);
            if (pillar.Distance(LiveWanted) < Soft + 0.05f || cast(Head, LiveWanted, RearPullRig.NearRadius) < Vector3.Distance(Head, LiveWanted) - 2e-3f) break;
            var (from, to) = LiveAhead(cast, new Vector3(4f, 0f, 0f));
            var cam = rig.Place(Head, LiveRear, LiveWanted, from, to, cast, Soft, Hard, Dt, i > 0, out _);
            Assert.True(cam == LiveWanted, $"depth {depth}, frame {i}, pillar at {x:F2}: the camera moved {Vector3.Distance(cam, LiveWanted):F3} m");
            frames++;
        }
        output.WriteLine($"strafe into a pillar reaching {depth} m back: {frames} frames, camera unmoved");
        Assert.True(frames > 100, "the scenario ended too early");
    }

    [Theory]
    [InlineData(0.9f)]
    [InlineData(0.5f)]
    public void Walking_past_a_pillar_with_the_lookahead_moves_nothing_until_it_reaches_the_camera(float gap)
    {
        // QA g3's `pass` run: walking forward at 4 m/s past a tall pillar `gap` m right of the head's line, from 3 m ahead, the client's lookahead included.
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        int frames = 0;
        for (int i = 0; i < 200; i++)
        {
            float y = 3f - 4f * Dt * i;
            var pillar = new Box(new Vector3(gap, y - 0.6f, 0f), new Vector3(gap + 0.6f, y, 4f));
            var cast = World(pillar);
            var soon = new Box(pillar.Min - new Vector3(0f, 1f, 0f), pillar.Max - new Vector3(0f, 1f, 0f));   // where it is 0.25 s on: the lookahead's reach
            if (soon.Distance(LiveWanted) < Soft + 0.05f || pillar.Distance(LiveWanted) < Soft + 0.05f || cast(Head, LiveWanted, RearPullRig.NearRadius) < Vector3.Distance(Head, LiveWanted) - 2e-3f) break;
            var (from, to) = LiveAhead(cast, new Vector3(0f, 4f, 0f));
            var cam = rig.Place(Head, LiveRear, LiveWanted, from, to, cast, Soft, Hard, Dt, i > 0, out _);
            Assert.True(cam == LiveWanted, $"gap {gap}, frame {i}, pillar face {y:F2}: the camera moved {Vector3.Distance(cam, LiveWanted):F3} m");
            frames++;
        }
        output.WriteLine($"walk past a pillar {gap} m right: {frames} frames, camera unmoved");
        Assert.True(frames > 50, "the scenario ended too early");
    }

    // ---- review-4 (pf-int g5): R4-S1 a contact only a turned or strafe-shifted lookahead line foresees moves nothing beyond the braked pull ----

    /// <summary>A shape turned <c>Radians</c> about the vertical through the head (the world as the turned view sees it).</summary>
    readonly record struct Spun(IShape Shape, float Radians) : IShape
    {
        public float Distance(Vector3 p)
        {
            var d = p - Head;
            float c = MathF.Cos(-Radians), s = MathF.Sin(-Radians);
            return Shape.Distance(Head + new Vector3(d.X * c - d.Y * s, d.X * s + d.Y * c, d.Z));
        }
    }

    [Fact]
    public void A_quick_look_away_beside_a_tall_wall_moves_the_camera_no_more_than_the_braked_pull()
    {
        // review-4 R4-S1 (a): standing, a tall wall 1.5 m to the camera's side; the view turns left at 4 rad/s for two frames (7.6 degrees) and holds. The client's lookahead lines
        // (standing: from the head) are the rear turned by the smoothed yaw rate x 0.12 and 0.25 s, so the 0.25 s line swings toward the wall; the camera's own place stays clear.
        var wall = new Box(new Vector3(1.5f, -20f, 0f), new Vector3(2.5f, 20f, 10f));
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        SettleLive(rig, World(wall));
        float yaw = 0f, rate = 0f, worst = 0f, guard = 0f; Vector3 last = LiveWanted;
        for (int i = 0; i < 90; i++)
        {
            float actual = i < 2 ? 4f : 0f;
            yaw += actual * Dt;
            rate += (actual - rate) * (1f - MathF.Exp(-14f * Dt));   // smoothed as the client's rate (review-4: 0.885, 1.574, 1.226, 0.955 rad/s)
            var shape = new Spun(wall, -yaw);   // the view turned left: the world turns right about the head
            var cast = World(shape);
            Assert.True(shape.Distance(LiveWanted) > Soft, "premise: the camera's own place stays clear of the wall");
            var from = new[] { Head, Head }; var to = new Vector3[2];
            for (int k = 0; k < 2; k++)
            {
                float a = rate * (k == 0 ? 0.12f : 0.25f), c = MathF.Cos(a), sn = MathF.Sin(a);
                var d = LiveRear - Head;
                to[k] = Head + new Vector3(d.X * c - d.Y * sn, d.X * sn + d.Y * c, d.Z);
            }
            var cam = rig.Place(Head, LiveRear, LiveWanted, from, to, cast, Soft, Hard, Dt, true, out _);
            worst = MathF.Max(worst, Vector3.Distance(cam, last));
            guard = MathF.Max(guard, rig.GuardMove);
            last = cam;
        }
        output.WriteLine($"look away beside a wall: largest step {worst:F3} m a frame, largest guard move {guard:F3} m, camera {Vector3.Distance(last, Head):F2} m from the head at the end");
        Assert.Equal(0f, guard);
        Assert.True(worst <= 0.06f, $"a frame moved {worst:F3} m (the braked pull's few centimetres expected)");
    }

    [Fact]
    public void A_short_strafe_toward_a_pillar_behind_and_back_moves_the_camera_no_more_than_the_braked_pull()
    {
        // review-4 R4-S1 (b): a tall pillar 1 m right and 2 m behind the head; the player strafes toward it at 4 m/s for 0.1 s, then back for 0.1 s, then stands. The strafe-shifted
        // lookahead lines (1 m right at 0.25 s) cross the pillar; the real head never comes near it and the line of sight never meets it.
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        var pillar0 = new Box(new Vector3(1f, -2.6f, 0f), new Vector3(1.6f, -2f, 4f));
        SettleLive(rig, World(pillar0));
        float x = 0f, worst = 0f, guard = 0f; Vector3 last = LiveWanted;
        for (int i = 0; i < 90; i++)
        {
            float vx = i < 6 ? 4f : i < 12 ? -4f : 0f;
            x += vx * Dt;
            var pillar = new Box(pillar0.Min - new Vector3(x, 0f, 0f), pillar0.Max - new Vector3(x, 0f, 0f));
            var cast = World(pillar);
            Assert.True(SeesHead(cast, LiveWanted) && pillar.Distance(LiveWanted) > Soft, "premise: the pillar never hides the head nor reaches the camera's place");
            var (from, to) = LiveAhead(cast, new Vector3(vx, 0f, 0f));
            var cam = rig.Place(Head, LiveRear, LiveWanted, from, to, cast, Soft, Hard, Dt, true, out _);
            worst = MathF.Max(worst, Vector3.Distance(cam, last));
            guard = MathF.Max(guard, rig.GuardMove);
            last = cam;
        }
        output.WriteLine($"short strafe toward a pillar: largest step {worst:F3} m a frame, largest guard move {guard:F3} m");
        Assert.Equal(0f, guard);
        Assert.True(worst <= 0.06f, $"a frame moved {worst:F3} m (the braked pull's few centimetres expected)");
    }

    [Fact]
    public void Sprinting_off_a_low_ledge_brings_the_camera_down_without_an_instant_move()
    {
        // QA g4 front-new (t 6.29 s): sprinting at 13.5 m/s off a 1.5 m ledge. With continuous motion (no drawn-position snap) there is no instant move.
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom()) { Up = Vector3.UnitZ };
        SettleLive(rig, World(new Box(new Vector3(-20f, -20f, -1f), new Vector3(20f, 20f, 0f))), 30);
        Vector3 last = LiveWanted; float worst = 0f; int instant = 0, hidden = 0;
        for (int i = 0; i < 90; i++)
        {
            float t = i * Dt, drop = MathF.Min(0.5f * 9.8f * t * t, 1.5f), fall = drop < 1.5f ? 9.8f * t : 0f, edge = -0.45f - 13.5f * t;
            var ledge = new Box(new Vector3(-20f, -40f, drop - 10f), new Vector3(20f, edge, drop));
            var floor = new Box(new Vector3(-20f, -40f, drop - 5f), new Vector3(20f, 40f, drop - 1.5f));
            var cast = World(ledge, floor);
            var (from, to) = LiveAhead(cast, new Vector3(0f, 13.5f, -fall));
            var cam = rig.Place(Head, LiveRear, LiveWanted, from, to, cast, Soft, Hard, Dt, true, out _);
            worst = MathF.Max(worst, Vector3.Distance(cam, last));
            if (rig.GuardInstant) instant++;
            if (!SeesHead(cast, cam)) hidden++;
            last = cam;
        }
        output.WriteLine($"sprint off a 1.5 m ledge: largest step {worst:F3} m a frame, {instant} instant moves, {hidden} frames with the head hidden");
        Assert.Equal(0, instant);
        Assert.True(worst <= RearPullRig.GuardCutMaxSpeed * Dt + 1e-3f, $"a frame moved {worst:F3} m");
    }
}
