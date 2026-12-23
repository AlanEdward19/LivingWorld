using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Cities;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#225 (AD-333), reteste de 2026-12-13: quem encarna chega na rua (não dentro da oficina, sobre quem trabalha), o mundo novo abre de manhã pelo
/// nascer do sol do motor e o prazo de presença vale em todo período.</summary>
public class PlayerArrival225Tests(ITestOutputHelper output)
{
    private static int Chebyshev(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    private static Npc Create(WorldState world, string player, CharacterRole? role = null, long seed = 1)
    {
        var city = world.Cities.OrderBy(c => c.FoundedAtTick).ThenBy(c => c.Id.Value).First();
        var made = new PlayerService(new PlayerAbsenceTests.AllEvents()).Character(world, player, new CharacterSpec(city.Id.Value, Seed: seed, Role: role));
        Assert.True(made.IsSuccess, made.Error);
        return made.Value!;
    }

    private static void AssertOnTheStreetAtTheDoor(WorldState world, Npc npc)
    {
        var pose = PlayerGround.PoseOf(world, npc);
        Assert.Null(npc.Interior);
        Assert.Null(PlayerGround.BuildingIdAt(world, pose)); // na rua, não dentro de um prédio
        Assert.Equal(0, PlayerGround.CrowdAt(world, npc, pose, 0, null, out var someone)); // sem ninguém na mesma célula
        Assert.Null(someone);
        var (doorstep, facing) = ArrivalSpot.Anchor(world, npc);
        Assert.NotEqual(default, facing); // há uma porta (casa, pensão ou o prédio do largo)
        Assert.InRange(Chebyshev(pose, doorstep), 0, ArrivalSpot.SearchRadius);
        var start = PlayerStartQuery.Of(world, npc);
        Assert.Equal(new StartFacing(Math.Sign(facing.X), Math.Sign(facing.Y)), start.Facing); // olhando para fora da porta
    }

    [Theory]
    [InlineData("cidade-media", 2UL)]
    [InlineData("cidade-media", 7UL)]
    [InlineData("vila-pequena", 3UL)]
    public void A_newcomer_arrives_on_the_street_at_a_door_not_inside_a_workshop_over_a_worker(string period, ulong seed)
    {
        var (world, clock) = MenuWorlds.Load(period, seed);
        clock.Run(world, 10); // a manhã já começou: gente trabalhando nas oficinas
        var city = world.Cities.OrderBy(c => c.FoundedAtTick).ThenBy(c => c.Id.Value).First();
        long? before = PlayerGround.BuildingIdAt(world, city.Location);
        output.WriteLine($"{period}/{seed}: o centro da cidade (onde nascia) é o prédio {before?.ToString() ?? "nenhum"}");

        var npc = Create(world, "ana");

        output.WriteLine($"chegou em {npc.CurrentLocation}, à porta do prédio {ArrivalSpot.Sleeps(world, npc)?.Id.Value}");
        AssertOnTheStreetAtTheDoor(world, npc);
    }

    [Fact]
    public void A_relative_who_joins_the_family_arrives_at_the_door_of_the_family_home()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 4);
        clock.Run(world, 10);
        var anchor = world.Npcs.Where(n => n.IsAlive && n.Household is { } h && world.FindHousehold(h)?.Dwelling is not null
            && n.AgeYears(world.CurrentDate) is >= 38 and <= 50).OrderBy(n => n.Id.Value).First();

        var npc = Create(world, "bia", new CharacterRole(CharacterRole.Child, anchor.Id.Value));

        var home = world.FindBuilding(world.FindHousehold(npc.Household!.Value)!.Dwelling!.Value)!;
        Assert.Equal(home.Id, ArrivalSpot.Sleeps(world, npc)!.Id);
        AssertOnTheStreetAtTheDoor(world, npc);
    }

    [Fact]
    public void Who_takes_over_a_person_that_already_exists_stays_where_she_is()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 5);
        clock.Run(world, 10);
        // parado na rua (o corpo preso na parede sai dela, #227). #214: com a vila em metros às 10h todos estavam dentro ou andando;
        // a primeira hora seguinte com alguém parado na rua
        Npc? Standing() => world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 20 && n.Interior is null && n.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Travel
            && PlayerGround.BuildingIdAt(world, n.CurrentLocation) is null).OrderBy(n => n.Id.Value).FirstOrDefault();
        for (int hour = 0; hour < 48 && Standing() is null; hour++) clock.Run(world, 1);
        var someone = Standing() ?? throw new InvalidOperationException("ninguém parado na rua em dois dias");
        var (location, interior) = (someone.CurrentLocation, someone.Interior);

        Assert.True(new PlayerService(new PlayerAbsenceTests.AllEvents()).Incarnate(world, someone.Id, "caio").IsSuccess);

        Assert.Equal((location, interior), (someone.CurrentLocation, someone.Interior));
    }

    [Theory]
    [InlineData("cidade-media", 2UL)]
    [InlineData("grande-metropole", 3UL)]
    public void A_new_menu_world_opens_in_daylight_from_the_sunrise_the_engine_computes(string period, ulong seed)
    {
        var (world, _) = MenuWorlds.Load(period, seed);
        Assert.NotNull(world.Weather);
        double daylight = world.Weather!.DaylightMinutes / 60.0;
        double sunrise = 12 - daylight / 2, sunset = 12 + daylight / 2;
        int hour = world.CurrentDate.Hour;
        output.WriteLine($"{period}: nascer {sunrise:0.00}, pôr {sunset:0.00}, começa às {hour:00}:00 do dia {world.CurrentDate.Day + 1}");

        Assert.Equal(0, world.CurrentDate.Day);
        Assert.InRange(hour, sunrise + 0.5, sunrise + 1.5); // de manhã, com o sol de pé (antes: 00:00, noite)
        Assert.True(hour < sunset - 2);
        Assert.InRange(sunrise, MenuWorlds.TextbookSunrise(world) - 0.1, MenuWorlds.TextbookSunrise(world) + 0.1); // o do lugar da vila (#311)
        Assert.True(sunrise > 7 + 14 / 60.0, "07:14 fixo seria noite (o rótulo do reteste)");
    }

    [Fact]
    public void Without_weather_the_sunrise_start_uses_the_rhythm_fallback_sunrise()
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor("vila-pequena"))!;
        root.AsObject().Remove("Climate");
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        Assert.Equal(7, loaded.Value.World.CurrentDate.Hour); // nascer de reserva 06:00 + meia hora → 07:00

        root["StartHour"] = "Noon";
        Assert.False(ScenarioLoaderV2.LoadWorld(root.ToJsonString()).IsSuccess); // só "Sunrise" ou a hora inteira
    }

    [Fact]
    public void Every_period_has_a_presence_deadline_unless_it_explicitly_chooses_never()
    {
        Assert.Equal(PlayerRules.DefaultSessionDeadAfterSeconds, PlayerRules.Default.SessionDeadAfter); // antes: nulo, nunca soltava
        Assert.Equal(45, (PlayerRules.Default with { SessionDeadAfterSeconds = 45 }).SessionDeadAfter);
        Assert.Null((PlayerRules.Default with { SessionDeadAfterSeconds = 0 }).SessionDeadAfter);
        foreach (var period in LivingWorld.Api.Periods.DefaultPeriodSeeder.PresetIds)
        {
            var root = System.Text.Json.Nodes.JsonNode.Parse(LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor(period))!;
            var rules = root["Players"] is { } players ? System.Text.Json.JsonSerializer.Deserialize<PlayerRules>(players)! : PlayerRules.Default;
            Assert.NotNull(rules.SessionDeadAfter);
        }
    }

    [Theory]
    [InlineData(271UL)]
    [InlineData(275UL)]
    public void Taking_the_body_back_draws_it_where_the_engine_put_it_not_where_the_player_left_it(ulong seed)
    {
        // o reteste: "Sentar e comer — 22%" no HUD com o corpo de Marina parado na pia. Solto, o motor a levou à cadeira pelo prédio e pela célula; a pose fina (o que o app desenha)
        // ficou na pia de quando o jogador saiu, e ao assumir de novo nada a trazia para o corpo
        var root = LivingWorld.Tests.Unit.Cities.SandboxFixtures.Parse();
        root["Seed"] = seed;
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        var service = new PlayerService(new PlayerAbsenceTests.AllEvents());
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        clock.Tick(world, 1000);
        Assert.True(service.Incarnate(world, marina.Id, "alan").IsSuccess);
        Assert.True(service.SetTickDelta(world, "alan", 250).IsSuccess);
        for (int i = 0; i < 3000; i++) clock.Tick(world, 1000);
        Assert.True(service.ReleaseDead(world, "alan").IsSuccess); // fechou o jogo sem sair: o corpo volta à vontade do motor
        bool stale = false;
        for (int i = 0; i < 6 * 3600 && !stale; i++)
        {
            clock.Tick(world, 1000);
            var pose = PlayerGround.PoseOf(world, marina);
            stale = marina.BodyTask is { Action: ObjectUsage.Action, Doing: true } && marina.Fine is { } f && (f.CellX, f.CellY) != (pose.X, pose.Y);
        }
        Assert.True(stale, "o motor pôs o corpo solto numa peça longe de onde o jogador o largou");

        Assert.True(service.Incarnate(world, marina.Id, "alan").IsSuccess); // "Continuar"

        var task = marina.BodyTask!;
        var slot = ObjectUsage.Resolve(world, task.Building, task.Piece, task.Use!).Value!;
        Assert.Equal(PlayerGround.PoseOf(world, marina), slot.Cell);
        Assert.Equal((slot.FineX, slot.FineY), (marina.Fine!.X, marina.Fine.Y)); // o app desenha o corpo na peça que o HUD diz
    }
}
