using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#205: os pares de mesma semente da obra (vinte sementes): a mesma casa do mesmo casal, com e sem ferramenta, com mais e menos braços,
/// e a casa que ajudou outras contra a que não ajudou ninguém.</summary>
[Trait("Speed", "Slow")]
public class WorksLabourPairTests
{
    private const int Seeds = 20, Cap = 400;
    private static readonly ResourceType Tool = new(4);

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static bool Adult(WorldState world, Npc npc) => world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Adult;

    /// <summary>Casa os dois primeiros solteiros sem moeda (só braço da família e de vizinho) e anda até a casa deles ficar pronta: dias e obra.</summary>
    private static (int Days, BuildWork? Work) House(ulong seed, Func<StreetRules, StreetRules>? streets = null, Action<WorldState>? everyDay = null,
        Action<WorldState, LivingWorld.Domain.Population.Family.Household>? before = null)
    {
        var (world, clock) = MenuWorlds.Load("padrao", seed, streets: streets);
        clock.Run(world, 24);
        var singles = world.Npcs.Where(n => n.IsAlive && n.Spouse is null && Adult(world, n) && n.Household is { } h
            && world.FindHousehold(h) is { Dwelling: not null } home && home.Members.Count > 1).OrderBy(n => n.Id.Value).ToList();
        var a = singles[0];
        var b = singles.First(n => n.Household != a.Household);
        foreach (var spouse in new[] { a, b }) spouse.TryDebitWallet(spouse.Wallet);
        var ctx = new TickContext(world, world.Rng, world.Scheduler, new Sink());
        MarriageSystem.Marry(world, ctx, a, b);
        var couple = world.FindHousehold(a.Household!.Value)!;
        before?.Invoke(world, couple);
        BuildWork? work = null;
        for (int day = 0; day < Cap; day++)
        {
            everyDay?.Invoke(world);
            clock.Run(world, 24);
            work ??= world.Ground!.Builds.FirstOrDefault(w => w.Household == couple.Id.Value);
            if (work is not null && !world.Ground!.Builds.Contains(work)) return (day, work);
        }
        return (Cap, work);
    }

    private static void Strip(WorldState world)
    {
        foreach (var h in world.Households) if (h.Stock.GetValueOrDefault(Tool) is > 0 and var n) h.Withdraw(Tool, n);
        foreach (var w in world.Workplaces) if (w.Stock.GetValueOrDefault(Tool) is > 0 and var n) w.Withdraw(Tool, n);
    }

    private static void Pairs(Func<ulong, (double A, double B)> run, int atLeast, string what)
    {
        var rows = new (double A, double B)[Seeds];
        Parallel.For(0, Seeds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => rows[i] = run((ulong)i + 1));
        string table = what + "\n" + string.Join("\n", rows.Select((r, i) => $"s{i + 1}: {r.A:F1} × {r.B:F1}"));
        Assert.True(rows.Count(r => r.A < r.B) >= atLeast, table);
    }

    /// <summary>Sem ferramenta nenhuma no mundo a mesma casa sai mais tarde (ou não sai).</summary>
    [Fact]
    public void Same_house_takes_longer_when_nobody_in_the_world_has_a_tool() =>
        Pairs(s => (House(s).Days, House(s, everyDay: Strip).Days), 18, "dias com × sem ferramenta");

    /// <summary>Com mais braços a casa sai antes.</summary>
    [Fact]
    public void Same_house_is_ready_sooner_with_more_hands() =>
        Pairs(s => (House(s).Days, House(s, everyDay: OneHand).Days), 18, "dias com a turma toda × com uma pessoa só");

    /// <summary>De cada obra fica uma pessoa só (a primeira que ajuda, senão o primeiro diarista).</summary>
    private static void OneHand(WorldState world)
    {
        foreach (var work in world.Ground!.Builds)
        {
            if (work.Helpers.Count > 1) work.Helpers.RemoveRange(1, work.Helpers.Count - 1);
            int crew = work.Helpers.Count > 0 ? 0 : 1;
            if (work.Crew.Count > crew) work.Crew.RemoveRange(crew, work.Crew.Count - crew);
        }
        LivingWorld.Simulation.Cities.Streets.SiteWork.Touch(world);
    }

    /// <summary>#244: a cidade média volta a calçar (tinha caído de 5 calçamentos em quatro anos para nenhum); sem a regra continua sem.</summary>
    [Fact]
    public void The_medium_city_paves_its_streets_again()
    {
        int Paved(Func<StreetRules, StreetRules>? streets)
        {
            var (world, clock) = MenuWorlds.Load("cidade-media", 2, streets: streets);
            var sink = new Sink();
            new WorldClock(clock.Systems, clock.MaxIterationsPerTick, sink).Run(world, 4 * 360 * 24);
            return sink.Events.Count(e => e.Kind == WorldEventKind.StreetWorkDone && e.Payload.Split('|')[4] != "1"); // uma célula é a prova da técnica, não uma rua
        }

        int on = 0, off = 0;
        Parallel.Invoke(() => on = Paved(null), () => off = Paved(r => r with { PavingNeed = null }));
        Assert.True(on >= 5, $"calçamentos em quatro anos: {on} com a regra, {off} sem");
        Assert.Equal(0, off);
    }

    /// <summary>A casa que ajudou as vizinhas recebe mais horas de ajuda delas na dela do que a mesma casa sem ter ajudado.</summary>
    [Fact]
    public void The_house_that_helped_others_gets_more_help_back() =>
        Pairs(s => (Outside(s, helped: false), Outside(s, helped: true)), 18, "horas de casa de fora sem × com favor feito");

    /// <summary>Horas de outras casas na obra do casal: o que devolveram do favor feito mais o que passou a ser favor delas.</summary>
    private static double Outside(ulong seed, bool helped)
    {
        WorldState? at = null;
        long couple = -1, given = 0;
        House(seed, before: (world, home) =>
        {
            (at, couple) = (world, home.Id.Value);
            if (!helped) return;
            long now = world.CurrentDate.TotalHours;
            var giver = home.Members.Select(m => world.FindNpc(m)!).First();
            foreach (var other in world.Households.Where(h => !h.IsEmpty && h.Id != home.Id && h.City == home.City).OrderBy(h => h.Id.Value).Take(12))
                WorkFavors.Helped(world, new BuildWork { Household = other.Id.Value, City = home.City.Value }, giver, 60, now);
            given = world.Ground!.Favors!.Where(f => f.From == couple).Sum(f => f.Hours);
        });
        var favors = at!.Ground!.Favors ?? [];
        return given - favors.Where(f => f.From == couple).Sum(f => f.Hours) + favors.Where(f => f.To == couple).Sum(f => f.Hours);
    }
}
