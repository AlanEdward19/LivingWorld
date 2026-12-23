using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Cities.Founding;

/// <summary>#659 (AD-421): a dotação de fundação. Quem funda leva a sua parte do caixa comum, na proporção de quem saiu da cidade-mãe;
/// ninguém saiu, nada vai. A moeda só muda de dono. Antes ia metade do caixa sem olhar quantos saíam: um aglomerado de 0 a 7 pessoas
/// levava até 639 mil de 1,28 milhão da Cidade do menu, e a mãe de 400 ficava sem como cobrir a folha das oficinas comuns.</summary>
internal static class FoundingDotation
{
    public static void Transfer(City mother, City daughter, long left, long total)
    {
        if (left <= 0 || total <= 0) return;
        var share = new Money((long)((Int128)mother.Treasury.Amount * Math.Min(left, total) / total));
        if (share.Amount > 0 && mother.TryDebitTreasury(share).IsSuccess) daughter.CreditTreasury(share);
    }
}
