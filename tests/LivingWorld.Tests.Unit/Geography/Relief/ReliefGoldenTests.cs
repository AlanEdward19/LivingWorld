using LivingWorld.Domain.Geography.Relief;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Unit.Economy.Mining;

namespace LivingWorld.Tests.Unit.Geography.Relief;

/// <summary>#308: o save guarda a receita do chão, não o chão. Se a conta do gerador mudar, o mundo salvo renasceria noutro relevo, com casa
/// no ar e mina fora do veio. Por isso a conta tem versão: quem a muda sobe <see cref="ReliefSpec.CurrentGenerator"/>, guarda a conta
/// antiga para os mundos dela e acrescenta aqui o hash da nova. NUNCA troque o hash de uma versão já publicada.</summary>
public class ReliefGoldenTests
{
    private const ulong ValleyV1 = 0x8E32ADB23E618FA5UL, FreeV1 = 0xDB04881648E2D213UL;

    [Fact]
    public void Generator_one_still_makes_the_same_ground()
    {
        Assert.Equal(1, ReliefSpec.CurrentGenerator);
        ulong valley = MountainVillage.Load().World.Map.Geology!.ContentHash(), free = ReliefMapTests.MapOf(0).Geology!.ContentHash();
        Assert.True((valley, free) == (ValleyV1, FreeV1), $"a conta do relevo mudou sem versão nova: 0x{valley:X16}UL, 0x{free:X16}UL");
    }

    [Fact]
    public void The_save_carries_the_generator_and_an_unknown_one_is_refused()
    {
        string json = WorldSnapshot.Serialize(MountainVillage.Load().World);
        Assert.Contains("\"Generator\":1", json);
        var error = Record.Exception(() => WorldSnapshot.Deserialize(json.Replace("\"Generator\":1", "\"Generator\":99")));
        Assert.NotNull(error);
        Assert.Contains("gerador 99", error.ToString());
    }
}
