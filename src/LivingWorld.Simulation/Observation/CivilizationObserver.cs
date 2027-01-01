using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cultures;

namespace LivingWorld.Simulation.Observation;

/// <summary>Observatório de civilização (issue #112 fatia A): lê o <see cref="WorldState"/> ao fim de cada ano
/// e devolve uma <see cref="WorldYearSample"/>. Serviço puro de leitura, chamado fora do tick pelo CLI ou teste:
/// não é <c>ISimulationSystem</c>, não escreve no mundo e não emite evento (o hash canônico não muda). Nascimentos,
/// mortes e cidades fundidas vêm do <see cref="YearEventTally"/> (sink do ano); o resto vem do estado.</summary>
public sealed class CivilizationObserver
{
    private readonly YearEventTally _tally;
    private long _previousPopulation;
    private long _previousTick;
    private int _year;

    public CivilizationObserver(WorldState world, YearEventTally tally)
    {
        _tally = tally;
        _previousPopulation = world.ActiveCities().Sum(c => CityPopulation(world, c.Id));
        _previousTick = world.CurrentDate.TotalHours;
    }

    public WorldYearSample Sample(WorldState world)
    {
        var (tallies, merged) = _tally.Drain();
        var active = world.ActiveCities().OrderBy(c => c.Id.Value).ToList();
        var activeIds = active.Select(c => c.Id).ToHashSet();

        // Cidade fundida já saiu de ActiveCities: o que ela contou no ano vai para a cidade que a absorveu.
        var byCity = new Dictionary<CityId, CityTally>();
        foreach (var (id, tally) in tallies)
        {
            var target = id;
            while (!activeIds.Contains(target) && world.FindCity(target)?.MergedIntoCityId is { } next) target = next;
            if (!byCity.TryGetValue(target, out var sum)) byCity[target] = sum = new CityTally();
            sum.Births += tally.Births;
            sum.Deaths += tally.Deaths;
            foreach (var (cause, n) in tally.ByCause) sum.ByCause[cause] = sum.ByCause.GetValueOrDefault(cause) + n;
            for (int i = 0; i < tally.DeathsByBand.Count; i++)
            {
                while (sum.DeathsByBand.Count <= i) sum.DeathsByBand.Add(0);
                sum.DeathsByBand[i] += tally.DeathsByBand[i];
            }
        }

        var aliveByCity = world.Npcs.Where(n => n.IsAlive).GroupBy(n => n.City).ToDictionary(g => g.Key, g => g.ToList());
        var cities = new List<CitySample>();
        var all = new Group();
        var designs = Invention.DesignAdoption.ByCity(world); // #175: a cidade tem o que alguém dela sabe fazer ou guarda
        foreach (var city in active)
        {
            var group = Group.Of(world, city, designs.GetValueOrDefault(city.Id)?.Count ?? 0, aliveByCity.GetValueOrDefault(city.Id) ?? [], byCity.GetValueOrDefault(city.Id), _tally.AgeBandYears);
            var metrics = group.ToMetrics(_tally.AgeBandYears);
            AddCulture(world, active, city, metrics);
            AddOrganizations(world, city.Id, metrics);
            cities.Add(new CitySample(city.Id.ToString(), metrics));
            all.Add(group);
        }

        var worldMetrics = all.ToMetrics(_tally.AgeBandYears);
        long tick = world.CurrentDate.TotalHours;
        long population = all.Materialized + all.Pool;
        worldMetrics["technologies"] = world.Technologies.Count(t => t.AdoptedBy.Count > 0) + designs.Values.SelectMany(d => d).Distinct().Count();
        if (world.CultureModel is not null)
            worldMetrics["cultures"] = active.Where(c => c.Culture.Dominant is not null).Select(c => c.Culture.Dominant).Distinct().Count();
        AddOrganizations(world, null, worldMetrics);
        worldMetrics["cities_active"] = active.Count;
        worldMetrics["cities_founded"] = world.Cities.Count(c => c.FoundedAtTick > _previousTick && c.FoundedAtTick <= tick);
        worldMetrics["cities_merged"] = merged;
        worldMetrics["population_delta"] = population - _previousPopulation;
        worldMetrics["net_migration"] = population - _previousPopulation - all.Births + all.Deaths;
        worldMetrics["population_unassigned"] = aliveByCity.Where(kv => !activeIds.Contains(kv.Key)).Sum(kv => kv.Value.Count);

        _previousPopulation = population;
        _previousTick = tick;
        return new WorldYearSample(++_year, tick, worldMetrics, cities);
    }

    /// <summary>Como cada cidade está agora, sem o que só a contagem do ano diz (nascimentos, mortes, expectativa de vida). <c>food</c>: a comida guardada nas casas.
    /// Os números vão arredondados: são para a tela e ficam guardados (#1195).</summary>
    public static IEnumerable<(CityId City, IReadOnlyDictionary<string, double> Metrics)> StandingOf(WorldState world)
    {
        var alive = world.Npcs.Where(n => n.IsAlive).GroupBy(n => n.City).ToDictionary(g => g.Key, g => g.ToList());
        var food = new Dictionary<CityId, long>();
        foreach (var home in world.Households) food[home.City] = food.GetValueOrDefault(home.City) + world.EconomyRules.FoodIn(home.Stock);
        var designs = Invention.DesignAdoption.ByCity(world);
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
        {
            var all = Group.Of(world, city, designs.GetValueOrDefault(city.Id)?.Count ?? 0, alive.GetValueOrDefault(city.Id) ?? [], null, YearEventTally.DefaultAgeBandYears)
                .ToMetrics(YearEventTally.DefaultAgeBandYears);
            var kept = new Dictionary<string, double>(StringComparer.Ordinal) { ["food"] = food.GetValueOrDefault(city.Id) };
            foreach (string key in StandingKeys) kept[key] = Math.Round(all[key], 3);
            yield return (city.Id, kept);
        }
    }

    private static readonly string[] StandingKeys = ["population", "unemployment_rate", "age_median", "gini", "treasury", "workshops", "buildings", "technologies"];

    /// <summary>#115: a cultura da maioria, a distância à referência dela e a média até as outras cidades (pontos), e o perfil, um
    /// valor por eixo do cenário. Sem o bloco de cultura (ou antes da primeira virada de ano) nenhuma chave aparece.</summary>
    private static void AddCulture(WorldState world, List<City> active, City city, Dictionary<string, double> metrics)
    {
        if (world.CultureModel is not { } model || city.Culture is not { Values: { } values, Dominant: { } dominant }) return;
        metrics["culture"] = dominant;
        metrics["culture_distance"] = 100 * CultureModel.Distance(values, world.Cultures!.Find(dominant)!.Reference);
        var others = active.Where(c => c.Id != city.Id && c.Culture.Values is not null).ToList();
        metrics["culture_distance_neighbours"] = others.Count == 0 ? 0 : 100 * others.Average(o => CultureMechanic.CityDistance(city, o));
        for (int i = 0; i < values.Length; i++) metrics[$"culture_axis_{model.Rules.Axes[i].Id}"] = model.ToAxisValue(i, values[i]);
    }

    /// <summary>#116: organizações vivas, membros, moeda nas caixas e as que já passaram do primeiro líder, na cidade ou no mundo
    /// (<paramref name="city"/> nulo). Sem o bloco de organizações nenhuma chave aparece.</summary>
    private static void AddOrganizations(WorldState world, CityId? city, Dictionary<string, double> metrics)
    {
        if (world.Organizations is not { } ledger) return;
        var here = ledger.All.Where(o => o.IsActive && (city is null || o.City == city)).ToList();
        metrics["organizations"] = here.Count;
        metrics["organization_members"] = here.Sum(o => o.Members.Count);
        metrics["organization_treasury"] = here.Sum(o => o.Treasury.Amount);
        metrics["organizations_past_first_leader"] = here.Count(o => o.Leaders.Count > 1);
    }

    private static long CityPopulation(WorldState world, CityId city) =>
        world.Npcs.LongCount(n => n.IsAlive && n.City == city) + (world.FindCity(city)?.AggregatePool.Count ?? 0);

    /// <summary>Somas brutas de um conjunto de cidades; razões e medianas saem delas, nunca da média das médias.</summary>
    private sealed class Group
    {
        public long Materialized, Pool, Births, Deaths, Treasury, Workshops, Buildings, Technologies, Adults, Unemployed;
        public readonly Dictionary<string, long> Causes = [];
        public readonly List<long> DeathsByBand = [];
        public readonly List<int> Ages = [];
        public readonly List<(double Value, double Weight)> Wealth = [];

        public static Group Of(WorldState world, City city, int designs, List<Domain.Population.Npc> alive, CityTally? tally, int bandYears)
        {
            var g = new Group { Materialized = alive.Count, Pool = city.AggregatePool.Count };
            foreach (var npc in alive)
            {
                int age = npc.AgeYears(world.CurrentDate);
                g.Ages.Add(age);
                g.Wealth.Add((npc.Wallet.Amount, 1));
                if (world.LifeStageRules.LifeStageOf(age) == LifeStage.Adult)
                {
                    g.Adults++;
                    if (!world.HasWork(npc)) g.Unemployed++;
                }
            }

            if (city.AggregatePool.Count > 0)
                g.Wealth.Add(((double)city.AggregatePool.WealthSum / city.AggregatePool.Count, city.AggregatePool.Count));
            if (tally is not null)
            {
                g.Births = tally.Births;
                g.Deaths = tally.Deaths;
                foreach (var (cause, n) in tally.ByCause) g.Causes[cause] = n;
                g.DeathsByBand.AddRange(tally.DeathsByBand);
            }

            g.Treasury = city.Treasury.Amount;
            g.Workshops = world.Workplaces.Count(w => w.City == city.Id);
            g.Buildings = world.Buildings.Count(b => b.City == city.Id);
            g.Technologies = designs + world.Technologies.Count(t => t.AdoptedBy.Contains(city.Id));
            return g;
        }

        public void Add(Group other)
        {
            Materialized += other.Materialized; Pool += other.Pool; Births += other.Births; Deaths += other.Deaths;
            Treasury += other.Treasury; Workshops += other.Workshops; Buildings += other.Buildings;
            Technologies += other.Technologies; Adults += other.Adults; Unemployed += other.Unemployed;
            foreach (var (cause, n) in other.Causes) Causes[cause] = Causes.GetValueOrDefault(cause) + n;
            for (int i = 0; i < other.DeathsByBand.Count; i++)
            {
                while (DeathsByBand.Count <= i) DeathsByBand.Add(0);
                DeathsByBand[i] += other.DeathsByBand[i];
            }

            Ages.AddRange(other.Ages);
            Wealth.AddRange(other.Wealth);
        }

        public Dictionary<string, double> ToMetrics(int bandYears)
        {
            var sortedAges = Ages.Order().ToList();
            double median = sortedAges.Count == 0 ? 0
                : sortedAges.Count % 2 == 1 ? sortedAges[sortedAges.Count / 2]
                : (sortedAges[sortedAges.Count / 2 - 1] + sortedAges[sortedAges.Count / 2]) / 2.0;
            return new Dictionary<string, double>(StringComparer.Ordinal)
            {
                ["population"] = Materialized + Pool,
                ["population_materialized"] = Materialized,
                ["population_pool"] = Pool,
                ["births"] = Births,
                ["deaths"] = Deaths,
                ["deaths_hunger_thirst"] = Causes.GetValueOrDefault("hunger_thirst"),
                ["deaths_disease"] = Causes.GetValueOrDefault("disease"),
                ["deaths_age"] = Causes.GetValueOrDefault("age"),
                ["deaths_other"] = Causes.GetValueOrDefault("other"),
                ["age_mean"] = Ages.Count == 0 ? 0 : (double)Ages.Sum(a => (long)a) / Ages.Count,
                ["age_median"] = median,
                ["life_expectancy_at_birth"] = LifeExpectancy(bandYears),
                ["gini"] = WealthInequality.Gini(Wealth),
                ["treasury"] = Treasury,
                ["unemployment_rate"] = Adults == 0 ? 0 : (double)Unemployed / Adults,
                ["workshops"] = Workshops,
                ["buildings"] = Buildings,
                ["technologies"] = Technologies,
            };
        }

        /// <summary>Tábua de período do ano: exposição da faixa = vivos no fim do ano + metade das mortes dela
        /// (quem morreu viveu em média meio ano). Só materializados têm idade; o pool fica fora (e não morre).</summary>
        private double LifeExpectancy(int bandYears)
        {
            int count = Math.Max(Ages.Count == 0 ? 0 : Ages.Max() / bandYears + 1, DeathsByBand.Count);
            if (count == 0 || Deaths == 0) return 0;

            var bands = new List<AgeBand>();
            for (int i = 0; i < count; i++)
            {
                long deaths = i < DeathsByBand.Count ? DeathsByBand[i] : 0;
                long alive = Ages.LongCount(a => a / bandYears == i);
                bands.Add(new AgeBand(bandYears, deaths, alive + deaths / 2.0));
            }

            return LifeTable.LifeExpectancyAtBirth(bands);
        }
    }
}
