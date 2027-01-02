using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Background;

/// <summary>#257: uma vez por dia os moradores de fundo gastam no comércio da cidade, e o comércio os paga. De cada dez moedas gastas uma fica no caixa do local, até ele ter guardado o capital de giro
/// (<see cref="WorkingDays"/> de vendas); daí em diante tudo volta em salário. A moeda só muda de mão, e a bolsa furtada ou levada por quem saiu da conta faz a cidade gastar menos.</summary>
[LivingCapability("BACKGROUND_PEOPLE", Consumers = ["hud.city-population", "city-scope"])]
public sealed class BackgroundEconomySystem : ISimulationSystem
{
    private const int SpendDays = 30, KeepOneIn = 10, WorkingDays = 10;

    public string Name => "cities-background-economy";
    public TickFrequency Frequency => TickFrequency.Daily;

    public void Tick(WorldState world, TickContext ctx)
    {
        foreach (var city in world.ActiveCities())
        {
            if (city.Background is not { Alive: > 0, Purse: > 0 } people) continue;
            long spend = people.Purse / SpendDays, room = Math.Max(0, spend * WorkingDays - people.Lent);
            if (spend == 0 || room == 0) continue; // o que gastam volta inteiro no mesmo dia: nada a escrever
            var shops = world.Workplaces.Where(w => w.City == city.Id && w.Building is not null).OrderBy(w => w.Id.Value).ToList();
            if (shops.Count == 0) continue;
            long keep = Math.Min(room, spend / KeepOneIn), each = keep / shops.Count, rest = keep % shops.Count;
            for (int i = 0; i < shops.Count; i++)
                if (people.Take(each + (i < rest ? 1 : 0)) is > 0 and var coins)
                {
                    shops[i].CreditTreasury(new Money(coins));
                    people.Lend(coins);
                }
        }
    }
}
