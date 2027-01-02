using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#508 (AD-363): quem está em casa não sai se uma necessidade que a casa atende ou a hora do hábito o chamaria de volta antes de a saída valer a pena (<c>Social.rules.outing.worthMin</c>):
/// passa no vaso, toma o café e então sai. Antes o Seu Tomás ia ao largo com a bexiga a 42 e voltava dez minutos depois para o vaso, e de novo para o desjejum (semente 99, dia 38). Controle: o dado sem <c>worthMin</c>.</summary>
public class CareBeforeLeaving508Tests
{
    private static string Catalog(string name) => File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", $"{name}.json"));

    /// <summary>O controle: o catálogo social sem <c>worthMin</c> (a saída de antes).</summary>
    internal static void WithoutWorth(JsonObject root)
    {
        bool own = root["Social"] is null;
        var social = root["Social"] ?? JsonNode.Parse(Catalog("social"))!["Social"]!.DeepClone();
        social["rules"]!["outing"]!.AsObject().Remove("worthMin");
        if (own) root["Social"] = social;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void At_home_with_the_bladder_about_to_call_him_back_he_does_not_go_out(bool data)
    {
        var run = Couple(body: false, 7, 99, data ? null : WithoutWorth);
        var world = run.World;
        var tomas = world.Npcs.Single(n => n.Name == "Seu Tomás");
        var home = world.FindHousehold(tomas.Household!.Value)!.Location;
        for (int i = 0; i < 2000 && !(tomas.CurrentLocation == home && CriticalNeeds.AtHomeNow(world, tomas)); i++) run.Host.Cycle(run.Service);
        Assert.Equal(home, tomas.CurrentLocation);
        long now = world.CurrentDate.TotalMilliseconds;
        var bladder = HomeLife.Catalog(world)!.Needs.Single(d => d.Id == "bladder");
        var rate = tomas.ExtraNeeds!["bladder"].DecayRatePerHour;
        Assert.True(rate > 2, $"a bexiga desce {rate}/h");

        tomas.SetExtraNeed("bladder", new LazyNeed(bladder.UrgentBelow + 2, now, rate)); // a 2 pontos da linha que chama para casa: cruza dentro da saída
        Assert.Equal(data, SocialOuting.CalledBackSoon(world, tomas, now));

        tomas.SetExtraNeed("bladder", new LazyNeed(bladder.UrgentBelow + 2 + rate * 2, now, rate)); // folga de duas horas: a saída vale a pena (a bexiga não o chama de volta)
        Assert.False(HomeLife.UrgentHomeServes(world, tomas, now + (SocialOuting.RulesOf(world)!.WorthMin is > 0 and var w ? w : 60) * 60_000L));
    }

    /// <summary>#1534: quem denunciou um furto é chamado à corte no largo às 8 h, sem ter tomado café. O hábito o chamava para casa e a corte o chamava de volta: ia e vinha a cada cinco minutos, sem comer e sem esperar.</summary>
    [Fact]
    public void Called_to_court_before_breakfast_she_waits_there_instead_of_going_back_and_forth()
    {
        var run = Couple(body: false, 7, 1);
        var world = run.World;
        var lucia = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        var city = world.FindActiveCity(lucia.City)!;
        int every = world.CrimeRules!.Justice!.CourtEveryDays;
        while (world.CurrentDate.TotalHours < every * 24 + 8) run.Host.Cycle(run.Service);
        Assert.Equal(every * 24 + 8, world.CurrentDate.TotalHours);
        world.Crime!.Cases.Add(new() { Id = world.Crime.NextCaseId++, Kind = LivingWorld.Simulation.Crime.CrimeKind.Theft, Offender = run.Rafael.Id.Value, Accused = run.Rafael.Id.Value, Victim = lucia.Id.Value, ReportedBy = lucia.Id.Value, City = city.Id.Value, Value = 20, Motive = "oportunidade", Tick = world.CurrentDate.TotalHours });
        world.Careers!.HabitsDone?.RemoveAll(d => d.Npc == lucia.Id.Value); // a cena: ainda sem o café da manhã
        var home = world.FindHousehold(lucia.Household!.Value)!.Location;
        int wentBack = 0, called = 0;
        bool arrived = false, atHome = true;
        while (world.CurrentDate.TotalHours < every * 24 + 10)
        {
            lucia.SetHunger(60, world.CurrentDate.TotalHours); // abaixo da linha do café da manhã, longe da urgência
            if (HomePlan.CallsHome(world, lucia, world.CurrentDate.TotalMilliseconds)) called++;
            run.Host.Cycle(run.Service);
            arrived |= lucia.CurrentLocation == city.Location;
            if (arrived && !atHome && lucia.CurrentLocation == home) wentBack++;
            atHome = lucia.CurrentLocation == home;
        }

        Assert.True(called > 0, "a cena pede o hábito chamando para casa");
        Assert.Equal(0, wentBack);
        Assert.Equal(city.Location, lucia.CurrentLocation);
    }

    /// <summary>56 dias do sandbox: o pior dia do Seu Tomás no largo (chegadas e saídas) e quantas idas de casa ao largo, de todos os moradores, voltaram para casa menos de <paramref name="soonMin"/> min depois de chegar
    /// (o vaivém do vaso e do café: a saída que não valeu a pena).</summary>
    private static (int WorstDay, int TurnedBack) Square(ulong seed, Action<JsonObject> edit, int soonMin = 15)
    {
        var run = Couple(body: false, 7, seed, edit);
        var tomas = run.World.Npcs.Single(n => n.Name == "Seu Tomás");
        var square = run.World.Cities.First().Location; // #468: o largo de cada mapa (era a célula fixa do antigo)
        var perDay = new Dictionary<long, int>();
        var at = new Dictionary<NpcId, CellCoord>();
        var arrived = new Dictionary<NpcId, long>();
        int turnedBack = 0;
        Live(run, 56, world =>
        {
            long now = world.CurrentDate.TotalMilliseconds;
            foreach (var npc in world.Npcs)
            {
                if (!npc.IsAlive) continue;
                bool known = at.TryGetValue(npc.Id, out var before);
                var here = SquareOutingTurnedBack493Tests.StillAt(square, before, npc.CurrentLocation);
                at[npc.Id] = here;
                if (!known || before == here) continue;
                var home = npc.Household is { } hid ? world.FindHousehold(hid)?.Location : null;
                // #150: só casa ↔ largo, o vaivém da issue; o passo do largo a um canto vizinho e de volta, na mesma saída, também contava (6 num dia de uma saída só, das 6:20 às 8:20)
                if (npc == tomas && (here == square && before == home || before == square && here == home))
                {
                    long day = now / WorldMillis.PerHour / 24;
                    perDay[day] = perDay.GetValueOrDefault(day) + 1;
                }

                if (here == square && before == home) arrived[npc.Id] = now;
                else if (before == square && arrived.Remove(npc.Id, out long since) && here == home && now - since < soonMin * 60_000L) turnedBack++;
            }
        });
        return (perDay.Count == 0 ? 0 : perDay.Values.Max(), turnedBack);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Without_the_data_the_square_morning_goes_back_and_forth_for_the_toilet_and_breakfast()
    {
        // #505 (AD-365): as duas pontas sem a comida por tipo, a agenda em que o vaivém foi achado (com ela o controle da 99 ficou em 2 contra 2: a manhã do Seu Tomás mudou)
        // #607: a medida é o próprio vaivém (chegou ao largo e voltou para casa em menos de 15 min), de todos os moradores. Antes era o pior dia de um só, um dia em 56 (6 contra 2): quem viaja com uma necessidade já
        // urgente passou a chegar na hora e aquele dia sumiu (2 contra 2), com a regra intacta. Em 8 sementes (99 e 1 a 7): 1 volta com o dado contra 30 sem ele; na 99, 0 contra 5
        // #349: com a comida de fora a manhã de cada semente mudou (na 99 sem o dado ninguém volta cedo): o controle fica no mundo em que foi medido, com os mesmos limites, e o de hoje se mede em quatro
        // sementes, cada uma com os mesmos limites do dado. Nas oito (99 e 1 a 7), hoje: 2 voltas com o dado contra 26 sem ele
        ulong[] seeds = [99, 1, 2, 3, 4, 5];
        // #409: seis sementes, e o controle do mundo de antes soma as mesmas seis. #961: o teto por semente volta a uma volta (a #409 o tinha levado a 3): a saída também conta o turno que começa no meio dela,
        // os hábitos de quem ainda está na cama, a hora de dormir e o frio
        int n = seeds.Length;
        var with = new (int WorstDay, int TurnedBack)[2 * n]; // as de hoje e, depois, as do mundo de antes da #349
        var without = new (int WorstDay, int TurnedBack)[2 * n];
        Parallel.For(0, 4 * n, i =>
        {
            int k = i / 2;
            (i % 2 == 0 ? with : without)[k] = Square(seeds[k % n], r =>
            {
                if (i % 2 != 0) WithoutWorth(r);
                if (k >= n) SandboxFixtures.WithoutMaking304(SandboxFixtures.WithoutMealsOut349(r)); // #304: o mundo em que foi medido também não inventava
                SandboxFixtures.WithoutFoodKinds505(r);
                if (k >= n) SandboxFixtures.WithoutDailyCar(r); // #296: nem carro; hoje, com ele
                SandboxFixtures.WithoutFaith(r); // #305: a roda de domingo é uma ida a mais ao largo (pior dia 6 na semente 3); em 8 sementes com ela, 1 volta em menos de 15 min contra 2 sem
            });
        });
        string table = $"com o dado {string.Join(" ", with)}; sem {string.Join(" ", without)}";
        Assert.True(with.All(w => w.WorstDay <= 4 && w.TurnedBack <= 1), $"o pior dia de idas e voltas ao largo e as voltas em menos de 15 min: {table}");
        Assert.True(without[n..].Sum(w => w.TurnedBack) >= with[n..].Sum(w => w.TurnedBack) + 3 * n, $"sem o dado o vaivém do vaso e do café volta: {table}"); // controle: é o worthMin que segura a saída
        Assert.True(without[..n].Sum(w => w.TurnedBack) > with[..n].Sum(w => w.TurnedBack), $"hoje, sem o dado o vaivém volta: {table}");
    }

    /// <summary>#341: a mesma volta do largo, contada em até 20 min e somada em quatro sementes (#380), com o tempo único do bairro.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Over_four_seeds_the_data_keeps_the_square_morning_from_going_back_and_forth()
    {
        // #341: com um tempo só no bairro o pior dia da 99 deu 2 nas duas pontas (o mínimo, uma ida e uma volta: não via o vaivém). Mede-se o próprio achado, a volta do largo em até 20 min, somada em quatro
        // sementes (#380): 7 com o dado, 17 sem
        int with = 0, without = 0;
        foreach (ulong seed in new[] { 99UL, 275UL, 11UL, 279UL })
        {
            var kept = SquareOutingTurnedBack493Tests.Square(seed, 56, r => Scene(r));
            var free = SquareOutingTurnedBack493Tests.Square(seed, 56, r => { WithoutWorth(r); Scene(r); });
            Assert.True(kept.WorstDay <= 4, $"com o dado, pior dia da semente {seed}: {kept.WorstDay} idas e voltas ao largo");
            with += kept.QuickReturns;
            without += free.QuickReturns;
        }

        Assert.True(without > with, $"sem o dado o vaivém do vaso e do café volta: {without} contra {with}"); // controle: é o worthMin que segura a saída

        // #1027: sem quem venda na feira nem o passeio nela, o mundo em que o controle foi achado (a manhã de sábado passa a ter outra saída)
        // #1534: sem as lojas, como foi medido: com elas, em 24 sementes × 56 dias, um dia da 279 tem três passeios (6:05, 10:50 e 16:10, de 25 a 60 min), e nenhum é a volta que se mede
        static void Scene(JsonObject root) { SandboxFixtures.WithoutFoodKinds505(root); SandboxFixtures.WithoutFairSellers(root); SandboxFixtures.WithoutFashion(root); }
    }
}
