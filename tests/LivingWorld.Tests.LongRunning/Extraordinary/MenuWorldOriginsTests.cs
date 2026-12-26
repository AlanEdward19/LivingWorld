using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.LongRunning.Extraordinary;

/// <summary>#697 (ADR-0076): as origens acontecem num mundo que o jogador cria pelo menu, sem pacote nem dado do teste, e cada elo fica no registro de
/// fatos. A da pedra é uma semente que a tem cedo; a do ofício e quem vem de fora se procuram; a frequência em 20 sementes está em <c>docs/domain/power-arrivals.md</c>.</summary>
public sealed class MenuWorldOriginsTests
{
    private static bool Fact(WorldState world, WorldEventKind kind, string part) => world.Facts.Any(f => f.Kind == kind && f.Payload.Contains(part, StringComparison.Ordinal));

    [Fact]
    public void A_rock_from_the_sky_changes_who_lives_near_and_becomes_an_object()
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", 5);
        clock.Run(world, 10 * world.Calendar.HoursPerYear);
        Assert.True(Fact(world, WorldEventKind.RelicFell, "|rocha-viva|"));
        Assert.True(Fact(world, WorldEventKind.RelicFound, "|rocha-viva|"));
        Assert.True(Fact(world, WorldEventKind.PowerAwakened, "|sentido-da-rocha|exposure:"));
        Assert.True(Fact(world, WorldEventKind.RelicMade, "|aro-da-rocha|"));
    }

    [Fact]
    public void A_life_of_work_awakens_what_the_family_carries()
    {
        // a primeira semente em que dois jovens de 10 a 20 anos levam o traço: o despertar pede uns trinta anos de lavoura, e a morte de um só não decide
        const string power = "mao-de-mestre";
        ulong seed = Enumerable.Range(1, 200).Select(s => (ulong)s).First(s => MenuWorlds.Load("vila-pequena", s).World is var born
            && born.Npcs.Count(n => n.AgeYears(born.CurrentDate) is >= 10 and <= 20 && ExtraordinaryStateSystem.PassesGenotypeGate(born, n, power)) >= 2);
        var (world, clock) = MenuWorlds.Load("vila-pequena", seed);
        clock.Run(world, 38 * world.Calendar.HoursPerYear);
        Assert.True(Fact(world, WorldEventKind.PowerAwakened, "|mao-de-mestre|training:"));
    }

    [Fact]
    public void A_child_of_another_world_grows_into_what_that_world_made_of_the_body()
    {
        // a primeira semente em que ao menos dois, crianças, chegam no primeiro ano, e todos os que vêm em 14 anos fugiram do mesmo mundo, de
        // gravidade que muda o corpo (a do dado: 1,2)
        const long years = 14 * 360 * MenuSkies.Day;
        ulong seed = MenuSkies.FirstSeed("vila-pequena", "ao menos duas crianças no primeiro ano, e todos os que vêm em 14 anos do mesmo mundo, de gravidade 1,2 vez a daqui ou mais",
            sky => sky.Events.Castaways(0, 360 * MenuSkies.Day).Count >= 2 && sky.Events.Castaways(0, years) is var coming
            && coming.All(c => c.End.Id == coming[0].End.Id && c.From.GravityMs2 > 1.2 * sky.World.GravityMs2 && c.ArriveAgeYears < 10));
        var (world, clock) = MenuWorlds.Load("vila-pequena", seed);
        Assert.Equal(360 * 24, world.Calendar.HoursPerYear);
        clock.Run(world, 14 * world.Calendar.HoursPerYear);
        // um fim só no registro, e cada um a queda e o achado dele
        int came = world.Cosmos!.Events.Castaways(0, years).Count;
        var all = world.Sky!.Strangers!.Where(s => s.FoundEvent != 0).ToList();
        Assert.Equal(came, all.Count);
        Assert.Single(world.Facts, f => f.Kind == WorldEventKind.DistantWorldEnded);
        Assert.Equal(came, world.Facts.Count(f => f.Kind == WorldEventKind.StrangerFell));
        Assert.All(all, s => Assert.True(Fact(world, WorldEventKind.StrangerFound, $"{s.Npc}|")));
        var from = all[0];
        Assert.True(Fact(world, WorldEventKind.PowerAwakened, $"{from.Npc}|corpo-de-outra-gravidade|biology:"));
        Assert.Contains("corpo-de-outra-gravidade", world.CarrierOf(new NpcId(from.Npc))!.PowerIds);
    }
}
