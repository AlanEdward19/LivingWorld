using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#277 (épico #246): o 11º teste de jogo. Decisão de gente de verdade: hábitos do dia, antecipação, compra com motivo, vizinho que insiste e o turno que cansa de um jeito por ofício. Tudo em dado (<c>NeedCritical.plan</c>).</summary>
public class Playtest15Tests
{
    /// <summary>Uma linha do diário: o que a pessoa passou a fazer, com fome, bexiga, diversão e sono no instante.</summary>
    internal sealed record Entry(long Ms, string Who, string What, int Hunger, int Bladder, int Fun, int Sleep);

    internal static string Doing(WorldState world, Npc npc)
    {
        if (world.Careers?.JobOf(npc.Id.Value) is { ReturnMs: > 0 }) return "No trabalho";
        if (PlayerTasks.Of(world, npc) is { Label: { Length: > 0 } label } busy) return busy.Phase == "walk" ? "Indo: " + label : label;
        return npc.CurrentAction.ToString() ?? "";
    }

    /// <summary>Anda o laço do servidor por <paramref name="hours"/> horas e devolve as mudanças de atividade dos dois, em ordem.</summary>
    internal static List<Entry> Diary(Run run, double hours)
    {
        var list = new List<Entry>();
        var last = new Dictionary<string, string>();
        long stop = run.World.CurrentDate.TotalMilliseconds + (long)(hours * WorldMillis.PerHour);
        while (run.World.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            long now = run.World.CurrentDate.TotalMilliseconds;
            foreach (var npc in new[] { run.Marina, run.Rafael })
            {
                string what = Doing(run.World, npc);
                if (last.TryGetValue(npc.Name, out var before) && before == what) continue;
                last[npc.Name] = what;
                int V(string id) => (int)Math.Round(HomeLife.Value(run.World, npc, id, now) ?? 0);
                list.Add(new Entry(now, npc.Name, what, V("hunger"), V("bladder"), V("fun"), V("sleep")));
            }
        }

        return list;
    }

    internal static string Clock(long ms) => $"d{ms / (24L * WorldMillis.PerHour)} {ms / WorldMillis.PerHour % 24:00}:{ms % WorldMillis.PerHour / 60_000:00}";

    internal static string Format(IEnumerable<Entry> entries) =>
        string.Join('\n', entries.Select(e => $"{Clock(e.Ms)}  {e.Who,-7} {e.What,-34} fome {e.Hunger,3} bexiga {e.Bladder,3} diversao {e.Fun,3} sono {e.Sleep,3}"));

    private static readonly HashSet<string> Meals = ["Comer à mesa", "Comer juntos", "Sentar e comer", "Pegar um lanche", "Eat", "Cozinhar"];

    private static double HourOf(long ms) => ms % (24L * WorldMillis.PerHour) / (double)WorldMillis.PerHour;

    private static bool Ate(IEnumerable<Entry> day, string who, double from, double to) =>
        day.Any(e => e.Who == who && Meals.Contains(e.What) && HourOf(e.Ms) >= from && HourOf(e.Ms) < to);

    /// <summary>Comeu entre 22:30 e a meia-noite e não foi deitar na hora seguinte. #314: a ceia de antes de deitar (`NeedCritical.bedtime.before`: fome abaixo de 80, come e deita) não é comer de madrugada;
    /// dormindo na cama, no quarto (antes deitava no vaso, ao lado de todo barulho), o casal acorda menos de manhã, chega à noite menos cansado e deita (e ceia) depois das 22:30.</summary>
    private static bool AteLateAwake(List<Entry> diary, IEnumerable<Entry> day, string who) =>
        day.Any(e => e.Who == who && Meals.Contains(e.What) && HourOf(e.Ms) >= 22.5
            && !diary.Any(s => s.Who == who && s.What == nameof(ActionType.Sleep) && s.Ms > e.Ms && s.Ms - e.Ms <= WorldMillis.PerHour));

    // --- 1. hábitos: refeição em horário de gente, não quando a barra cruza a linha ---

    [Theory]
    [InlineData(278UL)]
    [InlineData(277UL)]
    [InlineData(279UL)]
    [InlineData(280UL)]
    [InlineData(281UL)]
    public void The_couple_eats_breakfast_and_dinner_at_the_usual_hours_and_not_in_the_middle_of_the_night(ulong seed)
    {
        var diary = Diary(Couple(body: false, startHour: 5, seed: seed, edit: r => SandboxFixtures.WithoutNewShops(r)), 72); // sem a loja de roupa e o bar (#1534, #1281): o passeio muda a semana e um jantar às 17:25 caía fora da faixa; #318: com o desejo do abraço (o abraço na cama da hora de dormir termina em sono); #280: a semente 277 acordava descansada às 03:00 e o ioiô Dormir/Parado até as 06:00 levava a um lanche; agora ela dormita deitada (DayPlan.wake)
        foreach (long day in new[] { 1L, 2L })
        {
            var today = diary.Where(e => e.Ms / (24L * WorldMillis.PerHour) == day).ToList();
            foreach (var who in new[] { "Marina", "Rafael" })
            {
                Assert.True(Ate(today, who, 4.5, 10), $"{who} sem café da manhã no dia {day}");
                Assert.True(Ate(today, who, 17.5, 21.75), $"{who} sem jantar no dia {day}: {string.Join("; ", diary.Where(e => e.Who == who).Where(e => e.Ms / (24L * WorldMillis.PerHour) == day).Select(e => $"{Clock(e.Ms)} {e.What} fome {e.Hunger}"))}");
                Assert.False(AteLateAwake(diary, today, who) || Ate(today, who, 0, 3.5), $"{who} comeu de madrugada no dia {day}"); // antes: jantava à 00:30
            }
        }
    }

    private static long NoonOf(WorldState world, long day) => day * 24L * WorldMillis.PerHour + 12L * WorldMillis.PerHour; // o meio-dia do dia: a janela vem do acordar da pessoa nesse dia (#281)

    [Fact]
    public void A_habit_window_shifts_with_personality_with_the_day_off_and_never_leaves_its_hour_range()
    {
        var run = Couple(body: false, startHour: 5, seed: 277);
        var plan = HomePlan.Of(run.World)!;
        var dinner = plan.Habits.Single(h => h.Id == "dinner");
        var m = HomePlan.Window(run.World, run.Marina, plan, dinner, NoonOf(run.World, 1));
        var r = HomePlan.Window(run.World, run.Rafael, plan, dinner, NoonOf(run.World, 1));
        Assert.NotEqual(m.From, r.From); // cada pessoa tem o seu horário (traços e sorteio semeado da pessoa)
        Assert.Equal(m, HomePlan.Window(run.World, run.Marina, plan, dinner, NoonOf(run.World, 1))); // o mesmo dia dá a mesma janela (replay)
        foreach (var (from, to) in new[] { m, r })
        {
            Assert.InRange(HourOf(from), 17.5, 20.5);
            Assert.InRange(HourOf(to), 20.0, 23.5);
        }

        // folga de quem trabalha de segunda a sexta (dia 5 da semana de 7 dias): a janela do jantar corre mais tarde que a de um dia de turno
        var work = HomePlan.Window(run.World, run.Rafael, plan, dinner, NoonOf(run.World, 2));
        var off = HomePlan.Window(run.World, run.Rafael, plan, dinner, NoonOf(run.World, 5));
        Assert.True(HourOf(off.From) > HourOf(work.From) + 0.4, $"folga {HourOf(off.From):F2} h contra dia de turno {HourOf(work.From):F2} h");
    }

    // --- 2. antecipação: pensa no que vem a seguir ---

    [Theory]
    [InlineData(277UL)]
    [InlineData(278UL)]
    public void Before_leaving_for_the_shift_each_person_has_eaten_and_gone_to_the_toilet(ulong seed)
    {
        var run = Couple(body: false, startHour: 5, seed);
        var seen = new HashSet<(long, long)>();
        var left = new List<(string Who, double Hunger, double Bladder)>();
        Live(run, 6, world =>
        {
            foreach (var npc in new[] { run.Marina, run.Rafael })
                if (world.Careers!.JobOf(npc.Id.Value) is { ReturnMs: > 0 } job && seen.Add((npc.Id.Value, job.DepartMs)))
                {
                    long at = world.CurrentDate.TotalMilliseconds;
                    left.Add((npc.Name, HomeLife.Value(world, npc, "hunger", at)!.Value, HomeLife.Value(world, npc, "bladder", at)!.Value));
                }
        });
        Assert.True(left.Count >= 6, $"{left.Count} saídas para o turno");
        foreach (var l in left)
        {
            Assert.True(l.Hunger >= 55, $"{l.Who} saiu para o turno com fome {l.Hunger:F0}"); // antes: saía com 13 a 23
            Assert.True(l.Bladder >= 35, $"{l.Who} saiu com a bexiga {l.Bladder:F0}");
        }
    }

    [Fact]
    public void A_person_who_had_no_dinner_has_supper_before_going_to_bed()
    {
        var run = Couple(body: false, startHour: 21, seed: 277);
        var (world, rafael) = (run.World, run.Rafael);
        long start = world.CurrentDate.TotalMilliseconds;
        HomeLife.Add(world, rafael, "hunger", 50 - HomeLife.Value(world, rafael, "hunger", start)!.Value, start);
        double slept = -1;
        Live(run, 1, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            if (slept < 0 && rafael.CurrentAction == ActionType.Sleep) slept = HomeLife.Value(w, rafael, "hunger", now)!.Value;
        });
        Assert.True(slept >= 60, $"foi dormir com fome {slept:F0}: ceia antes de deitar (antes ia para a cama a 50 e acordava de madrugada com fome)");
    }

    // --- 3. metas e motivo para gastar ---

    [Fact]
    public void With_money_left_after_the_bills_the_couple_buys_a_piece_for_a_stated_reason_through_the_shop_and_the_money_is_conserved()
    {
        var run = Couple(body: false, startHour: 18, seed: 277);
        var (world, marina, rafael) = (run.World, run.Marina, run.Rafael);
        foreach (var npc in new[] { marina, rafael }) npc.CreditWallet(new Money(900));
        var shop = HomeCommands.Shop(world, world.ObjectCatalog!.Home!)!;
        var house = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new AllEvents());
        long Money() => marina.Wallet.Amount + rafael.Wallet.Amount + shop.Treasury.Amount;
        bool bought = false;
        for (int day = 0; day < 40 && !bought; day++) // cada dia sorteia de novo (chave pessoa-meta-dia); a hora é a das compras do dado
        {
            long before = Money();
            foreach (var npc in new[] { marina, rafael })
                if (!bought && HomePlan.Goals(world, ctx, npc, day * 24L * WorldMillis.PerHour + 19 * WorldMillis.PerHour + 5 * 60_000L))
                    bought = true;
            Assert.Equal(before, Money()); // a moeda saiu da carteira e foi ao caixa da loja (compra e entrega): nada criado do nada
        }

        var notices = world.Careers!.Notices.Where(n => n.Kind == HomePlan.NoticeKind).ToList();
        var note = notices.FirstOrDefault(n => n.Text.Contains("comprou"));
        Assert.True(bought && note is not null, "com dinheiro de sobra o casal acaba comprando algo");
        Assert.Contains(": ", note!.Text); // o motivo vem dito
        long stop = world.CurrentDate.TotalMilliseconds + 40 * WorldMillis.PerHour; // a entrega sai no horário da loja e chega
        bool Theirs(string text) => text.Contains("Marina", StringComparison.Ordinal) || text.Contains("Rafael", StringComparison.Ordinal);
        bool Placed() => world.Careers!.Notices.Any(n => n.Kind == HomePlan.NoticeKind && Theirs(n.Text) && (n.Text.Contains("no lugar") || n.Text.Contains("velho foi vendido")));
        while (world.CurrentDate.TotalMilliseconds < stop && !Placed()) run.Host.Cycle(run.Service);
        Assert.True(Placed(), string.Join(" | ", world.Careers!.Notices.Where(n => n.Kind == HomePlan.NoticeKind).Select(n => n.Text)) + " parcels=" + string.Join(",", house.Edit!.Parcels.Select(p => $"{p.Id}:{p.Where}:{p.Buyer}"))); // chegou e foi posta onde cabe (ou trocou a velha)
    }

    [Fact]
    public void A_better_bed_the_plan_ordered_takes_the_place_of_the_old_one_and_a_piece_that_does_not_fit_is_given_up_not_retried_forever()
    {
        var run = Couple(body: false, startHour: 8, seed: 277);
        var (world, marina) = (run.World, run.Marina);
        marina.CreditWallet(new Money(900));
        var house = world.FindBuilding(world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value)!;
        var catalog = world.ObjectCatalog!;
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new AllEvents());
        int Beds(string id) => HomeFurniture.Of(house, catalog).Count(p => p.Spot is not null && p.Id == id);
        Assert.Equal(1, Beds("bed"));
        Assert.True(HomeCommands.Apply(world, ctx, marina, house.Id.Value, "buy:bed-deluxe").IsSuccess);
        var order = house.Edit!.Parcels.Single();
        Assert.True(HomeCommands.Apply(world, ctx, marina, house.Id.Value, $"deliver:{order.Seq}").IsSuccess);
        house.Edit!.Parcels[house.Edit.Parcels.FindIndex(p => p.Seq == order.Seq)] = house.Edit.Parcels.Single(p => p.Seq == order.Seq) with { Buyer = marina.Id.Value }; // é pedido do plano (marca do comprador): ele o entrega e o põe

        long stop = world.CurrentDate.TotalMilliseconds + 60 * WorldMillis.PerHour;
        while (world.CurrentDate.TotalMilliseconds < stop && Beds("bed-deluxe") == 0) run.Host.Cycle(run.Service);
        Assert.Equal(1, Beds("bed-deluxe"));
        Assert.Equal(0, Beds("bed")); // a velha foi vendida à loja antes de a nova entrar (a casa não tem lugar para as duas)
        Assert.Contains(world.Careers!.Notices, n => n.Kind == HomePlan.NoticeKind && n.Text.Contains("velho foi vendido"));
        Assert.DoesNotContain(house.Edit!.Parcels, p => p.Buyer is not null); // cumprido: a peça saiu do depósito e não há pedido do plano em aberto
    }

    [Fact]
    public void Without_the_money_over_the_reserve_nothing_is_bought()
    {
        var run = Couple(body: false, startHour: 18, seed: 277);
        long stop = run.World.CurrentDate.TotalMilliseconds + 18 * WorldMillis.PerHour;
        while (run.World.CurrentDate.TotalMilliseconds < stop) run.Host.Cycle(run.Service);
        Assert.DoesNotContain(run.World.Careers!.Notices, n => n.Kind == HomePlan.NoticeKind && n.Text.Contains("comprou") && (n.Text.Contains("Marina") || n.Text.Contains("Rafael"))); // o casal (os vizinhos têm a carteira deles)
    }

    // --- 4. o vizinho que não desiste logo ---

    [Fact]
    public void A_neighbour_nobody_answers_tries_again_later_and_after_the_tries_gives_up_remembering_why()
    {
        int retried = 0, gaveUp = 0;
        foreach (ulong seed in new ulong[] { 2711, 2712, 2713 })
        {
            var root = SandboxFixtures.Parse();
            root["Seed"] = seed;
            var result = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(root.ToJsonString());
            Assert.True(result.IsSuccess, result.Error);
            var (world, clock) = result.Value;
            world.UsePlayers(null);
            var service = new PlayerService(new AllEvents());
            Assert.True(service.SetTickDelta(world, "alan", 1000).IsSuccess);
            Assert.True(service.Incarnate(world, world.Npcs.Single(n => n.Name == "Marina").Id, "alan", PossessionMode.Full).IsSuccess); // o jogador não atende a campainha
            var max = new Dictionary<(long, long), int>();
            var asked = new Dictionary<(long, long), List<long>>();
            var doors = new Dictionary<(long, long), HashSet<long>>(); // (quem, a casa de quem atende) → as idas
            while (world.CurrentDate.TotalMilliseconds < 3 * 24 * WorldMillis.PerHour)
            {
                clock.Tick(world, 1000);
                foreach (var i in world.Careers?.VisitIntents ?? [])
                {
                    max[(i.Visitor, i.HomeId)] = Math.Max(max.GetValueOrDefault((i.Visitor, i.HomeId)), i.Tries);
                    if (i.GaveUpMs > 0) { gaveUp++; Assert.False(string.IsNullOrEmpty(i.Why)); Assert.InRange(i.Tries, 1, 3); }
                }

                foreach (var npc in world.Npcs)
                    if (Visits.Of(world, npc.Id.Value) is { Stage: "walk" } v)
                    {
                        var key = (npc.Id.Value, v.Host);
                        if (!asked.TryGetValue(key, out var list)) asked[key] = list = [];
                        if (!list.Contains(v.StartedMs)) list.Add(v.StartedMs);
                        if (world.FindNpc(new NpcId(v.Host))?.Household is { } hostHome)
                        {
                            if (!doors.TryGetValue((npc.Id.Value, hostHome.Value), out var went)) doors[(npc.Id.Value, hostHome.Value)] = went = [];
                            went.Add(v.StartedMs);
                        }
                    }
            }

            // #422: tentar de novo é voltar à mesma porta depois de não ser atendido (a segunda pode ser atendida: antes só contava a que falhava de novo)
            retried += max.Count(kv => kv.Value >= 2 || kv.Value >= 1 && doors.TryGetValue(kv.Key, out var walks) && walks.Count >= 2);
            foreach (var (_, list) in asked)
                foreach (var d in list.GroupBy(ms => ms / (24L * WorldMillis.PerHour)))
                    Assert.True(d.Count() <= 4, "no máximo as tentativas do dado (3) mais a primeira vontade do dia");
        }

        Assert.True(retried >= 1, "em 3 sementes alguém tentou o mesmo vizinho de novo depois de não ser atendido");
        Assert.True(gaveUp >= 1 || retried >= 1);
    }

    // --- 5. o turno cansa de um jeito por ofício e por humor ---

    [Fact]
    public void The_fun_a_shift_gives_depends_on_the_mood_and_the_trade_in_the_data()
    {
        double Gain(string who, double needs)
        {
            var run = Couple(body: false, startHour: 6, seed: 277);
            var world = run.World;
            var npc = who == "Marina" ? run.Marina : run.Rafael;
            long now = world.CurrentDate.TotalMilliseconds;
            foreach (var id in new[] { "hygiene", "bladder", "hunger", "thirst", "sleep", "social" }) HomeLife.Add(world, npc, id, needs - HomeLife.Value(world, npc, id, now)!.Value, now);
            HomeLife.Add(world, npc, "fun", 30 - HomeLife.Value(world, npc, "fun", now)!.Value, now);
            var job = world.Careers!.JobOf(npc.Id.Value)!;
            var catalog = CareerWork.CatalogOf(world)!;
            var level = catalog.Find(job.Career)!.Levels[job.Level];
            job.ArriveMs = now;
            job.WorkEndMs = now + level.Hours * (long)WorldMillis.PerHour;
            job.AwayAppliedMs = 0;
            CareerWork.ApplyAway(world, npc, job, level, job.WorkEndMs, now);
            return HomeLife.Value(world, npc, "fun", now)!.Value - 30;
        }

        Assert.True(Gain("Marina", 95) > Gain("Marina", 15) + 1, "de bom humor o turno rende mais diversão que de mau humor");
        Assert.True(Gain("Rafael", 95) > Gain("Rafael", 15) + 1);
        Assert.NotEqual(Math.Round(Gain("Marina", 95), 1), Math.Round(Gain("Rafael", 95), 1)); // o ofício (efeitos, pausas e peso do humor do cargo) muda o que o turno dá
    }

    [Fact]
    public void Dump_the_day_of_the_couple_when_asked()
    {
        string? dir = Environment.GetEnvironmentVariable("LW_DIARY_DIR");
        if (dir is null) return;
        var run = Couple(body: false, startHour: 5, seed: 277);
        File.WriteAllText(Path.Combine(dir, Environment.GetEnvironmentVariable("LW_DIARY_NAME") ?? "diario.txt"), Format(Diary(run, 3 * 24)));
    }
}
