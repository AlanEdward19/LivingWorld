using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#1505: a história do velocista é só dado: o frasco na mão dele, o bando com uma ferramenta cada, o rival e o aprendiz, no mesmo mapa do filho do poente.</summary>
public class NightOfTheBolt1505Tests
{
    private static readonly (string Who, string Mask)[] Gang =
    [
        ("Leonardo Neves", "o Capitão Geada"), ("Lisa Neves", "a Patinadora Dourada"), ("Mico Rocha", "o Fornalha"), ("Marcos Ventura", "o Senhor Ventania"),
        ("Samuel Prata", "o Mestre do Reflexo"), ("Tiago Jessé", "o Pegadinha"), ("Jorge Garoa", "o Capitão Volteio"), ("Franca Canedo", "a Fúcsia"),
    ];

    private static string Map() => PackFixtures.Edit(PackFixtures.Read("periods", "campina-do-poente.json"), root => root.Remove(PeriodPacks.Key));

    private static WorldState World() => PackFixtures.World(Map(), HeroPacksTests.Read("filho-do-poente"), HeroPacksTests.Read("noite-do-raio")).World;

    private static Npc Who(WorldState world, string name) => world.Npcs.Single(n => n.Name == name);

    [Fact]
    public void Each_one_opens_with_what_the_story_gives_and_the_first_hero_keeps_his()
    {
        var world = World();

        var runner = Who(world, "Beto Alencar");
        Assert.True(PowerMobility.SprintOf(world, runner) is { Mps: >= 300 });
        Assert.True(PowerMobility.SprintOf(world, Who(world, "Elias")) is { Mps: >= 20 });
        Assert.NotNull(world.CarrierOf(Who(world, "Haroldo Poços").Id));
        Assert.NotNull(world.CarrierOf(Who(world, "Valter Oeste").Id));
        foreach (var (who, mask) in Gang)
        {
            var one = Who(world, who);
            Assert.Equal(mask, world.DoubleLifeOf(one.Id.Value)?.Name);
            Assert.NotEmpty(PowerEffects.Powers(world, world.CarrierOf(one.Id)!));
            Assert.False(DoubleLife.Masked(world, one), who); // de dia, é gente comum
        }
    }

    [Fact]
    public void The_mask_goes_on_for_the_robbery_and_comes_off_after()
    {
        var world = World();
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        foreach (var (who, _) in Gang)
        {
            var one = Who(world, who);
            DoubleLife.Disguise(world, ctx, one, true);
            Assert.True(DoubleLife.Masked(world, one), who);
            DoubleLife.Disguise(world, ctx, one, false);
            Assert.False(DoubleLife.Masked(world, one), who);
        }
    }

    [Fact]
    public void The_same_map_opens_without_the_pack_and_then_they_are_common_people()
    {
        var world = PackFixtures.World(Map(), HeroPacksTests.Read("filho-do-poente")).World;
        Assert.Null(world.CarrierOf(Who(world, "Beto Alencar").Id));
        Assert.Null(world.CarrierOf(Who(world, "Leonardo Neves").Id));
    }

    [Theory]
    [InlineData("Holds", "\"objeto-que-nao-existe\"", "objeto-que-nao-existe")]
    [InlineData("Persona", "{\"Side\": \"rei\"}", ".persona")]
    public void What_the_world_does_not_have_is_refused_by_name(string field, string value, string named)
    {
        string json = PackFixtures.Edit(Map(), root =>
        {
            var member = root["AuthoredHouseholds"]!.AsArray().SelectMany(h => h!["Members"]!.AsArray()).First(m => (string?)m!["Name"] == "Beto Alencar")!;
            member[field] = field == "Holds" ? new JsonArray(JsonNode.Parse(value)) : JsonNode.Parse(value);
        });
        var merged = WorldPackMerger.Apply(json, [HeroPacksTests.Read("filho-do-poente"), HeroPacksTests.Read("noite-do-raio")]);
        string? error = merged.IsSuccess ? ScenarioLoaderV2.LoadWorld(merged.Value!.Json).Error : merged.Error;
        Assert.Contains(named, error);
    }
}
