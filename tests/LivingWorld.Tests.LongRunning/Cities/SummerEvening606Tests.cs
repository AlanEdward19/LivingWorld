using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.LongRunning.Cities;

/// <summary>#606: na noite clara de verão a vila do menu tem gente na rua até o sol se pôr. Em 1× (passo de 1 s), das 19 h ao pôr do sol, alguém anda em toda janela
/// de 30 s. Controle: a mesma vila sem <c>Rhythm.Light</c> fica com janelas vazias.</summary>
[Trait("Category", "Scenario")]
[Trait("Speed", "Slow")]
public class SummerEvening606Tests
{
    private static (int Windows, int Empty, string Where) Evening(ulong seed, bool light)
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", seed, root => { if (!light) root["Rhythm"]!.AsObject().Remove("Light"); });
        clock.Run(world, 24 * 181);
        while (world.CurrentDate.Hour != 18) clock.Run(world, 1);
        clock.Run(world, 3600, 1000); // uma hora de passo fino antes, para a rua assentar
        int windows = 0, empty = 0;
        var where = new List<string>(); // a hora e o que cada fase da vida fazia, para a falha dizer por quê
        while (!PersonalRhythm.IsDarkMs(world, world.ActionCatalog.Rhythm!, world.CurrentDate.TotalMilliseconds + 30_000))
        {
            bool seen = false;
            for (int s = 0; s < 30; s++)
            {
                clock.Run(world, 1, 1000);
                seen |= StreetWatch.Walking(world) > 0;
            }
            windows++;
            if (seen) continue;
            empty++;
            where.Add($"{world.CurrentDate.TotalMilliseconds / 60000 % 1440 / 60.0:F2} h ({string.Join(", ", world.AliveNpcIndex.Alive.GroupBy(n => world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) + " " + n.CurrentAction).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"))})");
        }
        return (windows, empty, string.Join("; ", where));
    }

    [Theory]
    [InlineData(4242)]
    [InlineData(7)]
    [InlineData(2)]
    public void Someone_walks_in_every_half_minute_until_the_sun_sets(ulong seed)
    {
        var (windows, empty, where) = Evening(seed, light: true);
        var (_, blind, _) = Evening(seed, light: false);
        Assert.True(windows > 60, $"{windows} janelas de dia depois das 19 h");
        Assert.True(empty == 0 && blind > 0, $"vazias {empty} de {windows}; sem a luz {blind}; {where}");
    }
}
