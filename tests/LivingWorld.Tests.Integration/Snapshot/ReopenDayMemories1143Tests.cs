using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Snapshot;

/// <summary>#1143 (sobra da #771), as contas guardadas "por hora" ou "por dia": o mundo muda depois da conta, é salvo e reaberto, e o reaberto lê o mesmo que o
/// original. Cada caso é um fato raro, que a varredura de <see cref="ReopenInFineStep771Tests"/> não encontra sozinha.</summary>
[Trait("Category", "Scenario")]
public class ReopenDayMemories1143Tests
{
    private const int StepMs = 2000;

    private static WorldState Reopen(WorldState world) => WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));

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
