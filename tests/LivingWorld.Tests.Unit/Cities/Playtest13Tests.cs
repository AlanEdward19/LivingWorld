using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Round9Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#275 (épico #246): o 10º teste de jogo. O casal vive sozinho no tempo longo: salto de admin pelo laço real do servidor (<see cref="SimulationHost.Cycle"/>, um ciclo por tick, o Δ do plano), com e sem corpo conduzido.</summary>
public class Playtest13Tests
{
    internal sealed record Run(WorldState World, WorldClock Clock, PlayerService Service, SimulationHost Host, Npc Marina, Npc Rafael);

    internal sealed record Outcome(int MinHealth, double MorningSleep, double MeanMorning, int Absences, int Fired, bool BothAlive, bool BothEmployed);

    /// <summary>O casal do sandbox com Marina empregada (o Monitor escolar do jogo) e o admin acelerando; <paramref name="body"/> liga um jogador no corpo dela.</summary>
    internal static Run Couple(bool body, int startHour = 7, ulong seed = 275, Action<JsonObject>? edit = null)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
        root["StartHour"] = startHour;
        edit?.Invoke(root);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        world.UsePlayers(null);
        var service = new PlayerService(new AllEvents());
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        Assert.True(CareerWork.Hire(world, marina, "ensino", 0, world.FindWorkplace(new WorkplaceId(2))!, world.CurrentDate.TotalMilliseconds).IsSuccess);
        var host = new SimulationHost(new WorldHost(world, clock));
        if (body) Assert.True(service.Incarnate(world, marina.Id, "alan", PossessionMode.Full).IsSuccess);
        host.SetAccelerated(true);
        return new Run(world, clock, service, host, marina, rafael);
    }

    /// <summary>Anda o laço do servidor por <paramref name="days"/> dias e mede o casal: a pior saúde, o pior sono ao amanhecer (06:00), as faltas e demissões e se os dois seguem vivos e empregados.</summary>
    internal static Outcome Live(Run run, int days, Action<WorldState>? each = null)
    {
        var (world, host, service) = (run.World, run.Host, run.Service);
        long stop = world.CurrentDate.TotalMilliseconds + days * 24L * WorldMillis.PerHour;
        int minHealth = 100;
        double morning = 100, sum = 0;
        int count = 0;
        long lastMorning = -1;
        while (world.CurrentDate.TotalMilliseconds < stop)
        {
            host.Cycle(service);
            each?.Invoke(world);
            long now = world.CurrentDate.TotalMilliseconds;
            foreach (var npc in new[] { run.Marina, run.Rafael }) minHealth = Math.Min(minHealth, npc.IsAlive ? npc.Health : 0);
            if (now / WorldMillis.PerHour % 24 == 6 && now % WorldMillis.PerHour == 0 && now / WorldMillis.PerHour != lastMorning && now > 24L * WorldMillis.PerHour)
            {
                lastMorning = now / WorldMillis.PerHour;
                foreach (var npc in new[] { run.Marina, run.Rafael })
                {
                    double level = npc.SleepAt(world.CurrentDate.TotalHours);
                    morning = Math.Min(morning, level);
                    sum += level;
                    count++;
                }
            }
        }

        var notices = world.Careers?.Notices ?? [];
        bool employed(Npc n) => world.Careers?.JobOf(n.Id.Value) is not null;
        return new Outcome(minHealth, morning, count == 0 ? 0 : sum / count, notices.Count(n => n.Kind == "absent"), notices.Count(n => n.Kind == "fired"),
            run.Marina.IsAlive && run.Rafael.IsAlive, employed(run.Marina) && employed(run.Rafael));
    }

    private static void AssertLivesWell(Outcome o)
    {
        Assert.True(o.BothAlive, "os dois seguem vivos");
        Assert.True(o.MinHealth >= 70, $"a saúde chegou a {o.MinHealth}");
        Assert.Equal(0, o.Fired);
        Assert.True(o.BothEmployed, "os dois seguem empregados");
        Assert.Equal(0, o.Absences);
        Assert.True(o.MeanMorning >= 80, $"o sono médio ao amanhecer foi {o.MeanMorning:F0} (a noite inteira)");
        Assert.True(o.MorningSleep >= 30, $"o sono ao amanhecer chegou a {o.MorningSleep:F0}");
    }

    // --- 1. o casal vive sozinho no tempo longo (P1 do 10º teste) ---

    [Theory]
    [InlineData(1UL, 6)]
    [InlineData(2UL, 12)]
    [InlineData(3UL, 20)]
    public void The_couple_lives_thirty_days_of_admin_jump_with_no_player_connected_alive_healthy_and_employed(ulong seed, int hour) =>
        AssertLivesWell(Live(Couple(body: false, hour, seed), 30));

    [Theory]
    [InlineData(1UL, 6)]
    [InlineData(2UL, 12)]
    [InlineData(3UL, 20)]
    public void The_couple_lives_thirty_days_of_admin_jump_with_the_body_conducted_alive_healthy_and_employed(ulong seed, int hour) =>
        AssertLivesWell(Live(Couple(body: true, hour, seed), 30));

    [Fact]
    public void Without_a_player_the_admin_hour_step_is_split_by_the_scenario_data_in_a_home_with_life_and_stays_one_hour_otherwise()
    {
        var run = Couple(body: false);
        var plan = run.Host.Plan(run.World, run.Service);
        Assert.True(plan.DeltaMs <= run.World.Players.Time.AcceleratedStepMs && plan.DeltaMs < WorldMillis.PerHour, $"Δ {plan.DeltaMs}");
        Assert.True(plan.TicksPerSecond >= run.World.Players.Time.AcceleratedHoursPerSecond * (WorldMillis.PerHour / plan.DeltaMs), "a hora por segundo do admin é a mesma");
        var (world, clock) = ScenarioRunner.Create(7, initialPopulation: 30);
        var plain = new SimulationHost(new WorldHost(world, clock));
        plain.SetAccelerated(true);
        Assert.Equal(WorldMillis.HourTick, plain.Plan(world, new PlayerService(new AllEvents())).DeltaMs); // sem casa com vida, o passo de uma hora de sempre (o custo por NPC-tick não muda)
    }

    // --- 2. a falta ao turno sob salto (P1): o uso longo na hora de sair ---

    [Fact]
    public void The_free_body_in_a_chain_of_long_uses_when_the_shift_window_closes_leaves_for_work_instead_of_missing_it()
    {
        var run = Couple(body: true, startHour: 5, seed: 275);
        var (world, marina) = (run.World, run.Marina);
        var house = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        var pieces = HomeFurniture.Of(house, world.ObjectCatalog!);
        int sofa = Enumerable.Range(0, pieces.Count).First(i => world.ObjectCatalog!.Find(pieces[i].Id)?.Uses?.Any(u => u.Id == "chat") == true);
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new AllEvents());
        while (Now(world) < 6 * WorldMillis.PerHour) run.Host.Cycle(run.Service);
        // o corpo livre encadeia usos (o telefone, a TV) a manhã inteira: em cada hora cheia da janela de saída (7h e 8h) está no meio de um
        while (Now(world) < 10 * WorldMillis.PerHour)
        {
            if (Now(world) < 8 * WorldMillis.PerHour + 30 * 60_000L && marina.BodyTask is null && marina.CurrentAction != ActionType.Travel && world.Careers!.JobOf(marina.Id.Value)!.ReturnMs == 0)
                ObjectUsage.Begin(world, ctx, marina, house.Id.Value, sofa, "chat");
            run.Host.Cycle(run.Service);
        }

        var job = world.Careers!.JobOf(marina.Id.Value)!;
        Assert.Equal(0, job.ShiftDay); // saiu para o turno do dia 0
        Assert.Equal(0, job.Absences);
    }

    // --- 3. o parceiro dorme a noite inteira (P1) ---

    [Fact]
    public void The_partner_sleeps_the_whole_night_through_a_month_of_admin_jump_without_a_player()
    {
        var run = Couple(body: false, startHour: 20, seed: 11);
        int nights = 0;
        double worstMorning = 100;
        long lastDay = -1;
        Live(run, 30, world =>
        {
            long now = Now(world);
            if (now / WorldMillis.PerHour % 24 == 6 && now % WorldMillis.PerHour == 0 && now / (24L * WorldMillis.PerHour) != lastDay)
            {
                lastDay = now / (24L * WorldMillis.PerHour);
                nights++;
                worstMorning = Math.Min(worstMorning, run.Rafael.SleepAt(world.CurrentDate.TotalHours));
            }
        });
        Assert.True(nights >= 28);
        Assert.True(worstMorning >= 30, $"Rafael amanheceu com sono {worstMorning:F0}");
    }

    // --- 4. P2: a cama premium não encurta a noite, paga em humor ---

    // #280: SEM o bloco `wake` (o controle): com ele as duas camas dormitam até a hora de levantar e a noite sai igual por construção, sem medir a cama; é o piso da noite (#275) que este teste guarda
    private static (double Hours, bool GoodBedMoment) Night(string? buy)
    {
        // #314: o que se mede é a noite da cama; o cônjuge que acordou descansado e lava a louça ao lado do quarto (agora ele dorme na cama, e o caminho dele mudou) acordava Marina por sorteio
        var (world, clock, service, marina, _) = Playing(startHour: 20, seed: 2734, edit: Round16Tests.WithoutWakeOrNoise);
        if (buy is not null) Round8Tests.WithPiece(world, clock, service, marina, buy);
        service.Interrupt(world, "alan");
        long stop = Now(world) + 30 * WorldMillis.PerHour;
        while (Now(world) < stop && marina.CurrentAction != ActionType.Sleep)
        {
            foreach (var id in new[] { "sleep", "bladder", "hygiene", "hunger", "thirst" }) HomeLife.Add(world, marina, id, (id == "sleep" ? 35 : 90) - HomeLife.Value(world, marina, id, Now(world))!.Value, Now(world));
            clock.Tick(world, 60_000);
        }

        long slept = Now(world);
        while (Now(world) < stop && marina.CurrentAction == ActionType.Sleep) clock.Tick(world, 60_000);
        return ((Now(world) - slept) / (double)WorldMillis.PerHour, MoodMechanic.Moments(world, marina, Now(world)).Any(m => m.Id == "good-bed"));
    }

    [Fact]
    public void The_premium_bed_keeps_the_night_as_long_and_pays_the_gain_in_mood()
    {
        var plain = Night(null);
        var deluxe = Night("bed-deluxe");
        Assert.True(plain.Hours > 5, $"a noite da cama de sempre durou {plain.Hours:F1} h");
        Assert.True(Math.Abs(plain.Hours - deluxe.Hours) < 0.3, $"a noite premium durou {deluxe.Hours:F1} h contra {plain.Hours:F1} h");
        Assert.False(plain.GoodBedMoment);
        Assert.True(deluxe.GoodBedMoment, "a cama de primeira dá o momento de humor");
    }

    // --- 5. P2: o humor "Tenso" com as barras altas tem a causa na psique ---

    [Fact]
    public void A_bad_mood_with_every_bar_high_blames_the_psyche_not_the_lowest_bar()
    {
        var (world, _, _, marina, _) = Playing();
        long ms = Now(world);
        foreach (var id in new[] { "hygiene", "bladder", "fun", "hunger", "thirst", "sleep", "social" }) HomeLife.Add(world, marina, id, 55 - HomeLife.Value(world, marina, id, ms)!.Value, ms);
        marina.SetPsyche(new LivingWorld.Domain.Cognition.PsycheState(Array.Empty<LivingWorld.Domain.Cognition.EpisodicMemory>(), ms / WorldMillis.PerHour, long.MaxValue, Fear: 100, Shame: 100));
        var view = MoodMechanic.ViewOf(world, marina, ms)!;
        Assert.True(view.Score < 50, $"a nota é {view.Score}");
        Assert.NotNull(view.Reason);
        Assert.StartsWith("A cabeça pesa", view.Reason); // antes: "Diversão baixa (36%)", a barra mais baixa que quase não pesava
        HomeLife.Add(world, marina, "fun", 5 - HomeLife.Value(world, marina, "fun", ms)!.Value, ms);
        marina.SetPsyche(null);
        Assert.DoesNotContain("A cabeça pesa", MoodMechanic.ViewOf(world, marina, ms)!.Reason); // sem a psique, a causa é a necessidade (ou o momento dela)
    }

    // --- 6. P2: as contas cabem no salário de uma pessoa ---

    [Fact]
    public void The_weekly_bills_of_the_couple_fit_in_one_salary()
    {
        var run = Couple(body: false, startHour: 7, seed: 7);
        var outcome = Live(run, 28);
        var cat = CareerWork.CatalogOf(run.World)!;
        var paid = run.World.Careers!.Bills.Where(b => b.Household == run.Marina.Household!.Value.Value).Sum(b => b.Paid);
        double perWeek = paid / 4.0;
        var rafaelLevel = cat.Find("escritorio")!.Levels[0];
        var marinaLevel = cat.Find("ensino")!.Levels[0];
        double weekly = Math.Min(rafaelLevel.WagePerHour * rafaelLevel.Hours * rafaelLevel.Days.Count, marinaLevel.WagePerHour * marinaLevel.Hours * marinaLevel.Days.Count);
        Assert.True(perWeek > 0 && perWeek < weekly * 0.8, $"as contas foram {perWeek:F0} por semana contra {weekly:F0} de um salário");
        Assert.Equal(0, outcome.Fired);
    }
}
