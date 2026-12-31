using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Naming;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Lineages;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Population.Lineages;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Naming;

/// <summary>Duas aldeias por séculos (#61): concepção, parto, herança, morte e conta de linhagens são os do motor; só o namoro e a comida ficam de
/// fora (a sonda casa quem tem idade e não é parente), para séculos caberem num teste. Com a rota aberta, todo ano alguns jovens trocam de
/// aldeia; cortada, ninguém passa.</summary>
internal static class LineageProbe
{
    public static readonly LineageRules Fast = new() { MinDistancePm = 110, IsolationYears = 40, MinMembers = 12 };

    public static WorldState Run(ulong seed, int years, bool routeOpen, LineageRules? rules, EmergentNameRules? names = null)
    {
        var (world, _) = ScenarioRunner.Create(seed, initialPopulation: 200,
            populationRules: ScenarioRunner.DefaultPopulationRules with { MaxAliveNpcs = 1000 },
            familyRules: ScenarioRunner.DefaultFamilyRules with { ConceptionRelationshipFloor = 0, ConceptionResourceFloor = new Dictionary<int, long>() });
        world.UseLineages(rules);
        world.UseEmergentNames(names, null);
        var first = world.Cities[0];
        var second = new City(world.NextCityId(), first.Location, 0, null, AggregatePopulationPool.Empty);
        world.AddCity(second);
        foreach (var home in world.Households.Where((_, i) => i % 2 == 1).ToList())
            foreach (var member in home.Members) world.FindNpc(member)!.JoinCity(second.Id);
        var clock = new WorldClock([new MortalitySystem(), new Matchmaker(routeOpen, first.Id, second.Id), new NatalitySystem(), new LineageSystem()]);
        clock.Run(world, (long)years * world.Calendar.HoursPerYear);
        return world;
    }

    private sealed class Matchmaker(bool routeOpen, CityId a, CityId b) : ISimulationSystem
    {
        /// <summary>Terra para tantos casais em idade de ter filhos por aldeia: o tamanho fica estável por séculos, sem explosão nem sumiço.
        /// Com 18, em 5 de 80 aldeias isoladas (sementes 1 a 40) chegava o dia em que todos eram primos, ninguém podia casar e ela acabava; com 26, em 1 de 40.</summary>
        private const int Farms = 26;

        public string Name => "probe-matchmaker";
        public TickFrequency Frequency => TickFrequency.Monthly;

        public void Tick(WorldState world, TickContext ctx)
        {
            var single = world.AliveNpcIndex.Alive.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 17 and < 45
                && (n.Spouse is not { } s || world.FindNpc(s) is not { IsAlive: true })).ToList();
            if (routeOpen && ctx.CurrentTick % world.Calendar.HoursPerYear < world.Calendar.HoursPerMonth)
                foreach (var home in new[] { a, b })
                    foreach (var leaver in single.Where(n => n.City == home).TakeLast(2).ToList()) leaver.JoinCity(home == a ? b : a);
            var free = new[] { a, b }.ToDictionary(town => town, town => Farms - world.AliveNpcIndex.Alive.Count(n => n.IsAlive && n.City == town
                && n.Sex == Sex.Female && n.AgeYears(world.CurrentDate) < 45 && n.Spouse is { } s && world.FindNpc(s) is { IsAlive: true }));
            foreach (var woman in single.Where(n => n.Sex == Sex.Female))
            {
                if (free[woman.City] <= 0) continue;
                var man = single.Find(n => n.Sex == Sex.Male && n.City == woman.City && n.Spouse != woman.Id
                    && (n.Spouse is not { } s || world.FindNpc(s) is not { IsAlive: true }) && !Kinship.IsTaboo(world, woman, n));
                if (man is null) continue;
                MarriageSystem.Marry(world, ctx, woman, man);
                free[woman.City]--;
            }
        }
    }
}
