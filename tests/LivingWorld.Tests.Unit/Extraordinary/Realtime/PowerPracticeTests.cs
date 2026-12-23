using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Snapshot;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#825: quem perde o último poder não desaprende: o domínio e as formas voltam com o próximo.</summary>
public class PowerPracticeTests
{
    private static readonly string Core = Power("nucleo", extra: "\"Energy\": { \"Max\": 100, \"Start\": 0.5 }, \"Forms\": [{ \"Id\": \"alta\", \"Learn\": [\"training:90\"] }]");

    private static PowerArena Trained(int mastery = 40_000, bool player = true)
    {
        var a = Of(3, Core, "nucleo", player: player);
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { MasteryMilli = mastery, LearnedForms = mastery > 0 ? ["alta"] : null } });
        return a;
    }

    private static void Lose(PowerArena a) => Assert.True(ExtraordinaryStateSystem.RevokeAuthored(a.World, a.Ctx, a.Hero.Id, "nucleo").IsSuccess);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_loses_the_last_power_and_gets_another_keeps_what_was_learned(bool player)
    {
        var a = Trained(player: player);
        Lose(a);
        Assert.Null(a.World.CarrierOf(a.Hero.Id));
        a.Clock.Run(a.World, 30);
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, "nucleo").IsSuccess);
        Assert.Equal(40_000, a.State.Runtime!.MasteryMilli);
        Assert.Equal(["alta"], a.State.Runtime.LearnedForms!);
        Assert.True(PowerCommands.Form(a.World, a.Ctx, a.Hero, "alta").IsSuccess); // sem treinar de novo
        Assert.Null(a.World.PowerOrigins); // nada fica guardado à parte
    }

    [Fact]
    public void Losing_twice_keeps_the_best_of_both()
    {
        var a = Trained();
        Lose(a);
        ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, "nucleo");
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = a.State.Runtime! with { MasteryMilli = 55_000 } });
        Lose(a);
        var kept = Assert.Single(a.World.PowerOrigins!.Practice!);
        Assert.Equal((a.Hero.Id.Value, 55_000, "alta"), (kept.NpcId, kept.MasteryMilli, Assert.Single(kept.Forms!)));
    }

    [Fact]
    public void Who_learned_nothing_leaves_nothing_in_the_saved_world()
    {
        var a = Trained(mastery: 0);
        Lose(a);
        Assert.Null(a.World.PowerOrigins);
        Assert.DoesNotContain("\"Practice\"", WorldSnapshot.Serialize(a.World), StringComparison.Ordinal);
    }

    /// <summary>Quem morreu ainda pode voltar (#217) e lembra; quem saiu de vez do mundo não deixa nada para trás.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_dead_still_know_and_who_left_the_world_for_good_leaves_the_book(bool returns)
    {
        var a = Trained();
        Lose(a);
        NpcDeath.Apply(a.World, a.Ctx, a.Hero, WorldEventKind.Homicide);
        Assert.Equal(a.Hero.Id.Value, Assert.Single(a.World.PowerOrigins!.Practice!).NpcId);
        if (returns)
        {
            a.Hero.Revive(a.World.CurrentDate, 50);
            a.World.AliveNpcIndex.OnBorn(a.Hero);
            Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, "nucleo").IsSuccess);
            Assert.Equal(40_000, a.State.Runtime!.MasteryMilli);
        }
        else a.World.RemoveNpc(a.Hero.Id);
        Assert.Null(a.World.PowerOrigins);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_world_saved_while_the_person_has_no_power_reopens_with_the_same_hash_and_still_remembers(bool positional)
    {
        var a = Trained();
        Lose(a);
        var world = positional ? PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(a.World, out _)) : WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(world));
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler);
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, ctx, a.Hero.Id, "nucleo").IsSuccess);
        Assert.Equal(40_000, world.CarrierOf(a.Hero.Id)!.Runtime!.MasteryMilli);
    }
}
