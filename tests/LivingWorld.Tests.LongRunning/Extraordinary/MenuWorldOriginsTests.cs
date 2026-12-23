using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.LongRunning.Extraordinary;

/// <summary>#697 (ADR-0076): as origens acontecem num mundo que o jogador cria pelo menu, sem pacote nem dado do teste, e cada elo fica no registro de
/// fatos. As sementes são das que as têm cedo; a frequência em 20 sementes está em <c>docs/domain/power-arrivals.md</c>.</summary>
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
        var (world, clock) = MenuWorlds.Load("vila-pequena", 12);
        clock.Run(world, 38 * world.Calendar.HoursPerYear);
        Assert.True(Fact(world, WorldEventKind.PowerAwakened, "|mao-de-mestre|training:"));
    }

    [Fact]
    public void A_child_of_another_world_grows_into_what_that_world_made_of_the_body()
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", 692);
        clock.Run(world, 14 * world.Calendar.HoursPerYear);
        // dois fugiram do mesmo mundo: um fim só no registro, e cada um a queda e o achado dele
        var both = world.Sky!.Strangers!.Where(s => s.GravityG > 1.5).ToList();
        Assert.Equal(2, both.Count);
        Assert.Single(world.Facts, f => f.Kind == WorldEventKind.DistantWorldEnded);
        Assert.Equal(2, world.Facts.Count(f => f.Kind == WorldEventKind.StrangerFell));
        Assert.All(both, s => Assert.True(Fact(world, WorldEventKind.StrangerFound, $"{s.Npc}|")));
        var from = both[0];
        Assert.True(Fact(world, WorldEventKind.PowerAwakened, $"{from.Npc}|corpo-de-outra-gravidade|biology:"));
        Assert.Contains("corpo-de-outra-gravidade", world.CarrierOf(new NpcId(from.Npc))!.PowerIds);
    }
}
