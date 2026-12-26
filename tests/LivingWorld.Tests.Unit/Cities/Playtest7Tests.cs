using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#270 (épico #246): a rodada 7 do sandbox. Autonomia no ritmo certo (fila de críticas, hora de deitar, aviso que não derruba o tempo), turno vivo (pausas em dado),
/// sono que sobe dormindo.</summary>
public class Playtest7Tests
{
    private const int Fine = 250;

    private static (WorldState World, WorldClock Clock, PlayerService Service, Npc Marina, Npc Rafael) Playing(int startHour = 7, ulong seed = 270, bool fine = true, Action<JsonObject>? edit = null)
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

    // --- 1. autonomia no ritmo certo ---

    [Fact]
    public void Several_urgent_needs_are_taken_care_of_in_a_queue_in_a_single_wake_not_one_per_hour()
    {
        var (world, clock, _, marina, _) = Playing(startHour: 14);
        HomeLife.Add(world, marina, "bladder", -100, Now(world));
        HomeLife.Add(world, marina, "hygiene", -100, Now(world));
        Assert.True(CriticalNeeds.Now(world, marina, Now(world)).Count(c => c.Id is "bladder" or "hygiene") == 2);

        int queuedAtOnce = 0;
        var used = new HashSet<string>();
        long start = Now(world);
        while (Now(world) - start < 40 * 60_000L)
        {
            clock.Tick(world, Fine);
            queuedAtOnce = Math.Max(queuedAtOnce, marina.UseQueue?.Count ?? 0);
            if (marina.BodyTask is { Action: ObjectUsage.Action, Use: { } use }) used.Add(use);
        }

        Assert.True(queuedAtOnce >= 1, "a segunda necessidade entrou na fila no mesmo despertar");
        Assert.Contains("toilet", used);
        Assert.Contains("shower", used);
    }

    [Fact]
    public void The_free_will_body_goes_to_bed_at_bedtime_without_waiting_for_the_sleep_to_turn_critical_and_the_partner_too()
    {
        var (world, clock, _, marina, rafael) = Playing(startHour: 22);
        long hours = world.CurrentDate.TotalHours;
        marina.SetSleep(48, hours); // cansada, longe do crítico (12)
        rafael.SetSleep(48, hours);
        Assert.DoesNotContain(CriticalNeeds.Now(world, marina, Now(world)), c => c.Id == "sleep");

        bool marinaSlept = false, rafaelSlept = false;
        long limit = 4 * WorldMillis.PerHour + 22 * WorldMillis.PerHour;
        while (Now(world) < limit && !(marinaSlept && rafaelSlept))
        {
            clock.Tick(world, Fine);
            marinaSlept |= marina.CurrentAction == ActionType.Sleep;
            rafaelSlept |= rafael.CurrentAction == ActionType.Sleep;
        }

        Assert.True(marinaSlept, "o corpo livre foi dormir pela hora da noite");
        Assert.True(rafaelSlept, "o parceiro foi dormir pela hora da noite");
    }

    [Fact]
    public void Without_the_bedtime_data_the_free_will_body_does_not_go_to_bed_before_the_sleep_is_critical()
    {
        var (world, clock, _, marina, _) = Playing(startHour: 22, edit: r => { SandboxFixtures.WithoutFaith(r); RemoveBedtime(r); }); // #305: sem o plano do dia não há onde pôr a reza
        marina.SetSleep(48, world.CurrentDate.TotalHours);

        long limit = 22 * WorldMillis.PerHour + 4 * WorldMillis.PerHour;
        bool slept = false;
        while (Now(world) < limit && !slept)
        {
            clock.Tick(world, Fine);
            slept |= marina.CurrentAction == ActionType.Sleep;
        }

        Assert.False(slept);
    }

    private static void RemoveBedtime(JsonObject root)
    {
        // o cenário sobrescreve o NeedCritical do catálogo embutido por um sem bedtime
        root["NeedCritical"] = new JsonObject
        {
            ["below"] = new JsonObject { ["bladder"] = 14, ["hygiene"] = 14, ["fun"] = 10, ["hunger"] = 18, ["thirst"] = 18, ["sleep"] = 12, ["social"] = 8 },
            ["repeatHours"] = 3,
            ["freeWillDefault"] = true,
        };
        SandboxFixtures.WithoutMaking304(root); // #304: a peça nova se compra pela vontade (DayPlan.goals), que sai aqui
        root["DayPlan"] = new JsonObject(); // #281: a hora de deitar vem do `DayPlan.rhythm.bed`; sem o ritmo no dado ninguém vai à cama antes de o sono ficar crítico
    }

    [Theory]
    [InlineData("hunger", 38)]
    [InlineData("bladder", 34)]
    [InlineData("hygiene", 44)]
    public void The_free_will_body_looks_for_what_a_need_asks_before_it_is_critical_from_the_seek_band_in_the_data(string need, double level)
    {
        var (world, clock, _, marina, _) = Playing(startHour: 14);
        var rules = CriticalNeeds.RulesOf(world)!;
        Assert.True(rules.Seek![need] > rules.Below[need], "a faixa de procura fica acima do crítico, em dado");
        HomeLife.Add(world, marina, need, level - HomeLife.Value(world, marina, need, Now(world))!.Value, Now(world));
        Assert.DoesNotContain(CriticalNeeds.Now(world, marina, Now(world)), c => c.Id == need); // não é crítica ainda

        double before = HomeLife.Value(world, marina, need, Now(world))!.Value;
        double best = before;
        long start = Now(world);
        while (Now(world) - start < 40 * 60_000L) { clock.Tick(world, Fine); best = Math.Max(best, HomeLife.Value(world, marina, need, Now(world))!.Value); }

        Assert.True(best > before + 15, $"{need}: o corpo livre foi atender antes do crítico ({before:F0} → {best:F0})");
    }

    [Fact]
    public void The_critical_notice_does_not_stop_the_time_while_the_free_will_is_on_and_does_while_it_is_off()
    {
        var (world, _, _, marina, _) = Playing(fine: false);
        Assert.True(CriticalNeeds.FreeWill(world, marina));
        Assert.DoesNotContain("need-critical", CareerViews.Of(world, marina)!.StopKinds!);
        Assert.Contains("shift-soon", CareerViews.Of(world, marina)!.StopKinds!); // o resto do dado segue valendo

        CriticalNeeds.SetFreeWill(world, marina, false);

        Assert.Contains("need-critical", CareerViews.Of(world, marina)!.StopKinds!);
    }

    // --- 2. turno vivo ---

    [Fact]
    public void During_the_shift_the_partner_hunger_and_bladder_never_sink_for_hours_the_breaks_of_the_job_give_relief_on_time()
    {
        var (world, clock, _, _, rafael) = Playing(startHour: 7);
        double minHunger = 100, minBladder = 100, minThirst = 100;
        bool away = false;
        long ceiling = 20 * WorldMillis.PerHour;
        while (Now(world) < ceiling && !(away && world.Careers!.JobOf(rafael.Id.Value)!.ReturnMs == 0))
        {
            clock.Tick(world, Fine);
            if (world.Careers!.JobOf(rafael.Id.Value)!.ReturnMs <= 0) continue;
            away = true;
            long ms = Now(world);
            minHunger = Math.Min(minHunger, HomeLife.Value(world, rafael, "hunger", ms)!.Value);
            minBladder = Math.Min(minBladder, HomeLife.Value(world, rafael, "bladder", ms)!.Value);
            minThirst = Math.Min(minThirst, HomeLife.Value(world, rafael, "thirst", ms) ?? 100);
        }

        Assert.True(away, "saiu para o turno");
        Assert.True(minBladder > 25, $"a bexiga não afundou no turno (mínimo {minBladder:F0})"); // antes: 13 e só +40 de uma vez na volta
        Assert.True(minHunger > 30, $"a fome não afundou no turno (mínimo {minHunger:F0})");
        Assert.True(minThirst > 20, $"a sede não afundou (mínimo {minThirst:F0})");
    }

    [Fact]
    public void The_career_data_declares_the_lunch_and_the_breaks_of_every_level()
    {
        var (world, _, _, _, _) = Playing(fine: false);
        foreach (var career in CareerWork.CatalogOf(world)!.Careers)
            foreach (var level in career.Levels)
                Assert.Contains(level.Breaks!, b => b.Gains.Any(g => g.Need == "hunger")); // o almoço
    }

    [Fact]
    public void With_the_free_will_on_the_body_leaves_for_the_shift_by_itself_and_does_not_lose_the_job()
    {
        var (world, clock, _, marina, rafael) = Playing(startHour: 6);
        var partnerJob = world.Careers!.JobOf(rafael.Id.Value)!;
        var hired = CareerWork.Hire(world, marina, partnerJob.Career, 0, world.FindWorkplace(new WorkplaceId(partnerJob.Employer))!, Now(world));
        Assert.True(hired.IsSuccess, hired.Error);
        var job = hired.Value!;
        Assert.True(CareerWork.CatalogOf(world)!.Rules.FreeWillGoes, "o dado liga a saída sozinha");
        long limit = 20 * WorldMillis.PerHour;
        bool away = false;
        while (Now(world) < limit)
        {
            clock.Tick(world, Fine);
            away |= CareerWork.IsAway(world, marina);
        }

        Assert.True(away, "saiu para o turno sem o jogador mandar");
        Assert.Equal(0, job.Absences);
        Assert.Contains(world.Careers.Notices, n => n.Npc == marina.Id.Value && n.Kind == "departed");
    }

    [Fact]
    public void The_free_will_body_that_sleeps_wakes_for_a_critical_bladder_takes_care_of_it_and_goes_back_to_bed()
    {
        var (world, clock, _, marina, _) = Playing(startHour: 22);
        marina.SetSleep(50, world.CurrentDate.TotalHours);
        for (int i = 0; i < 40000 && marina.CurrentAction != ActionType.Sleep; i++) clock.Tick(world, Fine);
        Assert.Equal(ActionType.Sleep, marina.CurrentAction);
        for (int i = 0; i < 4 * 600; i++) clock.Tick(world, Fine); // dorme um bom tempo
        HomeLife.Add(world, marina, "bladder", -100, Now(world)); // a bexiga a 0 no meio da noite
        LivingWorld.Simulation.Players.PlayerCommands.WakeNow(world, marina); // #281: a próxima olhada da dormente é calculada pelo estado (a bexiga cruza a linha só de manhã); a bexiga posta à mão pede que ela olhe já, como o relógio da hora cheia fazia por acaso

        bool usedToilet = false, backToBed = false;
        long start = Now(world);
        while (Now(world) - start < 4 * WorldMillis.PerHour)
        {
            clock.Tick(world, Fine);
            if (marina.BodyTask is { Use: "toilet" }) usedToilet = true;
            if (usedToilet && marina.CurrentAction == ActionType.Sleep && marina.BodyTask is null) backToBed = true;
        }

        Assert.True(usedToilet, "acordou e foi ao vaso");
        Assert.True(HomeLife.Value(world, marina, "bladder", Now(world))! > 30, "a bexiga não ficou a zero a noite toda");
        Assert.True(backToBed, "e voltou a dormir (hora de deitar)");
    }

    [Fact]
    public void The_body_that_misses_the_shift_gets_a_notice_that_says_it_and_that_stops_the_time_the_consequence_that_already_exists()
    {
        var (world, clock, _, marina, rafael) = Playing(startHour: 7);
        CriticalNeeds.SetFreeWill(world, marina, false); // sem o livre-arbítrio o corpo não sai sozinho para o turno
        var partnerJob = world.Careers!.JobOf(rafael.Id.Value)!;
        var hired = CareerWork.Hire(world, marina, partnerJob.Career, 0, world.FindWorkplace(new WorkplaceId(partnerJob.Employer))!, Now(world));
        Assert.True(hired.IsSuccess, hired.Error);
        var job = hired.Value!;
        long limit = 14 * WorldMillis.PerHour;
        while (Now(world) < limit && job.Absences == 0) clock.Tick(world, Fine);

        Assert.Equal(1, job.Absences);
        var notice = world.Careers.Notices.Last(n => n.Npc == marina.Id.Value && n.Kind == "absent");
        Assert.Contains("perdeu o turno", notice.Text);
        Assert.Contains("Faltou ao trabalho", notice.Text);
        Assert.Contains("absent", CareerViews.Of(world, marina)!.StopKinds!);
    }

    // --- 3. sono gradual ---

    [Fact]
    public void While_asleep_the_sleep_bar_climbs_little_by_little_and_never_jumps_when_waking_up()
    {
        var (world, clock, _, marina, _) = Playing(startHour: 22);
        marina.SetSleep(20, world.CurrentDate.TotalHours);
        for (int i = 0; i < 40000 && marina.CurrentAction != ActionType.Sleep; i++) clock.Tick(world, Fine);
        Assert.Equal(ActionType.Sleep, marina.CurrentAction);

        var samples = new List<double>();
        long next = Now(world);
        bool woke = false;
        for (int i = 0; i < 400000 && !woke; i++)
        {
            clock.Tick(world, Fine);
            if (Now(world) < next) continue;
            next += 15 * 60_000L;
            woke = marina.CurrentAction != ActionType.Sleep;
            if (!woke) samples.Add(HomeLife.Value(world, marina, "sleep", Now(world))!.Value); // só as amostras dormindo: a de depois de acordar já cai na taxa de vigília (#288: a noite da curva termina noutro minuto)
        }

        Assert.True(samples.Count > 8, "dormiu horas");
        Assert.True(samples[3] > samples[0] + 5, $"depois de 45 min a barra já subiu ({samples[0]:F0} → {samples[3]:F0})");
        for (int i = 1; i < samples.Count; i++)
        {
            Assert.True(samples[i] >= samples[i - 1] - 0.5, $"não cai dormindo ({samples[i - 1]:F0} → {samples[i]:F0})");
            Assert.True(samples[i] - samples[i - 1] < 12, $"nenhum salto entre amostras de 15 min ({samples[i - 1]:F0} → {samples[i]:F0})");
        }

        Assert.True(samples.Max() >= 90, "acordou descansada");
    }

    [Fact]
    public void Both_of_them_sleep_the_whole_night_six_hours_or_more_and_wake_for_the_shift()
    {
        var (world, clock, _, marina, rafael) = Playing(startHour: 20);
        marina.SetSleep(45, world.CurrentDate.TotalHours); // o fim de um dia comum: cansados, mas longe do crítico
        rafael.SetSleep(45, world.CurrentDate.TotalHours);
        long marinaMs = 0, rafaelMs = 0, wakeRafael = -1;
        long start = Now(world);
        while (Now(world) - start < 14 * WorldMillis.PerHour)
        {
            clock.Tick(world, Fine);
            int hour = (int)(Now(world) / WorldMillis.PerHour % 24);
            if (hour >= 22 || hour < 9)
            {
                if (marina.CurrentAction == ActionType.Sleep) marinaMs += Fine;
                if (rafael.CurrentAction == ActionType.Sleep) rafaelMs += Fine;
            }

            if (rafael.CurrentAction == ActionType.Sleep) wakeRafael = Now(world);
        }

        Assert.True(marinaMs >= 6 * WorldMillis.PerHour, $"Marina dormiu {marinaMs / (double)WorldMillis.PerHour:F1} h (>= 6)");
        Assert.True(rafaelMs >= 6 * WorldMillis.PerHour, $"Rafael dormiu {rafaelMs / (double)WorldMillis.PerHour:F1} h (>= 6)");
        Assert.True(wakeRafael / WorldMillis.PerHour % 24 < 8, "Rafael acordou a tempo do turno das 7 h"); // ainda dormia no máximo até as 7:59
    }

    [Fact]
    public void After_waking_up_the_sleep_goes_back_to_falling_at_the_normal_rate()
    {
        var (world, clock, _, marina, _) = Playing(startHour: 22);
        marina.SetSleep(20, world.CurrentDate.TotalHours);
        for (int i = 0; i < 400000 && marina.CurrentAction != ActionType.Sleep; i++) clock.Tick(world, Fine);
        for (int i = 0; i < 400000 && marina.CurrentAction == ActionType.Sleep; i++) clock.Tick(world, Fine);
        Assert.NotEqual(ActionType.Sleep, marina.CurrentAction);

        Assert.True(marina.SleepNeed.DecayRatePerHour > 0, "voltou a cair ao acordar");
        Assert.Equal(4, marina.SleepNeed.DecayRatePerHour);
    }

    // --- 5. mais casa ---

    [Fact]
    public void A_bill_is_paid_from_the_wheel_of_the_house_with_the_wallet_of_the_household()
    {
        var (world, clock, service, marina, rafael) = Playing(fine: false);
        var dwelling = world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value.Value;
        // Marina pode estar fora a esta hora: desde o playtest 14 EnterHome põe o trabalhador sem controle para dentro da porta em toda volta de turno (não só na viagem de candidatura), o que mudou as trajetórias; por isso espera-se que ela esteja em casa.
        for (int i = 0; i < 72 && (world.Careers!.Bills.All(b => b.Open == 0) || LivingWorld.Simulation.Players.PlayerGround.InsideBuilding(world, marina) != dwelling); i++) clock.Tick(world, WorldMillis.PerHour); // a conta fica aberta: espera ela estar em casa (a roda das Contas é da casa)
        var open = world.Careers!.Bills.First(b => b.Household == marina.Household!.Value.Value && b.Open > 0);
        marina.CreditWallet(new Money(500));
        var home = world.FindHousehold(marina.Household!.Value)!;
        Assert.Contains(PlayerInteractions.Offers(world, marina), o => o.Kind == PlayerInteractions.BillsKind && o.Verbs.Contains($"pay:{open.Bill}"));
        long before = marina.Wallet.Amount + rafael.Wallet.Amount;
        long due = open.Open + open.Fee;

        var paid = service.Interact(world, "alan", PlayerInteractions.BillsKind, home.Id.Value, $"pay:{open.Bill}");

        Assert.True(paid.IsSuccess, paid.Error);
        Assert.Equal(0, open.Open);
        Assert.Equal(before - due, marina.Wallet.Amount + rafael.Wallet.Amount);
        Assert.DoesNotContain(PlayerInteractions.Offers(world, marina), o => o.Kind == PlayerInteractions.BillsKind && o.Verbs.Contains($"pay:{open.Bill}"));
        Assert.Contains(world.Careers.Notices, n => n.Kind == "bill-paid" && n.Npc == marina.Id.Value);
    }

    [Fact]
    public void The_shop_sells_more_than_the_sofa_every_new_piece_is_bought_delivered_and_placed_in_the_house()
    {
        // #316: medido na casa de antes do guarda-roupa e da máquina de lavar: com as duas peças a mais, o quadro grande (a quarta compra) não acha parede livre e o motor pede para tirar
        // um móvel do caminho, o que uma casa mais cheia de verdade pede. O teste mede a entrega e a colocação de cada peça nova, não a lotação
        var (world, clock, service, marina, _) = Playing(startHour: 8, fine: false, edit: root => SandboxFixtures.WithoutClothes(root));
        marina.CreditWallet(new Money(500));
        var house = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        var catalog = world.ObjectCatalog!;
        string[] pieces = ["pouf", "cactus", "palm", "bigpainting"];
        Assert.True(catalog.Home!.Items.Count >= 20, "o catálogo da loja tem mais que os móveis de sempre");
        int before = HomeFurniture.Of(house, catalog).Count;
        foreach (var piece in pieces)
        {
            var bought = service.Interact(world, "alan", "home", house.Id.Value, $"buy:{piece}");
            Assert.True(bought.IsSuccess, $"{piece}: {bought.Error}");
        }

        foreach (var parcel in house.Edit!.Parcels.ToList())
        {
            var asked = service.Interact(world, "alan", "home", house.Id.Value, $"deliver:{parcel.Seq}");
            Assert.True(asked.IsSuccess, $"{parcel.Id}: {asked.Error}");
            for (int h = 0; h < 30 && house.Edit.Parcels.Any(p => p.Seq == parcel.Seq && p.Where != "depot"); h++) clock.Tick(world, WorldMillis.PerHour / 4);
        }

        for (int h = 0; h < 72 && house.Edit.Parcels.Any(p => p.Where != "depot"); h++) clock.Tick(world, WorldMillis.PerHour);
        Assert.All(house.Edit.Parcels, p => Assert.Equal("depot", p.Where));
        foreach (var parcel in house.Edit.Parcels.ToList())
        {
            var put = service.Interact(world, "alan", "home", house.Id.Value, $"autoplace:{parcel.Seq}");
            Assert.True(put.IsSuccess, $"{parcel.Id}: {put.Error}");
        }

        Assert.Equal(before + pieces.Length, HomeFurniture.Of(house, catalog).Count);
        Assert.Contains(HomeFurniture.Of(house, catalog), p => p.Id == "palm");
    }

    [Fact]
    public void In_three_days_even_a_passive_couple_closes_wishes_and_reaches_the_first_milestone_of_the_aspiration()
    {
        var (world, clock, _, marina, rafael) = Playing(startHour: 7);
        // #325: o marco entra em Recent, que guarda só os 8 últimos cumprimentos; quem cumpre muitos desejos depois do marco o empurra para fora
        // da lista antes do fim (semente 270 com as portas: Rafael chega a 170 pontos, os três marcos). Por isso o marco é visto a cada minuto de mundo.
        var reached = new HashSet<long>();
        for (int i = 0; i < 72 * 3600 * 4; i++)
        {
            clock.Tick(world, Fine);
            if (i % 240 != 0) continue;
            foreach (var npc in new[] { marina, rafael })
                if (MoodMechanic.ViewOf(world, npc, Now(world)) is { } seen && seen.Recent.Any(r => r.Milestone)) reached.Add(npc.Id.Value);
        }

        foreach (var npc in new[] { marina, rafael })
        {
            var view = MoodMechanic.ViewOf(world, npc, Now(world))!;
            Assert.True(view.Done >= 2, $"{npc.Name} cumpriu desejos ({view.Done})");
            Assert.Contains(npc.Id.Value, reached); // o primeiro marco da aspiração, dado em moods.json
        }
    }
}
