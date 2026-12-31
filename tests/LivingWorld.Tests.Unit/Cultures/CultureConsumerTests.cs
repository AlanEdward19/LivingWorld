using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Migration;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Skills;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared;
using LivingWorld.Tests.Shared.Statistics;
using static LivingWorld.Tests.Unit.Cultures.CultureWorlds;

namespace LivingWorld.Tests.Unit.Cultures;

/// <summary>#115: os consumidores da cultura, em pares da mesma seed contra o braço de controle.</summary>
public class CultureConsumerTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int Seeds = 20;
    private const int Pass = 18;
    private static readonly CultureRules Rules = CultureRules.Medieval;

    /// <summary>#1262: quantas ajudas de gente (parente, conhecido, vizinho; comida, moeda ou água) cada pedido recebe, em quatro anos. Contam todos os pedidos,
    /// também os que ninguém atendeu: se a cultura mudasse a chance de alguém ajudar, e não só quantos ajudam, a conta veria. A esmola da cidade fica fora:
    /// ela cobre o que a gente não deu, e a cultura não a decide. Por pedido, porque o número de casas em aperto muda por acaso de um braço para o outro e
    /// esconde o efeito. A vila é a de moeda escassa, sem a moeda inicial repartida nem o
    /// destino da moeda (#168): com eles nenhuma casa fica sem moeda, e ninguém pede comida. Sem a venda da sobra do celeiro (#167) também: ela é medida no teste de baixo.
    /// <para>A #115 pedia a conta por casa. Ela sobe na média, mas oscila de um motor para o outro (de 16 a 19 das 20 sementes), porque depende de quantas casas
    /// passam aperto. A troca está na #1262. A conta por pedido foi escolhida olhando as sementes 1 a 20; por isso o teste roda nas 21 a 40.</para></summary>
    [Trait("Category", "Scenario")]
    [Trait("Speed", "Slow")]
    [Fact]
    public void Forced_collectivism_brings_more_aid_per_request_and_per_house_on_average()
    {
        var pairs = AidPairs(20, granary: false);
        string seen = Seen(pairs);
        output.WriteLine(seen);
        Assert.True(pairs.Count(p => p.High.PerAsk > p.Preset.PerAsk) >= Pass, seen);
        Assert.True(pairs.Average(p => p.High.PerHouse) > pairs.Average(p => p.Preset.PerHouse), seen);
    }

    /// <summary>#1338: a mesma conta com o celeiro que vende a sobra, nas vilas fora da carestia (menos de <see cref="Dearth"/> pedidos em quatro anos, nos dois braços). Na carestia
    /// quase toda casa pede quase todo dia, e ninguém tem para dar: a ajuda por pedido passa a medir a falta de pão, e não a cultura.</summary>
    [Trait("Category", "Scenario")]
    [Trait("Speed", "Slow")]
    [Fact]
    public void Forced_collectivism_brings_more_aid_per_request_outside_a_dearth_when_the_barn_sells_its_surplus()
    {
        var pairs = AidPairs(24, granary: true);
        output.WriteLine(Seen(pairs));
        PairedRise.Holds([.. pairs.Where(p => p.Preset.Asks < Dearth && p.High.Asks < Dearth).Select(p => (p.Preset.PerAsk, p.High.PerAsk))]);
    }

    private const long Dearth = 1000;

    /// <summary>A vila de moeda escassa a partir da semente 21, com a cultura do cenário e com o coletivismo a 95. Sem o celeiro (#167), a cena mede só a cultura.</summary>
    private static List<(AidSeen Preset, AidSeen High)> AidPairs(int seeds, bool granary)
    {
        var scarce = ScenarioRunner.DefaultEconomyRules with { InitialCoin = null, Circulation = null };
        var fields = granary ? null : AgricultureRules.Default with { Granary = null };
        AidSeen Aid(ulong seed, CultureRules rules)
        {
            var (world, _) = ScenarioRunner.Create(seed, initialPopulation: 100, economyRules: scarce, cultureRules: rules, agricultureRules: fields);
            var sink = new Sink();
            new WorldClock(ScenarioRunner.DefaultSystems(), 1000, sink).Run(world, 4L * world.Calendar.HoursPerYear);
            double people = sink.Events.Count(e => e.Kind == WorldEventKind.AidGiven && !e.Payload.StartsWith("city-", StringComparison.Ordinal));
            return new(people / Math.Max(1, world.InventionTally.AidAsked), people / world.Households.Count, world.InventionTally.AidAsked);
        }
        return [.. ParallelSeeds.Map(21, (ulong)(20 + seeds), seed => (Preset: Aid(seed, Rules), High: Aid(seed, Rules.With((1, "coletivismo", 95)))))];
    }

    private sealed record AidSeen(double PerAsk, double PerHouse, long Asks);

    private static string Seen(List<(AidSeen Preset, AidSeen High)> pairs) =>
        $"por casa sobe em {pairs.Count(p => p.High.PerHouse > p.Preset.PerHouse)}, média {pairs.Average(p => p.Preset.PerHouse):F2}->{pairs.Average(p => p.High.PerHouse):F2}: "
            + string.Join(" ", pairs.Select(p => $"{p.Preset.PerAsk:F2}->{p.High.PerAsk:F2} (por casa {p.Preset.PerHouse:F2}->{p.High.PerHouse:F2}; pedidos {p.Preset.Asks}->{p.High.Asks})"));

    /// <summary>O preset, com pessoas de verdade (sem virar perfil do avesso): vizinhos de um povo 15 pontos distante saem mais do que
    /// quem vive entre os seus, e quem vive entre os seus quase não sai.</summary>
    [Fact]
    public void Among_another_people_houses_leave_with_the_preset_and_among_their_own_they_stay()
    {
        static int[] Shifted(int[] v, int by) => [.. v.Select((x, i) => Math.Clamp(x + (i % 2 == 0 ? by : -by), 0, CultureModel.Scale))];
        var runs = ParallelSeeds.Map(1, Seeds, seed => (Own: Movers(seed, v => v), Other: Movers(seed, v => Shifted(v, 1500))));
        output.WriteLine(string.Join(" ", runs.Select(r => $"{r.Own}->{r.Other}")));
        Assert.True(runs.Count(r => r.Other > r.Own) >= Pass, string.Join(" ", runs));
        Assert.True(runs.Sum(r => r.Own) <= Seeds, string.Join(" ", runs)); // menos de 1 casa em 30 por ano
    }

    /// <summary>Casas que resolvem mudar em um ano: 30 de um adulto na cidade de origem e 30 na outra, com a mesma mesa. <paramref name="turn"/>
    /// diz como a origem passa a viver, a partir do que os moradores dela acreditam.</summary>
    private static int Movers(ulong seed, Func<int[], int[]> turn)
    {
        var cities = CityRules.Create(
            enabled: true, foodShortageThreshold: 20, housingShortageThreshold: 20, securityShortageThreshold: 20,
            emigrationRatePerDeficitUnit: 0.1, 1, 1, 1, 0,
            foundingConcentrationThreshold: 0.5, foundingResourceThreshold: 0.5, foundingRouteThreshold: 0.5,
            foundingDefensibilityThreshold: 0.5, foundingLeadershipThreshold: 0.5,
            organizationTicks: 10, materializationIdleTicksBeforeEligible: 5).Value!;
        var world = Empty(seed, Rules, cities);
        var random = new Random((int)seed);
        var (origin, other) = (AddCity(world, 1, 1), AddCity(world, 8, 8));
        foreach (var city in new[] { origin, other })
            for (int i = 0; i < 30; i++)
                AddHome(world, city, AddPerson(world, city, 25 + random.Next(30), 1, RandomPersonality(random)))
                    .Deposit(new ResourceType(world.EconomyRules.FoodResourceId), 200); // com a mesa farta, só a dissonância faz pensar em sair
        Years(world, 1);
        origin.SetCulture(origin.Culture with { Values = turn(origin.Culture.Values!) });

        var clock = new WorldClock([new MigrationSystem()]);
        clock.Run(world, world.Calendar.HoursPerYear);
        return world.Households.Count(h => h.City == origin.Id && h.PendingRelocationCity is not null);
    }

    [Fact]
    public void Houses_leave_a_city_where_they_do_not_recognise_themselves()
    {
        var pairs = ParallelSeeds.Map(1, Seeds, seed => (
            At: Movers(seed, v => v), Out: Movers(seed, v => [.. v.Select(x => x > CultureModel.Scale / 2 ? 0 : CultureModel.Scale)])));
        Assert.True(pairs.Count(p => p.Out > p.At) >= Pass, string.Join(" ", pairs.Select(p => $"{p.At}->{p.Out}")));
    }

    /// <summary>De 200 jovens, cada um numa casa de ferreiro, quantos seguem o ofício da casa.</summary>
    private static int Followers(ulong seed, double tradition)
    {
        var world = Empty(seed, Rules.With((1, "tradicao", tradition)));
        var city = AddCity(world, 5, 5);
        var random = new Random((int)seed);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        int followed = 0;
        for (int i = 0; i < 200; i++)
        {
            var adult = AddPerson(world, city, 40, 1, RandomPersonality(random));
            adult.SwitchProfession(new ProfessionType(2));
            var youth = AddPerson(world, city, 12, 1, RandomPersonality(random));
            AddHome(world, city, adult, youth);
            VocationMechanic.Choose(world, ctx, youth, ScenarioRunner.DefaultSkillsRules, ScenarioRunner.DefaultLifeStageRules);
            if (youth.Profession.Id == 2) followed++;
        }
        return followed;
    }

    [Fact]
    public void More_children_follow_the_house_trade_the_more_tradition_the_city_holds()
    {
        var runs = ParallelSeeds.Map(1, Seeds, seed => (Low: Followers(seed, 5), Mid: Followers(seed, 50), High: Followers(seed, 95)));
        Assert.True(runs.Count(r => r.Low < r.Mid && r.Mid < r.High) >= Pass, string.Join(" ", runs));
    }

    [Trait("Category", "Scenario")]
    [Trait("Speed", "Slow")]
    [Fact]
    public void Without_drift_the_same_people_live_another_decade()
    {
        string PeopleAfter(double drift)
        {
            var (world, _) = ScenarioRunner.Create(7, initialPopulation: 100, cultureRules: Rules with { DriftPerYear = drift });
            new WorldClock(ScenarioRunner.DefaultSystems(), 1000).Run(world, 10L * world.Calendar.HoursPerYear);
            // os valores diferem por construção: compara o que as pessoas viveram (vida, bolsa, emprego e casa), não o que pensam
            return string.Join(";", world.Npcs.Select(n =>
                $"{n.Id.Value}:{n.IsAlive}:{n.Wallet.Amount}:{n.Employer?.Value}:{n.Household?.Value}:{n.City.Value}"));
        }
        var arms = ParallelSeeds.Map([0, 1], arm => PeopleAfter(arm == 0 ? 0 : Rules.DriftPerYear));
        Assert.NotEqual(arms[0], arms[1]);
    }

    /// <summary>Casais sem amor que se separam em um ano, de 100, na cidade com este tanto de tradição e religiosidade.</summary>
    private static int Separations(ulong seed, double custom)
    {
        var world = Empty(seed, Rules.With((1, "tradicao", custom), (1, "religiosidade", custom)));
        var city = AddCity(world, 5, 5);
        var random = new Random((int)seed);
        for (int i = 0; i < 100; i++)
        {
            var (a, b) = (AddPerson(world, city, 30, 1, RandomPersonality(random)), AddPerson(world, city, 30, 1, RandomPersonality(random)));
            a.Marry(b.Id);
            b.Marry(a.Id);
            AddHome(world, city, a, b);
        }
        new WorldClock([new LivingWorld.Simulation.Population.Family.UnionSystem()]).Run(world, world.Calendar.HoursPerYear);
        return world.Npcs.Count(n => n.Spouse is null) / 2;
    }

    [Fact]
    public void Couples_part_less_in_a_city_that_does_not_accept_it()
    {
        var pairs = ParallelSeeds.Map(1, Seeds, seed => (Loose: Separations(seed, 10), Strict: Separations(seed, 90)));
        Assert.True(pairs.Count(p => p.Strict < p.Loose) >= Pass, string.Join(" ", pairs));
    }

    [Fact]
    public void The_widows_part_follows_how_equal_the_city_wants_people_to_be_and_coin_is_conserved()
    {
        (long Widow, long Children) Settle(CultureRules? rules)
        {
            var world = LivingWorld.Tests.Unit.Crime.CrimeTestWorld.New(crime: LivingWorld.Domain.Crime.CrimeRules.Default);
            world.UseCultures(rules);
            var city = AddCity(world, 5, 5);
            var (father, widow) = (AddPerson(world, city, 60), AddPerson(world, city, 55));
            father.CreditWallet(new Money(900));
            father.Marry(widow.Id);
            widow.Marry(father.Id);
            var child = AddPerson(world, city, 25, mother: widow.Id, father: father.Id);
            LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(
                world, new TickContext(world, world.Rng, world.Scheduler), father, WorldEventKind.Death);
            return (widow.Wallet.Amount, child.Wallet.Amount);
        }
        var (plain, norm, equal) = (Settle(null), Settle(Rules), Settle(Rules.With((1, "igualitarismo", 100))));
        Assert.Equal(plain, norm); // no preset, a cidade na norma da época reparte como o cenário manda
        Assert.True(equal.Widow > norm.Widow);
        Assert.Equal((900, 900), (norm.Widow + norm.Children, equal.Widow + equal.Children));
    }

    [Fact]
    public void Values_weigh_on_the_decision_without_ever_making_a_score_negative()
    {
        var model = CultureModel.Create(Rules).Value!;
        var steal = model.DecisionOf(LivingWorld.Domain.Behavior.ActionType.Steal)!;
        int[] Extreme(int value) => [.. Rules.Axes.Select(_ => value)];
        Assert.Equal(1, model.Multiplier(steal, model.Norm), 9);
        Assert.True(model.Multiplier(steal, Extreme(CultureModel.Scale)) < 1);
        Assert.True(model.Multiplier(steal, Extreme(0)) > 1);
        Assert.All(new[] { 0, CultureModel.Scale }, v => Assert.True(model.Multiplier(model.AidGive!, Extreme(v)) >= 0));
    }
}
