using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Migration;

// SPEC_DEVIATION: design.md não define a fórmula de pontuação por cidade — só que
// os 4 fatores (emprego, comida, segurança, laços familiares) são pesados por CityRules (R3).
// Cada fator normalizado em [0,1], score = soma dos pesos * nível:
//   - Emprego: fração de materializados da cidade com trabalho (WorldState.HasWork).
//   - Comida: mesmo nível 0-100 de CityGrowthSystem.FoodStock, normalizado pra [0,1].
//   - #141: os dois são os da cidade com a casa morando nela, pela mesma conta para ficar e para ir (MigrationOutlook): contam ela, quem
//     já está a caminho, as vagas do ofício de cada um e a comida das oficinas. Antes a cidade vazia valia 1.0 em ambos e quem estava a caminho não contava: na carestia todas as casas iam juntas
//     para a vila deserta (157 de 173 pessoas numa estação), a lavoura ficava sem gente e o mundo morria de fome.
//   - Com cozinha de carestia aberta (#191), o nível de comida é outro: por quantos dos dias até a ceifa há comida, contando a panela, e quem está
//     sem comida não muda para onde há menos (#1197). A conta segue a mesma para ficar e para ir.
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
        if (!world.CityRules.Enabled || activeCities.Count < 2 || LivingWorld.Simulation.Climate.Gales.HoldsDepartures(world)) return; // #966: a mudança espera o vendaval
        var rules = world.CityRules;
        // ponytail: cache por CityId dentro do Tick (não por household) — households da mesma
        // cidade não repetem o scan de mapa inteiro; cachear entre ticks só se aparecer no profiling.
        var scarcityCache = new Dictionary<CityId, bool>();
        var outlook = new MigrationOutlook(world);
        Dictionary<CityId, List<Building>>? emptyHomes = null;
        Dictionary<BuildingId, int>? tenants = null;
        IReadOnlyList<CellCoord>? probe = null;
        bool IsLandScarce(CityId cityId)
        {
            if (scarcityCache.TryGetValue(cityId, out var cached)) return cached;
            var city = world.FindActiveCity(cityId);
            bool scarce = city is not null && CityOccupancy.IsLandScarce(world, city, probe ??= ProbeShapeOf(world));
            scarcityCache[cityId] = scarce;
            return scarce;
        }
        // #171: casa vazia tem dono: só é teto para esta casa a que ele lhe daria (de parente, da comuna, comprada ou alugada)
        bool HasRoof(CityId cityId, Household household)
        {
            if (!(emptyHomes ??= EmptyHomes(world)).TryGetValue(cityId, out var empty)) return false;
            int open = empty.Count, coming = outlook.HomesComingTo(cityId);
            if (open <= coming || !world.TenureOn) return open > coming;
            double demand = Economy.Tenure.HousePricing.Demand(world, cityId, tenants ??= DwellingCapacity.TenantsByBuilding(world));
            open = 0;
            foreach (var b in empty)
                if (Economy.Tenure.HouseMarket.OfferFor(world, household, b, demand) is not null && ++open > coming) return true;
            return false;
        }

        // #764: o medo da doença, uma vez por cidade no tick; sem doente no mundo, nada
        var flight = world.DiseaseRules.Evolution is { HouseholdFlightFear: not null } evolution && world.Infections.Count > 0 ? evolution : null;
        var fears = flight is null ? null : activeCities.ToDictionary(c => c.Id, c => Health.DiseaseEvolution.CityFear(world, c.Id));
        double Calm(CityId id) => fears is null ? 1 : 1 / (1 + flight!.FlightPerFear * fears.GetValueOrDefault(id));

        var tales = LivingWorld.Simulation.History.Towns.TownTales.Of(world); // #987: o que se conta de cada cidade
        SafetyCache? safetyCache = null;
        var grownBounds = new Dictionary<CityId, (long Population, CityBounds Bounds)>();
        foreach (var household in world.Households.OrderBy(h => h.Id.Value).ToList())
        {
            if (household.PendingRelocationCity is not null || SoloHousehold.IsConductedAlone(world, household)) continue;
            var head = world.FindNpc(household.Head);
            if (head is not { IsAlive: true }) continue; // só household materializado decide
            bool conducted = HasConductedAdult(world, household); // #923, #955: a mudança levaria junto quem é conduzido: vira proposta a ele

            var currentCity = head.City;
            // #141: a falta de chão é do mapa inteiro, igual em toda cidade: quem já tem casa não ganha nada em sair dela. Antes, com o
            // mapa cheio, todas as casas mudavam de cidade todo dia (1 260 mudanças por mês em 42 casas) e a vila morria na estrada.
            bool landScarce = household.Dwelling is null && IsLandScarce(currentCity);
            // a casa que fechou a porta espera nela; a outra foge da cidade temida
            bool flees = fears is not null && fears.GetValueOrDefault(currentCity) >= flight!.HouseholdFlightFear && !world.IsHouseClosed(household.Id);
            if (!flees && !NeedsMigration(world, rules, household, head, landScarce, activeCities, grownBounds, outlook)) continue;

            // Sem casa e sem chão para fazer uma em lugar nenhum, só uma casa vazia muda a vida dela: se a cidade não tem nenhuma e outra tem
            // (além das que esperam quem já está a caminho), ela vai para lá. Sem casa vazia no mapa, compara as cidades como as outras.
            // #1426: quem tem trabalho aqui, ou veio há pouco pela vaga que ainda está aberta, não larga a cidade por um teto: a casa que deixou vazia ao vir o chamava de volta no dia seguinte.
            bool roofElsewhere = landScarce && !HasLivingHere(world, rules, household, head) && !HasRoof(currentCity, household) && activeCities.Any(c => c.Id != currentCity && HasRoof(c.Id, household));

            City? bestCity = null;
            var safety = safetyCache ??= new SafetyCache();
            double bestScore = roofElsewhere ? double.NegativeInfinity : Calm(currentCity) * (tales?.Pull(household, currentCity, currentCity) ?? 1) * ScoreOf(world, rules, household, currentCity, safety, outlook);

            // #1197: na carestia, a casa sem comida não troca a cidade da panela por uma com menos comida (nem por emprego: não haveria o que comprar)
            // #141: e quem tem trabalho não o larga por uma cidade que também passa falta. Antes ia por uma fração de ração a mais, que era a despensa
            // dos que chegavam: a vila inteira mudava-se em cinco dias para outra faminta, a lavoura ficava sem ninguém e o mundo morria na estrada.
            double leastFood = roofElsewhere || household.LostHome || !LacksFood(world, rules, household) ? 0
                : Economy.Relief.DearthKitchen.AnyOpen(world) ? outlook.FoodLevel(currentCity, household)
                : world.HasWork(head) ? 1.0 - rules.FoodShortageThreshold / 100.0 : 0;
            foreach (var candidate in activeCities)
            {
                if (candidate.Id == currentCity || (roofElsewhere && !HasRoof(candidate.Id, household))) continue;
                if (leastFood > 0 && outlook.FoodLevel(candidate.Id, household) < leastFood) continue;
                double score = Calm(candidate.Id) * (tales?.Pull(household, currentCity, candidate.Id) ?? 1) * ScoreOf(world, rules, household, candidate.Id, safety, outlook);
                // Hysteresis: a candidate must beat bestScore by more than HysteresisMargin
                // (relative) to be worth relocating for -- see HysteresisMargin doc above. When
                // bestScore is double.NegativeInfinity (roof-elsewhere case above), the margin stays
                // NegativeInfinity too, so any finite score still wins unconditionally.
                if (score > bestScore * (1 + HysteresisMargin))
                {
                    bestScore = score;
                    bestCity = candidate;
                }
            }

            if (bestCity is null) continue;

            if (conducted) LivingWorld.Simulation.Players.LifeOfferActs.AskMove(world, household, head, bestCity);
            else
            {
                Relocate(world, ctx, household, currentCity, bestCity.Id);
                outlook.SetOut(household, bestCity.Id);
            }
        }
    }

    internal static void Relocate(WorldState world, TickContext ctx, Household household, CityId from, CityId to)
    {
        LivingWorld.Simulation.Population.Family.ServiceSystem.Dismiss(world, ctx, household, "mudanca"); // #192: o criado não vai com a casa
        household.BeginRelocation(to);
        foreach (var memberId in household.Members)
        {
            var member = world.FindNpc(memberId);
            if (member is not { IsAlive: true } || member.City != from) continue;
            member.JoinHousehold(household.Id);
            member.SetCurrentAction(ActionType.Travel, ctx.CurrentTick);
        }
        LivingWorld.Simulation.Population.Family.ChildCare.HouseLeaves(world, household, ctx.CurrentTick); // #201
    }

    /// <summary>Casas prontas e sem ninguém, dentro de cada cidade: as que <c>BuildWorks</c> dá a quem está sem casa.</summary>
    private static Dictionary<CityId, List<Building>> EmptyHomes(WorldState world)
    {
        var empty = new Dictionary<CityId, List<Building>>();
        var bounds = new Dictionary<CityId, CityBounds>();
        foreach (var b in world.Buildings)
        {
            if (b.Position is not { } at || b.UnderWork is not null || !CityOccupancy.IsDwelling(world, b.BuildingTypeId) || LivingWorld.Simulation.Fire.Fires.Uninhabitable(world, b.Id.Value)) continue;
            if (world.CityCatalog.BuildingRecipes.TryGetValue(b.BuildingTypeId, out var recipe) && recipe.Lodging is not null) continue;
            if (world.HouseholdsIn(b.Id).Any(h => !h.IsEmpty) || world.FindActiveCity(b.City) is not { } city) continue;
            if (!bounds.TryGetValue(city.Id, out var limits))
                bounds[city.Id] = limits = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
            if (!limits.Contains(at) || LivingWorld.Simulation.Extraordinary.Afterlife.Haunting.Shunned(world, b.Id)) continue;
            if (!empty.TryGetValue(city.Id, out var list)) empty[city.Id] = list = [];
            list.Add(b);
        }
        return empty;
    }

    /// <summary>#923: mora na casa um adulto conduzido por um jogador: a casa só muda de cidade, ou de teto dentro dela, se ele decidir.</summary>
    internal static bool HasConductedAdult(WorldState world, Household household)
    {
        foreach (var id in household.Members)
            if (world.FindNpc(id) is { IsAlive: true, ControllerId: not null } member
                && world.LifeStageRules.LifeStageOf(member.AgeYears(world.CurrentDate)) is not LifeStage.Child) return true;
        return false;
    }

    private static bool NeedsMigration(
        WorldState world, CityRules rules, Household household, Npc head, bool landScarce,
        IReadOnlyList<City> activeCities, Dictionary<CityId, (long Population, CityBounds Bounds)> grownBounds, MigrationOutlook outlook)
    {
        if (landScarce || household.LostHome)
            return true;
        if (LivingWorld.Simulation.Cultures.CultureMechanic.WantsOut(world, household, head.City)) // #115
            return true;

        bool householdLacksFood = LacksFood(world, rules, household);
        bool cityLacksFood = outlook.PantryLevel(head.City) < 1.0 - rules.FoodShortageThreshold / 100.0;
        if (householdLacksFood && cityLacksFood)
            return true;

        if (world.EconomyRules.Enabled && !world.HasWork(head)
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

    /// <summary>A despensa não dá a ração mínima de quem vive na casa (<see cref="CityRules.FoodShortageThreshold"/>).</summary>
    internal static bool LacksFood(WorldState world, CityRules rules, Household household)
    {
        long aliveMembers = household.Members.Count(id => world.FindNpc(id) is { IsAlive: true });
        return world.EconomyRules.FoodIn(household.Stock) < aliveMembers * (1.0 - rules.FoodShortageThreshold / 100.0);
    }

    /// <summary>#1426: um adulto da casa tem trabalho na cidade em que ela está, ou a vaga do chefe segue aberta ali e ele espera por ela há menos que o prazo
    /// (<see cref="CityRules.MigrationOpeningWaitDays"/>): a que nunca contrata não o segura sem teto para sempre.</summary>
    private static bool HasLivingHere(WorldState world, CityRules rules, Household household, Npc head)
    {
        foreach (var id in household.Members)
            if (world.FindNpc(id) is { IsAlive: true } member && world.LifeStageRules.LifeStageOf(member.AgeYears(world.CurrentDate)) is not LifeStage.Child
                && (member.Employer?.Value ?? world.Careers?.JobOf(id.Value)?.Employer) is { } employer
                && (world.FindWorkplace(new WorkplaceId(employer)) is not { } place || place.City == head.City)) return true;
        if (!world.EconomyRules.Enabled || world.HasWork(head) || (household.ArrivedRooflessAtTick ?? household.EvictedAtTick) is not { } since) return false;
        return world.CurrentDate.TotalHours - since < (rules.MigrationOpeningWaitDays ?? CityRules.DefaultOpeningWaitDays) * (long)world.Calendar.HoursPerDay
            && HasVacancyFor(world, head, head.City);
    }

    private static bool HasVacancyFor(WorldState world, Npc npc, CityId cityId)
    {
        if (!world.EconomyCatalog.LocationTypeByProfession.TryGetValue(LivingWorld.Simulation.Population.Trades.TradeWork.PlacedTradeOf(world, npc).Id, out int locationTypeId))
            return false;

        return world.Workplaces.Any(workplace =>
            workplace.City == cityId
            && workplace.LocationType.Id == locationTypeId
            && workplace.Employees.Count < workplace.MaxVacancies);
    }

    private static double ScoreOf(WorldState world, CityRules rules, Household household, CityId cityId, SafetyCache safety, MigrationOutlook outlook) =>
        Belonging(world, household, cityId) * (rules.MigrationEmploymentWeight * outlook.EmploymentLevel(cityId, household)
        + rules.MigrationFoodWeight * outlook.FoodLevel(cityId, household)
        + rules.MigrationSecurityWeight * SecurityLevel(world, household, cityId, safety) // ver SPEC_DEVIATION acima
        + rules.MigrationFamilyTiesWeight * FamilyTiesLevel(world, household, cityId));

    /// <summary>#115: o quanto a casa se reconhece na cidade (1 = de todo, ou sem o bloco de cultura). Fator, não parcela: a nota segue
    /// positiva e a margem de histerese segue proporcional.</summary>
    private static double Belonging(WorldState world, Household household, CityId cityId) => world.CultureRules is { } cultures
        ? 1 / (1 + cultures.DissonanceWeight * LivingWorld.Simulation.Cultures.CultureMechanic.Dissonance(world, household, cityId)) : 1;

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
