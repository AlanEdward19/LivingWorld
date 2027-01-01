using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>#299 (AD-330): a falta que faz a casa querer um móvel, lida do estado do mundo para as cláusulas dos desejos (<c>DayPlan.goals</c>), pela mesma regra para quem o motor conduz e
/// para o jogador (o desejo só decide; comprar, trazer e pôr no lugar seguem os verbos do modo comprar). <c>broken</c>: a peça da casa está quebrada (a geladeira que parou, #298), e o valor
/// comparado com <c>below</c>/<c>above</c> é o conserto dividido pelo preço de uma nova na loja (o conserto de 60 de uma geladeira de 40 não vale a espera). <c>beauty</c>: a beleza do cômodo do
/// tipo <c>id</c> (ou da casa inteira, sem id) menos a esperada para o tipo, a mesma medida do humor (<see cref="RoomBeauty"/>): o pior cômodo do tipo conta (o quarto que só tem a cama).
/// <c>worn</c> (#424): a fração gasta da peça mais gasta do objeto <c>id</c> na casa (<see cref="FurnitureWear"/>). <c>aspiration</c>: a aspiração da pessoa (<see cref="MoodMechanic.AspirationOf"/>) é <c>id</c> (quem sonha com conforto quer onde pôr os pés).</summary>
internal static class FurnitureLack
{
    /// <summary>A falta sentida não espera o intervalo entre compras (<c>goals.wishGapDays</c>): a necessidade, o humor, o momento e a peça quebrada (a geladeira parada estraga a comida hoje).</summary>
    public static bool Felt(string kind) => kind is "need" or "mood" or "moment" or "broken" or Burnt or "walked" or "cramped";

    /// <summary>#745: a falta da peça que o fogo levou. Só o plano a escreve (<c>goals.burnt</c>): uma por peça queimada.</summary>
    internal const string Burnt = "burnt";

    private const string BurntGoal = "burnt-";

    /// <summary>#745: os desejos da casa: primeiro o que o fogo levou, uma vez cada objeto, e depois os do dado. Sem fogo, a lista do dado, a mesma.</summary>
    public static IReadOnlyList<PlanGoal> Wishes(PlanGoals goals, Building home) =>
        goals.Burnt is not { } rule || home.Edit?.Burnt is not { } burnt ? goals.Items
            : [.. burnt.Select(b => b.Id).Distinct().Select(id => new PlanGoal(BurntGoal + id, id, rule.Reason, rule.Chance, [new PlanClause(Burnt, id)], Save: true)), .. goals.Items];

    /// <summary>A cláusula vale agora para <paramref name="npc"/> na casa <paramref name="home"/>.</summary>
    public static bool Holds(WorldState world, Npc npc, Building home, ObjectCatalog catalog, PlanClause c)
    {
        bool Band(double v) => (c.Below is null || v < c.Below) && (c.Above is null || v > c.Above);
        switch (c.Kind)
        {
            case "broken":
                if (npc.Household is not { } hid || FoodSpoilage.RepairCostOf(world, hid.Value, c.Id) is not { } cost) return false;
                long price = catalog.Home?.Item(c.Id)?.Price ?? 0;
                return Band(price > 0 ? (double)cost / price : double.PositiveInfinity);
            case "beauty":
                double? worst = null;
                var rooms = RoomBeauty.Rooms(home, catalog);
                for (int i = 0; i < rooms.Count; i++)
                    if (c.Id.Length == 0 || rooms[i].Kind == c.Id)
                        worst = Math.Min(worst ?? double.MaxValue, rooms[i].Beauty - rooms[i].Expected);
                return worst is { } v && Band(v);
            case "worn": // #424: o desgaste da peça mais gasta do objeto na casa (o fogão que já cansou), a fração da vida já usada
                return FurnitureWear.WornOf(world, npc, home, catalog, c.Id) is { } wear && Band(wear);
            case Burnt: // o que falta além do que já foi pedido
                return home.Edit is { Burnt: { } burnt } edit && burnt.Count(b => b.Id == c.Id) > edit.Parcels.Count(p => p.Id == c.Id);
            case "aspiration":
                return MoodMechanic.AspirationOf(world, npc)?.Id == c.Id;
            default:
                return false;
        }
    }
}
