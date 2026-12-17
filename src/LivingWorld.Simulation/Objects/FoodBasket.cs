using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>#505 (AD-365): a lista de compras pelo tipo de comida, tudo em dado. Cada pessoa tem o gosto por cada tipo (<c>kinds[].taste</c>: o quanto ele varia de pessoa para pessoa), sorteado
/// uma vez pela semente do mundo para ela e o tipo (sem estado: sempre o mesmo). A cesta da casa é a <c>share</c> do dado vezes o gosto médio de quem mora nela e, com o dinheiro apertado
/// (<c>Spoilage.thrift</c>), o preço pesa: o tipo barato entra mais (o ovo e a verdura no lugar do peixe). A sacola paga a cesta que leva (o fator do preço sobre a parte fresca). A mesma regra
/// para o jogador e para o NPC. Sem gosto nem aperto, a cesta é a do dado e o preço é o do balcão (o mundo de antes).</summary>
public static class FoodBasket
{
    /// <summary>O gosto da pessoa pelo tipo de índice <paramref name="index"/>: 1 ± <c>taste</c>, sorteado pela semente para ela e o tipo (o mesmo a cada leitura).</summary>
    public static double Taste(WorldState world, Npc npc, FoodKind kind, int index) =>
        kind.Taste <= 0 ? 1 : 1 + kind.Taste * (2 * world.Rng.DrawFor("food-taste", unchecked(npc.Id.Value * 64 + index)) - 1);

    /// <summary>A cesta da casa: o peso de cada tipo do alimento (alinhado a <c>item.Kinds</c>) pelo gosto médio dos moradores e, no aperto <paramref name="tight"/> (0 a 1), pelo preço. Nula quando
    /// é a do dado (sem gosto que varie e sem aperto): a compra se divide como antes. Só lê o mundo.</summary>
    public static double[]? Weights(WorldState world, Household household, SpoilItem item, double tight)
    {
        if (item.Kinds is not { Count: > 0 } kinds) return null;
        bool taste = false;
        foreach (var k in kinds) taste |= k.Taste > 0 && k.Share > 0;
        if (!taste && tight <= 0) return null;
        var weights = new double[kinds.Count];
        int people = 0;
        foreach (var id in household.Members)
        {
            if (world.FindNpc(id) is not { IsAlive: true } npc) continue;
            people++;
            for (int i = 0; i < kinds.Count; i++) weights[i] += Taste(world, npc, kinds[i], i);
        }

        for (int i = 0; i < kinds.Count; i++)
        {
            double liking = people > 0 ? weights[i] / people : 1;
            weights[i] = kinds[i].Share * liking * (1 - tight + tight / kinds[i].Price);
        }

        return weights;
    }

    /// <summary>O fator do preço da unidade da compra com a cesta <paramref name="weights"/>: a parte fresca (<c>share</c>) pelo preço médio da cesta sobre o do dado; o mantimento seco, igual. 1 sem cesta.</summary>
    public static double PriceFactor(SpoilItem item, double[]? weights)
    {
        if (weights is null || item.Kinds is not { Count: > 0 } kinds) return 1;
        double sum = 0, weight = 0;
        for (int i = 0; i < kinds.Count && i < weights.Length; i++) { sum += weights[i] * kinds[i].Price; weight += weights[i]; }
        if (weight <= 0) return 1;
        double share = item.Share is > 0 and < 1 ? item.Share : 1;
        return 1 - share + share * (sum / weight) / item.MixPrice();
    }

    /// <summary>O aperto no balcão: o que se pode gastar sobre o custo da lista, pela linha do dado (<c>thrift.comfort</c>); 0 sem o dado.</summary>
    public static double Tight(WorldState world, long spend, long listCost) =>
        FoodSpoilage.RulesOf(world)?.Thrift is { } b && listCost > 0 ? b.Tight(spend / (double)listCost) : 0;

    /// <summary>O que custam <paramref name="units"/> da compra com o fator <paramref name="factor"/> sobre o preço <paramref name="price"/> (arredondado para a moeda mais perto; 1: o preço do balcão).</summary>
    public static long Coins(long units, long price, double factor) =>
        factor == 1 ? units * price : (long)Math.Round(units * price * factor, MidpointRounding.AwayFromZero);

    /// <summary>Quantas unidades <paramref name="money"/> paga com o fator <paramref name="factor"/> sobre o preço.</summary>
    public static long Afford(long money, long price, double factor)
    {
        if (money <= 0 || price <= 0) return 0;
        if (factor == 1) return money / price;
        long units = (long)Math.Floor(money / (price * factor) + 1e-9);
        while (units > 0 && Coins(units, price, factor) > money) units--;
        return units;
    }
}
