using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#378 (AD-317): Seu Joaquim saía do turno para o largo (12,12) e ficava ~3 h sem ninguém ao alcance de uma conversa (Seu Tomás, o único perto, dentro da loja): a escolha da folga
/// valia o bloco de 6 h. Agora a pessoa usa o que sabe e o que vê (<c>Social.rules.outing</c>): chegando sem ninguém ao alcance, espera <c>aloneGiveUpMin</c> e volta para casa, e lembra o lugar
/// vazio àquela hora (a vontade de ir de novo pesa <c>emptyFactor</c>). Com gente lá, fica. Mesma regra para jogador e NPC.</summary>
public class SocialOuting378Tests
{
    /// <summary>O controle: o catálogo sem o bloco <c>outing</c>, o mundo de antes (sobre o <c>Social</c> que o cenário já tiver).</summary>
    internal static void WithoutOuting(JsonObject root)
    {
        if (root["Social"] is JsonObject already) { already["rules"]!.AsObject().Remove("outing"); return; } // o cenário já editado (o controle de outro teste): só tira o bloco
        var social = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "social.json")))!["Social"]!.DeepClone();
        social["rules"]!.AsObject().Remove("outing");
        root["Social"] = social;
    }

    private sealed record Square(double AloneHours, double LongestAloneMin, double CompanyHours);

    /// <summary>7 dias do sandbox a partir das 05:00 sem ninguém conduzindo: as horas de gente acordada no largo (a até 1 célula do centro, fora de prédio) sem ninguém ao alcance de uma conversa,
    /// a maior espera seguida de uma pessoa lá sozinha, e as horas no largo com alguém ao alcance.</summary>
    private static Square Measure(ulong seed, Action<JsonObject>? edit)
    {
        var run = Couple(body: false, 5, seed, edit);
        var world = run.World;
        var city = world.Cities.First().Location;
        double alone = 0, company = 0, longest = 0;
        var since = new Dictionary<long, long>();
        long prev = world.CurrentDate.TotalMilliseconds;
        Live(run, 7, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            double dt = (now - prev) / 60_000.0;
            prev = now;
            foreach (var n in w.Npcs)
            {
                bool there = n.IsAlive && n.CurrentAction is not (ActionType.Sleep or ActionType.Travel) && PlayerGround.InsideBuilding(w, n) is null
                    && Math.Max(Math.Abs(n.CurrentLocation.X - city.X), Math.Abs(n.CurrentLocation.Y - city.Y)) <= 1;
                bool someone = there && SocialInteractions.AnyoneInReach(w, n);
                if (there && someone) company += dt;
                if (there && !someone)
                {
                    alone += dt;
                    if (!since.ContainsKey(n.Id.Value)) since[n.Id.Value] = now;
                    longest = Math.Max(longest, (now - since[n.Id.Value]) / 60_000.0);
                }
                else since.Remove(n.Id.Value);
            }
        });
        return new Square(alone / 60, longest, company / 60);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Whoever_goes_out_to_see_people_and_finds_nobody_gives_up_and_goes_home_and_the_square_with_people_keeps_them()
    {
        var seeds = new[] { 275UL, 276UL, 277UL, 278UL, 279UL };
        // #468: a regra vale nos dois bairros; o achado (horas seguidas sozinho no largo sem a regra) é do antigo: no de hoje a espera sem a regra é mais curta, e a soma pede mais sementes (as cinco e mais trinta). #1338: com quinze a
        // soma dava 49,9% ou 50,2% conforme uma só pessoa; com 65 dá 47,2% nas duas. O teto é o mesmo, e a espera de cada um segue conferida nas quinze de sempre
        foreach (bool old in new[] { false, true })
        {
            Action<JsonObject> map = root => { if (old) SmallMaps.OldNeighborhood(root); };
            var rows = (old ? seeds : [.. seeds, .. Enumerable.Range(1, 30).Select(s => (ulong)s)]).AsParallel().AsOrdered().Select(seed => (Seed: seed, Now: Measure(seed, map), Before: Measure(seed, root => { map(root); WithoutOuting(root); }))).ToList();
            string table = (old ? "bairro antigo: " : "bairro de hoje: ") + string.Join("; ", rows.Select(r => $"{r.Seed}: sozinho {r.Before.AloneHours:F1} -> {r.Now.AloneHours:F1} h (maior espera {r.Before.LongestAloneMin:F0} -> {r.Now.LongestAloneMin:F0} min), com gente {r.Before.CompanyHours:F1} -> {r.Now.CompanyHours:F1} h"));
            if (old) Assert.True(rows.Count(r => r.Before.LongestAloneMin >= 90) >= 2, table); // o achado: sem a regra, horas seguidas no largo sem ninguém (279: Seu Joaquim)
            foreach (var r in rows.Where(r => r.Seed is <= 10 or >= 275))
                Assert.True(r.Now.LongestAloneMin <= 20 + 15, table); // a espera do dado (aloneGiveUpMin) mais a olhada seguinte; nunca as horas de antes
            Assert.True(rows.Sum(r => r.Now.AloneHours) < 0.5 * rows.Sum(r => r.Before.AloneHours), table);
        }
    }

    // ---------------------------------------------------------------- por construção

    /// <summary>Seu Joaquim (fora do turno, às 17:00) posto no largo, à toa; com <paramref name="company"/>, Marina ao lado dele, também fora de prédio: o corpo dela o jogador conduz e, sem ordem,
    /// fica onde está (a companhia não vai embora no meio da medida).</summary>
    private static (Run Run, Npc Joaquim, CellCoord Square) AtTheSquare(bool company, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: company, 17, 279, edit);
        var world = run.World;
        var joaquim = world.Npcs.Single(n => n.Name == "Seu Joaquim");
        var square = world.Cities.First().Location;
        run.Host.Cycle(run.Service); // o passo fino começa no primeiro ciclo (o acordar na hora vem dele)
        Place(world, joaquim, square);
        if (company) Place(world, run.Marina, new CellCoord(square.X + 1, square.Y));
        return (run, joaquim, square);
    }

    private static void Place(WorldState world, Npc npc, CellCoord cell)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        npc.MoveTo(cell, world.CurrentDate.TotalHours);
        npc.SetCurrentActionAtMs(ActionType.Idle, now);
        PlayerCommands.WakeNow(world, npc);
    }

    /// <summary>Anda o laço por <paramref name="minutes"/> minutos; verdadeiro se, nesse tempo, Seu Joaquim saiu do largo rumo a casa (a ida com o destino da casa, ou já nela).</summary>
    private static bool LeftForHome(Run run, Npc joaquim, int minutes)
    {
        var world = run.World;
        var home = world.FindHousehold(joaquim.Household!.Value)!.Location;
        long stop = world.CurrentDate.TotalMilliseconds + minutes * 60_000L;
        while (world.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            if (joaquim.CurrentLocation == home || joaquim.CurrentAction == ActionType.Travel && joaquim.IntentTarget == $"{home.X},{home.Y}") return true;
        }

        return false;
    }

    [Fact]
    public void Alone_on_the_square_he_waits_the_minutes_of_the_data_and_goes_home_remembering_it_empty_at_that_hour()
    {
        var (run, joaquim, square) = AtTheSquare(company: false);
        var world = run.World;
        long start = world.CurrentDate.TotalMilliseconds;
        Assert.False(SocialInteractions.AnyoneInReach(world, joaquim)); // a pré-condição: ninguém ao alcance no largo
        Assert.False(LeftForHome(run, joaquim, 15)); // ainda espera (aloneGiveUpMin 20)
        Assert.True(LeftForHome(run, joaquim, 30), "passada a espera sem ninguém, volta para casa");
        Assert.True(world.CurrentDate.TotalMilliseconds - start >= 20 * 60_000L);

        long now = world.CurrentDate.TotalMilliseconds, day = 24L * WorldMillis.PerHour;
        Assert.Equal(0.15, SocialOuting.Belief(world, joaquim, square, now + day), 3); // amanhã a essa hora o largo pesa emptyFactor
        Assert.Equal(1, SocialOuting.Belief(world, joaquim, square, now + day + 6 * WorldMillis.PerHour)); // noutra hora, não (emptyHourSpan 2)
        Assert.Equal(1, SocialOuting.Belief(world, joaquim, square, now + 8 * day)); // passada a memória (emptyMemoryHours 168), esquece
    }

    /// <summary>#410 (achado na fusão com #297/#398): com uma necessidade já além da linha de urgência (o sono a 28, como a Helena da semente 279), o despertar atrasado ia para uma hora depois e
    /// passava por cima da desistência: 70 min sozinha no largo. A desistência é um instante marcado: o despertar de quem espera sozinho não passa dela.</summary>
    [Fact]
    public void Alone_on_the_square_with_a_need_already_urgent_the_wake_still_comes_at_the_give_up()
    {
        var (run, joaquim, _) = AtTheSquare(company: false);
        var world = run.World;
        run.Host.Cycle(run.Service); // o olhar em volta: a espera sem ninguém começa
        long now = world.CurrentDate.TotalMilliseconds;
        Assert.True(SocialOuting.GiveUpDueMs(world, joaquim) is { } due && due > now, "a pré-condição: esperando sozinho no largo");
        joaquim.SetBuiltinNeedAtMs("sleep", 28, now); // a necessidade já urgente: o despertar está atrasado
        long next = LivingWorld.Simulation.Behavior.Needs.NpcWakeScheduler.ComputeNextWakeMs(joaquim, world.NeedsRules, world.ActionCatalog, now, world);
        Assert.True(next <= SocialOuting.GiveUpDueMs(world, joaquim), $"o despertar às {next / 60_000 % 1440} min, a desistência às {SocialOuting.GiveUpDueMs(world, joaquim) / 60_000 % 1440} min");
    }

    [Fact]
    public void With_someone_in_reach_on_the_square_he_does_not_give_up()
    {
        var (run, joaquim, square) = AtTheSquare(company: true);
        var world = run.World;
        Assert.True(SocialInteractions.AnyoneInReach(world, joaquim));
        long start = world.CurrentDate.TotalMilliseconds;
        HomeLife.Add(world, joaquim, "social", 40 - (HomeLife.Value(world, joaquim, "social", start) ?? 100), start); // saiu para ver gente: a companhia baixa
        int away = 0;
        long stop = world.CurrentDate.TotalMilliseconds + 40 * 60_000L;
        while (world.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            Assert.False(SocialOuting.GaveUpHere(world, joaquim));
            if (joaquim.CurrentLocation != square) away++;
        }

        Assert.Equal(0, away); // fica no largo
        Assert.Equal(1, SocialOuting.Belief(world, joaquim, square, world.CurrentDate.TotalMilliseconds)); // nada de "vazio" na lembrança dele
        bool talked = new[] { (joaquim.Id, run.Marina.Id), (run.Marina.Id, joaquim.Id) }.Any(p => world.Relationships.TryGetValue(new LivingWorld.Domain.Population.Family.RelationshipKey(p.Item1, p.Item2), out var r)
            && r.LastSocial is not null && r.LastSocialMs >= start);
        Assert.True(talked, "com gente ao alcance no largo, os dois conversam");
    }

    [Fact]
    public void Someone_inside_a_shop_next_to_the_square_is_not_company_for_whoever_waits_outside()
    {
        var (run, joaquim, square) = AtTheSquare(company: false);
        var world = run.World;
        var shop = world.Buildings.Where(b => b.Position is { } p && Math.Max(Math.Abs(p.X - square.X), Math.Abs(p.Y - square.Y)) <= 3
            && BuildingLayoutCache.Of(b).WalkableByFloor[0].Length > 0).OrderBy(b => b.Id.Value).First();
        var cell = BuildingLayoutCache.Of(shop).WalkableByFloor[0].Select(c => c.Cell).First(c => Math.Max(Math.Abs(shop.Position!.Value.X + c.X - square.X), Math.Abs(shop.Position!.Value.Y + c.Y - square.Y)) <= 3);
        run.Rafael.MoveTo(new CellCoord(shop.Position!.Value.X + cell.X, shop.Position!.Value.Y + cell.Y), world.CurrentDate.TotalHours);
        Assert.True(InteriorEntry.TryEnter(world, run.Rafael, shop.Id, new FloorLevel(0), cell).IsSuccess);
        Assert.False(SocialInteractions.AnyoneInReach(world, joaquim)); // perto pela régua, mas dentro da loja: não é com quem conversar na rua
    }

    [Fact]
    public void Without_the_outing_block_nothing_is_remembered_and_nobody_gives_up()
    {
        var (run, joaquim, square) = AtTheSquare(company: false, WithoutOuting);
        var world = run.World;
        Assert.False(LeftForHome(run, joaquim, 45)); // o mundo de antes: fica no largo vazio (a escolha vale o bloco de 6 h)
        Assert.False(SocialOuting.GaveUpHere(world, joaquim));

        Assert.Null(world.Careers?.OutingsSeen);
        Assert.Equal(1, SocialOuting.Belief(world, joaquim, square, world.CurrentDate.TotalMilliseconds));
    }

    [Fact]
    public void The_loader_refuses_an_outing_out_of_range()
    {
        var root = SandboxFixtures.Parse();
        var social = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "social.json")))!["Social"]!.DeepClone();
        social["rules"]!["outing"]!["emptyFactor"] = 1.5;
        root["Social"] = social;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains("outing.emptyFactor", loaded.Error);
    }
}
