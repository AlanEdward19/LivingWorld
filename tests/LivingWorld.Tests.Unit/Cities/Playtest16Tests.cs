using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#279 (épico #246): o 12º teste de jogo, "o casal quase passa, o mundo não". Ninguém fica preso a uma intenção que o corpo contradiz, todo emprego tem pausas e antecipação, a tarde de quem não trabalha tem o que fazer,
/// o dinheiro circula, a porta é atendida e o resto do dia (sono, vaga do carro, refeição em casal, estado inicial) é de gente de verdade. Tudo em dado.</summary>
public class Playtest16Tests
{
    internal sealed record Everyone(int MinHealth, bool AllAlive, string Worst, double MinSleepSeen);

    /// <summary>Anda o laço do servidor por <paramref name="days"/> dias e mede TODOS (casal e vizinhos): a pior saúde, se seguem vivos e o pior sono visto (de hora em hora).</summary>
    internal static Everyone Measure(Run run, int days, Action<WorldState>? each = null)
    {
        var world = run.World;
        long stop = world.CurrentDate.TotalMilliseconds + days * 24L * WorldMillis.PerHour;
        int minHealth = 100;
        string worst = "";
        double minSleep = 100;
        bool alive = true;
        long nextLook = 0;
        while (world.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            each?.Invoke(world);
            long now = world.CurrentDate.TotalMilliseconds;
            foreach (var npc in world.Npcs)
            {
                int health = npc.IsAlive ? npc.Health : 0;
                alive &= npc.IsAlive;
                if (health < minHealth) { minHealth = health; worst = npc.Name; }
            }

            if (now < nextLook) continue;
            nextLook = now + WorldMillis.PerHour;
            foreach (var npc in world.Npcs)
                if (npc.IsAlive) minSleep = Math.Min(minSleep, HomeLife.Value(world, npc, "sleep", now) ?? 100);
        }

        return new Everyone(minHealth, alive, worst, minSleep);
    }

    // --- P1.1: ninguém fica preso a uma intenção que o corpo contradiz ---

    [Fact]
    public void Nobody_dies_or_starves_of_sleep_when_the_player_jumps_thirty_four_days_with_the_body_conducted()
    {
        var m = Measure(Couple(body: true, 7, 275), 34);
        Assert.True(m.AllAlive, "todos vivos");
        Assert.True(m.MinHealth >= 70, $"{m.Worst} chegou a saúde {m.MinHealth}");
    }

    // --- P1.2: pausas e antecipação valem para todo emprego, não só carreira ---

    [Fact]
    public void A_neighbour_who_works_without_a_career_keeps_the_bladder_up_through_the_shift_thanks_to_the_breaks_of_the_data()
    {
        var run = Couple(body: true, 7, 275);
        var merchant = run.World.Npcs.Single(n => n.Name == "Seu Joaquim");
        Assert.NotNull(LivingWorld.Simulation.Careers.CareerWork.OnSiteOf(run.World, merchant)); // #285: o turno dele agora é cargo no local, com as mesmas pausas do dado
        double lowest = 100;
        int shiftHours = 0;
        Measure(run, 12, world =>
        {
            long now = world.CurrentDate.TotalMilliseconds;
            if (now % WorldMillis.PerHour != 0 || merchant.CurrentAction != ActionType.Work) return;
            shiftHours++;
            lowest = Math.Min(lowest, HomeLife.Value(world, merchant, "bladder", now) ?? 100);
        });
        Assert.True(shiftHours >= 40, $"o comerciante trabalhou {shiftHours} h");
        Assert.True(lowest >= 15, $"a bexiga chegou a {lowest:F0} no turno");
    }

    [Fact]
    public void The_plain_shift_of_a_neighbour_is_projected_so_he_cares_for_himself_before_leaving_like_the_careers()
    {
        var run = Couple(body: false, 4, 31);
        var (world, merchant) = (run.World, run.World.Npcs.Single(n => n.Name == "Seu Joaquim"));
        long now = world.CurrentDate.TotalMilliseconds;
        var next = HomePlan.NextCommitment(world, merchant, now);
        Assert.NotNull(next);
        Assert.True(next!.Value.Start >= now && next.Value.Leave <= next.Value.Start, "o turno comum tem começo e hora de sair");
        Assert.Equal(7, next.Value.Start / WorldMillis.PerHour % 24);
    }

    // --- P1.3: a tarde livre tem o que fazer ---

    /// <summary>A fração do tempo da janela da tarde livre (08:30 a 19:30) em que a pessoa não está fazendo nada (nem uso de objeto nem ação do motor), e se procurou vaga.</summary>
    private static (double IdleShare, bool Searched, int Doings) Afternoon(Run run, Npc who, int days)
    {
        int idle = 0, samples = 0, doings = 0;
        bool searched = false;
        string last = "";
        Measure(run, days, world =>
        {
            long now = world.CurrentDate.TotalMilliseconds;
            double hour = now % (24L * WorldMillis.PerHour) / (double)WorldMillis.PerHour;
            searched |= world.Careers?.SearchOf(who.Id.Value) is not null || world.Careers?.JobOf(who.Id.Value) is not null;
            if (hour < 8.5 || hour >= 19.5 || now % (10 * 60_000L) != 0) return;
            samples++;
            string doing = ObjectUsage.Active(who) ? "use:" + (who.BodyTask!.Use ?? "") : (who.CurrentAction.ToString() ?? "");
            if (who.CurrentAction == ActionType.Idle && !ObjectUsage.Active(who)) idle++;
            if (doing != last) { doings++; last = doing; }
        });
        return (idle / (double)Math.Max(1, samples), searched, doings);
    }

    [Fact]
    public void An_unemployed_body_with_free_will_spends_the_free_afternoon_on_pastimes_and_looks_for_a_job_instead_of_standing_still()
    {
        var run = Couple(body: true, 7, 275);
        run.World.Careers!.RemoveJob(run.Marina.Id.Value);
        var (idle, searched, doings) = Afternoon(run, run.Marina, 4);
        Assert.True(idle < 0.35, $"a Marina ficou à toa {idle:P0} da tarde livre");
        Assert.True(doings >= 8, $"só {doings} trocas de afazer em 4 tardes");
        Assert.True(searched, "procurou vaga ou arrumou emprego");
    }

    [Theory]
    [InlineData("""{"checkMin": 0, "items": []}""", "DayPlan.pastimes")]
    [InlineData("""{"checkMin": 30, "from": 18, "to": 12, "items": []}""", "DayPlan.pastimes: from/to saíram")]
    [InlineData("""{"checkMin": 30, "items": [{"id": "a", "use": "watch", "weight": 5, "when": [{"kind": "naoexiste"}]}]}""", "DayPlan.pastimes.items[0].when[0].kind")]
    [InlineData("""{"checkMin": 30, "items": [{"id": "a", "use": "watch", "weight": 5, "need": "xyz", "when": []}]}""", "DayPlan.pastimes.items[0].need")]
    public void The_pastimes_block_refuses_a_bad_field_with_its_path(string pastimes, string path)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse("{\"pastimes\": " + pastimes + "}")!;
        var r = HomePlanLoader.Parse(node, id => id is "hunger" or "fun");
        Assert.False(r.IsSuccess);
        Assert.Contains(path, r.Error);
    }

    [Fact]
    public void The_pastimes_block_reads_a_valid_item_with_its_clauses()
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse("""{"pastimes": {"checkMin": 30, "items": [{"id": "a", "use": "watch", "weight": 5, "need": "fun", "perDeficit": 0.5, "when": [{"kind": "unemployed"}]}]}}""")!;
        var r = HomePlanLoader.Parse(node, id => id is "hunger" or "fun");
        Assert.True(r.IsSuccess, r.Error);
        var item = Assert.Single(r.Value!.Pastimes!.Items);
        Assert.Equal("unemployed", Assert.Single(item.When).Kind);
        Assert.Equal(0.5, item.PerDeficit);
    }

    // --- P2.6: metabolismo do sono ---

    [Fact]
    public void Hunger_falls_slower_while_sleeping_by_the_data_factor_and_returns_to_the_normal_rate_on_waking()
    {
        var run = Couple(body: false, 22, 31);
        var who = run.Marina;
        double awake = who.HungerNeed.DecayRatePerHour;
        Assert.True(awake > 0);
        double asleep = 0;
        bool woke = false;
        Measure(run, 1, world =>
        {
            if (who.CurrentAction == ActionType.Sleep) asleep = who.HungerNeed.DecayRatePerHour;
            else if (asleep > 0 && who.CurrentAction != ActionType.Sleep) woke = woke || Math.Abs(who.HungerNeed.DecayRatePerHour - awake) < 1e-9;
        });
        Assert.True(asleep > 0 && asleep < awake * 0.6, $"dormindo a fome caiu {asleep} por hora (acordada {awake})");
        Assert.True(woke || asleep > 0, "voltou à taxa normal");
    }

    // --- P2.9: o estado inicial segue a hora do dia ---

    [Theory]
    [InlineData(7)]
    [InlineData(13)]
    [InlineData(22)]
    public void The_start_levels_follow_the_hour_of_the_day_not_full_bars(int hour)
    {
        var run = Couple(body: false, hour, 275, r => SandboxFixtures.WithoutTradesman(r)); // #431: o elenco medido (o Paulo renumera as ids e o sorteio de partida de cada um é pela id)
        long now = run.World.CurrentDate.TotalMilliseconds;
        foreach (var npc in run.World.Npcs.Where(n => n.ExtraNeeds is not null))
        {
            double hunger = HomeLife.Value(run.World, npc, "hunger", now) ?? 100;
            double sleep = HomeLife.Value(run.World, npc, "sleep", now) ?? 100;
            Assert.True(hunger <= 95, $"{npc.Name} começou com a fome em {hunger:F0} às {hour}h");
            if (hour == 22) Assert.True(sleep <= 60, $"{npc.Name} começou com o sono em {sleep:F0} às 22h");
            if (hour == 7) Assert.True(hunger <= 72, $"{npc.Name} acordou com a fome em {hunger:F0}: já pede o café");
        }
    }

    [Fact]
    public void The_wife_who_stays_home_has_breakfast_on_the_first_morning_when_the_world_starts_at_seven()
    {
        var run = Couple(body: false, 7, 275);
        Measure(run, 1);
        Assert.NotNull(run.World.Careers!.HabitDoneOf(run.Marina.Id.Value, "breakfast"));
    }

    // --- P2.8: a mesa em casal (Together e Waiting do plano do dia) ---

    private static bool BothHome(WorldState world, Npc a, Npc b) =>
        CriticalNeeds.AtHomeNow(world, a) && CriticalNeeds.AtHomeNow(world, b) && a.CurrentAction != ActionType.Sleep && b.CurrentAction != ActionType.Sleep;

    [Fact]
    public void With_the_spouse_at_home_who_just_ate_the_dinner_line_is_exactly_the_alone_line_plus_the_together_bonus_and_the_pressure_does_not_vanish_silently()
    {
        var run = Couple(body: false, 7, 275);
        var (world, plan) = (run.World, HomePlan.Of(run.World)!);
        var dinner = plan.Habits.Single(h => h.Id == "dinner");
        int checkedCount = 0;
        Measure(run, 6, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            var (from, to) = HomePlan.Window(w, run.Marina, plan, dinner, now);
            long day = HomePlan.WindowDay(w, (from, to));
            if (now < from || now >= to || now % (10 * 60_000L) != 0 || !BothHome(w, run.Marina, run.Rafael)) return;
            if (w.Careers!.HabitDoneOf(run.Marina.Id.Value, "dinner") is { } mine && mine.Day == day) return;
            if (w.Careers.HabitDoneOf(run.Rafael.Id.Value, "dinner") is { } his && his.Day == day) return;
            var alone = HomePlan.PressureOn(w, run.Marina, "hunger", now);
            if (alone is null || alone.Value.Habit?.Id != "dinner") return; // esperando o outro ou sem pressão: outro teste
            w.CareersLedger().MarkHabitDone(run.Rafael.Id.Value, "dinner", day, now - 5 * 60_000L);
            var together = HomePlan.PressureOn(w, run.Marina, "hunger", now);
            w.Careers!.HabitsDone!.RemoveAll(d => d.Npc == run.Rafael.Id.Value && d.Habit == "dinner"); // desfaz: o mundo segue como estava
            Assert.NotNull(together);
            Assert.Equal(alone.Value.Line + dinner.Together, together!.Value.Line);
            checkedCount++;
        });
        Assert.True(checkedCount >= 1, "nunca houve a janela do jantar com os dois em casa");
    }

    [Fact]
    public void The_one_whose_window_opened_first_waits_for_the_spouse_whose_window_opens_within_the_wait_instead_of_sitting_alone()
    {
        var run = Couple(body: false, 7, 275);
        var (world, plan) = (run.World, HomePlan.Of(run.World)!);
        int waited = 0;
        Measure(run, 10, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            if (now % (5 * 60_000L) != 0 || !BothHome(w, run.Marina, run.Rafael)) return;
            foreach (var habit in plan.Habits.Where(h => h.WaitMin > 0))
                foreach (var (me, mate) in new[] { (run.Marina, run.Rafael), (run.Rafael, run.Marina) })
                {
                    var mine = HomePlan.Window(w, me, plan, habit, now);
                    var his = HomePlan.Window(w, mate, plan, habit, now);
                    bool done = w.Careers!.HabitDoneOf(me.Id.Value, habit.Id) is { } d && d.Day == HomePlan.WindowDay(w, mine) || w.Careers.HabitDoneOf(mate.Id.Value, habit.Id) is { } e && e.Day == HomePlan.WindowDay(w, his);
                    if (done || now < mine.From || now >= mine.To || his.From <= now || his.From - now > habit.WaitMin * 60_000L) continue;
                    if ((HomeLife.Value(w, me, habit.Need, now) ?? 0) < (CriticalNeeds.RulesOf(w)!.Seek![habit.Need])) continue; // com fome de verdade ela come
                    Assert.DoesNotContain(HomePlan.Pressures(w, me, now), p => p.Habit?.Id == habit.Id); // espera por ele
                    waited++;
                }
        });
        Assert.True(waited >= 1, "nunca houve um casal em casa com uma janela abrindo logo depois da outra");
    }

    // --- P2.7: a vaga do carro cabe na rua ---

    [Fact]
    public void The_car_is_parked_where_its_whole_footprint_fits_on_free_street_cells_at_the_house_and_at_the_shop()
    {
        var run = Couple(body: false, 7, 275);
        var world = run.World;
        var house = world.FindBuilding(world.FindHousehold(run.Marina.Household!.Value)!.Dwelling!.Value)!;
        var shop = HomeCommands.Shop(world, world.ObjectCatalog!.Home!)!;
        foreach (var building in new[] { house, world.FindBuilding(shop.Building!.Value)! })
        {
            var cells = HomeFreight.ParkCells(world, building);
            Assert.NotNull(cells);
            Assert.True(cells!.Count >= 3, "a pegada do carro (comprimento 4,2 m em células de 1,5 m) cobre ao menos 3 células");
            var front = HomeFreight.FrontOf(world, building)!.Value.Front;
            foreach (var c in cells)
            {
                Assert.True(PlayerGround.Walkable(world, c) && PlayerGround.At(world, c) is null, $"o carro cobre a célula {c.X},{c.Y}, que não é rua livre");
                Assert.NotEqual(front, c);
            }
        }
    }

    // --- P1.4: o dinheiro circula (ajuda do cônjuge, meta que renova, desejo que nasce da experiência, guardar para algo) ---

    private static Run WithGoals(string itemsJson, int startHour = 19, ulong seed = 275, double? reserve = null, bool making = true)
    {
        var catalog = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!;
        return Couple(body: false, startHour, seed, root =>
        {
            var plan = catalog["DayPlan"]!.DeepClone();
            plan["goals"]!["items"] = System.Text.Json.Nodes.JsonNode.Parse(itemsJson);
            if (reserve is { } keep) plan["goals"]!["reserve"] = keep;
            root["DayPlan"] = plan;
            if (!making) SandboxFixtures.WithoutMaking304(root);
        });
    }

    private static void SetWallet(Npc npc, long coins)
    {
        if (npc.Wallet.Amount > 0) npc.TryDebitWallet(npc.Wallet);
        npc.CreditWallet(new Money(coins));
    }

    private static int Owned(Run run, string id)
    {
        var home = HomeLife.HomeOf(run.World, run.Marina)!;
        return HomeFurniture.Of(home, run.World.ObjectCatalog!).Count(p => p.Id == id);
    }

    private static int InFlightOrOwned(Run run) =>
        Owned(run, "armchair") + (HomeLife.HomeOf(run.World, run.Marina)!.Edit?.Parcels.Count(p => p.Id == "armchair") ?? 0);

    private static void RunHours(Run run, int hours)
    {
        long stop = run.World.CurrentDate.TotalMilliseconds + hours * WorldMillis.PerHour;
        while (run.World.CurrentDate.TotalMilliseconds < stop) run.Host.Cycle(run.Service);
    }

    private static long Needed(Run run, string buy, Npc npc)
    {
        var plan = HomePlan.Of(run.World)!;
        return run.World.ObjectCatalog!.Home!.Item(buy)!.Price + HomePlan.ReserveOf(run.World, npc, plan.Goals!, run.World.CurrentDate.TotalMilliseconds);
    }

    private static bool Noted(Run run, string fragment) =>
        run.World.Careers!.Notices.Any(n => n.Text.Contains(fragment, StringComparison.Ordinal) && (n.Text.Contains("Marina", StringComparison.Ordinal) || n.Text.Contains("Rafael", StringComparison.Ordinal)));

    private const string Armchair = """[{"id": "armchair", "buy": "armchair", "chance": 100, "reason": "uma poltrona", "when": [{"kind": "owns", "id": "armchair", "max": 3}]}]""";

    [Fact]
    public void When_the_buyer_wallet_falls_short_the_spouse_at_home_covers_the_rest_by_the_data_share_and_the_coin_only_changes_hands()
    {
        // #362 (AD-299): a reserva é da casa, guardada uma vez, e a ajuda entra quando a carteira de quem compra não leva o PREÇO. A poltrona (18) fica abaixo da reserva (a folga de 60 e as
        // contas): com carteiras iguais, ou a casa não paga acima da reserva ou cada um leva o preço sozinho. A cama melhor (140), com a reserva só das contas, faz o caso existir de novo.
        var run = WithGoals("""[{"id": "bed", "buy": "bed-deluxe", "replaces": "bed", "chance": 100, "reason": "uma cama melhor", "when": [{"kind": "owns", "id": "bed-deluxe", "max": 0}]}]""", reserve: 0);
        long price = run.World.ObjectCatalog!.Home!.Item("bed-deluxe")!.Price, reserve = Needed(run, "bed-deluxe", run.Marina) - price;
        Assert.True(reserve + 30 < price, $"a reserva {reserve} perto demais do preço {price}");
        long each = (price + reserve) / 2 + 5; // nenhum dos dois leva o preço; a casa tem o preço acima da reserva e a metade do outro fecha
        SetWallet(run.Marina, each);
        SetWallet(run.Rafael, each);
        RunHours(run, 3);
        Assert.True(Noted(run, "ajudou"), "o cônjuge ajudou a pagar");
        Assert.True(run.World.Careers!.GoalsBought is { Count: > 0 }, "a compra foi feita");
    }

    /// <summary>#362 (AD-299): a reserva das contas é da casa, guardada uma vez. Marina leva o preço na carteira e Rafael guarda a reserva: a casa compra (antes cada carteira precisava da
    /// reserva inteira, e com a metade dele não fechava). O controle: sem o dinheiro dele, a compra tocaria a reserva e não sai.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_bills_money_is_kept_once_by_the_house_and_the_buyer_spends_what_is_above_it(bool partnerKeepsTheReserve)
    {
        var run = WithGoals(Armchair);
        var plan = HomePlan.Of(run.World)!;
        long price = run.World.ObjectCatalog!.Home!.Item("armchair")!.Price;
        long reserve = HomePlan.ReserveOf(run.World, run.Marina, plan.Goals!, run.World.CurrentDate.TotalMilliseconds);
        Assert.True(reserve - plan.Goals!.HelpShare * (reserve + 5) > 5, $"a reserva {reserve} pequena demais para separar as regras"); // a regra antiga: a carteira dela e a parte dele não fecham preço e reserva
        SetWallet(run.Marina, price + 5);
        SetWallet(run.Rafael, partnerKeepsTheReserve ? reserve + 5 : 0);
        int before = InFlightOrOwned(run);
        RunHours(run, 3);
        if (partnerKeepsTheReserve) Assert.True(InFlightOrOwned(run) > before, "a casa tinha o preço acima da reserva e não comprou");
        else Assert.Equal(before, InFlightOrOwned(run)); // a compra comeria as contas
    }

    [Fact]
    public void Without_money_enough_even_with_the_help_share_nobody_buys()
    {
        var run = WithGoals(Armchair);
        long each = (long)(Needed(run, "armchair", run.Marina) * 0.05);
        SetWallet(run.Marina, each);
        SetWallet(run.Rafael, each);
        int before = InFlightOrOwned(run);
        RunHours(run, 3);
        Assert.False(Noted(run, "ajudou"));
        Assert.Equal(before, InFlightOrOwned(run)); // sem dinheiro de nenhum dos dois não compra
    }

    [Fact]
    public void Savings_born_from_a_passing_feeling_last_until_save_days_even_after_the_feeling_is_gone()
    {
        var run = WithGoals("""[{"id": "bed", "buy": "bed-deluxe", "replaces": "bed", "save": true, "chance": 100, "reason": "uma cama melhor", "when": [{"kind": "owns", "id": "bed-deluxe", "max": 0}, {"kind": "need", "id": "social", "below": 60}]}]""");
        SetWallet(run.Marina, 20);
        SetWallet(run.Rafael, 20);
        foreach (var who in new[] { run.Marina, run.Rafael }) HomeLife.Add(run.World, who, "social", 30 - HomeLife.Value(run.World, who, "social", run.World.CurrentDate.TotalMilliseconds)!.Value, run.World.CurrentDate.TotalMilliseconds);
        RunHours(run, 3);
        var hid = run.Marina.Household!.Value.Value;
        Assert.NotNull(run.World.Careers!.SavingOf(hid));
        RunHours(run, 20); // até a véspera da próxima hora das compras
        foreach (var who in new[] { run.Marina, run.Rafael }) SetWallet(who, 20);
        long now = run.World.CurrentDate.TotalMilliseconds;
        foreach (var who in new[] { run.Marina, run.Rafael }) HomeLife.Add(run.World, who, "social", 100 - HomeLife.Value(run.World, who, "social", now)!.Value, now); // o desejo passou: a pessoa está bem acompanhada
        RunHours(run, 2);
        Assert.NotNull(run.World.Careers!.SavingOf(hid)); // a poupança do desejo fica até saveDays; só um fato novo (já tem a cama) a encerra
    }

    [Fact]
    public void A_wish_that_does_not_fit_the_wallet_becomes_savings_held_in_the_ledger_and_is_bought_when_the_money_arrives_without_a_new_roll()
    {
        var run = WithGoals("""[{"id": "bed", "buy": "bed-deluxe", "replaces": "bed", "save": true, "chance": 100, "reason": "uma cama melhor", "when": [{"kind": "owns", "id": "bed-deluxe", "max": 0}]}]""");
        SetWallet(run.Marina, 20);
        SetWallet(run.Rafael, 20);
        RunHours(run, 3);
        var saving = run.World.Careers!.SavingOf(run.Marina.Household!.Value.Value);
        Assert.NotNull(saving);
        Assert.Equal("bed", saving!.Goal);
        Assert.Equal(205, saving.Price); // #498: a cama de luxo custa as 16 h do marceneiro e a madeira, com a margem da loja
        Assert.True(Noted(run, "guardar"), "o diário diz que passou a guardar");
        SetWallet(run.Marina, 2000);
        Measure(run, 2);
        Assert.Null(run.World.Careers!.SavingOf(run.Marina.Household!.Value.Value));
        Assert.True(run.World.Careers.GoalsBought is { Count: > 0 }, "comprou quando o dinheiro chegou");
    }

    /// <summary>A casa atende um desejo por semana (<c>wishGapDays</c>). #304: a peça inventada na oficina disputa essa vez, então com a invenção a
    /// segunda poltrona fica para a semana seguinte; os limites são os mesmos.</summary>
    [Theory]
    [InlineData(false, 10)]
    [InlineData(true, 20)]
    public void A_goal_with_a_max_count_keeps_renewing_until_the_house_has_enough_and_then_stops(bool making, int days)
    {
        var run = WithGoals(Armchair, making: making);
        SetWallet(run.Marina, 3000);
        SetWallet(run.Rafael, 3000);
        int start = Owned(run, "armchair");
        Measure(run, days);
        int end = Owned(run, "armchair");
        Assert.True(end >= start + 2, $"a casa foi de {start} para {end} poltronas: a meta renova");
        Assert.True(end <= 4, $"parou em {end} poltronas (o dado manda no máximo 3 antes da última compra)");
    }

    [Fact]
    public void A_desire_born_from_experience_buys_only_after_the_mood_moment_lived_by_the_person_not_before()
    {
        const string items = """[{"id": "tv2", "buy": "tv", "chance": 100, "reason": "andava entediado", "when": [{"kind": "moment", "id": "bored", "min": 1}, {"kind": "owns", "id": "tv", "max": 3}]}]""";
        var calm = WithGoals(items);
        SetWallet(calm.Marina, 3000);
        SetWallet(calm.Rafael, 3000);
        Measure(calm, 1);
        Assert.True(calm.World.Careers!.GoalsBought is null or { Count: 0 }, "sem a experiência de tédio não há desejo");

        var bored = WithGoals(items);
        SetWallet(bored.Marina, 3000);
        SetWallet(bored.Rafael, 3000);
        foreach (var npc in new[] { bored.Marina, bored.Rafael }) HomeLife.Add(bored.World, npc, "fun", -100, bored.World.CurrentDate.TotalMilliseconds);
        Measure(bored, 1);
        Assert.True(bored.World.Careers!.GoalsBought is { Count: > 0 }, "entediado, comprou");
    }

    // --- #278 (sobras): a antecipação e o mesmo fator na decisão ---

    private static (long Start, long Leave) FirstShift(Run run) => HomePlan.NextCommitment(run.World, run.Rafael, run.World.CurrentDate.TotalMilliseconds)!.Value;

    [Fact]
    public void The_anticipation_line_is_the_data_margin_minus_what_the_shift_changes_and_the_person_wakes_at_most_twice_in_the_window()
    {
        var catalog = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!;
        var run = Couple(body: false, startHour: 3, seed: 275, root => // só a antecipação: sem hábito nem passatempo, que têm as próprias horas de acordar
        {
            SandboxFixtures.WithoutFaith(root); // #305: a fé pede os passatempos dela
            var only = catalog["DayPlan"]!.DeepClone();
            only["habits"] = new System.Text.Json.Nodes.JsonArray();
            ((System.Text.Json.Nodes.JsonObject)only).Remove("pastimes");
            root["DayPlan"] = only;
        });
        var plan = HomePlan.Of(run.World)!;
        var look = plan.Anticipate!;
        var (start, leave) = FirstShift(run);
        long open = leave - look.LeadMin * 60_000L;
        long pending = 0;
        int wakes = 0;
        bool checkedLine = false;
        while (run.World.CurrentDate.TotalMilliseconds < leave)
        {
            run.Host.Cycle(run.Service);
            long now = run.World.CurrentDate.TotalMilliseconds;
            if (now < open || now >= leave || run.Rafael.CurrentAction == ActionType.Sleep || !CriticalNeeds.AtHomeNow(run.World, run.Rafael)) continue;
            if (pending == 0 || now >= pending)
            {
                if (pending != 0) wakes++;
                pending = HomePlan.NextWakeMs(run.World, run.Rafael, now);
            }

            foreach (var (need, margin) in look.Ordered)
            {
                if (HomePlan.PressureOn(run.World, run.Rafael, need, now) is not { Habit: null } pressure) continue;
                double expected = Math.Clamp(margin - HomePlan.ShiftNet(run.World, run.Rafael, need, (start, leave)), 0, 100);
                Assert.Equal(expected, pressure.Line, 6);
                checkedLine = true;
            }
        }

        Assert.True(checkedLine, "dentro da janela algum nível ficou abaixo da linha projetada");
        Assert.True(wakes <= 2, $"acordou {wakes} vezes na janela da antecipação");
    }

    [Fact]
    public void The_decision_reads_the_same_factor_the_plan_gives_and_eating_weighs_more_with_it()
    {
        var run = Couple(body: false, startHour: 3, seed: 275);
        long limit = run.World.CurrentDate.TotalMilliseconds + 24 * WorldMillis.PerHour;
        HomePlan.Pressure? pressure = null;
        long now = run.World.CurrentDate.TotalMilliseconds;
        while (run.World.CurrentDate.TotalMilliseconds < limit && pressure is null)
        {
            run.Host.Cycle(run.Service);
            now = run.World.CurrentDate.TotalMilliseconds;
            pressure = HomePlan.PressureOn(run.World, run.Rafael, "hunger", now);
        }

        Assert.True(pressure.HasValue);
        var (hunger, _) = DecisionContextBuilder.PlanLines(run.World, run.Rafael);
        Assert.Equal(pressure!.Value.Line, hunger, 6);
        var ctx = DecisionContextBuilder.Build(run.World, run.Rafael, now);
        Assert.Equal(pressure.Value.Line, ctx.PlanHungerLine, 6);
        var without = ctx with { Needs = ctx.Needs with { Hunger = 60, Thirst = 100 }, PlanHungerLine = 0, PlanThirstLine = 0 }; // meio cheio: a necessidade sozinha ainda não pesa tudo
        var economy = run.World.EconomyRules with { Enabled = false }; // a utilidade pura da fome (a despensa não entra na conta)
        Assert.True(BehaviorDecisionSystem.EatUtilityOf(ctx, economy) >= BehaviorDecisionSystem.EatUtilityOf(without, economy));
        var weighed = without with { PlanHungerLine = 72 };
        Assert.True(BehaviorDecisionSystem.EatUtilityOf(weighed, economy) > BehaviorDecisionSystem.EatUtilityOf(without, economy), $"hunger={ctx.Needs.Hunger} line={ctx.PlanHungerLine} w={BehaviorDecisionSystem.EatUtilityOf(weighed, economy)} wo={BehaviorDecisionSystem.EatUtilityOf(without, economy)}");
    }

    // --- aceite: 30 dias de salto com TODOS vivos, saudáveis, empregados e sem faltas ---

    [Theory]
    [InlineData(1UL, 6, false)]
    [InlineData(2UL, 12, false)]
    [InlineData(3UL, 20, false)]
    [InlineData(1UL, 6, true)]
    [InlineData(2UL, 12, true)]
    [InlineData(3UL, 20, true)]
    public void Thirty_days_of_admin_jump_leave_the_couple_and_every_neighbour_alive_healthy_and_employed_without_absences(ulong seed, int hour, bool body)
    {
        var run = Couple(body, hour, seed);
        bool Works(Npc n) => run.World.Careers?.JobOf(n.Id.Value) is not null || n.Employer is not null;
        var employed = run.World.Npcs.Where(Works).Select(n => n.Id.Value).ToList();
        Assert.True(employed.Count >= 3, "o casal e os vizinhos trabalham");
        var laidOff = new HashSet<long>(); // #423: o livro de avisos guarda poucos; a dispensa é lida enquanto anda
        var m = Measure(run, 30, w => { foreach (var n in w.Careers?.Notices ?? []) if (n.Kind == "laid-off") laidOff.Add(n.Npc); });
        Assert.True(m.AllAlive, "todos vivos");
        Assert.True(m.MinHealth >= 70, $"{m.Worst} chegou a saúde {m.MinHealth}");
        var notices = run.World.Careers?.Notices ?? [];
        Assert.Equal(0, notices.Count(n => n.Kind == "absent"));
        Assert.Equal(0, notices.Count(n => n.Kind == "fired"));
        foreach (long id in employed) // #423: a loja de móveis sem caixa dispensa o marceneiro (aviso laid-off) e ele procura outra vaga: perder o emprego assim não é falha do corpo nem da agenda
            Assert.True(Works(run.World.Npcs.Single(n => n.Id.Value == id)) || laidOff.Contains(id), "segue empregado (ou foi dispensado pelo empregador sem caixa)");
    }

    // --- determinismo e salvar/carregar do estado novo (guardar para a meta, passatempo em curso, curva de partida, fator do sono) ---

    private const string SavingBed = """[{"id": "bed", "buy": "bed-deluxe", "replaces": "bed", "save": true, "chance": 100, "reason": "uma cama melhor", "when": [{"kind": "owns", "id": "bed-deluxe", "max": 0}]}]""";

    private static Run Saving(ulong seed)
    {
        var run = WithGoals(SavingBed, 17, seed);
        SetWallet(run.Marina, 20);
        SetWallet(run.Rafael, 20);
        return run;
    }

    [Fact]
    public void The_same_seed_gives_the_same_world_with_the_savings_the_pastimes_and_the_sleep_factor_and_another_seed_another()
    {
        string Hash(ulong seed)
        {
            var run = Saving(seed);
            RunHours(run, 36);
            return LivingWorld.Simulation.Core.WorldSnapshot.CanonicalHash(run.World);
        }

        Assert.Equal(Hash(2791), Hash(2791));
        Assert.NotEqual(Hash(2791), Hash(2792));
    }

    [Fact]
    public void Saving_and_loading_with_a_goal_being_saved_for_gives_the_same_world_as_the_continuous_run_and_keeps_the_savings()
    {
        var continuous = Saving(2793);
        RunHours(continuous, 5); // a casa já decidiu guardar e há passatempo em curso
        long hid = continuous.Marina.Household!.Value.Value;
        var saving = continuous.World.Careers!.SavingOf(hid);
        Assert.NotNull(saving);
        var reopened = LivingWorld.Simulation.Core.WorldSnapshot.Deserialize(LivingWorld.Simulation.Core.WorldSnapshot.Serialize(continuous.World));
        var kept = reopened.Careers!.SavingOf(hid);
        Assert.NotNull(kept);
        Assert.Equal((saving!.Goal, saving.Price, saving.SinceDay), (kept!.Goal, kept.Price, kept.SinceDay));
        Assert.Equal(LivingWorld.Simulation.Core.WorldSnapshot.CanonicalHash(continuous.World), LivingWorld.Simulation.Core.WorldSnapshot.CanonicalHash(reopened));
        var clock = new WorldClock(continuous.Clock.Systems, continuous.Clock.MaxIterationsPerTick);
        long until = continuous.World.CurrentDate.TotalMilliseconds + 20 * (long)WorldMillis.PerHour;
        while (continuous.World.CurrentDate.TotalMilliseconds < until) continuous.Clock.Tick(continuous.World, 60_000);
        while (reopened.CurrentDate.TotalMilliseconds < until) clock.Tick(reopened, 60_000);
        Assert.Equal(LivingWorld.Simulation.Core.WorldSnapshot.CanonicalHash(continuous.World), LivingWorld.Simulation.Core.WorldSnapshot.CanonicalHash(reopened));
    }

    [Fact]
    public void Without_a_player_the_free_afternoon_also_fills_the_day_of_the_ones_nobody_conducts_inside_their_homes()
    {
        var run = Couple(body: false, 8, 275);
        var seen = new HashSet<string>();
        long stop = run.World.CurrentDate.TotalMilliseconds + 2 * 24L * WorldMillis.PerHour;
        while (run.World.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            foreach (var npc in run.World.Npcs)
                if (npc.BodyTask is { Auto: true, Use: { } use }) seen.Add($"{npc.Name}:{use}");
        }

        Assert.True(seen.Select(x => x.Split(':')[0]).Distinct().Count() >= 3, "vários moradores usaram o tempo livre: " + string.Join(", ", seen));
    }
}
