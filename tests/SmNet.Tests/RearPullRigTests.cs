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

    /// <summary>A slab: the points within <c>Half</c> of the plane through <c>Point</c> with unit normal <c>Normal</c> (an endless wall at any angle).</summary>
    readonly record struct Slab(Vector3 Point, Vector3 Normal, float Half) : IShape
    {
        public float Distance(Vector3 p) => MathF.Max(0f, MathF.Abs(Vector3.Dot(p - Point, Normal)) - Half);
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
        for (float t = step; t <= length; t += step)
            if (boxes.Any(b => b.Distance(from + dir * t) < radius)) return MathF.Max(t - step, 0f);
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
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom());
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
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom());
        var cast = World();
        for (int i = 0; i < 30; i++)
            Assert.Equal(Wanted, rig.Place(Head, Rear, Wanted, default, default, cast, Soft, Hard, Dt, i > 0, out var rearAt));
    }

    [Fact]
    public void A_crate_in_front_never_moves_the_camera()
    {
        var crate = new Box(new Vector3(-0.6f, 0.35f, 0f), new Vector3(0.6f, 1.4f, 1.9f));   // the player walked into it: its face 0.35 m before the head
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom());
        var cast = World(crate);
        // with a lookahead that ends at the crate (the move cut short by it), as the client casts it
        Span<Vector3> aheadFrom = [Head + new Vector3(0f, 0.05f, 0f)], aheadTo = [Rear + new Vector3(0f, 0.05f, 0f)];
        for (int i = 0; i < 120; i++)
            Assert.Equal(Wanted, rig.Place(Head, Rear, Wanted, aheadFrom, aheadTo, cast, Soft, Hard, Dt, i > 0, out _));
    }

    [Fact]
    public void A_pillar_beside_the_head_never_moves_the_camera_while_strafing()
    {
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom());
        for (int i = 0; i < 180; i++)
        {
            float x = 0.35f + 0.4f * MathF.Sin(i * 0.05f);   // strafing: the pillar from touching the shoulder to 0.75 m away
            var pillar = new Box(new Vector3(x, -0.3f, 0f), new Vector3(x + 0.5f, 0.3f, 3f));
            Assert.Equal(Wanted, rig.Place(Head, Rear, Wanted, default, default, World(pillar), Soft, Hard, Dt, i > 0, out _));
        }
    }

    [Fact]
    public void Backing_into_a_wall_pulls_in_smoothly_and_never_enters_the_wall()
    {
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom());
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
        Assert.True(worstStep <= 2f * CameraBoom.RearPullMaxSpeed * Dt + 1e-3f, $"a frame moved {worstStep:F3} m");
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

    static Vector3 Settle(RearPullRig rig, RearPullRig.Cast cast, int frames = 180)
    {
        Vector3 cam = default;
        for (int i = 0; i < frames; i++) cam = rig.Place(Head, Rear, Wanted, default, default, cast, Soft, Hard, Dt, i > 0, out _);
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
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom());
        var cam = Settle(rig, World(wall));
        output.WriteLine($"wall {degrees} degrees: camera {cam.X:F2} right, {cam.Z:F2} up, {Vector3.Distance(cam, Head):F2} m from the head, clearance {wall.Distance(cam):F3} m");
        Assert.True(cam.X >= 0.6f, $"side offset given up: {cam.X:F2} m (wanted 0.70)");
        Assert.True(cam.Z >= 1.85f, $"height offset given up: {cam.Z:F2} m (wanted 1.90)");
        Assert.True(Vector3.Distance(cam, Head) > 1f, "the camera stays out of the head");
        Assert.True(wall.Distance(cam) >= Hard - 2e-3f, "never inside the wall");
    }

    [Fact]
    public void A_corner_behind_keeps_the_camera_off_the_head_and_out_of_both_walls()
    {
        // a wall 2 m behind and one on the camera side from 0.5 m back (a corridor's corner): the camera may lose part of its side, never all of it and never its height
        var walls = new IShape[] { AngledWall(0f), new Box(new Vector3(0.62f, -5f, 0f), new Vector3(1.5f, -0.5f, 5f)) };
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom());
        var cam = Settle(rig, World(walls));
        output.WriteLine($"corner: camera {cam.X:F2} right, {cam.Y:F2} back, {cam.Z:F2} up, {Vector3.Distance(cam, Head):F2} m from the head, clearance {Clearance(cam, walls):F3} m");
        Assert.True(Clearance(cam, walls) >= Hard - 2e-3f, "never inside a wall");
        Assert.True(Vector3.Distance(cam, Head) > 1f, "the camera stays out of the head");
        Assert.True(cam.Z >= 1.7f, $"most of the height offset given up: {cam.Z:F2} m (head 1.60, wanted 1.90)");
    }

    [Fact]
    public void A_ledge_above_and_behind_keeps_the_height_offset()
    {
        // an overhang behind from 1.8 m up, its face 1.2 m behind the head: nearer at the camera's height than at the head's
        var ledge = new Box(new Vector3(-5f, -4f, 1.8f), new Vector3(5f, -1.2f, 4f));
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom());
        var cam = Settle(rig, World(ledge));
        output.WriteLine($"ledge: camera {cam.X:F2} right, {cam.Y:F2} back, {cam.Z:F2} up, clearance {ledge.Distance(cam):F3} m");
        Assert.True(cam.Z >= 1.85f && cam.X >= 0.6f, $"offset given up: {cam.X:F2} right, {cam.Z:F2} up");
        Assert.True(ledge.Distance(cam) >= Hard - 2e-3f, "never inside the ledge");
    }

    [Fact]
    public void An_edge_that_clips_the_rear_line_at_once_moves_the_camera_at_most_the_guard_cap_a_frame()
    {
        // a box corner slides in from the left 0.6 m behind the head, 6 cm a frame, across the rear line and up to 0.11 m short of the shoulder's line: the hard cast is met before the
        // braked pull can arrive. A near-plane sphere still passes, so the camera is behind no surface and the guard cut is capped.
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom());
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
        Assert.True(least > 0f, "never inside the box");
    }

    [Fact]
    public void A_wall_truly_between_head_and_camera_still_moves_the_camera_in_front_of_it()
    {
        // a wall appears 1 m behind the head in one frame (a respawn into a corner, a teleport): the camera is never left behind it
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom());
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
        var rig = new RearPullRig(new CameraBoom(), new CameraBoom());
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
}
