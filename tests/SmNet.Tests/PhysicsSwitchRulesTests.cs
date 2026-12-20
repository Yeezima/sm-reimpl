using SmClient.PhysicsExperiment;

namespace SmNet.Tests;

/// <summary>perf-1221 P6 (experiment switches, defaults unchanged): reading <c>--physics-engine</c> and <c>--physics-interpolation</c>, and judging the engine that runs.</summary>
public class PhysicsSwitchRulesTests
{
    [Fact]
    public void No_switch_asks_for_nothing()
    {
        var plan = PhysicsSwitchRules.Read(new Dictionary<string, string?>());
        Assert.Null(plan.Engine);
        Assert.False(plan.Interpolate);
        Assert.Null(plan.Error);
    }

    [Theory]
    [InlineData("jolt", PhysicsEngineChoice.Jolt)]
    [InlineData("Jolt", PhysicsEngineChoice.Jolt)]
    [InlineData("godot", PhysicsEngineChoice.GodotPhysics)]
    [InlineData("default", PhysicsEngineChoice.GodotPhysics)]
    public void The_engine_is_read_without_case(string text, PhysicsEngineChoice expected)
    {
        var plan = PhysicsSwitchRules.Read(new Dictionary<string, string?> { ["physics-engine"] = text });
        Assert.Equal(expected, plan.Engine);
        Assert.Null(plan.Error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("bullet")]
    public void An_unknown_engine_is_an_error(string? text)
    {
        var plan = PhysicsSwitchRules.Read(new Dictionary<string, string?> { ["physics-engine"] = text });
        Assert.Null(plan.Engine);
        Assert.NotNull(plan.Error);
    }

    [Fact]
    public void Interpolation_is_a_flag()
    {
        Assert.True(PhysicsSwitchRules.Read(new Dictionary<string, string?> { ["physics-interpolation"] = null }).Interpolate);
    }

    [Theory]
    [InlineData("JoltPhysicsServer3D", PhysicsEngineChoice.Jolt)]
    [InlineData("GodotPhysicsServer3D", PhysicsEngineChoice.GodotPhysics)]
    [InlineData("PhysicsServer3DWrapMT", PhysicsEngineChoice.GodotPhysics)]
    public void The_running_engine_is_judged_by_the_server_class(string serverClass, PhysicsEngineChoice expected) =>
        Assert.Equal(expected, PhysicsSwitchRules.Running(serverClass, ""));

    [Fact]
    public void A_threaded_server_falls_back_to_the_setting() =>
        Assert.Equal(PhysicsEngineChoice.Jolt, PhysicsSwitchRules.Running("PhysicsServer3DWrapMT", "Jolt Physics"));

    [Fact]
    public void A_request_the_running_engine_does_not_meet_is_refused_with_the_way_to_meet_it()
    {
        Assert.Null(PhysicsSwitchRules.Mismatch(null, PhysicsEngineChoice.GodotPhysics));
        Assert.Null(PhysicsSwitchRules.Mismatch(PhysicsEngineChoice.Jolt, PhysicsEngineChoice.Jolt));
        var why = PhysicsSwitchRules.Mismatch(PhysicsEngineChoice.Jolt, PhysicsEngineChoice.GodotPhysics);
        Assert.NotNull(why);
        Assert.Contains("override.cfg", why);
        Assert.Contains("3d/physics_engine=\"Jolt Physics\"", why);
    }

    [Fact]
    public void The_override_file_names_the_engines_by_godots_names()
    {
        Assert.Contains("3d/physics_engine=\"Jolt Physics\"", PhysicsSwitchRules.OverrideText(PhysicsEngineChoice.Jolt));
        Assert.Contains("3d/physics_engine=\"GodotPhysics3D\"", PhysicsSwitchRules.OverrideText(PhysicsEngineChoice.GodotPhysics));
        Assert.StartsWith("[physics]", PhysicsSwitchRules.OverrideText(PhysicsEngineChoice.Jolt));
    }
}
