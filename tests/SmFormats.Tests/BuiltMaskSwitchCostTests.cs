using System.Reflection;
using SmContent.Customization;
using Xunit;

namespace SmFormats.Tests;

/// <summary>
/// perf-1221 P7 (the early-match string storm): the built-mask restore switches are read inside the builder's per-texel loops, millions of times for one
/// 1024 x 1024 mask. Each read used to ask the process for its environment variable and its whole command line (<c>Environment.GetCommandLineArgs</c>: a new
/// array and, in the Godot-hosted client, new strings every call), which made two thread-pool workers allocate 300-800 MB/s of strings for 10-30 s after
/// a join. The process's own switches are now read once; a value a test sets still wins.
/// </summary>
[Collection(BuiltMaskStatics.Name)]
public sealed class BuiltMaskSwitchCostTests
{
    static readonly (Type Owner, string Field, Func<bool> Read)[] Switches =
    [
        (typeof(PaintMaskBuilder), "_oldMaskRules", () => PaintMaskBuilder.OldMaskRules),
        (typeof(PaintMaskBuilder), "_oldDarkPlates", () => PaintMaskBuilder.OldDarkPlates),
        (typeof(BakedArmourPaint), "_oldRound4Look", () => BakedArmourPaint.OldRound4Look),
        (typeof(BakedArmourPaint), "_oldRegionStats", () => BakedArmourPaint.OldRegionStats),
        (typeof(BakedArmourPaint), "_oldBrightness", () => BakedArmourPaint.OldBrightness),
    ];

    static FieldInfo Field(Type owner, string name) =>
        owner.GetField(name, BindingFlags.NonPublic | BindingFlags.Static) ?? throw new InvalidOperationException($"{owner.Name}.{name} not found");

    /// <summary>Runs <paramref name="body"/> with every switch unset by a test (the process's own value applies), then puts the set values back.</summary>
    static void Unset(Action body)
    {
        var saved = Switches.Select(s => Field(s.Owner, s.Field).GetValue(null)).ToArray();
        try
        {
            foreach (var s in Switches) Field(s.Owner, s.Field).SetValue(null, null);
            body();
        }
        finally
        {
            for (int i = 0; i < Switches.Length; i++) Field(Switches[i].Owner, Switches[i].Field).SetValue(null, saved[i]);
        }
    }

    [Fact]
    public void ReadingTheSwitchesAllocatesNothing()
    {
        Unset(() =>
        {
            foreach (var s in Switches) s.Read();   // first reads (type initialisers) outside the measure
            long before = GC.GetAllocatedBytesForCurrentThread();
            bool any = false;
            for (int i = 0; i < 20_000; i++) foreach (var s in Switches) any |= s.Read();
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.False(any);   // the test host passes none of the switches
            Assert.True(bytes < 1024, $"100,000 switch reads allocated {bytes:N0} bytes");
        });
    }

    [Fact]
    public void ATestsValueStillWins()
    {
        Unset(() =>
        {
            Assert.False(PaintMaskBuilder.OldMaskRules);
            PaintMaskBuilder.OldMaskRules = true;
            Assert.True(PaintMaskBuilder.OldMaskRules);
            BakedArmourPaint.OldBrightness = true;
            Assert.True(BakedArmourPaint.OldBrightness);
        });
    }
}
