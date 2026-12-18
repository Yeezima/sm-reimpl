using SmContent;
using SmSim;

namespace SmNet.Tests.Extras.LongerStims;

/// <summary>release-aids-61 (E2 test aid): in Classic Extended the stim effect log measures the longer stims' 10 s (added content: LongerStims).</summary>
public class StimEffectLogExtendedTests
{
    [Fact]
    public void The_Extended_stim_effect_lasts_10_s_in_the_log() =>
        StimEffectLogTests.AssertOneEffect(GameplayTuning.ForPerkText(StimTests.Config, ContentExtras.All) with { Extras = ContentExtras.All }, "10.00");
}
