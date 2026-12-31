using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cosmos;

namespace LivingWorld.Tests.Unit.Multiverse.Incursions;

/// <summary>#691 com a #697: a criança que caiu do céu ainda espera quem a ache quando o universo em que caiu acaba. Ela foge como os outros, e quem a acolhe é a conta de sempre dos órfãos: uma casa só.</summary>
public class StrangerRefugee697Tests
{
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_child_still_waiting_when_the_universe_ends_flees_alone_and_is_taken_in_once()
    {
        var rules = StrangerTests.Doomed();
        ulong seed = StrangerTests.SeedWithOne(rules);
        var (from, _) = ScenarioRunner.Create(seed: seed, initialPopulation: 40);
        from.UseCosmos(rules);
        from.UseMultiverse(new MultiverseRules());
        var clock = new WorldClock(ScenarioRunner.DefaultSystems());
        for (int h = 0; h < 60 * 24 && from.Sky?.Falls is not [{ Stage: SkyFallStage.Waiting }]; h++) clock.Tick(from);
        var child = from.FindNpc(new NpcId(Assert.Single(from.Sky!.Falls!).Npc!.Value))!;
        Assert.Null(child.Household);

        var (to, _) = ScenarioRunner.Create(seed: seed + 1000, initialPopulation: 40);
        to.UseMultiverse(new MultiverseRules());
        var (there, here) = (new TickContext(from, from.Rng, from.Scheduler), new TickContext(to, to.Rng, to.Scheduler));
        var alone = Assert.Single(Crossing.Families(from, there), f => f.Any(n => n.Id == child.Id));
        Assert.Equal([child.Id], alone.Select(n => n.Id));
        var arrived = Crossing.ArriveTogether(to, here, [[Crossing.Leave(from, there, child, to.Seed)]]);
        var body = to.FindNpc(Assert.Single(arrived.Values))!;
        Assert.Single(to.Households, h => h.Members.Contains(body.Id));

        new OrphanCareSystem().Tick(to, here);
        Assert.NotNull(StrandedChildren.Of(to, body.Id)); // #201: ainda não anda, e ninguém a acolhe de longe: primeiro alguém a acha
        bool carried = false;
        for (int h = 0; h < 24 && StrandedChildren.Of(to, body.Id) is not null; h++)
        {
            clock.Tick(to);
            carried |= body.CarriedBy is not null;
        }
        Assert.True(carried && body.IsAlive);
        var home = Assert.Single(to.Households, h => h.Members.Contains(body.Id)); // saiu da casa que a chegada lhe deu ao entrar na de quem a cria
        Assert.Equal(home.Id, body.Household);
        Assert.Contains(home.Members, m => to.FindNpc(m)!.AgeYears(to.CurrentDate) >= 18);
        Assert.True(ChildCare.IsHome(to, body));
        new OrphanCareSystem().Tick(to, here);
        Assert.Equal(home.Id, body.Household);
    }
}
