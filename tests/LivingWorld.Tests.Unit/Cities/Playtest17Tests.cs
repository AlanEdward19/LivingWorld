using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#279 (rodada 15, correções da revisão): cada teste daqui falha sem a correção que ele nomeia.</summary>
public class Playtest17Tests
{
    /// <summary>Por dia e refeição em que os dois cumpriram o hábito, a distância (minutos) entre o começo das duas.</summary>
    private static List<(string Habit, long Day, long Min)> MealGaps(ulong seed, int days, bool making = true)
    {
        var run = Couple(body: false, 7, seed, making ? null : r => SandboxFixtures.WithoutFaith(SandboxFixtures.WithoutMaking304(r)));
        var gaps = new List<(string, long, long)>();
        var seen = new HashSet<(string, long)>();
        // #280: o último instante em que um dos dois estava fora de casa, no turno ou em outra saída: refeição em que um dos dois saiu/chegou do turno não é "os dois em casa". #341: a volta de meia hora
        // que acabou antes da primeira colher não tira a refeição da conta (na 275, com um tempo só, quatro refeições a dois sumiam assim: a caminhada das 17:20 às 17:45 antes do jantar das 18:40)
        long onShift = long.MinValue, outside = long.MinValue;
        Playtest16Tests.Measure(run, days, w =>
        {
            long d = w.CurrentDate.TotalMilliseconds / (24L * WorldMillis.PerHour);
            foreach (var n in new[] { run.Marina, run.Rafael })
            {
                if (CriticalNeeds.AtHomeNow(w, n)) continue;
                outside = w.CurrentDate.TotalMilliseconds;
                if (n.CurrentAction == ActionType.Work || CareerWork.IsAway(w, n)) onShift = outside;
            }

            foreach (var h in new[] { "breakfast", "lunch", "dinner" })
            {
                if (seen.Contains((h, d))) continue;
                var a = w.Careers!.HabitDoneOf(run.Marina.Id.Value, h);
                var b = w.Careers.HabitDoneOf(run.Rafael.Id.Value, h);
                if (a is { } x && b is { } y && x.Day == d && y.Day == d)
                {
                    seen.Add((h, d));
                    long first = Math.Min(x.AtMs, y.AtMs);
                    if (onShift >= first - 90 * 60_000L || outside >= first) continue; // um deles esteve fora de casa desde antes da primeira colher até a segunda: o intervalo é do turno, não da mesa
                    gaps.Add((h, d, Math.Abs(x.AtMs - y.AtMs) / 60000));
                }
            }
        });
        return gaps;
    }

    /// <summary>As sementes declaradas da #341 (22) e da #1027 (101 a 196).</summary>
    private static readonly ulong[] MealSeeds = [275, 99, .. Enumerable.Range(1, 20).Select(i => (ulong)i), .. Enumerable.Range(101, 96).Select(i => (ulong)i)];

    /// <summary>#304: sem a invenção nem a fé (#305), o mundo em que o achado foi medido. Era a mesa da semente 275 sozinha, com 12 refeições, no limite: de uma semente para outra a conta varia
    /// 2 refeições, e 37 das 118 já ficavam abaixo. Agora são os mesmos limites no conjunto (12,43 por semente antes da #150, 12,29 com ela).
    /// Fatia da mente: nas 118 a <c>main</c> já estava a uma refeição do piso (1417 de 1416) e a fatia deu 1415; em 120 sementes à parte (201 a 320), 12,16 e 12,13 por semente. O piso fica, e
    /// entram as 321 a 440, declaradas antes de rodar.</summary>
    [Trait("Speed", "Slow")]
    [Fact]
    public void The_couple_at_home_starts_each_meal_together_not_one_after_the_other_in_eight_days()
    {
        ulong[] seeds = [.. MealSeeds, .. Enumerable.Range(321, 120).Select(i => (ulong)i)];
        var gaps = seeds.AsParallel().SelectMany(seed => MealGaps(seed, 8, making: false)).ToList();
        Assert.True(gaps.Count >= 12 * seeds.Length, $"só {gaps.Count} refeições em que os dois comeram, em {seeds.Length} sementes");
        var sorted = gaps.Select(g => g.Min).OrderBy(m => m).ToList();
        int together = sorted.Count(m => m <= 30);
        Assert.True(together >= sorted.Count * 0.85, $"só {together} de {sorted.Count} refeições começaram juntas (≤30 min)"); // o caso da issue: 18:02 e 19:15, quase todo dia; quem não tem fome na hora (o outro chegou do turno) come quando tem
        Assert.True(sorted[sorted.Count / 2] <= 15, $"mediana {sorted[sorted.Count / 2]} min");
    }

    /// <summary>#341: os mesmos limites somados em 22 sementes, para o achado não depender da agenda de uma: ao menos 12 refeições a dois por semente em oito dias, e 85% começando juntas.
    /// #1027: mais as 101 a 196, declaradas antes de rodar, com os mesmos limites. A manhã de feira de quem vende tira 0,38 ± 0,15 refeição a dois por semente (12,94 → 12,56 nas 96 novas), e as 22 ficavam no limite
    /// (277 → 265, com piso de 264): duas refeições de sorte decidiam o teste.</summary>
    [Trait("Speed", "Slow")]
    [Fact]
    public void Over_many_seeds_the_couple_at_home_still_eats_together()
    {
        ulong[] seeds = MealSeeds;
        var gaps = seeds.AsParallel().SelectMany(seed => MealGaps(seed, 8)).ToList();
        Assert.True(gaps.Count >= 12 * seeds.Length, $"só {gaps.Count} refeições em que os dois comeram, em {seeds.Length} sementes");
        int together = gaps.Count(g => g.Min <= 30);
        Assert.True(together >= gaps.Count * 0.85, $"só {together} de {gaps.Count} refeições começaram juntas (≤30 min)");
    }

    // --- P1-a: a candidatura vem só do passatempo, pelo caminho do jogador (ida e horário) e pela vaga que convém ---

    [Fact]
    public void A_job_search_the_player_ordered_does_not_make_the_body_apply_by_itself()
    {
        var run = Couple(body: true, 12, 275);
        run.World.Careers!.RemoveJob(run.Marina.Id.Value);
        var building = run.World.FindBuilding(run.World.FindHousehold(run.Marina.Household!.Value)!.Dwelling!.Value)!;
        int piece = HomeFurniture.Of(building, run.World.ObjectCatalog!).ToList().FindIndex(p => p.Id == "newspaper");
        var ctx = new TickContext(run.World, run.World.Rng, run.World.Scheduler);
        Assert.True(ObjectUsage.Begin(run.World, ctx, run.Marina, building.Id.Value, piece, "search-job").IsSuccess);
        bool ownChoice = false; // depois que ela mesma escolhe um passatempo (inclusive o jornal) o corpo livre pode se candidatar por vontade: o que não vale é a leitura mandada do jogador
        string? pending = null;
        Playtest16Tests.Measure(run, 1, w =>
        {
            if (run.Marina.BodyTask is { Auto: true }) ownChoice = true;
            if (ownChoice) return;
            Assert.Null(w.Careers!.JobOf(run.Marina.Id.Value));
            Assert.False(run.Marina.BodyTask is { Action: PlayerGo.Action }, "o corpo saiu para se candidatar sem ordem");
            pending = w.Careers.SearchOf(run.Marina.Id.Value)?.PendingCareer;
            Assert.Null(pending); // nem saiu para se candidatar
        });
        Assert.NotNull(run.World.Careers!.SearchOf(run.Marina.Id.Value));
    }

    [Fact]
    public void A_controlled_free_will_body_that_walks_to_the_newspaper_by_own_choice_keeps_its_will_on_arrival_and_applies_after_reading()
    {
        var run = Couple(body: true, 12, 275);
        var world = run.World;
        world.Careers!.RemoveJob(run.Marina.Id.Value);
        var building = world.FindBuilding(world.FindHousehold(run.Marina.Household!.Value)!.Dwelling!.Value)!;
        int piece = HomeFurniture.Of(building, world.ObjectCatalog!).ToList().FindIndex(p => p.Id == "newspaper");
        run.Host.SetAccelerated(false); // tempo fino (1:1): o corpo do jogador anda de verdade até a peça, a chegada não é instantânea
        run.Host.Cycle(run.Service); // o laço assume o ritmo fino
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        Assert.True(ObjectUsage.Begin(world, ctx, run.Marina, building.Id.Value, piece, "search-job").IsSuccess);
        Assert.True(run.Marina.BodyTask is { Doing: false }, "saiu andando, não chegou na hora");
        run.Marina.SetBodyTask(run.Marina.BodyTask! with { Auto = true }); // o que o passatempo faz ao escolher o jornal por vontade
        bool reading = false, readingKeptWill = false;
        for (int i = 0; i < 20000 && !reading; i++)
        {
            run.Host.Cycle(run.Service);
            if (run.Marina.BodyTask is { Action: ObjectUsage.Action, Use: "search-job", Doing: true } read) { reading = true; readingKeptWill = read.Auto; }
        }

        Assert.True(reading, "chegou ao jornal");
        Assert.True(readingKeptWill, "ao chegar na peça o corpo segue por vontade (Auto), não vira leitura mandada");
        run.Host.SetAccelerated(true);
        Playtest16Tests.Measure(run, 1, _ => { });
        var search = world.Careers!.SearchOf(run.Marina.Id.Value);
        Assert.True(search is { PendingCareer: not null } || world.Careers.JobOf(run.Marina.Id.Value) is not null, "lida por vontade, a vaga leva à candidatura");
    }

    [Fact]
    public void A_neighbour_who_applies_by_himself_goes_the_same_way_as_the_player_so_he_is_hired_only_inside_the_office_hours_and_after_the_trip()
    {
        var run = Couple(body: false, 7, 275, root => SandboxFixtures.WithoutBus(root)); // #1367: a garagem fica fora do mapa e não tem porta a que chegar
        run.World.Careers!.RemoveJob(run.Marina.Id.Value);
        var rules = CareerWork.CatalogOf(run.World)!.Rules;
        long searchedAt = 0, hiredAt = 0;
        bool wasOut = false, atEmployer = false;
        long employerId = 0;
        int stranded = 0;
        Playtest16Tests.Measure(run, 4, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            if (employerId != 0 && Stranded(w, run.Marina, employerId)) stranded++;
            if (searchedAt == 0 && w.Careers!.SearchOf(run.Marina.Id.Value) is { } s) searchedAt = s.AtMs;
            if (hiredAt == 0 && w.Careers!.JobOf(run.Marina.Id.Value) is not null) hiredAt = now;
            if (w.Careers!.SearchOf(run.Marina.Id.Value) is { Out: true } trip)
            {
                wasOut = true;
                if (trip.PendingEmployer != 0) employerId = trip.PendingEmployer;
                Assert.True(CareerWork.IsAway(w, run.Marina), "na viagem o corpo está fora do mapa");
                Assert.NotEqual(HomeLife.HomeOf(w, run.Marina)!.Id.Value, PlayerGround.InsideBuilding(w, run.Marina)); // saiu de casa de verdade
                var employer = w.FindWorkplace(new WorkplaceId(trip.PendingEmployer));
                if (employer?.Building is { } b && PlayerGround.DoorOf(w.FindBuilding(b)!) is { } door)
                {
                    var here = PlayerGround.PoseOf(w, run.Marina);
                    if (Math.Max(Math.Abs(here.X - door.Doorstep.X), Math.Abs(here.Y - door.Doorstep.Y)) <= 2) atEmployer = true; // no empregador durante a espera da entrevista
                }
            }
        });
        Assert.True(wasOut && atEmployer, "o corpo saiu de casa e chegou ao empregador antes da entrevista");
        Assert.Equal(0, stranded); // e voltou: nunca ficou parado na porta do empregador depois da volta
        Assert.False(run.World.Careers!.SearchOf(run.Marina.Id.Value) is { Out: true });
        Assert.True(searchedAt > 0 && hiredAt > 0, "procurou e foi contratada");
        long hourOfDay = hiredAt % (24L * WorldMillis.PerHour) / WorldMillis.PerHour;
        var employerHours = CareerWork.CatalogOf(run.World)!.PlaceOf(CareerWork.CatalogOf(run.World)!.Find(run.World.Careers!.JobOf(run.Marina.Id.Value)!.Career)!.EmployerType)!; // #281: o horário é o do empregador dela
        Assert.InRange(hourOfDay, employerHours.OpenHour, employerHours.CloseHour - 1);
        Assert.True(hiredAt - searchedAt >= 5 * 60_000L, "a ida ao empregador leva tempo: não é contratada na hora de ler o jornal");
    }

    [Fact]
    public void The_vacancy_is_picked_by_what_matters_to_the_person_pay_chance_and_distance()
    {
        var run = Couple(body: false, 12, 275);
        run.World.Careers!.RemoveJob(run.Marina.Id.Value);
        CareerWork.Search(run.World, run.Marina, run.World.CurrentDate.TotalMilliseconds);
        var all = CareerWork.Vacancies(run.World, run.Marina);
        Assert.True(all.Count >= 1);
        var best = CareerWork.BestVacancy(run.World, run.Marina, all)!;
        double Score(CareerWork.Vacancy v) => v.Entry.WagePerHour * v.Entry.Hours * v.Chance / (1 + CareerWork.CatalogOf(run.World)!.Rules.PickCommuteWeight * CareerWork.CommuteMsOf(run.World, run.Marina, v.Career, v.Employer.Id.Value) / (double)WorldMillis.PerHour);
        Assert.Equal(all.Max(Score), Score(best), 9);
    }

    // --- P1-b: o fator do sono não estraga a taxa de vigília ---

    [Fact]
    public void Setting_the_hunger_rate_while_asleep_keeps_the_awake_rate_after_waking()
    {
        var run = Couple(body: false, 22, 31);
        var who = run.Marina;
        double awake = who.HungerNeed.DecayRatePerHour, newRate = awake * 1.5;
        bool set = false, checkedWake = false;
        Playtest16Tests.Measure(run, 1, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            if (!set && who.CurrentAction == ActionType.Sleep && who.SleepRestRate > 0) { who.SetHungerDecayRate(newRate, now / WorldMillis.PerHour); set = true; return; }
            if (set && !checkedWake && who.CurrentAction != ActionType.Sleep && who.SleepRestRate == 0)
            {
                checkedWake = true;
                Assert.Equal(newRate, who.HungerNeed.DecayRatePerHour, 6);
            }
        });
        Assert.True(set && checkedWake, "dormiu e acordou na janela do teste");
    }

    // --- P1-c: o idoso também tem tarde livre (a idade é do dado) ---

    [Fact]
    public void The_elder_neighbour_also_spends_the_free_afternoon_on_pastimes_by_the_age_in_the_data()
    {
        var run = Couple(body: false, 8, 275);
        var elder = run.World.Npcs.Single(n => n.Name == "Dona Lúcia");
        Assert.NotEqual(LivingWorld.Domain.Population.Body.LifeStage.Adult, run.World.LifeStageRules.LifeStageOf(elder.AgeYears(run.World.CurrentDate)));
        int auto = 0;
        Playtest16Tests.Measure(run, 3, w => { if (elder.BodyTask is { Auto: true }) auto++; });
        Assert.True(auto > 0, "Dona Lúcia fez passatempo");
    }

    // --- P1-d: a intenção social velha cai quando a ação não é a ida (fora da urgência também) ---

    [Fact]
    public void A_stale_company_intent_is_dropped_once_the_action_is_not_the_outing_even_without_urgent_need()
    {
        var run = Couple(body: false, 14, 275);
        var who = run.Rafael;
        long now = run.World.CurrentDate.TotalMilliseconds;
        who.SetIntent(ActionType.Socialize, now, "3,3");
        Assert.Equal(IntentStatus.Active, who.IntentStatus);
        int stale = 0, samples = 0;
        Playtest16Tests.Measure(run, 2, w =>
        {
            samples++;
            if (who.IntentStatus == IntentStatus.Active && who.CurrentIntent == ActionType.Socialize && who.CurrentAction is not (ActionType.Travel or ActionType.Socialize)) stale++;
        });
        Assert.True(samples > 100);
        Assert.True(stale < 40, $"{stale} amostras com a intenção velha de pé (sem a correção passam de 150)"); // a ida atrás de companhia só vale enquanto a ação é a ida
    }

    // --- P1-e: conversar entra no mesmo ranking da tarde livre ---

    private static (int Eligible, int Talked) TalkPicks(bool withTalk)
    {
        int eligible = 0, talked = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var run = Couple(body: false, 12, seed, root =>
            {
                if (withTalk) return;
                var plan = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"]!.DeepClone();
                var items = (JsonArray)plan["pastimes"]!["items"]!;
                for (int i = items.Count - 1; i >= 0; i--) if (items[i]!["kind"]?.GetValue<string>() == "talk") items.RemoveAt(i);
                root["DayPlan"] = plan;
            });
            var world = run.World;
            foreach (var n in new[] { run.Marina, run.Rafael }) world.Careers!.RemoveJob(n.Id.Value);
            long now = world.CurrentDate.TotalMilliseconds;
            var who = run.Rafael;
            HomeLife.Add(world, who, "social", 15 - HomeLife.Value(world, who, "social", now)!.Value, now);
            who.SetCurrentActionAtMs(ActionType.Idle, now);
            if (who.BodyTask is not null || PlayerGround.InsideBuilding(world, who) != HomeLife.HomeOf(world, who)!.Id.Value || CareerWork.IsAway(world, who)) continue;
            eligible++;
            var ctx = new TickContext(world, world.Rng, world.Scheduler);
            if (HomePlan.Pastime(world, ctx, who, now) == "conversar") talked++;
        }

        return (eligible, talked);
    }

    [Fact]
    public void Talking_with_the_spouse_is_one_of_the_options_of_the_free_afternoon_draw_next_to_the_tv()
    {
        var (eligible, talked) = TalkPicks(true);
        Assert.True(eligible >= 10, $"só {eligible} sementes com a pessoa livre em casa");
        Assert.True(talked >= 1, $"em {eligible} sorteios ninguém puxou conversa");
        Assert.Equal(0, TalkPicks(false).Talked);
    }

    // --- P2: o rumo do carro parado é do motor ---

    [Fact]
    public void The_engine_tells_the_parked_car_heading_along_the_facade_and_the_cells_it_covers()
    {
        var run = Couple(body: false, 7, 275);
        var world = run.World;
        var house = world.FindBuilding(world.FindHousehold(run.Marina.Household!.Value)!.Dwelling!.Value)!;
        var view = HomeFreightViews.Of(world, run.Marina, house, world.ObjectCatalog!, world.ObjectCatalog!.Home!);
        var car = view!.Car!;
        Assert.NotNull(car.Heading);
        var door = PlayerGround.DoorOf(house)!.Value;
        int ox = door.Doorstep.X - door.Door.X, oy = door.Doorstep.Y - door.Door.Y;
        Assert.Equal(0, car.Heading!.X * ox + car.Heading.Y * oy); // paralelo à fachada: perpendicular à saída da porta
        Assert.True(car.Footprint is { Count: >= 3 });
        Assert.Contains(car.Footprint!, c => c.X == (int)Math.Floor(car.X) && c.Y == (int)Math.Floor(car.Y));
    }
    // --- P2: o orçamento da casa vale para o jogador (o cônjuge completa o que falta; o motor decide) ---

    [Fact]
    public void The_player_buying_furniture_gets_the_spouse_help_for_what_is_missing_through_the_engine()
    {
        var run = Couple(body: true, 20, 275);
        var world = run.World;
        Assert.True(CriticalNeeds.AtHomeNow(world, run.Rafael));
        var house = world.FindBuilding(world.FindHousehold(run.Marina.Household!.Value)!.Dwelling!.Value)!;
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        void Wallet(Npc n, long coins) { if (n.Wallet.Amount > 0) n.TryDebitWallet(n.Wallet); n.CreditWallet(new Money(coins)); }
        Wallet(run.Marina, 10);
        Wallet(run.Rafael, 0);
        Assert.False(HomeCommands.Apply(world, ctx, run.Marina, house.Id.Value, "buy:bed-deluxe").IsSuccess, "sem dinheiro de ninguém não compra");
        Wallet(run.Rafael, 1000);
        long total = run.Marina.Wallet.Amount + run.Rafael.Wallet.Amount;
        var bought = HomeCommands.Apply(world, ctx, run.Marina, house.Id.Value, "buy:bed-deluxe");
        Assert.True(bought.IsSuccess, bought.IsSuccess ? "" : bought.Error);
        Assert.True(run.Rafael.Wallet.Amount < 1000, "o cônjuge completou o que faltava");
        Assert.True(run.Marina.Wallet.Amount + run.Rafael.Wallet.Amount < total, "o preço saiu do casal (a moeda foi ao caixa da loja)");
    }
    // --- P2: o fim do turno comum fora da hora cheia paga o pedaço final ---

    [Fact]
    public void The_plain_shift_that_ends_off_the_full_hour_still_pays_the_last_piece_and_a_break_that_fell_in_it()
    {
        var run = Couple(body: false, 9, 275);
        var world = run.World;
        var who = run.Rafael;
        var plain = CareerWork.CatalogOf(world)!.Plain!;
        world.Careers!.RemoveJob(who.Id.Value); // trabalha sem carreira: o turno é o da rotina do motor
        who.Hire(world.Workplaces.First().Id);
        long h = WorldMillis.PerHour;
        long now = world.CurrentDate.TotalMilliseconds / h * h + 20 * 60_000L; // 20 min depois da hora cheia
        long start = now - 3 * h - 20 * 60_000L + 30 * 60_000L; // o turno começou 2h50 atrás: a pausa das duas horas caiu no pedaço final (a hora cheia não a viu)
        who.SetCurrentActionAtMs(ActionType.Work, start);
        HomeLife.Add(world, who, "social", 50 - HomeLife.Value(world, who, "social", now)!.Value, now);
        double bladder = HomeLife.Value(world, who, "bladder", now)!.Value, social = HomeLife.Value(world, who, "social", now)!.Value;
        CareerWork.ClosePlain(world, who, now);
        double piece = 20 / 60.0; // só os 20 min desde a hora cheia, e a pausa de 2 h (em start+2h = now-50min... antes da hora cheia: não repete)
        Assert.Equal(Math.Abs(plain.AwayEffects.Single(e => e.Need == "social").PerHour * piece), Math.Abs(HomeLife.Value(world, who, "social", now)!.Value - social), 6); // pagou os 20 min desde a hora cheia (sem o conserto: nada)
        Assert.True(HomeLife.Value(world, who, "bladder", now)!.Value > bladder - 5 * piece); // sem pausa repetida: a que caiu antes da hora cheia já foi paga na hora cheia
    }
    // --- 15c P3: o turno comum pago até aqui é estado: a hora cheia e o fim do turno no mesmo instante não pagam duas vezes ---

    [Fact]
    public void The_plain_shift_is_paid_once_whichever_system_runs_first_at_the_same_instant()
    {
        var run = Couple(body: false, 9, 275);
        var world = run.World;
        var who = run.Rafael;
        var plain = CareerWork.CatalogOf(world)!.Plain!;
        world.Careers!.RemoveJob(who.Id.Value);
        who.Hire(world.Workplaces.First().Id);
        long h = WorldMillis.PerHour;
        long now = world.CurrentDate.TotalMilliseconds / h * h + h; // no instante da hora cheia
        who.SetCurrentActionAtMs(ActionType.Work, now - 5 * h);
        HomeLife.Add(world, who, "social", 50 - HomeLife.Value(world, who, "social", now)!.Value, now);
        double before = HomeLife.Value(world, who, "social", now)!.Value;
        CareerWork.ClosePlain(world, who, now); // o fim do turno vê a hora que acaba
        double once = HomeLife.Value(world, who, "social", now)!.Value;
        Assert.NotEqual(before, once);
        CareerWork.ApplyPlain(world, who, plain, now); // e a hora cheia, no mesmo instante, não paga de novo
        Assert.Equal(once, HomeLife.Value(world, who, "social", now)!.Value, 6);
    }
    [Fact]
    public void Leaving_the_plain_shift_to_take_care_of_oneself_pays_the_piece_already_worked()
    {
        var run = Couple(body: false, 9, 275, root =>
        {
            var block = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["NeedCritical"]!.DeepClone(); // o dado diz que o turno também cede a uma necessidade crítica
            ((JsonArray)block["interrupt"]!["actions"]!).Add("Work");
            root["NeedCritical"] = block;
        });
        var world = run.World;
        var who = run.Rafael;
        var plain = CareerWork.CatalogOf(world)!.Plain!;
        world.Careers!.RemoveJob(who.Id.Value);
        who.Hire(world.Workplaces.First().Id);
        long h = WorldMillis.PerHour;
        long now = world.CurrentDate.TotalMilliseconds / h * h + 20 * 60_000L;
        who.SetCurrentActionAtMs(ActionType.Work, now - 40 * 60_000L);
        HomeLife.Add(world, who, "social", 50 - HomeLife.Value(world, who, "social", now)!.Value, now);
        HomeLife.Add(world, who, "hunger", 3 - HomeLife.Value(world, who, "hunger", now)!.Value, now);
        var home = world.FindHousehold(who.Household!.Value)!;
        home.Deposit(new ResourceType(1), 20);
        home.Deposit(new ResourceType(3), 20);
        double before = HomeLife.Value(world, who, "social", now)!.Value;
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        Assert.True(CriticalNeeds.InterruptLong(world, ctx, who, now), "a fome crítica no meio do turno interrompe");
        Assert.NotEqual(ActionType.Work, who.CurrentAction);
        double paid = Math.Abs(HomeLife.Value(world, who, "social", now)!.Value - before);
        Assert.Equal(Math.Abs(plain.AwayEffects.Single(e => e.Need == "social").PerHour * (20 / 60.0)), paid, 6); // os 20 min desde a hora cheia, pagos ao largar o turno
    }
    // --- P2: o passatempo só cede a um comando que vale ---

    [Fact]
    public void A_refused_command_does_not_pull_the_body_out_of_the_pastime_it_chose()
    {
        var run = Couple(body: true, 15, 275);
        var world = run.World;
        var house = world.FindBuilding(world.FindHousehold(run.Marina.Household!.Value)!.Dwelling!.Value)!;
        var pieces = HomeFurniture.Of(house, world.ObjectCatalog!).ToList();
        int sofa = pieces.FindIndex(p => p.Id == "sofa"), shower = pieces.FindIndex(p => p.Id == "shower");
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        Assert.True(ObjectUsage.Begin(world, ctx, run.Marina, house.Id.Value, sofa, "relax").IsSuccess);
        run.Marina.SetBodyTask(run.Marina.BodyTask! with { Auto = true });
        var home = world.FindHousehold(run.Marina.Household!.Value)!;
        long water = home.Stock.GetValueOrDefault(new ResourceType(2));
        if (water > 0) home.Withdraw(new ResourceType(2), water); // sem água o banho é recusado
        var refused = ObjectUsage.Begin(world, ctx, run.Marina, house.Id.Value, shower, "shower");
        Assert.False(refused.IsSuccess);
        Assert.True(run.Marina.BodyTask is { Auto: true, Use: "relax" }, "o comando recusado não tirou o corpo do sofá");
        home.Deposit(new ResourceType(2), 50);
        var valid = ObjectUsage.Begin(world, ctx, run.Marina, house.Id.Value, shower, "shower");
        Assert.True(valid.IsSuccess, valid.Error);
        Assert.True(run.Marina.BodyTask is { Use: "shower" }, "o comando que vale larga o passatempo");
    }
    // --- P2: a ação que cedeu sem que nada a atendesse volta inteira (a viagem com a perna) ---

    [Fact]
    public void A_trip_that_gave_way_to_a_need_nothing_could_serve_comes_back_with_its_leg_and_purpose()
    {
        var run = Couple(body: false, 17, 275);
        var world = run.World;
        var who = run.Rafael;
        long now = world.CurrentDate.TotalMilliseconds;
        var home = world.FindHousehold(who.Household!.Value)!;
        foreach (var r in new[] { 2, 1, 3 }) { long have = home.Stock.GetValueOrDefault(new ResourceType(r)); if (have > 0) home.Withdraw(new ResourceType(r), have); } // sem água nem comida: nada atende a fome
        HomeLife.Add(world, who, "hunger", 3 - HomeLife.Value(world, who, "hunger", now)!.Value, now);
        who.SetCurrentActionAtMs(ActionType.Travel, now - 60_000L);
        who.SetTravelPurpose(ActionType.Work);
        var leg = new CellCoord(who.CurrentLocation.X + 2, who.CurrentLocation.Y);
        who.SetTravelLeg(leg, now + 600_000L);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        Assert.False(CriticalNeeds.InterruptLong(world, ctx, who, now), "nada atendia a necessidade");
        Assert.Equal(ActionType.Travel, who.CurrentAction);
        Assert.Equal(ActionType.Work, who.TravelPurpose);
        Assert.Equal(leg, who.TravelLegTo);
        Assert.Equal(now + 600_000L, who.TravelLegEndMs);
    }
    // --- P1-e: o corpo livre também age pelo que quer (um desejo aberto de gesto com o cônjuge) ---

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Whoever_has_an_open_wish_to_hug_the_spouse_picks_the_hug_even_when_not_lonely(bool controlled)
    {
        var run = Couple(body: controlled, 12, 275); // o corpo conduzido e quem o motor conduz: a mesma regra (ranking e iniciativa leem o desejo igual)
        var world = run.World;
        long now = world.CurrentDate.TotalMilliseconds;
        HomeLife.Add(world, run.Marina, "social", 100 - HomeLife.Value(world, run.Marina, "social", now)!.Value, now); // nada de solidão
        var social = SocialInteractions.CatalogOf(world)!;
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var state = run.Marina.Moods ?? MoodState.Empty;
        run.Marina.SetMoods(state with { Wishes = [] });
        Assert.Null(SocialInteractions.Pick(world, ctx, run.Marina, social, now));
        run.Marina.SetMoods(state with { Wishes = [new WishInstance("hug", run.Rafael.Id.Value + 1, now)] });
        var pick = SocialInteractions.Pick(world, ctx, run.Marina, social, now);
        Assert.NotNull(pick);
        Assert.Equal("hug", pick!.Value.Def.Id);
        Assert.Equal(run.Rafael.Id, pick.Value.With.Id);
    }
    // --- 15c P2-5: a louça é da pia da casa (marca em dado): cozinhar e comer a sujam de verdade, lavar a limpa para todos, não vence sozinha ---

    private static int DishPicks(bool dirty)
    {
        int washed = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var run = Couple(body: false, 15, seed); // #289: à tarde, longe da mesa (ao meio-dia o almoço da casa está para começar e a louça espera a refeição, `afterMeal`)
            var world = run.World;
            foreach (var n in new[] { run.Marina, run.Rafael }) world.Careers!.RemoveJob(n.Id.Value);
            long now = world.CurrentDate.TotalMilliseconds;
            var who = run.Rafael;
            who.SetCurrentActionAtMs(ActionType.Idle, now);
            if (who.BodyTask is not null || PlayerGround.InsideBuilding(world, who) != HomeLife.HomeOf(world, who)!.Id.Value || CareerWork.IsAway(world, who)) continue;
            long home = HomeLife.HomeOf(world, who)!.Id.Value;
            world.CareersLedger().SetHomeMark(home, "sink-dirty", dirty);
            var ctx = new TickContext(world, world.Rng, world.Scheduler);
            if (HomePlan.Pastime(world, ctx, who, now) == "Lavar a louça") washed++;
        }

        return washed;
    }

    [Fact]
    public void The_dishes_are_washed_only_when_the_sink_is_dirty_whoever_dirtied_it()
    {
        Assert.Equal(0, DishPicks(dirty: false)); // pia limpa: ninguém lava, nem quem cozinhou antes
        Assert.True(DishPicks(dirty: true) >= 1, "pia suja: qualquer um da casa lava em algum sorteio, não só quem sujou");
    }

    [Fact]
    public void Cooking_and_eating_really_dirty_the_sink_washing_cleans_it_for_the_house_and_it_never_expires_by_itself()
    {
        var run = Couple(body: false, 6, 275);
        var world = run.World;
        long home = HomeLife.HomeOf(world, run.Marina)!.Id.Value;
        Assert.False(world.Careers?.HomeMarked(home, "sink-dirty") ?? false);
        int dirtied = 0, cleaned = 0;
        bool was = false;
        long dirtySince = 0, longest = 0;
        Playtest16Tests.Measure(run, 6, w =>
        {
            bool now = w.Careers?.HomeMarked(home, "sink-dirty") ?? false;
            long ms = w.CurrentDate.TotalMilliseconds;
            if (now && !was) { dirtied++; dirtySince = ms; }
            if (!now && was) { cleaned++; longest = Math.Max(longest, ms - dirtySince); }
            was = now;
        });
        Assert.True(dirtied >= 3, $"a comida de verdade suja a pia ({dirtied})");
        Assert.True(cleaned >= 1, $"alguém lava e a pia fica limpa ({cleaned})");
        Assert.True(cleaned <= dirtied);
        Assert.True(longest > 240 * 60_000L, $"a louça não vence sozinha: a pia ficou suja até {longest / 60_000} min (o humor pessoal vencia em 240)");
    }

    // --- 15c P1-1: a idade de trabalhar é do dado: o idoso lê o jornal e não se candidata ---

    [Fact]
    public void An_elder_reading_the_paper_by_own_choice_finds_no_vacancy_and_cannot_apply()
    {
        var run = Couple(body: false, 12, 275);
        var world = run.World;
        var elder = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        long now = world.CurrentDate.TotalMilliseconds;
        world.Careers!.RemoveJob(run.Marina.Id.Value);
        if (world.Careers.JobOf(elder.Id.Value) is not null) world.Careers.RemoveJob(elder.Id.Value);
        Assert.True(CareerWork.Vacancies(world, run.Marina).Count > 0, "quem está na idade vê vagas");
        Assert.Empty(CareerWork.Vacancies(world, elder));
        CareerWork.Search(world, elder, now);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        CareerWork.Pursue(world, ctx, elder, now);
        Assert.Null(world.Careers.SearchOf(elder.Id.Value)?.PendingCareer);
        var all = CareerWork.Vacancies(world, run.Marina);
        Assert.False(CareerWork.Apply(world, elder, all[0].Career.Id, all[0].Employer.Id.Value, now).IsSuccess);
        Assert.Null(world.Careers.JobOf(elder.Id.Value));
    }
    // --- 15c P2-3: a intenção de visita velha não acorda quem dorme ---

    /// <summary>O corpo parado (à toa, fora do mapa não) na porta do empregador, sem viagem em curso: encalhado.</summary>
    private static bool Stranded(LivingWorld.Simulation.Core.WorldState w, Npc npc, long employerId)
    {
        if (w.Careers?.SearchOf(npc.Id.Value) is { Out: true } || CareerWork.IsAway(w, npc) || w.Careers?.JobOf(npc.Id.Value) is not null) return false;
        if (w.FindWorkplace(new WorkplaceId(employerId))?.Building is not { } b || PlayerGround.DoorOf(w.FindBuilding(b)!) is not { } door) return false;
        var here = PlayerGround.PoseOf(w, npc);
        return PlayerGround.InsideBuilding(w, npc) != HomeLife.HomeOf(w, npc)?.Id.Value && Math.Max(Math.Abs(here.X - door.Doorstep.X), Math.Abs(here.Y - door.Doorstep.Y)) <= 2;
    }

    // --- 15d P1-A/P2-A/P2-B/P2-C: a viagem de candidatura sobrevive à entrevista na hora cheia ---

    private static Run TripRun(int hour, out long employer)
    {
        var run = Couple(body: false, hour, 275);
        var world = run.World;
        world.Careers!.RemoveJob(run.Marina.Id.Value);
        long now = world.CurrentDate.TotalMilliseconds;
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        CareerWork.Search(world, run.Marina, now);
        CareerWork.Pursue(world, ctx, run.Marina, now);
        var search = world.Careers.SearchOf(run.Marina.Id.Value)!;
        Assert.True(search.InterviewAtMs > 0 && search.BackMs > search.InterviewAtMs);
        employer = search.PendingEmployer;
        return run;
    }

    [Theory]
    [InlineData(5)]
    [InlineData(7)]
    public void An_interview_that_lands_on_the_full_hour_does_not_strand_the_body_at_the_employer(int hour)
    {
        var run = TripRun(hour, out long employer); // antes da abertura: a entrevista cai exatamente na hora de abrir, e a hora cheia roda antes dos eventos
        var world = run.World;
        var search = world.Careers!.SearchOf(run.Marina.Id.Value)!;
        long back = search.BackMs;
        int stranded = 0;
        bool out1 = false;
        Playtest16Tests.Measure(run, 2, w =>
        {
            if (w.Careers!.SearchOf(run.Marina.Id.Value) is { Out: true }) out1 = true;
            if (w.CurrentDate.TotalMilliseconds > back + WorldMillis.PerHour && Stranded(w, run.Marina, employer)) stranded++;
        });
        Assert.Equal(0, stranded);
        Assert.True(world.Careers.SearchOf(run.Marina.Id.Value) is not { Out: true }, "a viagem acabou");
        Assert.True(world.Careers.SearchOf(run.Marina.Id.Value) is null or { AtMs: > 0 } or { PendingCareer: not null }, "o resto da viagem não fica no livro");
        Assert.True(out1 || world.Careers.JobOf(run.Marina.Id.Value) is not null);
    }

    [Fact]
    public void Rereading_the_paper_mid_trip_keeps_the_trip()
    {
        var run = TripRun(7, out _);
        var world = run.World;
        var before = world.Careers!.SearchOf(run.Marina.Id.Value)!;
        long leave = before.LeaveMs, back = before.BackMs;
        before.Out = true;
        CareerWork.Search(world, run.Marina, world.CurrentDate.TotalMilliseconds);
        var after = world.Careers.SearchOf(run.Marina.Id.Value)!;
        Assert.Equal((leave, back, true), (after.LeaveMs, after.BackMs, after.Out));
    }

    [Fact]
    public void The_trip_home_does_not_pull_the_body_out_of_a_shift_the_interview_already_started()
    {
        var run = TripRun(7, out _);
        var world = run.World;
        var search = world.Careers!.SearchOf(run.Marina.Id.Value)!;
        search.Out = true;
        world.Careers.AddSearch(new JobSearched { Npc = run.Rafael.Id.Value, LeaveMs = 1, BackMs = world.CurrentDate.TotalMilliseconds + 1000, Out = true });
        world.Careers.RemoveJob(run.Rafael.Id.Value);
        var job = new CareerJob { Npc = run.Rafael.Id.Value, ReturnMs = world.CurrentDate.TotalMilliseconds + 3 * WorldMillis.PerHour };
        world.Careers.AddJob(job);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        long at = world.Careers.SearchOf(run.Rafael.Id.Value)!.BackMs;
        run.Rafael.SetCurrentActionAtMs(ActionType.Work, world.CurrentDate.TotalMilliseconds);
        CareerWork.TripEvent(world, ctx, run.Rafael, "b", at);
        Assert.Equal(ActionType.Work, run.Rafael.CurrentAction); // a volta não o põe em casa nem ocioso no meio do turno
        Assert.Null(world.Careers.SearchOf(run.Rafael.Id.Value)); // e a sobra da viagem sai do livro
    }

    [Fact]
    public void A_visit_intent_does_not_wake_the_sleeper_nor_the_worker_and_a_stale_one_wakes_nobody()
    {
        var run = Couple(body: false, 23, 275);
        var world = run.World;
        var who = run.Rafael;
        long now = world.CurrentDate.TotalMilliseconds;
        who.SetCurrentActionAtMs(ActionType.Sleep, now);
        long without = HomePlan.NextWakeMs(world, who, now);
        var other = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        world.CareersLedger().VisitIntents = [new VisitIntent { Visitor = who.Id.Value, Host = other.Id.Value, HomeId = other.Household!.Value.Value, FromHome = who.Household!.Value.Value, FirstMs = now - 60_000L, LastMs = now - 60_000L, Tries = 1, Why = Visits.WhyNoAnswer }];
        Assert.Equal(without, HomePlan.NextWakeMs(world, who, now)); // dormindo, o retry não acorda a cada 10 min
        who.SetCurrentActionAtMs(ActionType.Idle, now);
        world.CareersLedger().VisitIntents![0].FirstMs = now - 40L * WorldMillis.PerHour; // vencida pela idade
        long idle = HomePlan.NextWakeMs(world, who, now);
        world.CareersLedger().VisitIntents = null;
        Assert.Equal(HomePlan.NextWakeMs(world, who, now), idle); // vencida: não agenda nada por ela

        var run2 = Couple(body: false, 11, 275); // em pleno horário dos passatempos: quem está no turno também não é acordado pelo retry
        var w2 = run2.World;
        var worker = run2.Rafael;
        long now2 = w2.CurrentDate.TotalMilliseconds;
        w2.Careers!.RemoveJob(worker.Id.Value);
        worker.Hire(w2.Workplaces.First().Id);
        worker.SetCurrentActionAtMs(ActionType.Work, now2);
        long workNoIntent = HomePlan.NextWakeMs(w2, worker, now2);
        var host2 = w2.Npcs.Single(n => n.Name == "Dona Lúcia");
        w2.CareersLedger().VisitIntents = [new VisitIntent { Visitor = worker.Id.Value, Host = host2.Id.Value, HomeId = host2.Household!.Value.Value, FromHome = worker.Household!.Value.Value, FirstMs = now2 - 100 * 60_000L, LastMs = now2 - 89 * 60_000L, Tries = 1, Why = Visits.WhyNoAnswer }];
        Assert.Equal(workNoIntent, HomePlan.NextWakeMs(w2, worker, now2));
        worker.SetCurrentActionAtMs(ActionType.Idle, now2);
        Assert.True(HomePlan.NextWakeMs(w2, worker, now2) <= now2 + 15 * 60_000L, "controle: à toa em casa de dia, a intenção viva agenda o retry");
    }

    [Fact]
    public void A_company_outing_that_ends_in_conversation_completes_its_intent_instead_of_dropping_it()
    {
        var (world, clock) = LivingWorld.Simulation.Scenarios.ScenarioRunner.Create(42);
        clock.Run(world, 24 * 90);
        var t = world.InventionTally;
        Assert.True(t.CompanyTrips > 0);
        Assert.True(t.IntentsCompleted > 0, "chegar e conversar completa a intencao (antes toda saida bem-sucedida era registrada como largada)");
    }
}
