using System.Globalization;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Emergence;

/// <summary>Tecnologia como composição de eixos (emergence-first-slice, ADR-0013), <c>Yearly</c>. Numa cidade onde a pressão de
/// trajeto longo, a habilidade de quem vive nela e o estoque de recurso coincidem, abre um protótipo: gasta o recurso (registrado
/// como consumido, então a conservação fecha) e agenda a conclusão no <see cref="EventScheduler"/>. O vetor de eixos nasce de
/// pressão, habilidade e estoque mais um sorteio do stream (cidade, ano). Ao concluir, o limiar de novidade decide entre variação
/// de uma tecnologia da cultura e entidade nova; a adoção espalha por familiaridade entre cidades da mesma cultura. Sem nome:
/// a tecnologia existe e já encurta o trajeto de mercado de quem a adotou (<see cref="Mobility"/>).</summary>
[LivingCapability("EMERGENCE", Events = [WorldEventKind.TechnologyDiscovered, WorldEventKind.TechnologyAdopted], Consumers = ["behavior.travel"])]
public sealed class TechDiscoverySystem : ISimulationSystem
{
    public const string SystemName = "tech-discovery";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Yearly;

    public void Tick(WorldState world, TickContext ctx)
    {
        var rules = world.EmergenceRules;
        if (!rules.Enabled) return;

        var residents = AliveResidentsByCity(world);
        var pending = PendingPrototypeCities(world);
        var marketIndex = MarketIndex.BuildForTick(world);
        long year = ctx.CurrentTick / world.Calendar.HoursPerYear;

        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
        {
            if (pending.Contains(city.Id) || !residents.TryGetValue(city.Id, out var people)) continue;

            var pressure = Pressure(world, city.Id, marketIndex, rules);
            if (pressure.Affected < rules.MinAffectedHouseholds) continue;

            double bestSkill = 0;
            foreach (var npc in people)
                foreach (var value in npc.Skills.Values.Values)
                    if (value > bestSkill) bestSkill = value;
            if (bestSkill < rules.MinSkill) continue;

            var resource = new ResourceType(rules.PrototypeResourceId);
            long stock = city.Stock.GetValueOrDefault(resource);
            if (stock < rules.PrototypeResourceCost) continue;
            bool bench = LivingWorld.Simulation.Invention.PrototypeBench.On(world);
            var maker = bench ? Maker(world, people) : null;
            if (bench && maker is null) continue;

            if (rules.PrototypeResourceCost > 0)
            {
                if (!city.WithdrawStock(resource, rules.PrototypeResourceCost).IsSuccess) continue;
                world.RecordResourceConsumed(resource, rules.PrototypeResourceCost);
            }

            var vector = Compose(rules, pressure.MeanTicks, bestSkill, stock, ctx.OneShot($"emergence-{city.Id.Value}-{year}"));
            var culture = LivingWorld.Simulation.Cultures.CultureMechanic.DominantOf(world, city.Id, people[0].Culture);
            string payload = $"{city.Id.Value}|{culture.Id.ToString(CultureInfo.InvariantCulture)}|{vector.Key}";
            // #196: com a invenção no mundo, o mais hábil da cidade faz o protótipo na bancada dele, com o material do largo; o prazo vira as
            // horas que ele daria nesse tempo
            if (maker is not null)
            {
                long days = Math.Max(1, rules.PrototypeTicks / world.Calendar.HoursPerDay);
                LivingWorld.Simulation.Invention.PrototypeBench.OpenTechnique(world, ctx, maker, $"M|{maker.Id.Value}|{payload}", city.Location,
                    days * world.InventionRules!.FreeHoursEmployed * 60);
                continue;
            }
            ctx.ScheduleEvent(ctx.CurrentTick + rules.PrototypeTicks, SystemName, payload);
        }

        // AD-176: a técnica de calçar entra pelo mesmo caminho (pressão da rua de terra batida, habilidade, trecho de teste)
        LivingWorld.Simulation.Cities.Streets.PavingTechnique.Tick(world, ctx, residents, PendingPavingCities(world), SystemName);
        LivingWorld.Simulation.Cities.Wells.WellTechnique.Tick(world, ctx, residents); // #194: e a de cavar poço

        Spread(world, ctx, residents);
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        var rules = world.EmergenceRules;
        if (!rules.Enabled || evt.Payload is null) return;
        if (evt.Payload.StartsWith(LivingWorld.Simulation.Cities.Streets.PavingTechnique.PayloadPrefix, StringComparison.Ordinal))
        {
            LivingWorld.Simulation.Cities.Streets.PavingTechnique.Handle(world, ctx, evt.Payload);
            return;
        }

        Discover(world, ctx, evt.Payload);
    }

    /// <summary>#196: quem faz o protótipo da cidade: o adulto com mais habilidade × horas livres por dia (as da rotina menos a ida e a
    /// volta do emprego), sem outro na bancada (empate: o de menor id). O mais hábil que trabalha longe não tem hora para a peça.</summary>
    private static LivingWorld.Domain.Population.Npc? Maker(WorldState world, List<LivingWorld.Domain.Population.Npc> people)
    {
        LivingWorld.Domain.Population.Npc? best = null;
        double top = -1;
        foreach (var npc in people)
        {
            if (npc.Household is null || npc.AgeYears(world.CurrentDate) < world.InventionRules!.MinInventorAgeYears
                || LivingWorld.Simulation.Invention.PrototypeBench.Busy(world, npc.Id.Value)
                || LivingWorld.Simulation.Invention.PrototypeBench.TooFrail(world, npc)) continue;
            double skill = 0;
            foreach (var value in npc.Skills.Values.Values) if (value > skill) skill = value;
            double free = world.InventionRules!.FreeHoursIdle;
            if (npc.Employer is { } job && world.FindWorkplace(job) is { } work && world.FindHousehold(npc.Household.Value) is { } home)
                free = world.InventionRules.FreeHoursEmployed - 2.0 * LivingWorld.Simulation.Economy.Market.TravelTicksCache.Between(world.Map, home.Location, work.Location);
            if (free <= 0) continue;
            skill = (1 + skill) * free;
            if (skill > top || (skill == top && npc.Id.Value < best!.Id.Value)) { top = skill; best = npc; }
        }
        return best;
    }

    internal static void Discover(WorldState world, TickContext ctx, string payload)
    {
        var rules = world.EmergenceRules;
        var parts = payload.Split('|');
        if (parts.Length != 3) return;
        var cityId = new CityId(Guid.Parse(parts[0]));
        var culture = new CultureId(int.Parse(parts[1], CultureInfo.InvariantCulture));
        var vector = new TechnologyVector(parts[2].Split('.').Select(a => int.Parse(a, CultureInfo.InvariantCulture)).ToArray());

        string? variationOf = null;
        int nearest = int.MaxValue;
        foreach (var known in world.Technologies)
        {
            if (!LivingWorld.Simulation.Cultures.CultureMechanic.Knows(world, known, culture) || known.Category != EmergenceRules.MobilityCategory) continue;
            int distance = known.Vector.DistanceTo(vector);
            if (distance < nearest) { nearest = distance; variationOf = known.Vector.Key; }
        }
        if (nearest >= rules.NoveltyThreshold) variationOf = null;

        // Protótipo de uma cidade fundida depois de agendado: a origem segue sendo ela (história), mas quem adota é a
        // cidade ativa que a absorveu, nunca a lápide (#114).
        var adopter = world.FindActiveCity(cityId)?.Id ?? cityId;
        var born = new Technology(culture, EmergenceRules.MobilityCategory, vector, ctx.CurrentTick, cityId, variationOf, [adopter]);
        world.AddTechnology(born);
        ctx.LogEvent(
            WorldEventKind.TechnologyDiscovered, $"{cityId.Value}|{culture.Id}|{vector.Key}|{variationOf ?? ""}",
            sourceSystem: SystemName);
        LivingWorld.Simulation.Naming.Denominating.AtBirth(world, ctx, born);
    }

    private static TechnologyVector Compose(EmergenceRules rules, double meanTicks, double bestSkill, long stock, WorldRng rng)
    {
        int max = rules.AxisMax;
        int pressureLevel = (int)Math.Min(max, meanTicks * max / (4.0 * rules.PressureTravelTicks));
        int skillLevel = (int)Math.Min(max, bestSkill * max / 100.0);
        int stockLevel = rules.PrototypeResourceCost == 0
            ? max / 2
            : (int)Math.Min(max, stock * max / (4.0 * rules.PrototypeResourceCost));
        int[] levels = [pressureLevel, skillLevel, stockLevel];

        var axes = new int[rules.AxisCount];
        for (int i = 0; i < axes.Length; i++)
        {
            int jitter = (int)Math.Floor(rng.NextDouble() * 5) - 2;
            axes[i] = Math.Clamp(levels[i % levels.Length] + jitter, 0, max);
        }
        return new TechnologyVector(axes);
    }

    private readonly record struct PressureReading(int Affected, double MeanTicks);

    /// <summary>Domicílios da cidade cujo trajeto até o mercado (já com a mobilidade adotada) passa do limiar.</summary>
    private static PressureReading Pressure(WorldState world, CityId city, MarketIndex marketIndex, EmergenceRules rules)
    {
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        int bonus = Mobility.BonusPct(world, city);
        int affected = 0;
        long total = 0;
        foreach (var household in world.Households)
        {
            if (household.City != city) continue;
            var market = marketIndex.NearestSelling(household.Location, food, water);
            if (market is null) continue;

            long ticks = Mobility.Apply(LivingWorld.Simulation.Cities.Streets.StreetRoutes.Ticks(world, household.Location, market.Location), bonus); // AD-176: pela rota
            if (ticks < rules.PressureTravelTicks) continue;
            affected++;
            total += ticks;
        }
        return new PressureReading(affected, affected == 0 ? 0 : (double)total / affected);
    }

    private static Dictionary<CityId, List<LivingWorld.Domain.Population.Npc>> AliveResidentsByCity(WorldState world)
    {
        var byCity = new Dictionary<CityId, List<LivingWorld.Domain.Population.Npc>>();
        foreach (var npc in world.Npcs)
        {
            if (!npc.IsAlive) continue;
            if (!byCity.TryGetValue(npc.City, out var list)) byCity[npc.City] = list = [];
            list.Add(npc);
        }
        return byCity;
    }

    private static HashSet<CityId> PendingPrototypeCities(WorldState world)
    {
        var cities = new HashSet<CityId>();
        foreach (var evt in world.Scheduler.Snapshot())
            if (evt.SystemName == SystemName && evt.Payload is { } payload
                && !payload.StartsWith(LivingWorld.Simulation.Cities.Streets.PavingTechnique.PayloadPrefix, StringComparison.Ordinal))
                cities.Add(new CityId(Guid.Parse(payload.Split('|')[0])));
        if (world.Invention?.Prototypes is { } benches) // #196: o protótipo da cidade na bancada de alguém
            foreach (var work in benches) if (work.Payload.StartsWith("M|", StringComparison.Ordinal)) cities.Add(new CityId(work.City));
        return cities;
    }

    private static HashSet<string> PendingPavingCities(WorldState world)
    {
        var prefix = LivingWorld.Simulation.Cities.Streets.PavingTechnique.PayloadPrefix;
        var cities = new HashSet<string>();
        foreach (var evt in world.Scheduler.Snapshot())
            if (evt.SystemName == SystemName && evt.Payload is { } payload && payload.StartsWith(prefix, StringComparison.Ordinal))
                cities.Add(payload[prefix.Length..].Split('|')[0]);
        return cities;
    }

    /// <summary>Uma cidade da mesma cultura adota a tecnologia quando alguém dela tem vínculo (confiança + afeto) forte com
    /// alguém de uma cidade que já a usa.</summary>
    private static void Spread(
        WorldState world, TickContext ctx, Dictionary<CityId, List<LivingWorld.Domain.Population.Npc>> residents)
    {
        var rules = world.EmergenceRules;
        for (int index = 0; index < world.Technologies.Count; index++)
        {
            var tech = world.Technologies[index];
            if (tech.IsVariation) continue;

            var adopters = new HashSet<CityId>(tech.AdoptedBy);
            var newcomers = new List<CityId>();
            foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
            {
                if (adopters.Contains(city.Id) || !residents.TryGetValue(city.Id, out var people)) continue;
                if (!LivingWorld.Simulation.Cultures.CultureMechanic.Knows(world, tech,
                    LivingWorld.Simulation.Cultures.CultureMechanic.DominantOf(world, city.Id, people[0].Culture))) continue;
                if (HasTieTo(world, people, adopters, rules.SpreadAffinity)) newcomers.Add(city.Id);
            }
            if (newcomers.Count == 0) continue;

            world.ReplaceTechnology(index, tech with { AdoptedBy = [.. tech.AdoptedBy, .. newcomers] });
            foreach (var city in newcomers)
                ctx.LogEvent(
                    WorldEventKind.TechnologyAdopted, $"{city.Value}|{tech.Culture.Id}|{tech.Vector.Key}",
                    sourceSystem: SystemName);
        }
    }

    private static bool HasTieTo(
        WorldState world, List<LivingWorld.Domain.Population.Npc> people, HashSet<CityId> adopters, double affinity)
    {
        foreach (var npc in people)
        {
            foreach (var target in world.RelationshipTargetsOf(npc.Id))
            {
                if (world.FindNpc(target) is not { } other || !adopters.Contains(other.City)) continue;
                var tie = world.Relationships[new RelationshipKey(npc.Id, target)];
                if (tie.Trust + tie.Affection >= affinity) return true;
            }
        }
        return false;
    }
}
