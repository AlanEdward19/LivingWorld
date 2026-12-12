using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#387 (AD-316): quem volta do turno da noite dorme logo depois de chegar. A noite perdida (acordado pelo vale do próprio relógio do corpo, já de pé havia horas) soma
/// <c>bed.missedNightPts</c> à linha da cama até a pessoa dormir de verdade. Mesma regra para NPC e o corpo do jogador no livre-arbítrio, por dado. Controles: sem o dado (0), o vigia
/// fica horas acordado de manhã (o comportamento de antes); quem trabalha de dia não deita de manhã.</summary>
public class NightShiftSleep387Tests
{
    private static readonly string[] DayWorkers = ["Helena", "Rafael", "Marina"];

    /// <summary>O controle: o mesmo plano do dia sem a pressão da noite perdida.</summary>
    private static void NoMissedNight(JsonObject root) => SandboxFixtures.WithoutMissedNight(root);

    private static double HourOfDay(long ms) => ms % (24L * WorldMillis.PerHour) / (double)WorldMillis.PerHour;

    /// <summary>Anda <paramref name="days"/> dias e mede, a cada volta do turno da noite (chega em casa de manhã depois de sair à noite), as horas até o vigia deitar; e quantas vezes
    /// quem trabalha de dia começa a dormir entre 08:00 e 13:00.</summary>
    private static (List<double> AwakeAfterShift, int DayWorkersMorningSleeps) Measure(Run run, Npc watchman, int days)
    {
        var world = run.World;
        var day = DayWorkers.Select(n => world.Npcs.Single(x => x.Name == n)).ToArray();
        var dayPrev = day.Select(n => n.CurrentAction).ToArray();
        bool home = CriticalNeeds.AtHomeNow(world, watchman);
        long leftAtNight = -1, arrived = -1;
        var gaps = new List<double>();
        int morning = 0;
        long stop = world.CurrentDate.TotalMilliseconds + days * 24L * WorldMillis.PerHour;
        while (world.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            long now = world.CurrentDate.TotalMilliseconds;
            bool h = CriticalNeeds.AtHomeNow(world, watchman);
            if (home && !h) leftAtNight = HourOfDay(now) >= 21 ? now : -1;
            if (!home && h && leftAtNight >= 0 && HourOfDay(now) is >= 5.5 and < 8) arrived = now;
            if (arrived >= 0 && watchman.CurrentAction == ActionType.Sleep)
            {
                gaps.Add((now - arrived) / (double)WorldMillis.PerHour);
                arrived = -1;
            }

            home = h;
            for (int i = 0; i < day.Length; i++)
            {
                if (day[i].CurrentAction == ActionType.Sleep && dayPrev[i] != ActionType.Sleep && HourOfDay(now) is >= 8 and < 13) morning++;
                dayPrev[i] = day[i].CurrentAction;
            }
        }

        return (gaps, morning);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void The_night_watchman_goes_to_bed_soon_after_coming_home_and_the_day_workers_do_not_sleep_in_the_morning(ulong seed)
    {
        // #369 (AD-315): sem o carinho na hora de deitar do casal; a medida é o vigia (com ele, na semente 11 o Rafael acorda com 3 pontos a menos e a utilidade o deita 50 min às 08:00, antes do turno: #399)
        var run = Couple(body: false, 7, seed, r => BedCuddle369Tests.WithoutBedtime(r));
        var (gaps, morning) = Measure(run, run.World.Npcs.Single(n => n.Name == "Marcos"), 5);
        Assert.True(gaps.Count >= 3, $"voltas do turno medidas: {gaps.Count}");
        Assert.All(gaps, g => Assert.True(g <= 1.5, $"acordado {g:F2} h depois de chegar do turno da noite ({string.Join(", ", gaps.Select(x => x.ToString("F1")))})"));
        Assert.Equal(0, morning); // controle: quem trabalha de dia não deita de manhã

        var control = Couple(body: false, 7, seed, r => { NoMissedNight(r); BedCuddle369Tests.WithoutBedtime(r); }); // controle: sem o dado, o comportamento de antes (horas acordado)
        var (before, _) = Measure(control, control.World.Npcs.Single(n => n.Name == "Marcos"), 5);
        Assert.True(before.Count >= 3 && before.Average() >= 3, $"sem o dado o vigia ficava acordado {before.DefaultIfEmpty().Average():F2} h em média");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_player_body_on_free_will_as_the_night_watchman_follows_the_same_rule()
    {
        var run = Couple(body: false, 7, 275);
        var marcos = run.World.Npcs.Single(n => n.Name == "Marcos");
        Assert.True(run.Service.Incarnate(run.World, marcos.Id, "alan", PossessionMode.Full).IsSuccess);
        CriticalNeeds.SetFreeWill(run.World, marcos, true);
        var (gaps, _) = Measure(run, marcos, 5);
        Assert.True(gaps.Count >= 3, $"voltas do turno medidas: {gaps.Count}");
        Assert.All(gaps, g => Assert.True(g <= 1.5, $"acordado {g:F2} h depois de chegar do turno da noite"));
    }
}
