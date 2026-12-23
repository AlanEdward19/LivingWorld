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

    /// <summary>56 dias do sandbox: o pior dia do Seu Tomás no largo (chegadas e saídas) e quantas idas de casa ao largo, de todos os moradores, voltaram para casa menos de <paramref name="soonMin"/> min depois de chegar
    /// (o vaivém do vaso e do café: a saída que não valeu a pena).</summary>
    private static (int WorstDay, int TurnedBack) Square(ulong seed, Action<JsonObject> edit, int soonMin = 15)
    {
        var run = Couple(body: false, 7, seed, edit);
        var tomas = run.World.Npcs.Single(n => n.Name == "Seu Tomás");
        var square = new CellCoord(12, 12);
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
                var here = npc.CurrentLocation;
                bool known = at.TryGetValue(npc.Id, out var before);
                at[npc.Id] = here;
                if (!known || before == here) continue;
                if (npc == tomas && (here == square || before == square))
                {
                    long day = now / WorldMillis.PerHour / 24;
                    perDay[day] = perDay.GetValueOrDefault(day) + 1;
                }

                var home = npc.Household is { } hid ? world.FindHousehold(hid)?.Location : null;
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
        // #409: a soma de cinco semanas de vaivém (a 99 e 1 a 4), com as margens de antes por semente. A 99 sozinha deu 1 contra 1 com a hora de antes do turno em casa; em 8 sementes (99 e 1 a 7), 4 contra 39
        ulong[] seeds = [99, 1, 2, 3, 4];
        var with = new (int WorstDay, int TurnedBack)[seeds.Length];
        var without = new (int WorstDay, int TurnedBack)[seeds.Length];
        Parallel.For(0, seeds.Length * 2, i =>
        {
            if (i % 2 == 0) with[i / 2] = Square(seeds[i / 2], r => SandboxFixtures.WithoutFoodKinds505(r));
            else without[i / 2] = Square(seeds[i / 2], r => { WithoutWorth(r); SandboxFixtures.WithoutFoodKinds505(r); });
        });
        string table = $"com o dado {string.Join(" ", with)}; sem {string.Join(" ", without)}";
        Assert.True(with.All(w => w.WorstDay <= 4), $"pior dia de idas e voltas ao largo: {table}");
        Assert.True(with.Sum(w => w.TurnedBack) <= seeds.Length, $"idas ao largo que voltaram em menos de 15 min: {table}");
        Assert.True(without.Sum(w => w.TurnedBack) >= with.Sum(w => w.TurnedBack) + 3 * seeds.Length, $"sem o dado o vaivém do vaso e do café volta: {table}"); // controle: é o worthMin que segura a saída
    }

    /// <summary>#341: a mesma volta do largo, contada em até 20 min e somada em oito sementes (#380), com o tempo único do bairro.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Over_eight_seeds_the_data_keeps_the_square_morning_from_going_back_and_forth()
    {
        // #341: com um tempo só no bairro o pior dia da 99 deu 2 nas duas pontas (o mínimo, uma ida e uma volta: não via o vaivém). Mede-se o próprio achado, a volta do largo em até 20 min, somada em quatro
        // sementes (#380): 7 com o dado, 17 sem
        // #409: mais quatro sementes (1 a 4): nas quatro de antes a soma mal separa (6 contra 8 antes da #409, 10 contra 9 depois); nas oito, 11 contra 22
        ulong[] seeds = [99, 275, 11, 279, 1, 2, 3, 4];
        var kept = new (int WorstDay, int QuickReturns)[seeds.Length];
        var free = new (int WorstDay, int QuickReturns)[seeds.Length];
        Parallel.For(0, seeds.Length * 2, i =>
        {
            if (i % 2 == 0) kept[i / 2] = SquareOutingTurnedBack493Tests.Square(seeds[i / 2], 56, r => SandboxFixtures.WithoutFoodKinds505(r));
            else free[i / 2] = SquareOutingTurnedBack493Tests.Square(seeds[i / 2], 56, r => { WithoutWorth(r); SandboxFixtures.WithoutFoodKinds505(r); });
        });
        string table = $"com o dado {string.Join(" ", kept)}; sem {string.Join(" ", free)}";
        Assert.True(kept.All(k => k.WorstDay <= 4), $"pior dia de idas e voltas ao largo: {table}");
        Assert.True(free.Sum(f => f.QuickReturns) > kept.Sum(k => k.QuickReturns), $"sem o dado o vaivém do vaso e do café volta: {table}"); // controle: é o worthMin que segura a saída
    }
}
