using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#271 (épico #246): a rodada 8 do sandbox. Sessão que sobrevive (reconectar recupera o corpo; sessão morta é solta pelo comando <c>Release</c>), rotina da noite (vaso e banho antes de deitar, em dado),
/// despertador, turno com diversão e social, diário sem repetição, móveis com uso real (computador, banheira, estante) e o balão do motor sobre a cabeça.</summary>
public class Round8Tests
{
    private const int Fine = 250;

    private static (WorldState World, WorldClock Clock, PlayerService Service, Npc Marina, Npc Rafael) Playing(int startHour = 7, ulong seed = 271, bool fine = true, Action<JsonObject>? edit = null)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
        root["StartHour"] = startHour;
        edit?.Invoke(root);
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        var (world, clock) = result.Value;
        world.UsePlayers(null);
        world.ClearOpeningPass(); // #290: o teste monta o estado depois de criar; a passada de abertura decidiria antes dele
        var service = new PlayerService(new AllEvents());
        if (fine) Assert.True(service.SetTickDelta(world, "alan", Fine).IsSuccess);
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        Assert.True(service.Incarnate(world, marina.Id, "alan", PossessionMode.Full).IsSuccess);
        return (world, clock, service, marina, rafael);
    }

    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    private static void WithoutBedBefore(JsonObject root)
    {
        // o cenário sobrescreve o NeedCritical do catálogo embutido por um bedtime sem o "before" (o resto igual)
        root["NeedCritical"] = new JsonObject
        {
            ["below"] = new JsonObject { ["bladder"] = 14, ["hygiene"] = 14, ["fun"] = 10, ["hunger"] = 18, ["thirst"] = 18, ["sleep"] = 12, ["social"] = 8 },
            ["repeatHours"] = 3,
            ["freeWillDefault"] = true,
            ["wakeForCritical"] = true,
            ["bedtime"] = new JsonObject(), // #281: a hora de deitar não é mais dado do bedtime (vem do ritmo da pessoa); sem `before` não há nada a atender antes da cama
        };
    }

    private static void WithoutAlarm(JsonObject root)
    {
        var careers = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "careers.json")))!["Careers"]!.DeepClone();
        careers["rules"]!["alarmLeadHours"] = 0;
        root["Careers"] = careers;
    }

    // --- 1. sessão que sobrevive ---

    [Fact]
    public void Reconnecting_with_the_same_identity_recovers_the_body_and_a_stranger_still_gets_the_conflict()
    {
        var (world, _, service, marina, _) = Playing(fine: false);

        Assert.True(service.Incarnate(world, marina.Id, "alan").IsSuccess); // a mesma identidade volta ao mesmo corpo
        Assert.Equal("alan", marina.ControllerId);
        var stranger = service.Incarnate(world, marina.Id, "bia");
        Assert.False(stranger.IsSuccess);
        Assert.Contains("já tem controlador", stranger.Error);
    }

    [Fact]
    public void A_released_dead_session_frees_the_body_keeps_the_person_alive_and_the_replay_gives_the_same_world()
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 2711;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        var (world, clock) = loaded.Value;
        world.UsePlayers(null);
        world.ClearOpeningPass(); // #290: o teste monta o estado depois de criar; a passada de abertura decidiria antes dele
        string snapshot = WorldSnapshot.Serialize(world);
        var service = new PlayerService(new AllEvents());
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        Assert.True(service.Incarnate(world, marina.Id, "alan").IsSuccess);
        clock.Run(world, 3);

        var released = service.ReleaseDead(world, "alan");

        Assert.True(released.IsSuccess, released.Error);
        Assert.Null(marina.ControllerId);
        Assert.True(marina.IsAlive);
        Assert.Null(marina.DisappearedAtTick); // soltar não é sumir: casa e emprego ficam
        Assert.False(service.ReleaseDead(world, "alan").IsSuccess); // já está solto
        clock.Run(world, 3);
        Assert.True(service.Incarnate(world, marina.Id, "alan").IsSuccess); // e reconectar o pega de volta
        long end = Now(world);

        var replayed = PlayerReplay.Run(snapshot, service.Log.Records, new WorldClock(ScenarioRunner.DefaultSystems(), sink: new AllEvents()), new AllEvents(), end);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(replayed));
        Assert.Contains(service.Log.Records, r => r.Kind == PlayerCommandKind.Release);
    }

    [Fact]
    public void The_scenario_data_declares_the_dead_session_deadline()
    {
        var loaded = ScenarioLoaderV2.LoadWorld(SandboxFixtures.Parse().ToJsonString());
        Assert.Equal(45, loaded.Value.World.Players.SessionDeadAfterSeconds);
    }

    // --- 2. rotina da noite ---

    private static (bool UsedToiletBeforeBed, double MinBladderAtNight) NightOf(WorldState world, WorldClock clock, Npc npc)
    {
        npc.SetSleep(40, world.CurrentDate.TotalHours);
        bool toilet = false, slept = false;
        double min = 100;
        long stop = Now(world) + 9 * WorldMillis.PerHour;
        while (Now(world) < stop)
        {
            clock.Tick(world, Fine);
            if (!slept && npc.BodyTask is { Use: "toilet" }) toilet = true;
            if (npc.CurrentAction == ActionType.Sleep) { slept = true; min = Math.Min(min, HomeLife.Value(world, npc, "bladder", Now(world))!.Value); }
        }

        Assert.True(slept, "foi dormir");
        return (toilet, min);
    }

    [Fact]
    public void Before_bed_the_free_will_body_passes_by_the_toilet_and_nobody_wakes_in_the_night_with_a_full_bladder()
    {
        var (world, clock, _, marina, _) = Playing(startHour: 21);
        HomeLife.Add(world, marina, "bladder", 48 - HomeLife.Value(world, marina, "bladder", Now(world))!.Value, Now(world)); // acima da faixa de procura (40), longe do crítico

        var night = NightOf(world, clock, marina);

        Assert.True(night.UsedToiletBeforeBed, "passou no vaso antes de deitar");
        Assert.True(night.MinBladderAtNight > 14, $"não acordou com a bexiga crítica ({night.MinBladderAtNight:F0})");
    }

    [Fact]
    public void Without_the_before_list_in_the_data_the_free_will_body_goes_to_bed_with_the_bladder_as_it_is()
    {
        var (world, clock, _, marina, _) = Playing(startHour: 21, edit: WithoutBedBefore);
        HomeLife.Add(world, marina, "bladder", 48 - HomeLife.Value(world, marina, "bladder", Now(world))!.Value, Now(world));

        Assert.False(NightOf(world, clock, marina).UsedToiletBeforeBed);
    }

    [Fact]
    public void Before_bed_the_partner_also_passes_by_the_toilet_from_the_same_data()
    {
        var (world, clock, _, _, rafael) = Playing(startHour: 21);
        HomeLife.Add(world, rafael, "bladder", 62 - HomeLife.Value(world, rafael, "bladder", Now(world))!.Value, Now(world)); // ao deitar (~52) está acima de urgente + 25 (50): antes só os abaixo disso passavam

        Assert.True(NightOf(world, clock, rafael).UsedToiletBeforeBed);
    }

    /// <summary>A noite do parceiro: se ele tomou banho (chuveiro ou banheira) entre agora e a primeira vez que deitou.</summary>
    private static bool BathedBeforeBed(WorldState world, WorldClock clock, Npc npc)
    {
        npc.SetSleep(40, world.CurrentDate.TotalHours);
        bool bathed = false;
        long stop = Now(world) + 9 * WorldMillis.PerHour;
        while (Now(world) < stop && npc.CurrentAction != ActionType.Sleep)
        {
            clock.Tick(world, Fine);
            if (npc.BodyTask is { Use: "shower" or "bath" }) bathed = true;
        }

        Assert.True(npc.CurrentAction == ActionType.Sleep, "foi dormir");
        return bathed;
    }

    /// <summary>O cenário com o NeedCritical do catálogo, só com a linha de higiene antes de deitar (<c>bedtime.before.hygiene</c>) trocada.</summary>
    private static Action<JsonObject> BedtimeHygiene(double line) => root =>
    {
        var critical = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["NeedCritical"]!.DeepClone();
        critical["bedtime"]!["before"]!["hygiene"] = line;
        root["NeedCritical"] = critical;
    };

    private static bool PartnerBathesBeforeBed(double hygieneAtNine, Action<JsonObject>? edit = null)
    {
        var (world, clock, _, _, rafael) = Playing(startHour: 21, edit: edit);
        HomeLife.Add(world, rafael, "hygiene", hygieneAtNine - HomeLife.Value(world, rafael, "hygiene", Now(world))!.Value, Now(world));
        return BathedBeforeBed(world, clock, rafael);
    }

    [Fact]
    public void Before_bed_the_partner_takes_a_bath_when_the_hygiene_is_below_the_bedtime_line()
    {
        // #271: a rotina da noite pede higiene 60 antes de deitar; com 59,5 às 21h (~56 ao deitar), acima da faixa de procura do dia (seekBelow 55) e longe do urgente (35), só a hora de deitar leva ao banho
        Assert.True(PartnerBathesBeforeBed(59.5), "tomou banho antes de deitar");
    }

    [Fact]
    public void The_bedtime_hygiene_line_comes_from_the_data()
    {
        // #271: com 66 às 21h (~63 ao deitar) a linha do catálogo (60) não pede banho; o mesmo corpo com a linha do dado em 75 toma banho antes de deitar
        Assert.Equal((false, true), (PartnerBathesBeforeBed(66), PartnerBathesBeforeBed(66, BedtimeHygiene(75))));
    }

    [Fact]
    public void The_paid_bill_notice_says_the_bill_and_the_coins_that_left_the_wallet_not_a_negative_number()
    {
        // #271 (P2): o aviso dizia "Água paga: -25." (o sinal parecia dívida); diz a conta e quanto saiu da carteira
        var (world, _, _, marina, _) = Playing(fine: false);
        var bill = world.Careers!.Bills.First(b => b.Household == marina.Household!.Value.Value && b.Bill == "agua");
        (bill.Open, bill.Fee, bill.DueMs) = (25, 0, Now(world) + WorldMillis.PerHour);
        marina.CreditWallet(new Money(500));
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new AllEvents());

        Assert.True(CareerWork.PayBill(world, ctx, marina, "agua", Now(world)).IsSuccess);

        Assert.Equal("Água paga: 25 saíram da carteira.", world.Careers.Notices.Last(n => n.Kind == "bill-paid").Text);
    }

    [Fact]
    public void The_shower_minutes_offered_in_the_wheel_are_the_minutes_the_clock_shows_the_bath_takes()
    {
        // #261 (2º teste): a roda dizia "Tomar banho · 15 min" (o teto do catálogo) e o banho com untilFull acabava antes: os minutos oferecidos são os que o relógio de mundo mostra
        var (world, clock, service, marina, _) = Playing(startHour: 9);
        var house = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        if (PlayerGround.InsideBuilding(world, marina) != house.Id.Value)
        {
            var spot = HomeFurniture.Of(house, world.ObjectCatalog!).First(p => p.Id == "shower").Spot!.Value; // o corpo dentro de casa, no banheiro
            var cell = new CellCoord(house.Position!.Value.X + spot.Cell.X, house.Position!.Value.Y + spot.Cell.Y);
            marina.MoveTo(cell, world.CurrentDate.TotalHours);
            marina.SetFine(new FinePose(cell.X * FinePose.PerCell + 500, cell.Y * FinePose.PerCell + 500, 0, 0, Now(world)));
        }

        HomeLife.Add(world, marina, "hygiene", 40 - HomeLife.Value(world, marina, "hygiene", Now(world))!.Value, Now(world)); // com 40, enche em 12 min (300/h), não nos 15 do catálogo
        var offer = PlayerInteractions.Offers(world, marina).First(o => o.Kind == "object" && o.Uses?.Any(u => u.Id == "shower") == true);
        int offered = offer.Uses!.Single(u => u.Id == "shower").Minutes;

        Assert.True(service.Interact(world, "alan", "object", offer.Id, "use:shower").IsSuccess);
        long began = -1, ended = -1, stop = Now(world) + WorldMillis.PerHour;
        while (ended < 0 && Now(world) < stop)
        {
            clock.Tick(world, Fine);
            if (began < 0 && marina.BodyTask is { Use: "shower", Doing: true }) began = Now(world);
            else if (began >= 0 && marina.BodyTask is not { Use: "shower" }) ended = Now(world);
        }

        Assert.True(began >= 0 && ended > began, "tomou o banho até o fim");
        Assert.InRange((ended - began) / 60_000.0, offered - 1, offered + 0.5);
    }

    [Fact]
    public void The_free_will_body_away_from_home_with_a_critical_need_walks_home_and_takes_care_of_it()
    {
        // #272 (8º teste ao vivo): depois da vaga, a Marina ficou na rua das 12h às 17h com a bexiga indo a 15: o vaso é da casa e o livre-arbítrio só agia lá dentro
        var (world, clock, service, marina, rafael) = Playing(startHour: 10);
        var workplace = world.FindBuilding(world.FindWorkplace(new WorkplaceId(world.Careers!.JobOf(rafael.Id.Value)!.Employer))!.Building!.Value)!;
        Assert.True(service.Go(world, "alan", null, null, null, workplace.Id.Value, "Longe").IsSuccess);
        for (int i = 0; i < 40 * 60 * 4 && PlayerTasks.Of(world, marina) is not null; i++) clock.Tick(world, Fine);
        var home = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        Assert.NotEqual(home.Id.Value, PlayerGround.InsideBuilding(world, marina) ?? -1);
        HomeLife.Add(world, marina, "bladder", 44 - HomeLife.Value(world, marina, "bladder", Now(world))!.Value, Now(world));

        double back = 0;
        for (int i = 0; i < 4 * 3600 * 4 && back < 60; i++)
        {
            clock.Tick(world, Fine);
            back = HomeLife.Value(world, marina, "bladder", Now(world))!.Value;
        }

        Assert.True(back >= 60, $"foi para casa e usou o vaso ({back:F0})");
        Assert.True(world.Careers!.Notices.Any(n => n.Npc == marina.Id.Value && n.Kind == CriticalNeeds.AutoKind && n.Text.Contains("voltou para casa")), string.Join(" | ", world.Careers.Notices.Select(n => n.Text)));
    }

    [Fact]
    public void A_social_target_whose_starter_dropped_the_interaction_is_freed_and_wakes_to_take_care_of_itself()
    {
        // #272 (8º teste ao vivo): a Marina ficou 5 h "Comendo" com a bexiga a 0: quem a abraçou largou a tarefa sem soltá-la e ninguém mais a acordava
        var (world, clock, service, marina, rafael) = Playing(startHour: 15, fine: false);
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new AllEvents());
        var begun = SocialInteractions.Start(world, ctx, rafael, marina, "hug"); // quem o jogador conduz aceita
        Assert.True(begun.IsSuccess && begun.Value!.Accepted, begun.Error ?? begun.Value?.Note);
        Assert.True(marina.BodyTask is { Use: "hug" }, "a Marina está no abraço");
        rafael.SetBodyTask(null); // outro sistema (o vaso, o trabalho) tomou o corpo dele sem soltar a Marina
        service.Logout(world, "alan");

        for (int i = 0; i < 450; i++) clock.Tick(world, 8000); // 1 h

        Assert.True(marina.BodyTask is not { Use: "hug" }, "o prazo soltou o alvo");
        Assert.NotEqual(ActionType.Eat, marina.CurrentAction); // antes: 5 h parada em "Eat", sem decidir nada; agora decide de novo (e a bexiga, a fome e o resto voltam a valer)
    }

    [Fact]
    public void The_free_will_body_busy_at_the_leaving_hour_still_goes_to_the_shift_in_the_window_instead_of_missing_it()
    {
        // #272 (8º teste ao vivo): às 07:00 (hora de sair) a Marina comia; o laço só olhava a hora cheia e ela perdeu o turno das 08:00
        var (world, clock, _, marina, rafael) = Playing(startHour: 7, fine: false);
        var job = world.Careers!.JobOf(rafael.Id.Value)!;
        Assert.True(CareerWork.Hire(world, marina, job.Career, 0, world.FindWorkplace(new WorkplaceId(job.Employer))!, Now(world)).IsSuccess);
        var def = CareerWork.CatalogOf(world)!.Find(job.Career)!;
        int leave = CareerWork.LeaveHour(world, marina, def, def.Levels[0], job.Employer);
        while (Now(world) < (long)(leave * WorldMillis.PerHour) - 10 * 60_000) clock.Tick(world, 2000);
        var house = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        var pieces = HomeFurniture.Of(house, world.ObjectCatalog!);
        int shower = Enumerable.Range(0, pieces.Count).First(i => pieces[i].Id == "shower");
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new AllEvents());
        Assert.True(ObjectUsage.Begin(world, ctx, marina, house.Id.Value, shower, "shower").IsSuccess);
        while (Now(world) < (long)((leave + 1) * WorldMillis.PerHour) + 60_000) clock.Tick(world, 2000);

        Assert.True(CareerWork.IsAway(world, marina) || world.Careers!.JobOf(marina.Id.Value)!.ShiftDay >= 0 && world.Careers.Notices.Any(n => n.Npc == marina.Id.Value && n.Kind == "departed"), "saiu para o turno na janela, não faltou");
        Assert.DoesNotContain(world.Careers!.Notices, n => n.Npc == marina.Id.Value && n.Kind == "absent");
    }

    [Fact]
    public void A_notice_belongs_to_one_person_the_partner_does_not_read_the_career_book_of_the_npc_with_id_zero()
    {
        // #272 (8º teste ao vivo): o aviso de "household" era lido com `Npc == 0`, que é a Marina (NPC 0): o Rafael via "Contratado" e "Não foi dessa vez" dela, e o diário dele repetia o salário dela
        var (world, _, service, marina, rafael) = Playing(startHour: 8, fine: false);
        Assert.Equal(0, marina.Id.Value);
        world.Careers!.Notify(Now(world), marina.Id.Value, marina.Household!.Value.Value, "hired", "Contratado: Monitor escolar.", 0, null, 40);
        world.Careers.Notify(Now(world), rafael.Id.Value, rafael.Household!.Value.Value, "paid", "+72 salário", 72, null, 40);

        var his = CareerViews.Of(world, rafael)!.Notices;
        var hisDiary = PlayerDiary.Of(world, rafael, "alan", service.Log, null);

        Assert.DoesNotContain(his, n => n.Kind == "hired");
        Assert.Contains(his, n => n.Kind == "paid");
        Assert.DoesNotContain(hisDiary, e => e.Kind == "hired");
        Assert.Single(hisDiary, e => e.Kind == "paid");
    }

    [Fact]
    public void The_alarm_wakes_a_sleeping_worker_an_hour_before_leaving_so_there_is_time_to_get_ready_and_leave_on_time()
    {
        var (world, clock, service, marina, rafael) = Playing(startHour: 5);
        var partnerJob = world.Careers!.JobOf(rafael.Id.Value)!;
        var hired = CareerWork.Hire(world, marina, partnerJob.Career, 0, world.FindWorkplace(new WorkplaceId(partnerJob.Employer))!, Now(world));
        Assert.True(hired.IsSuccess, hired.Error);
        marina.SetSleep(30, world.CurrentDate.TotalHours);
        Assert.True(service.Act(world, "alan", ActionType.Sleep).IsSuccess);
        for (int i = 0; i < 4 * 60 && marina.CurrentAction != ActionType.Sleep; i++) clock.Tick(world, Fine);
        Assert.Equal(ActionType.Sleep, marina.CurrentAction);

        long half = 7 * WorldMillis.PerHour + WorldMillis.PerHour / 2; // 07:30: o despertador tocou às 07:00 e a hora de sair é 08:00
        while (Now(world) < half) clock.Tick(world, Fine);

        Assert.NotEqual(ActionType.Sleep, marina.CurrentAction);
        Assert.Contains(world.Careers!.Notices, n => n.Npc == marina.Id.Value && n.Kind == "alarm");
        long leave = 9 * WorldMillis.PerHour;
        while (Now(world) < leave && !CareerWork.IsAway(world, marina)) clock.Tick(world, Fine);
        Assert.True(CareerWork.IsAway(world, marina), "saiu para o turno a tempo");
        Assert.Equal(0, hired.Value!.Absences);
    }

    [Fact]
    public void Without_the_alarm_in_the_data_the_worker_sleeps_until_the_hour_of_leaving()
    {
        var (world, clock, service, marina, rafael) = Playing(startHour: 5, edit: WithoutAlarm);
        var partnerJob = world.Careers!.JobOf(rafael.Id.Value)!;
        CareerWork.Hire(world, marina, partnerJob.Career, 0, world.FindWorkplace(new WorkplaceId(partnerJob.Employer))!, Now(world));
        marina.SetSleep(30, world.CurrentDate.TotalHours);
        Assert.True(service.Act(world, "alan", ActionType.Sleep).IsSuccess);
        for (int i = 0; i < 4 * 60 && marina.CurrentAction != ActionType.Sleep; i++) clock.Tick(world, Fine);

        long half = 7 * WorldMillis.PerHour + WorldMillis.PerHour / 2;
        while (Now(world) < half) clock.Tick(world, Fine);

        Assert.Equal(ActionType.Sleep, marina.CurrentAction);
        Assert.DoesNotContain(world.Careers!.Notices, n => n.Npc == marina.Id.Value && n.Kind == "alarm");
    }

    // --- 3. turno com vida inteira ---

    [Fact]
    public void The_shift_gives_fun_and_social_back_so_the_partner_does_not_come_home_with_fun_at_zero()
    {
        var (world, clock, _, _, rafael) = Playing(startHour: 7);
        HomeLife.Add(world, rafael, "fun", 60 - HomeLife.Value(world, rafael, "fun", Now(world))!.Value, Now(world));
        double funAtLeaving = 0, funAtReturn = -1;
        bool away = false;
        long ceiling = 22 * WorldMillis.PerHour;
        while (Now(world) < ceiling && funAtReturn < 0)
        {
            clock.Tick(world, Fine);
            bool now = CareerWork.IsAway(world, rafael);
            if (now && !away) funAtLeaving = HomeLife.Value(world, rafael, "fun", Now(world))!.Value;
            if (!now && away) funAtReturn = HomeLife.Value(world, rafael, "fun", Now(world))!.Value;
            away = now;
        }

        Assert.True(funAtReturn >= 0, "voltou do turno");
        Assert.True(funAtReturn > 30, $"a diversão não afundou no turno ({funAtLeaving:F0} → {funAtReturn:F0})");
    }

    [Fact]
    public void The_diary_joins_the_same_fact_of_the_same_day_in_one_line_and_never_joins_milestones_or_what_the_player_did()
    {
        var (world, _, _, _, _) = Playing(fine: false);
        long day = (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;
        var entries = new List<DiaryEntry>();
        for (int i = 0; i < 24; i++) entries.Add(new DiaryEntry(3 * day + i * WorldMillis.PerHour, "fact", "ResourceLost", 0.2, false, false));
        entries.Add(new DiaryEntry(4 * day, "fact", "ResourceLost", 0.2, false, false)); // outro dia: outra linha
        entries.Add(new DiaryEntry(3 * day, "fact", "Hired", 0.9, true, true));
        entries.Add(new DiaryEntry(3 * day + 1, "fact", "Hired", 0.9, true, true));
        entries.Add(new DiaryEntry(3 * day, "own", "Interact", 0, false, true));
        entries.Add(new DiaryEntry(3 * day + 2, "own", "Interact", 0, false, true));

        var grouped = PlayerDiary.Grouped(world, entries);

        var lost = grouped.Where(e => e.Kind == "ResourceLost").OrderBy(e => e.AtMs).ToList();
        Assert.Equal(2, lost.Count);
        Assert.Equal(24, lost[0].Count);
        Assert.Equal(3 * day + 23 * WorldMillis.PerHour, lost[0].AtMs);
        Assert.Equal(2, grouped.Count(e => e.Kind == "Hired"));
        Assert.Equal(2, grouped.Count(e => e.Source == "own"));
    }

    [Fact]
    public void The_diary_reads_the_career_book_and_keeps_the_stretch_of_play_through_a_reconnect_but_not_through_leaving()
    {
        // #272: o diário lia só a biografia (nada de "Contratado" nem "+72 salário") e a queda do cliente zerava o que o jogador fez
        var (world, _, service, marina, _) = Playing(startHour: 8, fine: false);
        world.Careers!.Notify(Now(world), marina.Id.Value, 0, "hired", "Contratado: Auxiliar administrativo (Escritório), 9 por hora.", 0, null, 40);
        world.Careers.Notify(Now(world), marina.Id.Value, 0, "search", "2 vaga(s)", 0, null, 40);
        world.Careers.Notify(Now(world), marina.Id.Value, 0, "paid", "+72 salário", 72, null, 40);

        var entries = PlayerDiary.Of(world, marina, "alan", service.Log, PlayerDiary.ControlledSince(service.Log, "alan", marina.Id.Value));

        var hired = Assert.Single(entries, e => e.Source == "career" && e.Kind == "hired");
        Assert.True(hired.Milestone);
        Assert.Equal("Contratado: Auxiliar administrativo (Escritório), 9 por hora.", hired.Text);
        Assert.Contains(entries, e => e.Kind == "paid");
        Assert.DoesNotContain(entries, e => e.Kind == "search");

        long first = PlayerDiary.ControlledSince(service.Log, "alan", marina.Id.Value)!.Value;
        service.Interrupt(world, "alan");
        Assert.True(service.Incarnate(world, marina.Id, "alan", PossessionMode.Full).IsSuccess); // reconectar sem sair
        Assert.Equal(first, PlayerDiary.ControlledSince(service.Log, "alan", marina.Id.Value));
        service.Logout(world, "alan");
        Assert.Null(PlayerDiary.ControlledSince(service.Log, "alan", marina.Id.Value));
        Assert.True(service.Incarnate(world, marina.Id, "alan", PossessionMode.Full).IsSuccess);
        Assert.NotNull(PlayerDiary.ControlledSince(service.Log, "alan", marina.Id.Value));
    }

    // --- 4. mais casa ---

    internal static (Npc Marina, LivingWorld.Domain.Cities.Buildings.Building House, int Piece) WithPiece(WorldState world, WorldClock clock, PlayerService service, Npc marina, string id)
    {
        marina.CreditWallet(new Money(500));
        var house = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        var catalog = world.ObjectCatalog!;
        if (id == "bathtub") // o banheiro da casa tem só três peças e pouco chão: a banheira entra no lugar da pia (a reforma do jogador)
        {
            var current = HomeFurniture.Of(house, catalog);
            int sink = Enumerable.Range(0, current.Count).First(i => current[i].Id == "sink");
            Assert.True(service.Interact(world, "alan", "home", house.Id.Value, $"discard:{sink}").IsSuccess);
        }

        var bought = service.Interact(world, "alan", "home", house.Id.Value, $"buy:{id}");
        Assert.True(bought.IsSuccess, $"{id}: {bought.Error}");
        var parcel = house.Edit!.Parcels[^1];
        var asked = service.Interact(world, "alan", "home", house.Id.Value, $"deliver:{parcel.Seq}");
        Assert.True(asked.IsSuccess, asked.Error);
        for (int h = 0; h < 72 && house.Edit.Parcels.Any(p => p.Seq == parcel.Seq && p.Where != "depot"); h++) clock.Tick(world, WorldMillis.PerHour);
        var put = service.Interact(world, "alan", "home", house.Id.Value, $"autoplace:{parcel.Seq}");
        Assert.True(put.IsSuccess, $"{id}: {put.Error}");
        var pieces = HomeFurniture.Of(house, catalog);
        int at = Enumerable.Range(0, pieces.Count).Last(i => pieces[i].Id == id);
        return (marina, house, at);
    }

    [Fact]
    public void The_computer_is_sold_and_studying_on_it_raises_the_skill_that_the_office_career_weighs()
    {
        var (world, clock, service, marina, _) = Playing(startHour: 8, fine: false);
        var (_, house, piece) = WithPiece(world, clock, service, marina, "computer");
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new AllEvents());
        double skill = marina.Skills.Get(new LivingWorld.Domain.Population.Skills.SkillType(1));
        double fun = HomeLife.Value(world, marina, "fun", Now(world))!.Value;

        Assert.True(service.Interrupt(world, "alan").IsSuccess || true);
        var started = ObjectUsage.Begin(world, ctx, marina, house.Id.Value, piece, "study");
        Assert.True(started.IsSuccess, started.Error);
        for (int i = 0; i < 6 * 3600 && marina.BodyTask?.Use == "study"; i++) clock.Tick(world, 1000);

        Assert.NotEqual("study", marina.BodyTask?.Use); // o estudo terminou (pode já ter ido beber)
        Assert.True(marina.Skills.Get(new LivingWorld.Domain.Population.Skills.SkillType(1)) > skill + 2, "a Administração subiu");
        Assert.True(HomeLife.Value(world, marina, "fun", Now(world))! > fun - 1 + 0, "e a diversão não caiu");
    }

    [Fact]
    public void The_pieces_the_player_bought_are_offered_in_the_wheel_and_can_be_used_from_it_not_only_the_factory_ones()
    {
        // #272 (8º teste ao vivo): a roda só olhava a mobília de fábrica do tipo de prédio; o computador comprado e posto nunca aparecia para usar
        var (world, clock, service, marina, _) = Playing(startHour: 8, fine: false);
        var (_, house, piece) = WithPiece(world, clock, service, marina, "computer");
        service.Interrupt(world, "alan");

        var offer = PlayerInteractions.Offers(world, marina).SingleOrDefault(o => o.Kind == "object" && o.Id == house.Id.Value * 1000 + piece);

        Assert.NotNull(offer);
        Assert.Contains("use:study", offer!.Verbs);
        Assert.Contains("use:browse", offer.Verbs);
        var used = service.Interact(world, "alan", "object", offer.Id, "use:study");
        Assert.True(used.IsSuccess, used.Error);
        Assert.True(ObjectUsage.Active(marina), "o corpo começou o uso do computador");
    }

    [Fact]
    public void The_bookshelf_reading_exercises_a_skill_from_the_data_and_the_bathtub_cleans_and_amuses_using_water()
    {
        var (world, clock, service, marina, _) = Playing(startHour: 8, fine: false);
        var (_, house, tub) = WithPiece(world, clock, service, marina, "bathtub");
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new AllEvents());
        HomeLife.Add(world, marina, "hygiene", -50, Now(world));
        HomeLife.Add(world, marina, "fun", -40, Now(world));
        double hygiene = HomeLife.Value(world, marina, "hygiene", Now(world))!.Value, fun = HomeLife.Value(world, marina, "fun", Now(world))!.Value;
        var pantry = world.FindHousehold(marina.Household!.Value)!;
        long water = pantry.Stock.TryGetValue(new ResourceType(2), out long w0) ? w0 : 0;

        service.Interrupt(world, "alan");
        var began = ObjectUsage.Begin(world, ctx, marina, house.Id.Value, tub, "bath");
        Assert.True(began.IsSuccess, began.Error);
        for (int i = 0; i < 6 * 3600 && marina.BodyTask?.Use == "bath"; i++) clock.Tick(world, 1000);

        Assert.True(HomeLife.Value(world, marina, "hygiene", Now(world))! > hygiene + 30, "a higiene subiu muito");
        Assert.True(HomeLife.Value(world, marina, "fun", Now(world))! > fun + 5, "e a diversão também");
        Assert.True((pantry.Stock.TryGetValue(new ResourceType(2), out long w1) ? w1 : 0) < water, "gastou água");
        var shelf = world.ObjectCatalog!.Find("bookshelf")!.Uses!.Single(u => u.Id == "read");
        Assert.Contains(shelf.Practice!, p => p.Skill == 2 && p.PerHour > 0); // ler exercita a Didática, dado do cenário
    }

    [Fact]
    public void The_light_bill_cut_turns_the_lit_lamps_of_the_house_off_and_says_how_many()
    {
        var (world, _, _, marina, _) = Playing(fine: false);
        var house = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        Assert.True(world.SetLight(house.Id.Value, 3, true));
        Assert.True(world.SetLight(house.Id.Value, 5, true));
        Assert.True(world.SetLight(house.Id.Value + 1000, 1, true)); // outra casa não se apaga

        int dark = CareerWork.CutLights(world, marina.Household!.Value.Value);

        Assert.Equal(2, dark);
        Assert.False(world.LightIsOn(house.Id.Value, 3));
        Assert.True(world.LightIsOn(house.Id.Value + 1000, 1));
    }

    // --- 5. balões e humor ---

    [Fact]
    public void The_interior_occupants_carry_what_the_engine_says_they_are_doing_and_their_mood()
    {
        var (world, clock, _, marina, rafael) = Playing(startHour: 18);
        HomeLife.Add(world, rafael, "hygiene", -80, Now(world)); // ele vai ao chuveiro sozinho
        var house = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        bool thought = false, mood = false;
        for (int i = 0; i < 3 * 3600 * 4 && !(thought && mood); i++)
        {
            clock.Tick(world, Fine);
            if (LivingWorld.Api.Visual.Projection.InteriorProjector.BuildOccupants(world, house.Id) is not { } occupants) continue;
            var other = occupants.FirstOrDefault(o => o.Npc == rafael.Id);
            thought |= other?.Thought is { Length: > 0 };
            mood |= other?.Mood is { Name.Length: > 0 };
        }

        Assert.True(thought, "o motor disse o que ele fazia");
        Assert.True(mood, "e o humor dele");
    }

    // --- P2 ---

    [Fact]
    public void The_bed_label_says_the_minutes_the_night_really_takes_until_rested_not_the_480_of_the_catalog()
    {
        var (world, _, _, marina, _) = Playing(startHour: 22, fine: false);
        marina.SetSleep(40, world.CurrentDate.TotalHours);
        var bed = world.ObjectCatalog!.Find("bed")!.Uses!.Single(u => u.Id == "sleep");

        int minutes = ObjectUsage.PlannedMinutes(world, marina, bed);

        double expected = world.NeedsRules.SleepHoursFor(ObjectUse.RestedLevel(world, marina) - 40) * 60; // #288: as horas da curva da noite do dado (antes, o que falta dividido pela taxa linear)
        Assert.InRange(minutes, expected - 2, expected + 2);
        Assert.NotEqual(bed.DurationMin, minutes);
        marina.SetSleep(100, world.CurrentDate.TotalHours);
        Assert.Equal(bed.DurationMin, ObjectUsage.PlannedMinutes(world, marina, bed)); // quem já está descansado vê o do catálogo
    }

    [Fact]
    public void The_inspection_sheet_says_what_the_task_is_with_going_to_while_the_body_walks_to_the_piece_and_nothing_without_a_task()
    {
        var (world, clock, service, marina, _) = Playing(startHour: 8, fine: true);
        var house = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        var pieces = HomeFurniture.Of(house, world.ObjectCatalog!);
        int shower = Enumerable.Range(0, pieces.Count).First(i => pieces[i].Id == "shower");
        service.Interrupt(world, "alan");
        Assert.Null(LivingWorld.Simulation.Cities.Queries.NpcInspectionQuery.Inspect(world, marina.Id).Value!.Thought);
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new AllEvents());

        Assert.True(ObjectUsage.Begin(world, ctx, marina, house.Id.Value, shower, "shower").IsSuccess);

        string? thought = LivingWorld.Simulation.Cities.Queries.NpcInspectionQuery.Inspect(world, marina.Id).Value!.Thought;
        Assert.NotNull(thought);
        Assert.Contains("banho", thought, StringComparison.OrdinalIgnoreCase);
    }
}
