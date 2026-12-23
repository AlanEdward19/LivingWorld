using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities.Founding;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Naming;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Snapshot;

/// <summary>#771, as contas guardadas "por hora" ou "por dia": o mundo muda depois da conta, é salvo e reaberto, e o reaberto lê o mesmo que o
/// original. Cada caso é um fato raro, que a varredura de <see cref="ReopenInFineStep771Tests"/> não encontra sozinha.</summary>
[Trait("Category", "Scenario")]
public class ReopenMemories771Tests
{
    private const int StepMs = 2000;

    private static WorldState Reopen(WorldState world) => WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));

    /// <summary>Alguém ganha honra no meio da hora: a conversa seguinte (no passo fino) já vê a fama nova da família, no original e no reaberto.</summary>
    [Fact]
    public void A_deed_in_the_middle_of_the_hour_reaches_the_family_in_both_worlds()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 7);
        clock.Run(world, 9);
        clock.Run(world, 3, StepMs);
        var family = world.Npcs.Where(n => n.IsAlive && Honor.FamilyOf(n.Name).Length > 0)
            .GroupBy(n => (n.City, Honor.FamilyOf(n.Name))).First(g => g.Count() > 1).ToList();
        long hour = world.CurrentDate.TotalHours;
        Honor.Credit(world, family[0].Id.Value, 5, hour);
        double before = Honor.StandingOf(world, family[1], hour); // alguém conversou sobre a família nesta hora
        clock.Run(world, 1, StepMs);
        Honor.Credit(world, family[0].Id.Value, 60, hour);
        var reopened = Reopen(world);
        var reopenedClock = new WorldClock(clock.Systems, clock.MaxIterationsPerTick);
        clock.Run(world, 1, StepMs);
        reopenedClock.Run(reopened, 1, StepMs);

        Assert.Equal(hour, world.CurrentDate.TotalHours);
        double seen = Honor.StandingOf(world, family[1], hour);
        Assert.True(seen > before);
        Assert.Equal(seen, Honor.StandingOf(reopened, reopened.FindNpc(family[1].Id)!, hour));
    }

    /// <summary>A metade leste da cidade vira outra cidade no meio do dia, depois da conta do valor do trabalho: no resto do dia quem procura emprego vê as
    /// oficinas da cidade em que elas estavam na conta. Salvo a cada hora daquele dia, o reaberto vê as mesmas e segue igual até o dia seguinte.</summary>
    [Fact]
    public void The_day_a_city_is_founded_offers_the_same_jobs_after_reopening()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 7);
        while (world.CurrentDate.TotalHours < 24 + 7) clock.Run(world, 1);
        var mother = world.ActiveCities().Single();
        LaborValueIndex.BuildForTick(world).In(mother.Id);
        var placed = world.Buildings.Where(b => b.Position is not null).OrderBy(b => b.Position!.Value.X).ToList();
        var east = placed.Skip(placed.Count / 2).Select(b => b.Id.Value);
        new TickContext(world, world.Rng, world.Scheduler).ScheduleEvent(world.CurrentDate.TotalHours + 1,
            SpatialSettlementFoundingSystem.SystemName, $"{mother.Id.Value}|{string.Join(",", east)}");
        clock.Run(world, 2);
        var daughter = world.ActiveCities().Single(c => c.Id != mother.Id);
        Assert.Contains(world.Workplaces, w => w.City == daughter.Id);

        var reopened = new List<(WorldState World, WorldClock Clock)>();
        for (int hour = 0; hour < 24; hour++)
        {
            if (world.CurrentDate.TotalHours / 24 == 1) // ainda o dia da fundação
            {
                Assert.NotNull(world.LaborOfDay);
                string saved = WorldSnapshot.Serialize(world);
                var other = WorldSnapshot.Deserialize(saved);
                Assert.Equal(saved, WorldSnapshot.Serialize(other));
                reopened.Add((other, new WorldClock(clock.Systems, clock.MaxIterationsPerTick)));
            }

            foreach (var other in reopened)
                foreach (var city in new[] { mother.Id, daughter.Id })
                    Assert.Equal(LaborValueIndex.BuildForTick(world).In(city).Select(w => w.Id), LaborValueIndex.BuildForTick(other.World).In(city).Select(w => w.Id));
            clock.Run(world, 1);
            foreach (var other in reopened)
            {
                other.Clock.Run(other.World, 1);
                Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(other.World));
            }
        }

        Assert.True(reopened.Count > 10);
    }

    /// <summary>Quem foi morar de favor depois da conta do dia só divide o pote de água amanhã, no original e no reaberto; e no dia em que ninguém ainda
    /// perguntou, os dois veem a casa nova.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_moved_in_as_a_lodger_today_shares_the_pot_from_the_same_day(bool askedBefore)
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 7);
        clock.Run(world, 24 + 9);
        var homes = world.Households.Where(h => !h.IsEmpty && !h.IsHomeless && h.Dwelling is not null).OrderBy(h => h.Id.Value).Take(4).ToList();
        void Lodge(Household guest, Household host)
        {
            world.MoveHousehold(guest, host.Dwelling!.Value, host.Location);
            world.Ground!.Lodgers.Add(guest.Id.Value);
        }

        Lodge(homes[1], homes[0]);
        if (askedBefore) Assert.Equal(homes[0], WaterFetch.PotPartner(world, homes[1]));
        Lodge(homes[3], homes[2]);
        var reopened = Reopen(world);
        for (int hour = 0; hour < 24; hour += 23) // hoje e amanhã
        {
            foreach (var home in homes)
                Assert.Equal(WaterFetch.PotPartner(world, home)?.Id, WaterFetch.PotPartner(reopened, reopened.FindHousehold(home.Id)!)?.Id);
            if (hour == 0) Assert.Equal(askedBefore, WaterFetch.PotPartner(world, homes[3]) is null);
            clock.Run(world, 23);
            new WorldClock(clock.Systems, clock.MaxIterationsPerTick).Run(reopened, 23);
            Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        }
    }

    /// <summary>A rua calçada, a cidade fundada e a cidade que perde gente no meio da hora mudam onde há árvore já no passo seguinte, no original e no reaberto.</summary>
    [Theory]
    [InlineData("calçada")]
    [InlineData("cidade")]
    [InlineData("gente")]
    public void The_trees_follow_the_ground_within_the_hour_in_both_worlds(string change)
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 7,
            streets: change == "calçada" ? rules => rules with { ClearAroundBuildingsCells = 1 } : null);
        clock.Run(world, 9);
        clock.Run(world, 3, StepMs);
        List<CellCoord> Trees(WorldState w) => [.. w.Map.Cells.Select(c => c.Coord).Where(c => PlayerNature.TreeAt(w, c) is not null)];
        var before = Trees(world);
        Assert.NotEmpty(before);
        clock.Run(world, 1, StepMs);
        var tree = before[before.Count / 2];
        if (change == "calçada") world.Ground!.SetPaving(world.Ground.IndexOf(tree), GroundSurface.Dirt, 1000);
        else if (change == "cidade")
            world.AddCity(new(world.NextCityId(), tree, world.CurrentDate.TotalHours, world.ActiveCities().First().Id, LivingWorld.Domain.Cities.AggregatePopulationPool.Empty, name: "Nova"));
        else
            foreach (var npc in world.Npcs.Where(n => n.IsAlive).Skip(3).ToList()) npc.JoinCity(new CityId(new Guid(1, 0, 0, new byte[8])));
        var after = Trees(world); // antes de reabrir: carregar prédios já refaz a conta

        var reopened = Reopen(world);
        Assert.Equal(Trees(reopened), after);
        Assert.NotEqual(before, after);
    }

    /// <summary>O que marca a pessoa no meio da hora (um luto, um casamento) muda a hora de deitar já na pergunta seguinte, no original e no reaberto.</summary>
    [Fact]
    public void A_mark_on_the_character_moves_the_bedtime_within_the_hour_in_both_worlds()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 7);
        clock.Run(world, 9);
        clock.Run(world, 3, StepMs);
        var rules = world.ActionCatalog.Rhythm!;
        long ToBed(WorldState w, Npc npc) => PersonalRhythm.MsToBed(w, npc, rules, w.LifeStageRules.LifeStageOf(npc.AgeYears(w.CurrentDate)), world.CurrentDate.TotalMilliseconds);
        var npc = world.Npcs.First(n => n.IsAlive && n.Spouse is null && n.AgeYears(world.CurrentDate) is > 20 and < 50);
        long before = ToBed(world, npc);
        clock.Run(world, 1, StepMs);
        before = ToBed(world, npc);
        clock.Run(world, 1, StepMs);
        var p = npc.Personality;
        npc.ImprintPersonality(p with { Extroversion = 100 - p.Extroversion / 2, Conscientiousness = p.Conscientiousness / 4, Openness = 100 - p.Openness / 4 });
        long after = ToBed(world, npc);
        var reopened = Reopen(world);
        reopened.TickDeltaMs = StepMs; // o relógio o anota no primeiro tick

        Assert.Equal(ToBed(reopened, reopened.FindNpc(npc.Id)!), after);
        Assert.NotEqual(before - StepMs, after);
    }
}
