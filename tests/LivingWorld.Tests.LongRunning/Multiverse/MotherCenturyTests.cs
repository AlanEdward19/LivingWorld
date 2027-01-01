using LivingWorld.Tests.Integration.Multiverse;

namespace LivingWorld.Tests.LongRunning.Multiverse;

/// <summary>#1069: cem anos de uma filha sem uma escrita na mãe; os dez anos do gate estão em <c>MultiverseAcceptanceTests</c>.</summary>
public class MotherCenturyTests
{
    [Fact]
    public void Mother_stays_the_same_during_a_century_of_a_child() => Assert.Null(MotherWatch.LiveTheChild(100 * 360));
}
