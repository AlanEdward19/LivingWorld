using System.Text.Json.Nodes;
using LivingWorld.Simulation.Objects;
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
        var (median, zaps, _) = Measure(275, 7, root => SandboxFixtures.WithoutPastimeSessions(root));

        Assert.True(median < 25, $"sem sessão a mediana foi {median:F0} min"); // é o sessionMin do dado que segura a pessoa no programa
        Assert.True(zaps > 4, $"sem sessão, {zaps:F1} trocas por pessoa e dia");
    }

    [Fact]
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
        int with = 0, without = 0;
        foreach (ulong seed in new ulong[] { 275, 1, 2 })
        {
            with += Visits(seed, root => WithoutNoiseSources(root));
            without += Visits(seed, root => WithoutNoiseSources(SandboxFixtures.WithoutPastimeSessions(root)));
        }
        Assert.True(with >= without * 0.85, $"com a sessão da TV {with} visitas em 14 dias (soma das sementes 275, 1 e 2), sem ela {without}"); // o trecho é de no máximo checkMin: a visita e a conversa seguem concorrendo no sorteio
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
