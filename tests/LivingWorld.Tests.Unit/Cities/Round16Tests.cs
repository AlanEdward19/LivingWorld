using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Cities.Playtest16Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#280 (rodada 16 do épico #246): o sono de madrugada, a porta atendida por quem está ocupado, o corpo livre que come com o cônjuge e os P2 do 14º teste de jogo.</summary>
public class Round16Tests
{
    // --- P1.3: o corpo sob livre-arbítrio espera/junta-se ao cônjuge na refeição ---

    [Fact]
    public void A_body_under_free_will_joins_the_spouse_who_just_sat_down_to_dinner_before_its_own_window_but_a_commanded_body_does_not()
    {
        var run = Couple(body: true, 7, 275);
        var (world, plan) = (run.World, HomePlan.Of(run.World)!);
        var dinner = plan.Habits.Single(h => h.Id == "dinner");
        int joined = 0;
        Measure(run, 5, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            var (from, to) = HomePlan.Window(w, run.Marina, plan, dinner, now);
            long day = HomePlan.WindowDay(w, (from, to));
            if (now % (5 * 60_000L) != 0 || now >= from || now < from - dinner.JoinEarlyMin * 60_000L + 60_000L || !BothHome(w, run.Marina, run.Rafael)) return;
            if (w.Careers!.HabitDoneOf(run.Marina.Id.Value, "dinner") is { } mine && mine.Day == day) return;
            if (w.Careers.HabitDoneOf(run.Rafael.Id.Value, "dinner") is { } his && his.Day == day) return;
            if (run.Marina.ControlledAction is not null and not ActionType.Idle) return; // só o corpo livre (sem ordem do jogador)
            w.CareersLedger().MarkHabitDone(run.Rafael.Id.Value, "dinner", day, now - 5 * 60_000L); // ele acabou de se sentar
            var free = HomePlan.PressureOn(w, run.Marina, "hunger", now);
            var before = run.Marina.ControlledAction;
            run.Marina.SetControlledAction(ActionType.Work); // uma ordem do jogador vence o plano
            var commanded = HomePlan.PressureOn(w, run.Marina, "hunger", now);
            run.Marina.SetControlledAction(before);
            w.Careers!.HabitsDone!.RemoveAll(d => d.Npc == run.Rafael.Id.Value && d.Habit == "dinner");
            Assert.Null(commanded);
            Assert.True(free is { Habit.Id: "dinner" }, "o corpo livre deveria sentir a hora da refeição junto do cônjuge");
            joined++;
        });
        Assert.True(joined >= 1, "nunca houve o casal em casa com a janela da Marina ainda fechada");
    }

    // --- P1.1: o sono de madrugada ---

    /// <summary>Por pessoa e por noite (00:00 a 07:00): as vezes em que voltou a Dormir depois de já ter acordado na mesma noite (ioiô) e as refeições/lanches feitos entre 00:00 e 04:00; mais a pior saúde e o sono às 06:00.</summary>
    internal sealed record NightStats(int ReBeds, int NightSnacks, int Nights, int MinHealth, double MeanSleepAt6, int AsleepAt3);

    internal static NightStats Nights(Run run, int days)
    {
        var world = run.World;
        long stop = world.CurrentDate.TotalMilliseconds + days * 24L * WorldMillis.PerHour;
        var last = new Dictionary<long, ActionType>();
        var wokeThisNight = new HashSet<long>();
        int reBeds = 0, snacks = 0, minHealth = 100, sleeping3 = 0, samples3 = 0;
        double sleepSum = 0; int sleepCount = 0; long lastDay = -1;
        while (world.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            long now = world.CurrentDate.TotalMilliseconds;
            long hour = now / WorldMillis.PerHour % 24, day = now / (24L * WorldMillis.PerHour);
            if (day != lastDay) { wokeThisNight.Clear(); lastDay = day; }
            foreach (var npc in world.Npcs)
            {
                if (!npc.IsAlive) continue;
                minHealth = Math.Min(minHealth, npc.Health);
                var action = npc.CurrentAction ?? ActionType.Idle;
                if (last.TryGetValue(npc.Id.Value, out var before) && before != action && day >= 1 && hour is >= 0 and < 7)
                {
                    if (before == ActionType.Sleep && !(world.Careers?.RhythmOf(npc.Id.Value) is { InterruptedMs: > 0 } pr && now - pr.InterruptedMs < 10 * 60_000L)) { wokeThisNight.Add(npc.Id.Value); } // #318: o barulho que acordou (a volta à cama dele é a regra `backToBedMin`, outro teste) não é o acordar descansado

                    else if (action == ActionType.Sleep && wokeThisNight.Contains(npc.Id.Value)) reBeds++;
                    if (action == ActionType.Eat && hour < 4) snacks++;
                }

                if (npc.BodyTask is { Use: "toilet" }) wokeThisNight.Remove(npc.Id.Value); // #318: levantar para o vaso de madrugada e voltar para a cama é a ida ao banheiro, não o ioiô do descansado (com o casal deitando às 21h30 em vez das 23 h, a bexiga chega ao vaso antes do amanhecer)

                if (last.TryGetValue(npc.Id.Value, out var prev) && prev == ActionType.Sleep && action != ActionType.Sleep && day >= 1 && hour is >= 3 and < 10 && !LivingWorld.Simulation.Careers.CareerWork.IsAway(world, npc)) { sleepSum += npc.SleepAt(world.CurrentDate.TotalHours); sleepCount++; } // o sono de cada pessoa quando de fato levanta (não às 06:00 em ponto: cada um acorda na sua hora)
                last[npc.Id.Value] = action;
                // #281 (17d): a amostra é o escuro de verdade (a luz do motor: ao nascer do sol todos podem estar de pé). Só fica de fora quem vive a noite como o dia dele, pelo PRÓPRIO acordar: o último acordar dele veio depois do acordar mais tarde de uma manhã (#284: das regras, `LatestMorningWakeMs`; o vigia na folga acorda à tarde). Quem dorme entra sempre; quem está de pé e acordou de manhã (a Helena acordada pelo barulho dele) entra e conta como fora da cama.
                if (LivingWorld.Simulation.Careers.CareerWork.IsAway(world, npc)) continue; // #281: quem está no turno da noite não está em casa, nem deitado nem de pé: fora da amostra (a casa dele, a mulher deitada, entra)
                if (day >= 1 && hour == 3 && now % WorldMillis.PerHour < 5 * 60_000L && LivingWorld.Simulation.Objects.HomeTending.IsDarkAt(world, now) && (action == ActionType.Sleep || world.Careers?.RhythmOf(npc.Id.Value) is not { Asleep: false, WokeMs: > 0 } own || own.WokeMs <= LatestMorningWakeMs(world, now))) { samples3++; if (action == ActionType.Sleep) sleeping3++; }
            }
        }

        return new NightStats(reBeds, snacks, (int)Math.Max(1, days - 1), minHealth, sleepCount == 0 ? 0 : sleepSum / sleepCount, samples3 == 0 ? 0 : 100 * sleeping3 / samples3);
    }

    /// <summary>#284: o acordar mais tarde de um dia que começa de manhã, das regras do ritmo: o nascer do sol do dia anterior à amostra (a luz do motor) mais <c>afterSunriseMin</c> e o maior desvio que o hábito aprende (<c>maxLearnMin</c>).
    /// Quem acordou depois disso vive a noite como o dia (antes: um corte fixo de 15 h).</summary>
    private static long LatestMorningWakeMs(WorldState world, long now)
    {
        var r = LivingWorld.Simulation.Objects.Rhythm.Rules(world)!;
        long day = now / (world.Calendar.HoursPerDay * (long)WorldMillis.PerHour) - 1;
        return LivingWorld.Simulation.Objects.Rhythm.SunriseMs(world, r, day) + (long)((r.AfterSunriseMin + r.MaxLearnMin) * 60_000);
    }

    /// <summary>O plano do catálogo com o ajuste de <paramref name="edit"/>, posto no cenário.</summary>
    private static Action<JsonObject> Plan(Action<JsonObject> edit) => root =>
    {
        var all = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!;
        var plan = JsonNode.Parse(all["DayPlan"]!.ToJsonString())!.AsObject();
        edit(plan);
        root["DayPlan"] = plan;
    };

    internal static readonly Action<JsonObject> WithoutWake = Plan(plan => plan.Remove("wake"));

    /// <summary>#314: sem o bloco `wake` e sem o barulho acordar ninguém (`noise.thresholdDb` 120): a medida da noite da cama, sem o cônjuge acordado lavando a louça ao lado do quarto.</summary>
    internal static readonly Action<JsonObject> WithoutWakeOrNoise = Plan(plan =>
    {
        plan.Remove("wake");
        plan["rhythm"]!["noise"]!["thresholdDb"] = 120;
    });

    /// <summary>#281: o controle do ioiô. O ioiô de antes vinha da faixa de sono da rotina (mandava de volta à cama a cada 10 min); ela saiu, e agora só a cama sem histerese o recria: sem o bloco `wake` e com a linha em 100 e o teto
    /// (`neverAbove`) em 100, qualquer ponto abaixo do cheio manda deitar. O dado de hoje tem a histerese (`neverAbove` 72, `reBedBelow` 88), que é o que o teste protege.</summary>
    private static readonly Action<JsonObject> YoYoControl = Plan(plan =>
    {
        plan.Remove("wake");
        plan["rhythm"]!["bed"]!["line"] = 100;
        plan["rhythm"]!["bed"]!["neverAbove"] = 100;
    });

    private static readonly Action<JsonObject> GetsUp = Plan(plan => plan["wake"]!["dozeWithinMin"] = 0);

    [Theory]
    [InlineData(277UL)]
    [InlineData(279UL)]
    public void A_person_who_wakes_rested_before_dawn_stays_in_bed_or_gets_up_but_never_flips_between_sleep_and_idle_every_ten_minutes(ulong seed)
    {
        var yoYo = Nights(Couple(body: false, startHour: 5, seed: seed, edit: YoYoControl), 8); // o controle (SINTÉTICO, não um mundo que já existiu: tira a histerese do dado para provar que o teste enxerga o ioiô): sem o bloco `wake` e sem histerese na cama, o ioiô do 14º teste
        var dozes = Nights(Couple(body: false, startHour: 5, seed: seed), 8); // o dado de hoje: deitada até a hora de levantar, no escuro
        var gets = Nights(Couple(body: false, startHour: 5, seed: seed, edit: GetsUp), 8); // outra decisão do mesmo dado: sem tempo de cochilo ela se levanta quieta
        Assert.True(yoYo.ReBeds >= 100, $"o controle deveria mostrar o ioiô ({yoYo.ReBeds} voltas à cama)");
        Assert.True(dozes.ReBeds <= 7 && gets.ReBeds <= 25, // quem se levanta pode se cansar de verdade (sono abaixo do dado) horas depois e voltar à cama uma vez: não é o ioiô de 10 em 10 minutos
             $"voltas à cama: dormitando {dozes.ReBeds}, levantando {gets.ReBeds} (controle {yoYo.ReBeds})");
        Assert.Equal(0, dozes.NightSnacks); // ninguém sai da cama para o lanche das 03:00
        Assert.True(dozes.AsleepAt3 == 100, $"de madrugada todos seguem deitados: {dozes.AsleepAt3}%");
        Assert.True(gets.AsleepAt3 < dozes.AsleepAt3, "o outro ramo do dado levanta quem acordou descansado antes das 03:00");
        Assert.True(dozes.MeanSleepAt6 >= 95 && dozes.MeanSleepAt6 >= yoYo.MeanSleepAt6 - 3, $"ao levantar ninguém levanta cansado (o controle sobe a cama de 10 em 10 min, a pessoa dormitando fica ~1 ponto abaixo): {dozes.MeanSleepAt6:F1} contra {yoYo.MeanSleepAt6:F1}");
        Assert.True(dozes.MinHealth >= yoYo.MinHealth, $"a saúde não piora: {dozes.MinHealth} contra {yoYo.MinHealth}");
    }

    /// <summary>#359: a semente 279 até a madrugada do 6º dia, quando o comerciante que mora só (Seu Joaquim) dorme quase descansado com a companhia baixa; com <paramref name="hourCame"/>, a hora de levantar dele já passou
    /// (o hábito aprendido puxa o acordar para antes das 01:45). Devolve as amostras de 5 min, até as 04:00, em que ele "conversa" na casa escura sem ninguém.</summary>
    private static int LonelyTalksBeforeDawn(bool hourCame)
    {
        var run = Couple(body: false, startHour: 5, seed: 279);
        var world = run.World;
        long day = 24L * WorldMillis.PerHour, at = 6 * day + 105 * 60_000L;
        while (world.CurrentDate.TotalMilliseconds < at) run.Host.Cycle(run.Service);
        var joaquim = world.Npcs.Single(n => n.Name == "Seu Joaquim");
        long now = world.CurrentDate.TotalMilliseconds;
        Assert.Equal(ActionType.Sleep, joaquim.CurrentAction);
        // #361: a companhia baixa é a premissa, por construção (18, a da trajetória antes das camadas): com o agasalho seguindo a porta, Dona Lúcia passa perto no dia 0 e ele conversa com ela no dia 5
        HomeLife.Add(world, joaquim, "social", 18 - (HomeLife.Value(world, joaquim, "social", now) ?? 18), now);
        Assert.True(HomeLife.Value(world, joaquim, "social", now) < 30, "a companhia dele deveria estar baixa");
        // #498: o descanso também é premissa por construção: no mundo com a marcenaria e o chamado de fora a noite dele mudou e às 01:45 do dia 6 ele dormia com o sono em 42 (não acorda descansado);
        // a premissa da cena é a de acordar descansado no escuro, então o sono vem cheio, como a companhia vem baixa
        joaquim.SetSleep(100, now / WorldMillis.PerHour);
        if (hourCame) world.Careers!.RhythmOf(joaquim.Id.Value)!.WakeShiftMin -= 4 * 60;
        int talks = 0;
        while (world.CurrentDate.TotalMilliseconds < 6 * day + 4 * WorldMillis.PerHour)
        {
            run.Host.Cycle(run.Service);
            if (joaquim.CurrentAction == ActionType.Socialize && HomeTending.IsDarkAt(world, world.CurrentDate.TotalMilliseconds)) talks++;
        }

        return talks;
    }

    /// <summary>#359: quem mora só e acorda descansado no escuro, antes e perto da hora dele, com a companhia baixa, segue dormitando: não sai da cama às 01:50 para "conversar" sozinho até as 04:00. Controle: o mesmo homem na
    /// mesma madrugada com a hora dele já passada se levanta, e a companhia baixa o põe a "conversar" sozinho (o teste enxerga a conversa sozinho; o que a segura é o cochilo).</summary>
    [Trait("Speed", "Slow")]
    [Fact]
    public void Who_wakes_rested_and_lonely_in_the_dark_before_the_own_hour_dozes_instead_of_talking_alone()
    {
        Assert.Equal(0, LonelyTalksBeforeDawn(hourCame: false));
        Assert.True(LonelyTalksBeforeDawn(hourCame: true) > 0, "com a hora dele passada, o controle deveria mostrar a conversa sozinho");
    }

    /// <summary>Medida emparelhada para o AD-254 (<c>LW_ROUND16_MEASURE=1</c>): o mesmo mundo com e sem o bloco `wake`, 5 sementes, 8 dias.</summary>
    [Fact]
    public void Measure_the_nights_with_and_without_the_wake_block()
    {
        if (Environment.GetEnvironmentVariable("LW_ROUND16_MEASURE") != "1") return;
        foreach (ulong seed in new ulong[] { 277, 278, 279, 280, 281 })
            foreach (var (name, edit) in new (string, Action<JsonObject>?)[] { ("antes", WithoutWake), ("depois", null) })
            {
                var stats = Nights(Couple(body: false, startHour: 5, seed: seed, edit: edit), 8);
                Console.WriteLine($"MEASURE {name} seed={seed} voltasACama={stats.ReBeds} lanchesDeMadrugada={stats.NightSnacks} noites={stats.Nights} saudeMinima={stats.MinHealth} sonoAs06={stats.MeanSleepAt6:F1} deitadosAs03={stats.AsleepAt3}%");
            }
    }

    private static readonly Action<JsonObject> LongPrep = Plan(plan => plan["wake"]!["prepMin"] = 150);

    /// <summary>A hora de levantar da pessoa é a do compromisso dela: antes dela dormita; depois (descansou tarde) levanta já, sem voltar à faixa da rotina.</summary>
    [Fact]
    public void A_person_rested_after_the_own_wake_time_gets_up_now_and_before_it_dozes_until_the_sunrise_at_the_latest()
    {
        var run = Couple(body: false, startHour: 3, seed: 279, edit: LongPrep); // saída do turno 150 min depois da hora de levantar da rotina: a dela vem antes da faixa
        var (world, marina) = (run.World, run.Marina);
        long now = world.CurrentDate.TotalMilliseconds;
        var shift = HomePlan.NextCommitment(world, marina, now)!.Value;
        long own = shift.Leave - 150 * 60_000L, slot = Rhythm.WakeTargetMs(world, marina, now);
        Assert.True(own < slot, "o ajuste põe o compromisso antes do fim da faixa");
        long before = own - 10 * 60_000L, after = own + 10 * 60_000L;
        Assert.True(HomeTending.IsDarkAt(world, after), "ainda é escuro depois da hora dela: só a hora dela a levanta");
        Assert.Equal(own, RestedWake.DozeUntilMs(world, marina, before)); // antes da hora: dormita até ela (o nascer do sol vem depois)
        Assert.Equal(0, RestedWake.DozeUntilMs(world, marina, after)); // depois: levanta já (antes: voltava à faixa e ficava deitada até a saída)
        Assert.False(RestedWake.StaysInBed(world, marina, after));
    }

    /// <summary>O nascer do sol também levanta quem dormita (a luz do motor), sem esperar a hora da faixa: o fim da cama é o mais cedo dos dois.</summary>
    [Fact]
    public void The_sunrise_ends_the_doze_before_the_routine_wake_time()
    {
        var run = Couple(body: false, startHour: 3, seed: 279);
        var (world, marina) = (run.World, run.Marina);
        long now = world.CurrentDate.TotalMilliseconds;
        long sunrise = HomeTending.NextSunriseMs(world, now)!.Value, slot = Rhythm.WakeTargetMs(world, marina, now);
        Assert.True(sunrise < slot, "nesta época o sol nasce antes do acordar esperado dela (ritmo)");
        Assert.False(HomeTending.IsDarkAt(world, sunrise));
        Assert.True(HomeTending.IsDarkAt(world, sunrise - 1));
        Assert.Equal(sunrise, RestedWake.DozeUntilMs(world, marina, sunrise - 20 * 60_000L)); // dormita até o sol, não até a faixa
        Assert.Equal(0, RestedWake.DozeUntilMs(world, marina, sunrise)); // já de dia: levanta
    }

    private static bool BothHome(WorldState world, Npc a, Npc b) =>
        CriticalNeeds.AtHomeNow(world, a) && CriticalNeeds.AtHomeNow(world, b) && a.CurrentAction != ActionType.Sleep && b.CurrentAction != ActionType.Sleep;
}
