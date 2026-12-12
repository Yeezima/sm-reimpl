namespace SmNet.Tests;

/// <summary>
/// A wall-clock speed test (flaky-tests-1212, owner option B "Skip in normal runs"): it runs only when <c>SM_TIMING_ALONE=1</c>, which the ship and
/// <c>test-and-mark.cmd</c> set for their second <c>dotnet test</c> (<c>--filter Category=Timing</c>, nothing else running; <c>tools/release/tested-marker.ps1</c>).
/// In a plain <c>dotnet test</c> it is skipped with the reason, because the parallel main run loads the machine and a 33 ms budget then fails without a bug.
/// The test also carries <c>[Trait("Category", "Timing")]</c> (the ship's filter); its correctness half is a separate ordinary test in the main suite.
/// </summary>
public static class TimingAlone
{
    /// <summary>The environment variable the release scripts set for the Timing run only.</summary>
    public const string Variable = "SM_TIMING_ALONE";

    /// <summary>The skip reason shown in a plain <c>dotnet test</c>.</summary>
    public const string SkipReason = "wall-clock speed test: runs alone in the ship's and test-and-mark's Timing step (SM_TIMING_ALONE=1, dotnet test --filter Category=Timing); a parallel full run loads the PC and fails it without a bug";

    /// <summary>True when this process runs the Timing tests alone.</summary>
    public static bool On => Environment.GetEnvironmentVariable(Variable) == "1";
}

/// <summary>A <see cref="FactAttribute"/> that is skipped unless <see cref="TimingAlone.On"/> (see <see cref="TimingAlone"/>).</summary>
public sealed class TimingFactAttribute : FactAttribute
{
    public TimingFactAttribute() { if (!TimingAlone.On) Skip = TimingAlone.SkipReason; }
}

/// <summary>A <see cref="TheoryAttribute"/> that is skipped unless <see cref="TimingAlone.On"/> (see <see cref="TimingAlone"/>).</summary>
public sealed class TimingTheoryAttribute : TheoryAttribute
{
    public TimingTheoryAttribute() { if (!TimingAlone.On) Skip = TimingAlone.SkipReason; }
}
