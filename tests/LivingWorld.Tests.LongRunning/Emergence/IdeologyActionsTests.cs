using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cultures;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cultures;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.LongRunning.Emergence;

/// <summary>#61: a ideologia que as pessoas adotam muda o que elas fazem, no sentido que ela prega, contra o mesmo mundo da mesma semente sem ela.</summary>
public class IdeologyActionsTests
{
    private const int Pairs = 20, Needed = 18;

    /// <summary>Sementes que não serviram para escolher <see cref="IdeologyRules.Zeal"/> (1 a 20 e 41 a 60). Medido nelas: 18 de 20 (eram 20 antes de a doutrina deixar de valer com o corpo em estado crítico).</summary>
    private const ulong First = 61;

    [Fact]
    public void Who_follows_a_doctrine_of_the_group_spends_more_of_the_day_with_others_than_the_same_people_without_it()
    {
        var with = new double[Pairs];
        var without = new double[Pairs];
        Parallel.For(0, Pairs * 2, new ParallelOptions { MaxDegreeOfParallelism = ParallelSeeds.Degree },
            i => (i < Pairs ? with : without)[i % Pairs] = TimeWithOthers(First + (ulong)(i % Pairs), preached: i < Pairs));

        int more = with.Zip(without).Count(pair => pair.First > pair.Second);
        Assert.True(more >= Needed, $"{more} de {Pairs}: {string.Join(' ', with.Zip(without, (a, b) => $"{(a - b) * 100:F2}"))}");
    }

    /// <summary>A parte do tempo dos adultos em conversa, no terceiro ano depois da pregação.</summary>
    private static double TimeWithOthers(ulong seed, bool preached)
    {
        var (world, clock) = ScenarioRunner.Create(seed);
        world.UseCultures(CultureRules.Medieval with { Ideologies = new IdeologyRules { FoundingPerYear = 0 } });
        clock.Run(world, world.Calendar.HoursPerYear); // a primeira virada dá os valores de cada um
        if (preached) PreachToAll(world);
        clock.Run(world, 2 * world.Calendar.HoursPerYear);
        long talking = 0, all = 0;
        for (long hour = 0; hour < world.Calendar.HoursPerYear; hour++)
        {
            clock.Run(world, 1);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (!npc.IsAlive || npc.CultureValues is null || CultureSystem.IsChild(world, npc)) continue;
                all++;
                if (npc.CurrentAction == ActionType.Socialize) talking++;
            }
        }
        return (double)talking / all;
    }

    /// <summary>Uma pessoa prega o coletivo contra o indivíduo, com a mutação padrão, e todos os adultos aderem.</summary>
    private static void PreachToAll(WorldState world)
    {
        var rules = world.CultureRules!;
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        int Axis(string id) => rules.Axes.ToList().FindIndex(a => a.Id == id);
        int step = (int)(rules.Ideologies!.MutationPoints * CultureModel.Scale / 100);
        var adults = world.AliveNpcIndex.Alive.Where(n => n is { IsAlive: true, CultureValues: not null } && !CultureSystem.IsChild(world, n)).ToList();
        var own = adults[0].CultureValues!;
        var ideology = IdeologySystem.Preach(world, ctx, rules.Ideologies, world.Cultures!, adults[0], new SortedDictionary<int, int>
        {
            [Axis("coletivismo")] = Math.Min(CultureModel.Scale, own[Axis("coletivismo")] + step),
            [Axis("individualismo")] = Math.Max(0, own[Axis("individualismo")] - step),
        }, null);
        foreach (var npc in adults.Skip(1)) ideology.Add(new IdeologyFollower(npc.Id.Value, ctx.CurrentTick, ideology.Founder));
        world.Cultures!.Acting = null;
    }
}
