using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Behavior;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.LongRunning.Cities;

/// <summary>#606: na noite clara de verão a vila do menu tem gente na rua até o sol se pôr. Em 1× (passo de 1 s), das 19 h ao pôr do sol, alguém anda em toda janela
/// de 30 s. Controle: a mesma vila sem <c>Rhythm.Light</c> tem menos da metade da gente na rua e, onde a noite clara passa de vinte minutos, janelas vazias (na semente 2 são
/// 14 minutos, e a rua sem a luz pode ficar cheia por acaso: 7 vazias de 28 antes da #1311, nenhuma com ela, 4,9 contra 1,1 pessoas andando).</summary>
[Trait("Category", "Scenario")]
[Trait("Speed", "Slow")]
public class SummerEvening606Tests
{
    /// <summary>Janelas de 30 s entre as 19 h e o pôr do sol de hoje pela latitude da vila, que muda com a semente (#311: de 14 min a 37° a 1 h 43 a 57°).</summary>
    private static double ExpectedWindows(WorldState world)
    {
        var cal = world.Calendar;
        double day = world.CurrentDate.Month * cal.DaysPerMonth + world.CurrentDate.Day + 0.5;
        return (12 + world.ClimateRules.Weather!.DaylightHours(day, cal.DaysPerMonth * cal.MonthsPerYear) / 2 - 19) * 120;
    }

    private static (int Windows, int Empty, long Steps, double Expected, string Where) Evening(ulong seed, bool light, bool season = true)
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", seed, root =>
        {
            if (!light) root["Rhythm"]!.AsObject().Remove("Light");
            if (!season) RoutineProbe.WithoutSeason(root);
        });
        clock.Run(world, 24 * 181);
        while (world.CurrentDate.Hour != 18) clock.Run(world, 1);
        clock.Run(world, 3600, 1000); // uma hora de passo fino antes, para a rua assentar
        int windows = 0, empty = 0;
        long steps = 0; // pessoas andando × segundos
        var where = new List<string>(); // a hora e o que cada fase da vida fazia, para a falha dizer por quê
        while (!PersonalRhythm.IsDarkMs(world, world.ActionCatalog.Rhythm!, world.CurrentDate.TotalMilliseconds + 30_000))
        {
            bool seen = false;
            for (int s = 0; s < 30; s++)
            {
                clock.Run(world, 1, 1000);
                int walking = StreetWatch.Walking(world);
                steps += walking;
                seen |= walking > 0;
            }
            windows++;
            if (seen) continue;
            empty++;
            where.Add($"{world.CurrentDate.TotalMilliseconds / 60000 % 1440 / 60.0:F2} h ({string.Join(", ", world.AliveNpcIndex.Alive.GroupBy(n => world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) + " " + n.CurrentAction).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"))})");
        }
        return (windows, empty, steps, ExpectedWindows(world), string.Join("; ", where));
    }

    [Theory]
    [InlineData(4242)]
    [InlineData(7)]
    [InlineData(2)]
    [InlineData(5)]  // 51° N: o sol se põe às 20:07
    [InlineData(13)] // 57° N: 20:43
    public void Someone_walks_in_every_half_minute_until_the_sun_sets(ulong seed)
    {
        var (windows, empty, _, expected, where) = Evening(seed, light: true);
        // #149: a volta do turno longo do verão também enche a rua a esta hora; o par com e sem a luz se mede com o turno de 8 h
        var (_, alone, bright, _, lit) = Evening(seed, light: true, season: false);
        var (_, blind, dark, _, _) = Evening(seed, light: false, season: false);
        Assert.True(windows > 20 && Math.Abs(windows - expected) <= 2, $"{windows} janelas de dia depois das 19 h; pela latitude, {expected:F0}");
        Assert.True(empty == 0, $"vazias {empty} de {windows}; {where}");
        Assert.True(alone == 0 && (blind > 0 || windows < 40), $"com o turno de 8 h, vazias {alone} de {windows}; sem a luz {blind}; {lit}");
        Assert.True(bright > 2 * dark, $"pessoas na rua por segundo: {bright / 30.0 / windows:F2} com a luz, {dark / 30.0 / windows:F2} sem");
    }
}
