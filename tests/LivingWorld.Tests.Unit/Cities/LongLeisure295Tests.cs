using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#295: o lazer em casa era picado (sofá e TV trocados a cada 5–25 min: a TV acabava quando a diversão enchia e a tarde livre sorteava de novo a cada 10 min).
/// O passatempo do dado ganha <c>sessionMin</c>: quem escolhe a TV fica no programa um tempo sorteado, em trechos do catálogo; refeição, cama, turno e necessidade vêm antes entre um trecho e outro.</summary>
public class LongLeisure295Tests
{
    private static readonly HashSet<string> Leisure = ["watch", "relax", "read", "browse"];

    /// <summary>O passo acelerado do laço (5 min): entre dois trechos da mesma sessão o corpo fica livre no máximo um passo.</summary>
    private const long SameSessionGapMs = 6 * 60_000L;

    /// <summary>Anda <paramref name="days"/> dias do casal sem ninguém conduzindo e mede o lazer por vontade (sofá, TV, estante, computador) de todos: a duração de cada sessão (trechos do mesmo uso a até um passo de distância
    /// contam como uma) e as trocas de um lazer para outro em até um passo (zapear), por pessoa e dia.</summary>
    private static (double MedianMin, double ZapsPerPersonDay, double HoursPerPersonDay) Measure(ulong seed, int days, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var open = new Dictionary<long, (string Use, long Start, long Last)>();
        var lastEnd = new Dictionary<long, (string Use, long At)>();
        var sessions = new List<double>();
        int zaps = 0;
        Live(run, days, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive) continue;
                string? use = n.BodyTask is { Use: { } u, Doing: true, Partner: 0, Auto: true } && Leisure.Contains(u) ? u : null;
                if (open.TryGetValue(n.Id.Value, out var o))
                {
                    if (use == o.Use) { open[n.Id.Value] = o with { Last = now }; continue; }
                    if (use is null && now - o.Last <= SameSessionGapMs) continue;
                    sessions.Add((o.Last - o.Start) / 60_000.0);
                    lastEnd[n.Id.Value] = (o.Use, o.Last);
                    open.Remove(n.Id.Value);
                }

                if (use is null) continue;
                if (lastEnd.TryGetValue(n.Id.Value, out var end) && end.Use != use && now - end.At <= SameSessionGapMs) zaps++;
                open[n.Id.Value] = (use, now, now);
            }
        });
        int people = run.World.Npcs.Count(n => n.IsAlive);
        sessions.Sort();
        Assert.True(sessions.Count > 20, $"só {sessions.Count} sessões de lazer");
        return (sessions[sessions.Count / 2], zaps / (double)(people * days), sessions.Sum() / 60 / (people * days));
    }

    [Fact]
    public void Someone_who_sits_down_to_watch_tv_stays_for_the_show_instead_of_zapping_between_sofa_and_tv()
    {
        var (median, zaps, hours) = Measure(275, 7);

        Assert.True(median >= 30, $"a sessão de lazer mediana durou {median:F0} min"); // antes: 15 min (a TV, 10)
        Assert.True(zaps < 2, $"{zaps:F1} trocas de sofá para TV (e volta) em até um passo, por pessoa e dia"); // antes: ~8
        Assert.InRange(hours, 3, 9); // o tempo de lazer não muda de natureza: o que muda é a sessão
    }

    [Fact]
    public void Control_without_session_in_the_plan_the_same_days_are_zapped_in_short_pieces()
    {
        var (median, zaps, _) = Measure(275, 7, root => { SandboxFixtures.WithoutDailyCar(root); SandboxFixtures.WithoutFaith(root); SandboxFixtures.WithoutTradesman(root); SandboxFixtures.WithoutPastimeSessions(root); SandboxFixtures.RegionalWeather(root); }); // #341: o tempo das regiões de 7,5 m, a semana em que o zapear foi medido; #431: o elenco medido (o Paulo renumera as ids e a agenda de cada um)

        // #296: sem o carro, como no mundo medido: o passeio ocupa parte do que era zapear (em 96 sementes, 4,04 trocas por pessoa e dia sem ele e 3,63 com ele)
        // #305: sem a fé, como no mundo medido: a reza ocupa parte do que era zapear (em 96 sementes, 4,04 trocas por pessoa e dia sem ela e 3,79 com ela)
        Assert.True(median < 25, $"sem sessão a mediana foi {median:F0} min"); // é o sessionMin do dado que segura a pessoa no programa
        Assert.True(zaps > 4, $"sem sessão, {zaps:F1} trocas por pessoa e dia");
    }

    private const long DayMs = 24L * 3_600_000;

    /// <summary>O casal (Marina e Rafael) nos 14 dias, sem ninguém conduzindo: cada sentada de lazer por vontade (trechos do mesmo uso a até um passo de distância contam como uma, a mesma régua de <see cref="Measure"/>), a mediana delas,
    /// as sentadas por pessoa em cada dia de trabalho completo (dia 1 a 13 em que passou ao menos 1 h fora, no turno) e as horas de lazer por pessoa e dia.</summary>
    internal static (double MedianMin, List<int> PerWorkday, double HoursPerPersonDay) Sittings(ulong seed, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var couple = new[] { run.Marina, run.Rafael };
        var sittings = new Dictionary<long, List<(string Use, long Start, long End)>>();
        var open = new Dictionary<long, (string Use, long Start, long Last)>();
        var awayMs = new Dictionary<(long, long), long>();
        long prev = run.World.CurrentDate.TotalMilliseconds;
        Live(run, 14, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            foreach (var n in couple)
            {
                long id = n.Id.Value;
                if (w.Careers?.JobOf(id) is { ReturnMs: > 0 }) awayMs[(id, now / DayMs)] = awayMs.GetValueOrDefault((id, now / DayMs)) + (now - prev); // #498: fora no turno (a régua do resumo); a ida ao mercado de uma hora num domingo em casa não faz dele dia de trabalho
                string? use = n.BodyTask is { Use: { } u, Doing: true, Partner: 0, Auto: true } && Leisure.Contains(u) ? u : null;
                if (open.TryGetValue(id, out var o))
                {
                    if (use == o.Use) { open[id] = o with { Last = now }; continue; }
                    if (use is null && now - o.Last <= SameSessionGapMs) continue;
                    if (!sittings.TryGetValue(id, out var list)) sittings[id] = list = [];
                    list.Add((o.Use, o.Start, o.Last));
                    open.Remove(id);
                }

                if (use is not null) open[id] = (use, now, now);
            }

            prev = now;
        });
        var all = sittings.Values.SelectMany(l => l).Select(s => (s.End - s.Start) / 60_000.0).Order().ToList();
        var perWorkday = new List<int>();
        foreach (var n in couple)
            for (long d = 1; d <= 13; d++)
                if (awayMs.GetValueOrDefault((n.Id.Value, d)) >= 3_600_000) perWorkday.Add(sittings.GetValueOrDefault(n.Id.Value)?.Count(s => s.Start / DayMs == d) ?? 0);
        Assert.True(all.Count > 20 && perWorkday.Count >= 10, $"{all.Count} sentadas, {perWorkday.Count} dias de trabalho");
        return (all[all.Count / 2], perWorkday, all.Sum() / 60 / (couple.Length * 14));
    }

    [Fact]
    public void Over_the_couples_fourteen_days_a_working_day_has_about_four_long_leisure_sittings()
    {
        var days = new List<int>();
        foreach (var seed in new[] { 275UL, 11UL, 280UL })
        {
            var (median, perWorkday, hours) = Sittings(seed, root => { PlateOfBefore(root); SandboxFixtures.WithoutPastimes297(root); SandboxFixtures.WithoutKindLife505(root); SandboxFixtures.WithoutMealsOut349(root); }); // #349: a agenda em que a régua foi achada; o sandbox entregue é medido no teste abaixo // #505 (AD-365): sem a validade por tipo (o fresco que passa antes muda o dia das idas ao mercado e, na 275, um dia de trabalho ficou com 9 sentadas cortadas) // #297: a sentada é a da TV e do sofá; arrumar, cozinhar e sair entre dois programas não é trocar de lazer
            days.AddRange(perWorkday);

            // antes (AD-258): 4,4 a 4,9 sentadas por pessoa em dia de trabalho, até 8 num dia, mediana 40 a 45 min; agora 3,2 a 3,8, até 7, mediana 65 a 75 min (AD-296). O dia de 7 (semente 11) é
            // o sofá da noite cortado pelo jantar e pela conversa com Marina, mais dois minutos de sofá antes de sair: sentadas curtas de verdade, não a troca de lazer de antes
            Assert.True(median >= 30, $"a sentada mediana do casal durou {median:F0} min (semente {seed})");
            Assert.True(perWorkday.Max() <= 7, $"um dia de trabalho com {perWorkday.Max()} sentadas (semente {seed})");
            Assert.InRange(hours, 2, 9); // o tempo de lazer não muda de natureza: o que muda é a sentada
        }

        // #371: a média das três sementes juntas, como o controle abaixo (uma só oscila: na 11 o sofá da noite, que o passo à toa da rua cortava, passou a contar inteiro: antes da main de hoje, 4,06 na 11 e 3,63 nas três)
        Assert.True(days.Average() <= 4, $"{days.Average():F2} sentadas de lazer por pessoa em dia de trabalho [{string.Join(",", days)}]");
    }

    /// <summary>#349: a mesma régua no sandbox entregue, menos o carro da #296, em 24 sementes: a comida de fora (a marmita, o café na rua, a feira) não corta o lazer. Um dia isolado passa de 7 com ou sem ela (2 dias em
    /// 430 nos dois braços; o que corta também é igual: o banheiro, a refeição, a conversa), por isso a conta é da soma, contra o controle sem a #349, e a média tem o limite de sempre.
    /// #1027: às 24 sementes somam-se as 101 a 148, com os mesmos limites. A diferença de uma semente varia 0,41, e em 24 o limite de 0,15 fica a menos de dois erros padrão: elas deram +0,20 ± 0,06, e em 96 sementes
    /// declaradas antes de rodar (101 a 196) deram −0,03 ± 0,04 (3,48 sem a comida de fora, 3,45 com ela). Em 72 o limite fica a três erros padrão.</summary>
    [Trait("Speed", "Slow")]
    [Fact]
    public void In_the_shipped_sandbox_eating_out_does_not_cut_the_leisure_of_a_working_day()
    {
        ulong[] seeds = [275, 11, 280, .. Enumerable.Range(1, 21).Select(i => (ulong)i), .. Enumerable.Range(101, 48).Select(i => (ulong)i)];
        var shipped = new (double MedianMin, List<int> PerWorkday, double Hours)[seeds.Length];
        var control = new (double MedianMin, List<int> PerWorkday, double Hours)[seeds.Length];
        Parallel.For(0, seeds.Length * 2, i => (i % 2 == 0 ? shipped : control)[i / 2] = Sittings(seeds[i / 2], root =>
        {
            SandboxFixtures.WithoutDailyCar(root); // #296: os dois braços sem o carro (a régua é a da comida de fora); com ele, em 48 sementes, 3,42 sentadas por dia contra 3,43 e 2 dias acima de 7 em 861 nos dois
            SandboxFixtures.WithoutFaith(root); // #305: os dois braços sem a fé (a régua é a da comida de fora). Com ela, em 96 sementes, a média é 3,40 (3,48 sem) e os dias acima de 7 são 9 em 1.724 (4 em 1.725)
            if (i % 2 != 0) SandboxFixtures.WithoutMealsOut349(root);
        }));
        List<int> days = shipped.SelectMany(s => s.PerWorkday).ToList(), before = control.SelectMany(s => s.PerWorkday).ToList();
        int over = days.Count(d => d > 7), overBefore = before.Count(d => d > 7);
        string table = $"média {before.Average():F2} -> {days.Average():F2}, dias acima de 7: {overBefore} de {before.Count} -> {over} de {days.Count}, mediana {control.Average(s => s.MedianMin):F0} -> {shipped.Average(s => s.MedianMin):F0} min";

        Assert.True(days.Average() <= 4 && days.Average() <= before.Average() + 0.15, table);
        Assert.True(over * 100 <= days.Count, table); // no máximo 1 dia em 100
        Assert.True(shipped.Average(s => s.MedianMin) >= 30, table);
        Assert.All(shipped, s => Assert.InRange(s.Hours, 2, 9));
    }

    [Fact]
    public void Control_with_the_chores_cutting_the_show_and_no_settling_the_working_day_is_hopped()
    {
        var days = new[] { 275UL, 11UL, 280UL }.SelectMany(seed => Sittings(seed, root => { SandboxFixtures.WithoutDailyCar(root); SandboxFixtures.WithoutFaith(root); PlateOfBefore(root); BeforeSettling(root); }).PerWorkday).ToList(); // as três sementes juntas: uma só oscila (4,2 a 4,8); #296: sem o carro (em 96 sementes, 4,45 sem ele e 4,36 com ele; #305: sem a fé (4,41 com ela, ± 0,04))

        Assert.True(days.Average() > 4.2, $"sem afterSession e settleWeight, {days.Average():F2} sentadas por dia de trabalho"); // é o dado (o afazer espera o programa, mais um episódio pesa mais) que acomoda a pessoa
    }

    /// <summary>#362: o mundo em que a sentada foi medida, sem <c>Spoilage.items[].serves</c> (quem fica com a cadeira come a crua). A panela servida aos dois muda o que cada um come e, pelo sorteio
    /// semeado, a noite inteira da semente 11 (dia 11 de Marina: o sofá cortado por conversa, carinho, piada, elogio, banheiro, copo d'água e o jantar, oito sentadas curtas de verdade, nenhuma troca
    /// de lazer). O prato não é o que este teste mede; a panela a dois é medida em <c>ReadyMeal295Tests</c>.</summary>
    private static Action<JsonObject> PlateOfBefore => ReadyMeal295Tests.Without("serves");

    /// <summary>O plano de antes da acomodação: sem <c>settleWeight</c>, sem <c>afterSession</c> nos afazeres, com as sessões curtas de antes (TV 40–150, sofá e estante 20–60, computador 15–60) e sem o convite de #300.</summary>
    private static void BeforeSettling(JsonObject root)
    {
        var plan = root["DayPlan"] ?? JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"]!.DeepClone();
        plan["pastimes"]!.AsObject().Remove("settleWeight");
        foreach (var item in plan["pastimes"]!["items"]!.AsArray())
        {
            item!.AsObject().Remove("afterSession");
            item.AsObject().Remove("invite"); // #300: o convite para ver TV junto veio depois (o plano de antes não o tinha)
            int[]? range = item["id"]!.ToString() switch { "tv" => [40, 150], "sofa" or "read" => [20, 60], "browse" => [15, 60], _ => null };
            if (range is not null) item["sessionMin"] = new JsonArray(range[0], range[1]);
        }

        root["DayPlan"] = plan;
    }

    /// <summary>Anda o casal a partir das 15 h até a Marina estar no meio de uma sessão de TV por vontade (com o programa ainda por pelo menos meia hora); com <paramref name="partnerAround"/>, também
    /// com o Rafael acordado em casa e ao alcance dela (a situação do chamado; #443: com a fome antes do cuidado, nas sessões dos dois primeiros dias ele está no turno).</summary>
    private static Run InTheShow(ulong seed, bool partnerAround = false)
    {
        var run = Couple(body: false, 15, seed);
        long stop = run.World.CurrentDate.TotalMilliseconds + (partnerAround ? 3 : 2) * DayMs; // com o parceiro ao alcance: a primeira tarde dele em casa (nos dois primeiros dias o turno o leva na hora do programa)
        while (run.World.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            long now = run.World.CurrentDate.TotalMilliseconds;
            if (run.Marina.BodyTask is { Use: "watch", Doing: true, Auto: true } && run.World.Careers?.SessionOf(run.Marina.Id.Value) is { } s && s.UntilMs - now >= 30 * 60_000L
                && (!partnerAround || run.Rafael.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Sleep && LivingWorld.Simulation.Objects.CriticalNeeds.AtHomeNow(run.World, run.Rafael) && SocialInteractions.InSight(run.World, SocialInteractions.CatalogOf(run.World)!, run.Rafael, run.Marina))) return run;
        }

        Assert.Fail(partnerAround ? "a Marina não sentou para ver TV com o Rafael em casa em três dias" : "a Marina não sentou para ver TV em dois dias");
        return run;
    }

    /// <summary>Anda <paramref name="minutes"/> minutos do mundo e diz o que a Marina fez nesse tempo (os usos do corpo, na ordem).</summary>
    private static List<string> Next(Run run, int minutes)
    {
        var seen = new List<string>();
        long stop = run.World.CurrentDate.TotalMilliseconds + minutes * 60_000L;
        while (run.World.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            string now = run.Marina.BodyTask switch { { Use: { } u } => u, { Action: { } a } => a, _ => $"{run.Marina.CurrentAction}" };
            if (seen.Count == 0 || seen[^1] != now) seen.Add(now);
        }

        return seen;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_critical_need_cuts_the_show_within_one_piece(bool bursting)
    {
        var run = InTheShow(275);
        long now = run.World.CurrentDate.TotalMilliseconds;
        if (bursting) run.Marina.SetExtraNeed("bladder", new LazyNeed(5, now, run.Marina.ExtraNeeds!["bladder"].DecayRatePerHour)); // abaixo da linha crítica do dado (interrupt.below 12)
        else run.Marina.SetExtraNeed("bladder", new LazyNeed(100, now, run.Marina.ExtraNeeds!["bladder"].DecayRatePerHour)); // #503: o controle fixa a bexiga cheia (só ela muda entre os dois; antes dependia da tarde da semente)

        var after = Next(run, 15);

        if (bursting) Assert.Contains("toilet", after); // entre um trecho e outro (no máximo um checkMin) a necessidade vem antes do programa
        else Assert.DoesNotContain("toilet", after); // controle: sem a bexiga apertando, a mesma meia hora segue no programa
        Assert.True(after[^1] == "watch" || bursting, string.Join(" → ", after)); // controle: um copo d'água (a sede procura a 88) e volta ao mesmo programa
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_partner_calling_gets_her_up_from_the_show(bool calls)
    {
        var run = InTheShow(275, partnerAround: true);
        if (calls)
        {
            var called = SocialInteractions.Start(run.World, new TickContext(run.World, run.World.Rng, run.World.Scheduler), run.Rafael, run.Marina, "chat"); // o mesmo caminho da conversa que o parceiro puxa sozinho
            Assert.True(called.IsSuccess && called.Value!.Accepted, called.Error ?? called.Value?.Note);
        }

        Assert.Equal(!calls, run.Marina.BodyTask is { Use: "watch" }); // o passatempo por vontade cede ao parceiro na hora; controle: ninguém a chama, ela segue no programa
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_tv_does_not_cost_the_neighbours_their_visits_the_person_still_reconsiders_between_pieces()
    {
        int Visits(ulong seed, Action<JsonObject>? edit)
        {
            var run = Couple(body: false, 7, seed, edit);
            var seen = new HashSet<(long, long)>();
            Live(run, 14, w =>
            {
                foreach (var n in w.Npcs)
                    if (n.IsAlive && LivingWorld.Simulation.Objects.Visits.Of(w, n.Id.Value) is { } v) seen.Add((v.Visitor, v.StartedMs));
            });
            return seen.Count;
        }

        // #283: as fontes de barulho (porta, campainha, TV que segue tocando) mudam a trajetória dos 14 dias sem mudar a conta das visitas (275: 34 com/41 sem; 1: 40/35; 2: 38/36):
        // o teste mede a sessão da TV, então os dois braços rodam sem essas fontes, para o caos da trajetória não decidir por ele.
        // #336+#347: sem as fontes, uma semente sozinha ainda oscila ±15% para qualquer lado (sem TV/com TV em 10 sementes: 0,84 a 1,16 na 275 a 9; só #347: 0,81 na 3; só #336: 0,87 na 9),
        // com a soma estável (0,98–1,00). A conta soma os dois braços nas três sementes citadas acima, para medir a sessão e não a trajetória de uma semente
        // #341: com um tempo só no bairro as três deram 48/59, dentro da oscilação de ±15% de cada uma (~18 visitas por semente hoje, eram ~36); a conta soma as dez sementes já citadas, com o mesmo limite: 188/200 = 0,94
        // com a chegada na hora (#607); em 60 sementes 1159/1224 = 0,95, e com o tempo de antes 1154/1239 = 0,93
        int with = 0, without = 0;
        foreach (ulong seed in new ulong[] { 275, 1, 2, 3, 4, 5, 6, 7, 8, 9 })
        {
            with += Visits(seed, root => WithoutNoiseSources(root));
            without += Visits(seed, root => WithoutNoiseSources(SandboxFixtures.WithoutPastimeSessions(root)));
        }
        Assert.True(with >= without * 0.85, $"com a sessão da TV {with} visitas em 14 dias (soma das sementes 275 e 1 a 9), sem ela {without}"); // o trecho é de no máximo checkMin: a visita e a conversa seguem concorrendo no sorteio
    }

    private static JsonObject WithoutNoiseSources(JsonObject root)
    {
        var plan = root["DayPlan"] ?? JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"]!.DeepClone();
        var noise = plan["rhythm"]!["noise"]!.AsObject();
        foreach (var key in new[] { "events", "social", "continuous", "bands" }) noise.Remove(key);
        root["DayPlan"] = plan;
        return root;
    }

    [Theory]
    [InlineData("""{"id": "a", "use": "watch", "weight": 5, "sessionMin": [0, 30], "when": []}""")]
    [InlineData("""{"id": "a", "use": "watch", "weight": 5, "sessionMin": [40, 30], "when": []}""")]
    [InlineData("""{"id": "a", "use": "watch", "weight": 5, "sessionMin": [30, 600], "when": []}""")]
    [InlineData("""{"id": "a", "use": "watch", "weight": 5, "sessionMin": [30], "when": []}""")]
    [InlineData("""{"id": "a", "use": "watch", "weight": 5, "sessionMin": [30.5, 60], "when": []}""")]
    [InlineData("""{"id": "a", "kind": "talk", "weight": 5, "sessionMin": [30, 60], "when": []}""")]
    public void A_bad_session_range_is_refused_with_its_path(string item)
    {
        var node = JsonNode.Parse("{\"pastimes\": {\"checkMin\": 10, \"items\": [" + item + "]}}")!;
        var r = HomePlanLoader.Parse(node, id => id is "fun");
        Assert.False(r.IsSuccess);
        Assert.Contains("DayPlan.pastimes.items[0].sessionMin", r.Error);
    }

    [Fact]
    public void The_session_range_is_read_and_an_item_without_it_has_no_session()
    {
        var node = JsonNode.Parse("""{"pastimes": {"checkMin": 10, "items": [{"id": "tv", "use": "watch", "weight": 5, "sessionMin": [40, 150], "when": []}, {"id": "s", "use": "relax", "weight": 5, "when": []}]}}""")!;
        var r = HomePlanLoader.Parse(node, id => id is "fun");
        Assert.True(r.IsSuccess, r.Error);
        var items = r.Value!.Pastimes!.Items;
        Assert.True(items[0].HasSession);
        Assert.Equal((40, 150), (items[0].SessionMinMin, items[0].SessionMaxMin));
        Assert.False(items[1].HasSession);
    }
}
