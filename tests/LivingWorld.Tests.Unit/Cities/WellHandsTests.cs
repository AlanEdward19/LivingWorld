using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Wells;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#194: quem cava. A obra só abre com quem a faça; largada por falta de mão, diz por quê, espera e guarda a cova; e a casa longe de toda
/// água (#1141), que é a que mais precisa, conta na decisão e pega na pá. Antes, na semente 103, o mesmo poço abria e era largado todo ano.</summary>
public class WellHandsTests
{
    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static (WorldState World, City City, Sink Sink) Village(Func<StreetRules, StreetRules>? streets = null)
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", 2, streets: streets);
        clock.Run(world, 24);
        var city = world.ActiveCities().OrderBy(c => c.Id.Value).First();
        world.AddTechnology(new Technology(world.Npcs.First().Culture, WellTechnique.Category, new TechnologyVector([3, 3, 3]), 0, city.Id, null, [city.Id]));
        city.CreditTreasury(new Money(5000));
        return (world, city, new Sink());
    }

    private static TickContext Ctx(WorldState world, Sink sink) => new(world, world.Rng, world.Scheduler, sink);

    private static List<BuildWork> Water(WorldState world) => world.Ground!.Builds.Where(b => b.IsWater).ToList();

    /// <summary>Ninguém mais põe a mão na obra: passa o prazo dela e o dia das obras.</summary>
    private static string LeaveAlone(WorldState world, Sink sink, BuildWork work)
    {
        work.LastProgressTick = world.CurrentDate.TotalHours - (world.StreetRules.SiteStaleMonths + 1L) * world.Calendar.HoursPerMonth;
        BuildWorks.Tick(world, Ctx(world, sink));
        Assert.DoesNotContain(work, world.Ground!.Builds);
        return sink.Events.Last(e => e.Kind == WorldEventKind.WorkAbandoned && e.Payload.StartsWith($"{work.Id}|", StringComparison.Ordinal)).Payload;
    }

    [Fact]
    public void Nobody_willing_opens_no_work_however_much_it_would_save()
    {
        var (world, city, sink) = Village(r => r with { HelpersBuild = false, SiteJoinMin = 1e9 });

        WellDecision.Monthly(world, Ctx(world, sink));

        Assert.Empty(Water(world));
        var (other, town, heard) = Village();
        WellDecision.Monthly(other, Ctx(other, heard));
        Assert.Single(Water(other)); // a mesma vila, com quem queira: abre
        Assert.Null(WellDecision.Best(world, city));
    }

    /// <summary>#165: quem está preso (na cadeia ou num cativeiro) não cava: com todos assim nenhuma obra de água abre; soltos, abre.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void People_who_are_held_are_not_hands_for_a_well(bool jailed)
    {
        var (world, city, sink) = Village();
        var plan = WellDecision.Public(world, city, WellDecision.UsesOf(world, city.Id))!.Value;
        bool Hands() => WellWorks.HasHands(world, WellWorks.Draft(city, plan));
        Assert.True(Hands());

        foreach (var npc in world.Npcs.Where(n => n.IsAlive).ToList())
            if (jailed) LivingWorld.Simulation.Crime.CourtCustody.Put(world, npc, LivingWorld.Simulation.Crime.CustodyKind.Sentence, 0, city.Location, null, world.CurrentDate.TotalHours);
            else (world.Crime!.Captives ??= []).Add(new LivingWorld.Simulation.Crime.Captivity { Victim = npc.Id.Value, Offender = -1 });
        Assert.False(Hands());
        WellDecision.Monthly(world, Ctx(world, sink));
        Assert.Empty(Water(world));

        world.Crime!.Court?.Custody.Clear();
        world.Crime.Captives = null;
        Assert.True(Hands());
    }

    [Fact]
    public void A_work_nobody_came_to_says_why_and_waits_longer_each_time()
    {
        var (world, city, sink) = Village();
        var plan = WellDecision.Public(world, city, WellDecision.UsesOf(world, city.Id))!.Value;
        long month = world.Calendar.HoursPerMonth, retry = world.StreetRules.Wells!.RetryMonths;

        for (int fail = 1; fail <= 3; fail++)
        {
            var fields = LeaveAlone(world, sink, WellWorks.Open(world, Ctx(world, sink), city, plan)).Split('|');
            Assert.Equal("sem-mao", fields[^3]);
            Assert.False(string.IsNullOrEmpty(fields[^1])); // o porquê
            var last = Assert.Single(world.Ground!.WellTries!);
            Assert.Equal((fail, world.CurrentDate.TotalHours + fail * retry * month), (last.Fails, last.RetryTick));
            Assert.Null(WellDecision.Public(world, city, WellDecision.UsesOf(world, city.Id))); // no mês seguinte não chama de novo
        }

        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(3, Assert.Single(copy.Ground!.WellTries!).Fails);
        world.Ground!.WellTries![0].RetryTick = world.CurrentDate.TotalHours;
        Assert.NotNull(WellDecision.Public(world, city, WellDecision.UsesOf(world, city.Id))); // passou a espera
    }

    [Fact]
    public void The_pit_left_open_spares_its_hours_to_whoever_resumes_it()
    {
        var (world, city, sink) = Village();
        var plan = WellDecision.Public(world, city, WellDecision.UsesOf(world, city.Id))!.Value;
        var work = WellWorks.Open(world, Ctx(world, sink), city, plan);
        work.HoursLeft -= 30;
        LeaveAlone(world, sink, work);

        Assert.Equal(plan.Hours - 30, WellWorks.HoursLeftAt(world, plan.Cell, plan.Hours));

        var resumed = WellWorks.Open(world, Ctx(world, sink), city, plan with { Hours = plan.Hours - 30 });
        BuildWorks.Finish(world, Ctx(world, sink), resumed);
        Assert.Null(world.Ground!.WellTries); // pronto: nada a lembrar
        Assert.Equal(plan.Hours, Assert.Single(world.Ground.Wells!).Hours); // o conserto custa pela obra inteira
    }

    [Fact]
    public void The_yard_work_ends_when_the_family_moves_out_of_that_house()
    {
        var (world, city, sink) = Village();
        var homes = world.Households.Where(h => h.City == city.Id && h is { IsEmpty: false, IsHomeless: false, Dwelling: not null } && BuildWorks.CanOrder(world, h))
            .OrderBy(h => h.Id.Value).ToList();
        var home = homes[0];
        var other = homes.First(h => h.Dwelling != home.Dwelling);
        var plan = new WellPlan(WellKind.Well, new(home.Location.X + 1, home.Location.Y), home, 4, 80, 4, 100, 10, 10);
        var work = WellWorks.Open(world, Ctx(world, sink), city, plan);
        BuildWorks.Tick(world, Ctx(world, sink));
        Assert.Contains(work, world.Ground!.Builds);

        world.MoveHousehold(home, other.Dwelling!.Value, other.Location);
        BuildWorks.Tick(world, Ctx(world, sink));

        Assert.DoesNotContain(work, world.Ground.Builds);
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.WorkAbandoned && e.Payload.Contains("|mudou-se|"));
    }

    [Fact]
    public void A_house_out_of_reach_of_any_water_counts_in_the_decision_and_digs()
    {
        var (world, city, sink) = Village();
        var fetch = world.NaturalWaterRules.Fetch;
        world.NaturalWaterRules = world.NaturalWaterRules with { Fetch = fetch with { MaxWalkHours = -1 } }; // nenhuma fonte ao alcance de ninguém
        Assert.All(world.Households.Where(h => h.City == city.Id && h is { IsEmpty: false, IsHomeless: false }), h => Assert.Null(WaterFetch.SourceOf(world, h)));

        var uses = WellDecision.UsesOf(world, city.Id);
        Assert.NotEmpty(uses);
        Assert.All(uses, u => Assert.True(u.HoursPerTrip > 0));
        var plan = WellDecision.Public(world, city, uses)!.Value;
        var work = WellWorks.Open(world, Ctx(world, sink), city, plan);
        var helper = work.Helpers.Select(id => world.FindNpc(new NpcId(id))!).First(n => n.Employer is null || work.Mutirao.Contains(n.Id.Value));
        var home = world.FindHousehold(helper.Household!.Value)!;
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        home.Withdraw(water, home.Stock.GetValueOrDefault(water)); // o pote seco
        Assert.True(WaterFetch.HomeNeedsWater(world, helper));

        Assert.True(HelpsWithin(world, helper), "sem fonte ao alcance, quem tem o pote seco cava o poço");

        world.NaturalWaterRules = world.NaturalWaterRules with { Fetch = fetch }; // com fonte, a ida à água vem primeiro
        Assert.False(HelpsWithin(world, helper));

        // alguma hora de uma semana em que ele iria à obra, sem fome nem sede e com o pote como está
        static bool HelpsWithin(WorldState world, LivingWorld.Domain.Population.Npc npc)
        {
            var start = world.CurrentDate;
            bool helps = false;
            for (int h = 0; h < 24 * 7 && !helps; h++)
            {
                world.CurrentDate = start.AddHours(h);
                npc.SetHunger(100, world.CurrentDate.TotalHours);
                npc.SetThirst(100, world.CurrentDate.TotalHours);
                helps = SiteWork.HelpingNow(world, npc);
            }
            world.CurrentDate = start;
            return helps;
        }
    }

    /// <summary>A semente 103 do cenário padrão, seis anos: antes o primeiro poço abria todo ano e ninguém ia. Agora a cidade espera ter quem o cave (com os
    /// vieses da #163, no sexto ano; sem eles, no quinto. Em 80 sementes os poços de cinco anos são os mesmos: 2,48 e 2,50 por vila).</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_village_that_reopened_the_same_well_every_year_digs_it_once()
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "default.json")))!.AsObject();
        root["Seed"] = 103;
        root["Kin"] = new System.Text.Json.Nodes.JsonObject { ["Enabled"] = false }; // #173: com ela esta semente só cava no 8º ano; a cena é a do poço que reabria
        var (world, loaded) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        var sink = new Sink();
        new WorldClock(loaded.Systems, loaded.MaxIterationsPerTick, sink).Run(world, 6L * world.Calendar.HoursPerYear);

        int abandoned = sink.Events.Count(e => e.Kind == WorldEventKind.WorkAbandoned && e.Payload.Contains("|poco|"));
        Assert.True(abandoned <= 1, $"poços largados: {abandoned}");
        Assert.NotEmpty(world.Ground!.Wells ?? []);
    }
}
