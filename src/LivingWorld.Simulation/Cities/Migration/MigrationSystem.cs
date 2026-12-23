using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Migration;

// SPEC_DEVIATION: design.md não define a fórmula de pontuação por cidade — só que
// os 4 fatores (emprego, comida, segurança, laços familiares) são pesados por CityRules (R3).
// Cada fator normalizado em [0,1], score = soma dos pesos * nível:
//   - Emprego: fração de materializados da cidade com Npc.Employer != null.
//   - Comida: mesmo nível 0-100 de CityGrowthSystem.FoodStock, normalizado pra [0,1].
//   - No destino (#141) os dois são o que a casa acharia ao chegar: contam ela, quem já está a caminho, as vagas abertas e a comida das
//     oficinas de lá. Antes a cidade vazia valia 1.0 em ambos e quem estava a caminho não contava: na carestia todas as casas iam juntas
//     para a vila deserta (157 de 173 pessoas numa estação), a lavoura ficava sem gente e o mundo morria de fome.
//   - Segurança: nenhuma fonte de dado existe em Foundation — nível sempre neutro 0.5.
//   - Laços familiares: fração de MotherId/FatherId/Spouse vivos do household que já residem na
//     cidade candidata.
// Só household materializado e sob uma necessidade real decide (falta de emprego/comida,
// residência fora dos bounds ou escassez total de terra). O score escolhe o destino; ele não é,
// sozinho, motivo para abandonar uma vida estável.

/// <summary>Household/NPC materializado decide migrar pesando emprego/comida/segurança/laços
/// familiares — inicia deslocamento para o destino; <see
/// cref="RelocationArrivalSystem"/> só muda <see cref="CityId"/> na chegada.</summary>
[LivingCapability("MIGRATION", Consumers = ["map.migration"])]
public sealed class MigrationSystem : ISimulationSystem
{
    public const string SystemName = "cities-migration";

    // dynamic-city-growth post-ship fix (user-reported, 2026-08-23): two cities close enough to
    // legitimately coexist (now supported after the CityBoundsResolver/MigrationSystem-adjacent
    // fixes that day) made households flip-flop daily -- moving a household shifts the very
    // population/food counts (EmploymentLevel/FoodLevel, both recomputed live) that feed
    // tomorrow's score for the OTHER city, so a strict `score > bestScore` self-reinforcingly
    // ping-pongs. ScoreOf's scale is weight-dependent (CityRules configures each weight freely,
    // not normalized to sum to 1), so a relative margin -- not a fixed additive one -- is the
    // only choice that stays proportionate to whatever weights a scenario configures. 15% chosen
    // as a "meaningful, not marginal" improvement threshold, matching the real-world intuition a
    // household relocates for a substantial gain, not a rounding-error one; no cooldown/timer
    // added since a plain margin is enough to stop the oscillation this file's own tests reproduce
    // (see MigrationSystemTests) and every other rule in this file is already timer-free.
    private const double HysteresisMargin = 0.15;

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    // dynamic-city-growth (Edge Case: mapa sem célula livre em lugar nenhum): footprint
    // representativo de "casa" só pra sondar escassez de terra via CityOccupancy.IsLandScarce —
    // não corresponde a nenhum prédio real, é só uma sonda de tamanho plausível.
    private static readonly IReadOnlyList<CellCoord> LegacyProbeShape =
        BuildingFootprintGenerator.Generate(new BuildingId(1), buildingTypeId: 1).Select(c => c.Cell).ToList();

    /// <summary>#214: com o motor dimensionando os prédios, a sonda é a menor casa comum (a de uma família sem moradores conhecidos).</summary>
    private static IReadOnlyList<CellCoord> ProbeShapeOf(WorldState world)
    {
        if (world.CityRules.EffectiveLayout().Sizes is not { } sizes) return LegacyProbeShape;
        var shape = BuildingSizing.ShapeFor(new BuildingNeed(BuildingUse.Dwelling, 0), BuildingMaterial.WoodWall, 1, 0, sizes);
        return BuildingFootprintGenerator.Generate(new BuildingId(1), buildingTypeId: 1, 0, shape).Select(c => c.Cell).ToList();
    }

    public void Tick(WorldState world, TickContext ctx)
    {
        var activeCities = world.ActiveCities().OrderBy(city => city.Id.Value).ToList();
        if (!world.CityRules.Enabled || activeCities.Count < 2) return;
        var rules = world.CityRules;
        // ponytail: cache por CityId dentro do Tick (não por household) — households da mesma
        // cidade não repetem o scan de mapa inteiro; cachear entre ticks só se aparecer no profiling.
        var scarcityCache = new Dictionary<CityId, bool>();
        IReadOnlyList<CellCoord>? probe = null;
        bool IsLandScarce(CityId cityId)
        {
            if (scarcityCache.TryGetValue(cityId, out var cached)) return cached;
            var city = world.FindActiveCity(cityId);
            bool scarce = city is not null && CityOccupancy.IsLandScarce(world, city, probe ??= ProbeShapeOf(world));
            scarcityCache[cityId] = scarce;
            return scarce;
        }

        SafetyCache? safetyCache = null;
        Dictionary<CityId, int>? onTheWay = null;
        var grownBounds = new Dictionary<CityId, (long Population, CityBounds Bounds)>();
        foreach (var household in world.Households.OrderBy(h => h.Id.Value).ToList())
        {
            if (household.PendingRelocationCity is not null) continue;
            var head = world.FindNpc(household.Head);
            if (head is not { IsAlive: true }) continue; // só household materializado decide

            var currentCity = head.City;
            // #141: a falta de chão é do mapa inteiro, igual em toda cidade: quem já tem casa não ganha nada em sair dela. Antes, com o
            // mapa cheio, todas as casas mudavam de cidade todo dia (1 260 mudanças por mês em 42 casas) e a vila morria na estrada.
            bool landScarce = household.Dwelling is null && IsLandScarce(currentCity);
            if (!NeedsMigration(world, rules, household, head, landScarce, activeCities, grownBounds)) continue;

            City? bestCity = null;
            // Edge case (dynamic-city-growth): mapa sem célula livre em lugar nenhum força o score de
            // "ficar" pro mínimo teórico, sem afetar o score de nenhuma cidade candidata.
            var safety = safetyCache ??= new SafetyCache();
            double bestScore = landScarce ? double.NegativeInfinity : ScoreOf(world, rules, household, currentCity, safety, newcomers: 0);
            onTheWay ??= OnTheWay(world);
            int mouths = AliveMembers(world, household);

            foreach (var candidate in activeCities)
            {
                if (candidate.Id == currentCity) continue;
                double score = ScoreOf(world, rules, household, candidate.Id, safety,
                    newcomers: onTheWay.GetValueOrDefault(candidate.Id) + mouths);
                // Hysteresis: a candidate must beat bestScore by more than HysteresisMargin
                // (relative) to be worth relocating for -- see HysteresisMargin doc above. When
                // bestScore is double.NegativeInfinity (land-scarce "ficar" case above), the
                // margin stays NegativeInfinity too, so any finite score still wins unconditionally
                // (land scarcity must always force relocation, never gated by the margin).
                if (score > bestScore * (1 + HysteresisMargin))
                {
                    bestScore = score;
                    bestCity = candidate;
                }
            }

            if (bestCity is null) continue;

            LivingWorld.Simulation.Population.Family.ServiceSystem.Dismiss(world, ctx, household, "mudanca"); // #192: o criado não vai com a casa
            household.BeginRelocation(bestCity.Id);
            onTheWay[bestCity.Id] = onTheWay.GetValueOrDefault(bestCity.Id) + mouths;
            foreach (var memberId in household.Members)
            {
                var member = world.FindNpc(memberId);
                if (member is not { IsAlive: true } || member.City != currentCity) continue;
                member.JoinHousehold(household.Id);
                member.SetCurrentAction(ActionType.Travel, ctx.CurrentTick);
            }
        }
    }

    private static int AliveMembers(WorldState world, Household household) => household.Members.Count(id => world.FindNpc(id) is { IsAlive: true });

    /// <summary>Quantas pessoas já estão de mudança para cada cidade.</summary>
    private static Dictionary<CityId, int> OnTheWay(WorldState world)
    {
        var coming = new Dictionary<CityId, int>();
        foreach (var household in world.Households)
            if (household.PendingRelocationCity is { } destination)
                coming[destination] = coming.GetValueOrDefault(destination) + AliveMembers(world, household);
        return coming;
    }

    private static bool NeedsMigration(
        WorldState world, CityRules rules, Household household, Npc head, bool landScarce,
        IReadOnlyList<City> activeCities, Dictionary<CityId, (long Population, CityBounds Bounds)> grownBounds)
    {
        if (landScarce || household.IsHomeless)
            return true;

        long aliveMembers = AliveMembers(world, household);
        var foodResource = new ResourceType(world.EconomyRules.FoodResourceId);
        double minimumFood = aliveMembers * (1.0 - rules.FoodShortageThreshold / 100.0);
        bool householdLacksFood = household.Stock.GetValueOrDefault(foodResource) < minimumFood;
        bool cityLacksFood = FoodLevel(world, head.City) < 1.0 - rules.FoodShortageThreshold / 100.0;
        if (householdLacksFood && cityLacksFood)
            return true;

        if (world.EconomyRules.Enabled && head.Employer is null
            && activeCities.Any(city => city.Id != head.City && HasVacancyFor(world, head, city.Id)))
            return true;

        var city = world.FindActiveCity(head.City);
        if (city is null)
            return true;

        // #251 (custo): o limite crescido é da cidade (prédios e população), não da casa: um por cidade e população no tick,
        // não um por casa (com o dobro de casas, refazer as caixas dos prédios por família dobrava a alocação do sistema).
        long population = CityPopulationQuery.Population(world, city.Id);
        if (!grownBounds.TryGetValue(city.Id, out var known) || known.Population != population)
            grownBounds[city.Id] = known = (population, CityOccupancy.ResolveGrownBounds(world, city, population).Bounds);
        var bounds = known.Bounds;
        // A posição corrente pode estar fora da cidade por trabalho, visita ou deslocamento.
        // Só a residência estável fora dos bounds representa falta real de moradia local.
        return !bounds.Contains(household.Location);
    }

    private static bool HasVacancyFor(WorldState world, Npc npc, CityId cityId)
    {
        if (!world.EconomyCatalog.LocationTypeByProfession.TryGetValue(npc.Profession.Id, out int locationTypeId))
            return false;

        return world.Workplaces.Any(workplace =>
            workplace.City == cityId
            && workplace.LocationType.Id == locationTypeId
            && workplace.Employees.Count < workplace.MaxVacancies);
    }

    private static double ScoreOf(WorldState world, CityRules rules, Household household, CityId cityId, SafetyCache safety, int newcomers) =>
        rules.MigrationEmploymentWeight * EmploymentLevel(world, cityId, newcomers)
        + rules.MigrationFoodWeight * FoodLevel(world, cityId, newcomers)
        + rules.MigrationSecurityWeight * SecurityLevel(world, household, cityId, safety) // ver SPEC_DEVIATION acima
        + rules.MigrationFamilyTiesWeight * FamilyTiesLevel(world, household, cityId);

    /// <summary>Por tick: limite crescido e parte suja (casas de sujeira ≥ <c>DenseSqualor</c>) de cada cidade, calculados uma vez.</summary>
    internal sealed class SafetyCache
    {
        public readonly Dictionary<CityId, (LivingWorld.Domain.Cities.Spatial.CityBounds Bounds, double DenseShare)> Cities = [];
        public readonly List<Npc> Members = [];
    }

    private static bool Knows(LivingWorld.Simulation.Crime.CrimeCase c, List<Npc> members)
    {
        foreach (var m in members)
        {
            if (c.Victim == m.Id.Value) return true;
            foreach (var k in c.Knowers)
                if (k.Npc == m.Id.Value) return true;
        }
        return false;
    }

    /// <summary>AD-192: a segurança da cidade para esta casa (0–1). Antes 0,5 fixo (nenhuma fonte de dado); agora 0,5 × (1 − medo),
    /// medo = os crimes que a casa conhece lá (vítima ou boato, <c>RegardPerCrime</c> cada) + a aversão média dos adultos ao bairro
    /// sujo × a parte suja da cidade. Sem crime conhecido e sem aversão, os 0,5 de sempre.</summary>
    internal static double SecurityLevel(WorldState world, Household household, CityId cityId, SafetyCache safety)
    {
        var streets = world.StreetRules;
        if (!streets.QuarterInMigration || world.FindActiveCity(cityId) is not { } city) return 0.5;
        if (!safety.Cities.TryGetValue(cityId, out var known))
        {
            var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, cityId)).Bounds;
            int houses = 0, dense = 0;
            foreach (var b in world.Buildings)
            {
                if (b.City != cityId || b.Position is null || b.UnderWork is not null || !CityOccupancy.IsDwelling(world, b.BuildingTypeId)) continue;
                houses++;
                if (Quarter.PlaceSqualor(world, b) >= streets.DenseSqualor) dense++;
            }
            safety.Cities[cityId] = known = (bounds, houses == 0 ? 0 : dense / (double)houses);
        }
        var members = safety.Members;
        members.Clear();
        foreach (var id in household.Members)
            if (world.FindNpc(id) is { IsAlive: true } m) members.Add(m);
        double crimes = 0;
        if (world.Crime is { } ledger)
            foreach (var c in ledger.Cases)
            {
                if (c.City != cityId.Value) continue;
                if (Knows(c, members)) crimes++;
            }
        double fear = Math.Clamp(crimes * streets.RegardPerCrime / Math.Max(1, members.Count)
            + Quarter.HouseholdAversion(world, members, city, known.Bounds) * known.DenseShare, 0, 1);
        return 0.5 * (1 - fear);
    }

    /// <summary>Parte dos moradores com trabalho; com <paramref name="newcomers"/> &gt; 0, a que haveria depois de eles chegarem e
    /// tomarem as vagas abertas.</summary>
    private static double EmploymentLevel(WorldState world, CityId cityId, int newcomers)
    {
        int people = 0, employed = 0, openings = 0;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.City != cityId) continue;
            people++;
            if (npc.Employer is not null) employed++;
        }
        if (people + newcomers == 0) return 1.0;
        if (newcomers > 0)
            foreach (var workplace in world.Workplaces)
                if (workplace.City == cityId && !workplace.Closed) openings += Math.Max(0, workplace.MaxVacancies - workplace.Employees.Count);
        return (employed + Math.Min(openings, newcomers)) / (double)(people + newcomers);
    }

    /// <summary>Rações por morador nas despensas da cidade (até 1); com <paramref name="newcomers"/> &gt; 0, contando com eles e com a
    /// comida guardada nas oficinas de lá.</summary>
    private static double FoodLevel(WorldState world, CityId cityId, int newcomers = 0)
    {
        long population = CityPopulationQuery.Population(world, cityId) + newcomers;
        if (population <= 0) return 1.0;
        var foodResource = new ResourceType(world.EconomyRules.FoodResourceId);
        long food = world.Households.Where(h => h.City == cityId).Sum(h => h.Stock.GetValueOrDefault(foodResource));
        if (newcomers > 0) food += world.Workplaces.Where(w => w.City == cityId).Sum(w => w.Stock.GetValueOrDefault(foodResource));
        return Math.Min(1.0, food / (double)population);
    }

    private static double FamilyTiesLevel(WorldState world, Household household, CityId cityId)
    {
        var ties = new List<NpcId>();
        foreach (var memberId in household.Members)
        {
            var member = world.FindNpc(memberId);
            if (member is null) continue;
            if (member.MotherId is { } m) ties.Add(m);
            if (member.FatherId is { } f) ties.Add(f);
            if (member.Spouse is { } s) ties.Add(s);
        }
        if (ties.Count == 0) return 0.0;

        int inCity = ties.Count(id => world.FindNpc(id) is { IsAlive: true } relative && relative.City == cityId);
        return inCity / (double)ties.Count;
    }
}
