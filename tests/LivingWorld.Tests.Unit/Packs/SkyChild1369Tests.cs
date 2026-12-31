using System.Text.Json.Nodes;
using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cosmos.CosmosFixtures;
using LivingWorld.Simulation.Packs;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#1369: a criança que chega do céu, só com dado: um mundo que acaba, um berço que cai perto da vila e a força que acorda com a idade.</summary>
public class SkyChild1369Tests
{
    private sealed class Log : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
        public WorldEvent One(WorldEventKind kind) => Assert.Single(Events, e => e.Kind == kind);
    }

    /// <summary>A noite da chegada depois de <paramref name="hours"/> horas; <paramref name="age"/> troca a idade de quem parte, para ver o que cada idade acorda.</summary>
    private static (WorldState World, Log Log) Night(int seed, int hours, double? age = null)
    {
        string period = PackFixtures.Edit(PackFixtures.Read("periods", "noite-do-berco.json"), root => { root.Remove(PeriodPacks.Key); root["Seed"] = seed; });
        string cradle = PackFixtures.Read("packs", "noite-do-berco", "pack.json");
        if (age is { } years)
            cradle = PackFixtures.Edit(cradle, root => root["blocks"]!["Cosmos"]!["Events"]!["Exodus"]!["AgeYears"] = new JsonObject { ["Min"] = years, ["Max"] = years });
        var made = PackFixtures.World(period, HeroPacksTests.Read("filho-do-poente"), WorldPack.Parse(cradle).Value!);
        var log = new Log();
        var clock = new WorldClock(made.Clock.Systems, sink: log);
        for (int h = 0; h < hours; h++) clock.Tick(made.World);
        return (made.World, log);
    }

    /// <summary>Qualquer semente: na primeira noite vem uma pessoa só, um bebê, e alguém da vila a acha e a cria. Ninguém é escolhido de antemão.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6944)]
    public void On_the_first_night_one_baby_falls_is_found_and_is_raised(int seed)
    {
        var (world, log) = Night(seed, 72);

        var fell = log.One(WorldEventKind.StrangerFell);
        Assert.InRange(fell.Tick, 1, 30);
        var found = log.One(WorldEventKind.StrangerFound);
        var raised = log.One(WorldEventKind.StrangerRaised);
        Assert.Equal((log.One(WorldEventKind.DistantWorldEnded).EventId, fell.EventId), (fell.CauseEventId, found.CauseEventId));

        var child = world.FindNpc(new NpcId(long.Parse(found.Payload.Split('|')[0])))!;
        Assert.True(child.IsAlive);
        Assert.InRange(child.AgeYears(world.CurrentDate), 0, 2);
        Assert.NotNull(child.Household);
        Assert.NotNull(world.FindNpc(new NpcId(long.Parse(raised.Payload.Split('|')[1]))));
        Assert.Null(world.CarrierOf(child.Id)); // no berço ainda não pode nada: a força vem com a idade
        Assert.DoesNotContain(log.Events, e => e.Kind == WorldEventKind.PowerAwakened);
    }

    /// <summary>Cada poder acorda na sua idade, só por dado, e mais ninguém da vila ganha nenhum.</summary>
    [Theory]
    [InlineData(4, 1)]
    [InlineData(9, 3)]
    [InlineData(13, 5)]
    [InlineData(16, 7)]
    public void The_powers_wake_one_by_one_with_age(double age, int powers)
    {
        var (world, log) = Night(1, 72, age);

        var child = new NpcId(world.Sky!.Strangers!.Single().Npc);
        Assert.Equal(powers, world.CarrierOf(child)!.PowerIds.Count);
        Assert.All(log.Events.Where(e => e.Kind == WorldEventKind.PowerAwakened), e => Assert.StartsWith($"{child.Value}|", e.Payload));
    }

    /// <summary>O dado diz quantos fogem; um número que não cabe é recusado com o lugar do erro.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void A_wrong_number_of_castaways_is_refused(int sends)
    {
        var rules = new CosmosRules
        {
            Events = new CosmosEventRules { Ends = new WorldEndRules { Declared = [new WorldEndSpec { Id = "far", Target = "home", Cause = WorldEndCause.GiantImpact, AtDay = -10, WarningDays = 1, Sends = sends }] } },
        };

        Assert.Contains("Declared[0].Sends", CosmosValidation.Validate(rules));
    }
}
