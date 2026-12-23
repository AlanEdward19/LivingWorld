using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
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

    [Fact]
    [Trait("Speed", "Slow")]
    public void Without_the_data_the_square_morning_goes_back_and_forth_for_the_toilet_and_breakfast()
    {
        // #505 (AD-365): as duas pontas sem a comida por tipo, a agenda em que o vaivém foi achado (com ela o controle da 99 ficou em 2 contra 2: a manhã do Seu Tomás mudou)
        // #341: com um tempo só no bairro o pior dia da 99 deu 2 nas duas pontas (o mínimo, uma ida e uma volta: não via o vaivém). Mede-se o próprio achado, a volta do largo em até 20 min, somada em quatro
        // sementes (#380): 7 com o dado, 17 sem
        int with = 0, without = 0;
        foreach (ulong seed in new[] { 99UL, 275UL, 11UL, 279UL })
        {
            var kept = SquareOutingTurnedBack493Tests.Square(seed, 56, r => SandboxFixtures.WithoutFoodKinds505(r));
            var free = SquareOutingTurnedBack493Tests.Square(seed, 56, r => { WithoutWorth(r); SandboxFixtures.WithoutFoodKinds505(r); });
            Assert.True(kept.WorstDay <= 4, $"com o dado, pior dia da semente {seed}: {kept.WorstDay} idas e voltas ao largo");
            with += kept.QuickReturns;
            without += free.QuickReturns;
        }

        Assert.True(without > with, $"sem o dado o vaivém do vaso e do café volta: {without} contra {with}"); // controle: é o worthMin que segura a saída
    }
}
