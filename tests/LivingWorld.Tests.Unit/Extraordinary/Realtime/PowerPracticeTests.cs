using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Multiverse;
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

    /// <summary>A possessão deixa um registro de portador sem poder nenhum: a prática volta do mesmo jeito.</summary>
    [Fact]
    public void Who_was_possessed_in_between_still_gets_back_what_was_learned()
    {
        var a = Of(3, Core + ", " + Power("posse", "\"control.possess\""), "nucleo", player: false);
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { MasteryMilli = 40_000, LearnedForms = ["alta"] } });
        Lose(a);
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Other.Id, "posse").IsSuccess);
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Other, "posse", a.Hero.Id, null).Value!.Applied);
        Assert.Empty(a.State.PowerIds);
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, "nucleo").IsSuccess);
        Assert.Equal((40_000, "alta"), (a.State.Runtime!.MasteryMilli, Assert.Single(a.State.Runtime.LearnedForms!)));
        Assert.Null(a.World.PowerOrigins);
    }

    /// <summary>Noutro universo ninguém conhece o poder dele, e ele chega sem portador: não desaprende, usa o que sabe com um poder de lá e volta com tudo.</summary>
    [Fact]
    public void Who_crosses_to_where_the_power_does_not_exist_keeps_what_was_learned_there_and_back()
    {
        var a = Trained(player: false);
        var b = Of(4, Core.Replace("nucleo", "outro", StringComparison.Ordinal), "outro", player: false);
        a.World.UseMultiverse(new());
        b.World.UseMultiverse(new());
        var abroad = Crossing.Arrive(b.World, b.Ctx, Crossing.Leave(a.World, a.Ctx, a.Hero, b.World.Seed));
        Assert.Null(b.World.CarrierOf(abroad.Id));
        Assert.Equal((abroad.Id.Value, 40_000), Assert.Single(b.World.PowerOrigins!.Practice!) is var p ? (p.NpcId, p.MasteryMilli) : default);

        Assert.True(ExtraordinaryStateSystem.GrantAuthored(b.World, b.Ctx, abroad.Id, "outro").IsSuccess);
        var there = b.World.CarrierOf(abroad.Id)!;
        Assert.Equal((40_000, "alta"), (there.Runtime!.MasteryMilli, Assert.Single(there.Runtime.LearnedForms!)));
        b.World.UpsertExtraordinaryCarrier(there with { Runtime = there.Runtime with { MasteryMilli = 50_000 } });

        var back = Crossing.Arrive(a.World, a.Ctx, Crossing.Leave(b.World, b.Ctx, abroad, a.World.Seed));
        Assert.Equal(a.Hero.Id, back.Id);
        Assert.Equal((50_000, "alta"), (a.State.Runtime!.MasteryMilli, Assert.Single(a.State.Runtime.LearnedForms!)));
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
