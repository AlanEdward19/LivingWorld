using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#363 (achado na #324): a passada horária da <see cref="BuildingOccupancySystem"/> tirava do prédio quem não dormia nem trabalhava, inclusive quem estava no meio do uso
/// de uma peça do próprio prédio (Marcos vendo a TV de casa): o corpo ia para a célula guardada do mundo e o uso seguia, com a tela desenhando a pessoa na TV.</summary>
public class HourlyKeepsUse363Tests
{
    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static (WorldState World, WorldClock Clock) Load(ulong seed, int startHour)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
        root["StartHour"] = startHour;
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        var (world, clock) = result.Value;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        return (world, clock);
    }

    private static void RunUntil(WorldState world, WorldClock clock, long atMs)
    {
        while (world.CurrentDate.TotalMilliseconds < atMs) clock.Tick(world, 60_000);
    }

    private static int Tv(WorldState world, Building home) => HomeFurniture.Of(home, world.ObjectCatalog!).ToList().FindIndex(p => p.Id == "tv");

    private static long At(WorldState world, int hour, int minute) => world.CurrentDate.TotalMilliseconds / (24 * WorldMillis.PerHour) * 24 * WorldMillis.PerHour
        + hour * WorldMillis.PerHour + minute * 60_000L;

    /// <summary>O aceite: Marcos (semente 11) começa a ver a TV de casa às 20:20 por 70 min; às 21:02 a hora cheia já passou e ele segue no mesmo uso, dentro de casa, na célula do sofá.
    /// Na base a passada das 21:00 o tirava do prédio e o corpo ficava na célula guardada do mundo.</summary>
    [Fact]
    public void Watching_the_home_tv_across_the_full_hour_keeps_the_body_on_the_sofa()
    {
        var (world, clock) = Load(11, 20);
        var marcos = world.Npcs.Single(n => n.Name == "Marcos");
        var home = world.FindBuilding(world.FindHousehold(marcos.Household!.Value)!.Dwelling!.Value)!;
        RunUntil(world, clock, At(world, 20, 20));
        int tv = Tv(world, home);
        var sofa = ObjectUsage.Resolve(world, home.Id.Value, tv, "watch").Value!;
        ObjectUsage.Stop(world, Ctx(world), marcos);
        Assert.True(ObjectUsage.Begin(world, Ctx(world), marcos, home.Id.Value, tv, "watch", 70 * 60_000L).IsSuccess);
        var started = marcos.BodyTask!;

        RunUntil(world, clock, At(world, 21, 2));

        Assert.Equal((ObjectUsage.Action, "watch", started.StartedAtMs, home.Id.Value), (marcos.BodyTask?.Action, marcos.BodyTask?.Use, marcos.BodyTask?.StartedAtMs, marcos.BodyTask?.Building));
        Assert.Equal(home.Id, marcos.Interior?.Building);
        Assert.Equal(sofa.Cell, PlayerGround.PoseOf(world, marcos));
    }

    private enum Doing { Watching, Nothing, ElsewhereUse, EndsBeforeNextLook }

    /// <summary>A passada horária sozinha, com Marcos dentro de casa (célula do sofá, de pé, sem dormir nem trabalhar) e conduzido ou não: devolve se ele segue no prédio.</summary>
    private static bool StaysAfterHourlyPass(Doing doing, bool player)
    {
        var (world, _) = Load(11, 20);
        var marcos = world.Npcs.Single(n => n.Name == "Marcos");
        var home = world.FindBuilding(world.FindHousehold(marcos.Household!.Value)!.Dwelling!.Value)!;
        var ctx = Ctx(world);
        if (player) Assert.True(PlayerCommands.Incarnate(world, ctx, marcos.Id, "alan").IsSuccess);
        int tv = Tv(world, home);
        var sofa = ObjectUsage.Resolve(world, home.Id.Value, tv, "watch").Value!;
        var local = new CellCoord(sofa.Cell.X - home.Position!.Value.X, sofa.Cell.Y - home.Position!.Value.Y);
        ObjectUsage.Stop(world, ctx, marcos);
        Assert.True(InteriorEntry.TryEnter(world, marcos, home.Id, new FloorLevel(sofa.Floor), local).IsSuccess);
        long now = world.CurrentDate.TotalMilliseconds;
        marcos.SetCurrentActionAtMs(ActionType.Idle, now);
        if (doing != Doing.Nothing)
        {
            long building = doing == Doing.ElsewhereUse ? world.Buildings.First(b => b.Id != home.Id && b.Position is not null).Id.Value : home.Id.Value;
            long until = now + (doing == Doing.EndsBeforeNextLook ? 10 : 70) * 60_000L; // o passo deste mundo é de 1 h: a TV de 10 min acaba antes do próximo olhar
            marcos.SetBodyTask(new BodyTask(ObjectUsage.Action, now, until) { Use = "watch", Building = building, Piece = tv, Doing = true, LastMs = now });
        }

        new BuildingOccupancySystem().Tick(world, ctx);
        return marcos.Interior?.Building == home.Id;
    }

    /// <summary>A mesma regra para o NPC e o corpo do jogador: quem usa a TV da casa fica. Controles: quem está em casa sem usar nada (nem dormir, nem trabalhar) sai na passada,
    /// o uso de uma peça de outro prédio não segura ninguém neste, e o uso que acaba antes do próximo passo do mundo (no passo de 1 h, a TV de 10 min) também não: sem isso, no mundo de passo
    /// horário quem começava um uso na hora cheia ficava preso em casa a hora toda e o turno não saía (Seu Joaquim, #258).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_hourly_pass_keeps_whoever_uses_a_piece_of_the_building_and_still_puts_out_whoever_does_nothing(bool player)
    {
        Assert.True(StaysAfterHourlyPass(Doing.Watching, player));
        Assert.False(StaysAfterHourlyPass(Doing.Nothing, player));
        Assert.False(StaysAfterHourlyPass(Doing.ElsewhereUse, player));
        Assert.False(StaysAfterHourlyPass(Doing.EndsBeforeNextLook, player));
    }
}
