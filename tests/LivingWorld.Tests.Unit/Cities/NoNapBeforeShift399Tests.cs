using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#399 (AD-318): de dia, quem tem o próximo compromisso a menos de um ciclo de sono útil (<c>bed.napCycleMin</c>, a saída menos o preparo) não deita. A causa achada: não era a utilidade (o sono 85 não é urgente; a decisão
/// era a da rotina), e sim a volta à cama depois do barulho (<c>RestedWake.LiesBackDown</c>, #281 17d): acordado pelo barulho às 06:00, de pé, o Rafael voltava à cama às 07:55, quando o sono caía abaixo de <c>wake.reBedBelow</c> (88)
/// dentro de <c>backToBedMin</c> (120), e dormia até o turno o levar às 08:50. Mesma regra para NPC e o corpo do jogador no livre-arbítrio (os dois passam por <c>Rhythm.WantsBed</c> e <c>RestedWake.StaysInBed</c>), por dado.</summary>
public class NoNapBeforeShift399Tests
{
    private static readonly string[] DayWorkers = ["Helena", "Rafael", "Marina"];

    /// <summary>O controle: o mesmo mundo sem o ciclo de sono (0).</summary>
    private static void NoCycle(JsonObject root)
    {
        var plan = (root["DayPlan"] ?? JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"])!.DeepClone();
        plan["rhythm"]!["bed"]!["napCycleMin"] = 0;
        root["DayPlan"] = plan;
    }

    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    private static void SetSleep(WorldState world, Npc npc, double level) => HomeLife.Add(world, npc, "sleep", level - (HomeLife.Value(world, npc, "sleep", Now(world)) ?? 0), Now(world));

    /// <summary>Quantas vezes quem trabalha de dia deita com a luz do dia e o compromisso a menos de 2,5 h (o ciclo de 90 min e o preparo de 60) em <paramref name="days"/> dias.
    /// Quem passa mal e deita porque o corpo pede (#320) não é o cochilo que se conta.</summary>
    private static int BedsBeforeShift(Run run, int days)
    {
        var world = run.World;
        var day = DayWorkers.Select(n => world.Npcs.Single(x => x.Name == n)).ToArray();
        var prev = day.Select(n => n.CurrentAction).ToArray();
        int count = 0;
        long stop = Now(world) + days * 24L * WorldMillis.PerHour;
        while (Now(world) < stop)
        {
            run.Host.Cycle(run.Service);
            long now = Now(world);
            for (int i = 0; i < day.Length; i++)
            {
                if (day[i].CurrentAction == ActionType.Sleep && prev[i] != ActionType.Sleep && !BodySymptoms.WantsRest(world, day[i], now) && !HomeTending.IsDarkAt(world, now)
                    && HomePlan.NextCommitment(world, day[i], now) is { } next && next.Leave - now < 150 * 60_000L)
                    count++;
                prev[i] = day[i].CurrentAction;
            }
        }

        return count;
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(11UL)]
    [InlineData(275UL)]
    [InlineData(5UL)]
    public void Day_workers_do_not_lie_down_by_day_with_the_shift_less_than_a_sleep_cycle_away(ulong seed)
    {
        static void Plan(JsonObject root) => SandboxFixtures.WithoutPastimes297(root); // #297: a agenda em que o controle foi achado (as saídas e os passatempos novos mudam quando o barulho acorda quem dorme)
        Assert.Equal(0, BedsBeforeShift(Couple(body: false, 7, seed), 7));
        // #289: o que acordava o Rafael às 06:00 era a campainha da visita de madrugada, que o costume novo tirou (AD-320); a regra e o controle se medem também no mundo de antes, onde o barulho vem
        Assert.Equal(0, BedsBeforeShift(Couple(body: false, 7, seed, root => { SmallRealisms289Tests.Before(root); Plan(root); }), 7));
        // #410 (AD-328): nas sementes 11 e 5 o Rafael só era acordado antes de descansar (o sono a 93, não 100) porque ia deitar depois da segunda refeição da despensa; comendo só pelo uso ele deita às
        // 22h15 e acorda descansado às 06:00, sem barulho que o tire da cama. A regra se mede também no mundo de antes da #410, o mesmo do controle, onde a volta à cama existe
        Assert.Equal(0, BedsBeforeShift(Couple(body: false, 7, seed, root => { SmallRealisms289Tests.Before(root); NoAbstractMeal410Tests.Before(root); Plan(root); }), 7));
    }

    /// <summary>#297 (#380: soma de sementes, como Layers361): o controle das três sementes juntas, com o mesmo limite (pelo menos uma volta à cama antes do turno). Depois da #416 (o pijama ao deitar) a
    /// agenda da semente 11 mudou e o barulho que acordava o Rafael já não cai antes do turno nela; nas 275 e 5 o achado segue. #410: medido no mundo de antes da #410 (a refeição dobrada que atrasava a cama).</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Control_without_the_cycle_day_workers_lie_down_before_the_shift()
    {
        int beds = new[] { 11UL, 275UL, 5UL }.Sum(seed => BedsBeforeShift(Couple(body: false, 7, seed, root => { SandboxFixtures.WithoutNewShops(root); SmallRealisms289Tests.Before(root); NoAbstractMeal410Tests.Before(root); NoCycle(root); SandboxFixtures.WithoutPastimes297(root); SandboxFixtures.WithoutFoodKinds505(root); SandboxFixtures.WithoutMealsOut349(root); SandboxFixtures.WithoutFaith(root); }), 7)); // #349: nem a comida de fora (a manhã muda de novo e a volta à cama não cai nas três); #505 (AD-365): o controle no mundo de antes da comida por tipo (com ela nenhuma volta à cama antes do turno cai nas três sementes: a agenda do dia muda)
        Assert.True(beds >= 1, "controle: sem o ciclo, quem trabalha de dia volta à cama antes do turno");
    }

    /// <summary>O achado, por construção: de manhã, em casa e de pé, com o turno a menos de 2,5 h, o Rafael acaba de ser acordado pelo barulho (<c>InterruptedMs</c>) com o sono a 60: se ele deita
    /// antes de sair para o turno. Não depende de a agenda da semente trazer o barulho na hora certa.</summary>
    private static bool LiesDownAfterNoise(Action<JsonObject>? edit)
    {
        var run = Couple(body: false, 7, 11, edit);
        var world = run.World;
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        long stop = Now(world) + 3 * 24L * WorldMillis.PerHour;
        while (Now(world) < stop && !(rafael.CurrentAction != ActionType.Sleep && !HomeTending.IsDarkAt(world, Now(world)) && CriticalNeeds.AtHomeNow(world, rafael)
            && HomePlan.NextCommitment(world, rafael, Now(world)) is { } next && next.Leave - Now(world) is > 90 * 60_000L and < 150 * 60_000L))
            run.Host.Cycle(run.Service);
        Assert.True(Now(world) < stop, "uma manhã em casa antes do turno");
        world.CareersLedger().RhythmFor(rafael.Id.Value).InterruptedMs = Now(world);
        SetSleep(world, rafael, 60);
        for (long end = HomePlan.NextCommitment(world, rafael, Now(world))!.Value.Leave; Now(world) < end;)
        {
            run.Host.Cycle(run.Service);
            if (rafael.CurrentAction == ActionType.Sleep) return true;
        }

        return false;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Control_by_construction_without_the_cycle_who_is_woken_by_noise_before_the_shift_lies_back_down()
    {
        Assert.False(LiesDownAfterNoise(null), "com o ciclo, acordado pelo barulho com o turno perto, fica de pé");
        Assert.True(LiesDownAfterNoise(NoCycle), "sem o ciclo, volta à cama antes do turno");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_player_body_on_free_will_follows_the_same_rule()
    {
        var run = Couple(body: false, 7, 11);
        var rafael = run.World.Npcs.Single(n => n.Name == "Rafael");
        Assert.True(run.Service.Incarnate(run.World, rafael.Id, "alan", PossessionMode.Full).IsSuccess);
        CriticalNeeds.SetFreeWill(run.World, rafael, true);
        Assert.Equal(0, BedsBeforeShift(run, 7));
    }

    /// <summary>O cochilo de verdade continua: de dia, com o sono baixo e o compromisso longe, a pessoa deita; com o turno logo ali, não (o controle sem o ciclo deita nos dois).</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void A_real_nap_with_low_sleep_and_free_time_still_happens()
    {
        foreach (bool rule in new[] { true, false })
        {
            var run = rule ? Couple(body: false, 7, 275) : Couple(body: false, 7, 275, NoCycle);
            var world = run.World;
            var helena = world.Npcs.Single(n => n.Name == "Helena");
            bool? free = null, soon = null;
            long stop = Now(world) + 3 * 24L * WorldMillis.PerHour;
            while (Now(world) < stop && (free is null || soon is null))
            {
                run.Host.Cycle(run.Service);
                long now = Now(world);
                if (helena.CurrentAction == ActionType.Sleep || HomeTending.IsDarkAt(world, now) || !CriticalNeeds.AtHomeNow(world, helena)
                    || HomePlan.NextCommitment(world, helena, now) is not { } next) continue;
                double before = HomeLife.Value(world, helena, "sleep", now) ?? 100;
                long left = next.Leave - now;
                if (free is null && left > 5 * WorldMillis.PerHour || soon is null && left is > 0 and < 120 * 60_000L)
                {
                    // o sono logo abaixo da linha da cama de agora (a de quem não tem pressa: o turno longe não a sobe)
                    var r = Rhythm.Rules(world)!;
                    SetSleep(world, helena, Math.Min(r.Bed.NeverAbove, Rhythm.BedLine(world, helena, now, r, 100)) - 2);
                    bool wants = Rhythm.WantsBed(world, helena, now);
                    if (left > 5 * WorldMillis.PerHour) free = wants; else soon = wants;
                    SetSleep(world, helena, before);
                }
            }

            Assert.True(free, $"regra={rule}: com o sono abaixo da linha da cama, de dia e o turno longe, Helena deita (o cochilo)");
            Assert.Equal(!rule, soon); // com o turno a menos de um ciclo, só o controle deita
        }
    }
}
