using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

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
        var veteran = Who(world, "Jair Garrido"); // o da geração anterior: mais lento que Beto, perito aposentado, com casa e família
        Assert.True(PowerMobility.SprintOf(world, veteran) is { Mps: >= 150 and < 300 });
        Assert.NotNull(world.Careers!.JobOf(runner.Id.Value));
        Assert.Null(world.Careers.JobOf(veteran.Id.Value));
        Assert.Equal(3, world.Npcs.Count(n => n.Household == veteran.Household));
        Assert.Equal("traje-do-primeiro-lampejo", Assert.Single(PowerEffects.Powers(world, world.CarrierOf(veteran.Id)!).SelectMany(p => p.Forms ?? [])).Id);
        Assert.Contains(world.Presentation!.Forms, f => f.Id == "traje-do-primeiro-lampejo"); // e o cliente sabe desenhá-lo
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

    /// <summary>Com a tecla de correr apertada do começo ao fim, de uma cidade à outra pela rua do mapa: chega vivo, sem cair e sem ficar preso.</summary>
    [Theory]
    [InlineData("Rodovia do Ferro", false)] // de Pedra-Chave a Megalópolis
    [InlineData("Rodovia dos Ventos", true)] // de Centrolândia à estrada de Miudópolis
    public void He_runs_from_one_city_to_the_next_and_gets_there_whole(string road, bool back)
    {
        var (world, clock) = PackFixtures.World(Map(), HeroPacksTests.Read("filho-do-poente"), HeroPacksTests.Read("noite-do-raio"));
        var hero = Who(world, "Beto Alencar");
        var service = new PlayerService(new LivingWorld.Tests.Unit.Players.PlayerAbsenceTests.AllEvents());
        Assert.True(service.Incarnate(world, hero.Id, "alan", PossessionMode.Full).IsSuccess);
        Assert.True(service.SetTickDelta(world, "admin", 1).IsSuccess);
        var path = world.Presentation!.Highways!.Single(h => h.Name == road).Path.Select(p => (X: p[0], Y: p[1])).ToList();
        if (back) path.Reverse();
        Place(world, hero, new CellCoord((int)path[0].X, (int)path[0].Y));
        double health = hero.Health, top = 0;
        int next = 1, ms = 0;
        for (; ms < 15_000 && next < path.Count; ms++)
        {
            var at = PlayerWalk.FineOf(world, hero, world.CurrentDate.TotalMilliseconds);
            double x = at.X / (double)FinePose.PerCell, y = at.Y / (double)FinePose.PerCell;
            while (next < path.Count && Math.Abs(path[next].X - x) + Math.Abs(path[next].Y - y) < 5) next++;
            if (next == path.Count) break;
            double dx = path[next].X - x, dy = path[next].Y - y, far = Math.Sqrt(dx * dx + dy * dy);
            var step = service.Walk(world, "alan", (int)(dx / far * 1000), (int)(dy / far * 1000), run: true);
            Assert.True(step.IsSuccess, step.Error);
            top = Math.Max(top, HighSpeed.MpsOf(world, hero));
            Assert.Null(hero.Combat?.Thrown);
            clock.Tick(world, 1);
        }

        string all = $"{road}: {ms} ms, ponto {next} de {path.Count}, em {hero.CurrentLocation}, até {top:0} m/s, saúde {health} -> {hero.Health}";
        Assert.True(next == path.Count && hero.IsAlive && hero.Health >= health - 1 && top > 100, all);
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
