using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Economy.Production;

// Parte de CropSystem — o ano agrícola (AD-135). Roda uma vez por dia (Midshift), uma passada pelas fazendas.
public sealed partial class CropSystem
{
    /// <summary>O alimento da fazenda vem dos campos (ano agrícola ou plantio por processo), não da receita diária.</summary>
    public static bool FieldsFeedFood(WorldState world) =>
        world.AgricultureRules.Enabled || world.ProcessRecipes.Any(item => item.Kind == ProcessKind.Plant);

    private static void TickSeasonal(WorldState world, TickContext ctx, SkillsRules? skills)
    {
        var ag = world.AgricultureRules;
        var econ = world.EconomyRules;
        var food = new ResourceType(econ.FoodResourceId);
        long tick = ctx.CurrentTick;
        var (month, monthStart) = (world.SeasonDate().Month, world.SeasonDate().Day == 0); // os meses da lavoura são os da estação do lugar
        var farms = Farms(world);
        if (farms.Count == 0) return;

        var vacancyIndex = VacancyIndex.BuildForTick(world);
        var temperature = EnvironmentTemperatureMechanic.FieldAt(world, tick);
        var residents = ResidentsByCity(world);
        var farmsPerCity = new Dictionary<CityId, int>();
        foreach (var (farm, field) in farms)
            if (CanSow(farm, field, farms)) farmsPerCity[farm.City] = farmsPerCity.GetValueOrDefault(farm.City) + 1;
        var dearthBoost = DearthSowBoost(ag, farms, residents);

        foreach (var (farm, field) in farms)
        {
            float t = temperature.At(farm.Location);
            var workers = LivingWorld.Simulation.Economy.Labor.Daily.DayWork.WithReapers(world, farm, vacancyIndex.PresentWorkersAt(farm)); // #172: e quem ceifa por dia
            // AD-180: chuva forte, neve no chão e terra congelada param a lavra
            bool canWorkField = t >= ag.MinFieldWorkTemperature && Climate.WeatherNow.OutdoorWorkable(world, farm.Location);

            // a lavoura que não amadureceu até a hora de semear de novo se perde (ano frio demais)
            if (field.Status == CropStatus.Growing && monthStart && month == ag.FailMonth && field.LastSeedSown > 0)
                field.LayFallow(); // a semente já saiu do estoque ao semear; a lavoura em pé nunca foi produzida

            if (field.Status == CropStatus.Fallow && ag.IsSowingMonth(month) && canWorkField && workers.Count > 0)
                field.StartSeason();

            if (field.Status == CropStatus.Growing)
            {
                if (ag.IsSowingMonth(month) && canWorkField && workers.Count > 0)
                    Sow(world, ag, farm, field, farms, workers, skills, residents, farmsPerCity, dearthBoost);
                else if (!ag.IsSowingMonth(month) && field.LastSeedSown == 0)
                    field.LayFallow(); // sem semente nenhuma o campo fica em pousio até o próximo outono

                if (field.LastSeedSown > 0)
                    field.Develop(Math.Max(0, t - ag.BaseTemperature));

                if (field.LastSeedSown > 0 && field.Development >= ag.DevelopmentToMaturity && month >= ag.EarliestRipeningMonth && month < ag.FailMonth)
                {
                    double climate = world.ClimateFactorAt(farm.Location, tick) / 1000.0;
                    field.Ripen(tick, (long)Math.Floor(field.EffectiveSeedMilli / 1000.0 * ag.YieldPerSeed * climate * SoilFactor(world, farm)));
                }
            }
            else if (field.Status == CropStatus.Mature)
            {
                // AD-180: o granizo derruba parte do grão em pé
                if (Climate.WeatherNow.Hail(world, farm.Location))
                    field.LoseStanding((long)Math.Floor(field.Standing * world.ClimateRules.Weather!.HailCropLoss));
                if (Climate.Gales.CropLoss(world) is > 0 and var lodged) // #317: o vendaval deita o trigo
                    field.LoseStanding((long)Math.Floor(field.Standing * lodged));
                Harvest(world, ctx, ag, farm, field, workers, food, residents, farmsPerCity);
            }

            // #191: a semente que ainda falta para semear não entra na conta da cozinha do celeiro (com o campo semeado, a do ano seguinte sai da colheita)
            bool reaping = field.Status == CropStatus.Mature;
            if (field.Status == CropStatus.Fallow && Relief.DearthKitchen.On(world)) OpenSeedForTheTable(world, ag, farm, field, farms, residents);
            long seedMissing = Relief.DearthKitchen.On(world) && (field.LastSeedSown == 0 || reaping)
                ? Math.Max(0, SeedTarget(ag, farm, field, residents, farmsPerCity) - field.SeedReserve) : 0;
            // na ceifa, com grão em pé para a semente e para a mesa, o prato do dia não espera a próxima colheita: ela é esta
            bool plenty = reaping && Relief.DearthKitchen.ServesTheReaping(world, farm, field, seedMissing, residents.GetValueOrDefault(farm.City), ag.MaxHarvestDays);
            if (seedMissing > 0 && !reaping) // #1206: a parte da mesa não espera a semente
                seedMissing = Math.Min(seedMissing, Math.Max(0, StoredIn(farm.City, farms, seed: false)
                    - Relief.DearthKitchen.TableGrain(world, farm.City, farms, residents.GetValueOrDefault(farm.City), DaysToNextHarvest(world, ag, field))));
            StockShop(world, econ, ag, farm, field, farms, residents, food, reaping ? 0 : seedMissing, plenty);
            if (monthStart)
                SpoilStores(world, ctx, ag, farm, field, food);
        }

        if (ag.Granary is not null && monthStart && month == (ag.SowEndMonth + 1) % world.Calendar.MonthsPerYear)
            Granary.KeepOrSell(world, ctx, ag, farms, residents); // #167: semente na terra, o dono olha o que sobra
    }

    /// <summary>Fazendas em ordem de id, cada uma com o seu campo (criado em pousio na primeira vez).</summary>
    private static List<(Workplace Farm, CropBatch Field)> Farms(WorldState world)
    {
        var list = new List<(Workplace, CropBatch)>();
        foreach (var workplace in world.Workplaces.OrderBy(item => item.Id.Value))
        {
            if (workplace.LocationType.Id != DefaultFarmLocationTypeId) continue;
            list.Add((workplace, FieldOf(world, workplace)));
        }

        return list;
    }

    private static CropBatch FieldOf(WorldState world, Workplace farm)
    {
        if (world.FindCropAt(farm.Location) is { } existing) return existing;
        long now = world.CurrentDate.TotalHours;
        var created = CropBatch.Create(
            world.NextCropBatchIdAndAdvance(), world.EconomyRules.FoodResourceId, farm.Location, now, now + 1, waterRequired: 0).Value!;
        created.LayFallow();
        world.AddCropBatch(created);
        return created;
    }

    /// <summary>#141: a roça que entra na divisão das bocas é a que pode semear: tem quem lavre, e grão nela ou noutra roça da cidade dela. Antes a
    /// abandonada e a do povoado sem grão levavam a parte delas e não a semeavam: a vila encolhida plantava um quarto a menos do que comia, ano após
    /// ano, até a fome acabar com ela.</summary>
    private static bool CanSow(Workplace farm, CropBatch field, List<(Workplace Farm, CropBatch Field)> farms)
    {
        if (farm.Employees.Count == 0) return false;
        if (field.LastSeedSown > 0) return true;
        foreach (var (other, its) in farms)
            if (other.City == farm.City && its.Barn + its.SeedReserve > 0) return true;
        return false;
    }

    /// <summary>Semente que o campo quer: o bastante para as bocas do mundo repartidas entre as fazendas (povoado sem fazenda
    /// compra da vila), até a terra que os empregados da fazenda dão conta de lavrar e até a terra que o campo tem (AD-149).</summary>
    internal static long SeedTarget(AgricultureRules ag, Workplace farm, CropBatch field, Dictionary<CityId, long> residents, Dictionary<CityId, int> farmsPerCity,
        Dictionary<CityId, double>? dearthBoost = null)
    {
        double boost = dearthBoost is not null && dearthBoost.TryGetValue(farm.City, out var b) ? b : 1.0;
        long target = Math.Min(
            (long)(residents.Values.Sum() / Math.Max(1, farmsPerCity.Values.Sum()) * ag.SeedPerResident * boost),
            Math.Max(1, farm.Employees.Count) * ag.MaxSeedPerWorker);
        return field.ArableSeed > 0 ? Math.Min(target, field.ArableSeed) : target;
    }

    /// <summary>AD-190: com a reserva curta a cidade semeia mais. Por cidade, o que falta no celeiro e na semente das fazendas dela
    /// para duas vezes <see cref="AgricultureRules.InitialProvisionPerPerson"/> por morador (o que chega à colheita, mais outro tanto
    /// de reserva) aumenta a semente desejada em até metade de <see cref="AgricultureRules.DearthSowBoost"/>, ainda presa às mãos e à
    /// terra; abaixo do que chega à colheita, não (a semente a mais seria o pão de agora). Antes a semeadura era só a das bocas (150 por morador, "sem margem para ano ruim"): uma quebra no
    /// primeiro ano deixava a cidade média sem reserva e ela semeava o mesmo, ano após ano, com a fome por perto.</summary>
    internal static Dictionary<CityId, double> DearthSowBoost(AgricultureRules ag, List<(Workplace Farm, CropBatch Field)> farms, Dictionary<CityId, long> residents)
    {
        var boost = new Dictionary<CityId, double>();
        if (ag.DearthSowBoost <= 0 || ag.InitialProvisionPerPerson <= 0) return boost;
        var stores = new Dictionary<CityId, long>();
        foreach (var (farm, field) in farms) stores[farm.City] = stores.GetValueOrDefault(farm.City) + field.Barn + field.SeedReserve;
        foreach (var (city, store) in stores)
        {
            long mouths = residents.GetValueOrDefault(city);
            if (mouths <= 0) continue;
            double provision = mouths * (double)ag.InitialProvisionPerPerson;
            // a semente a mais sai do que passa de chegar à colheita: com menos que isso, comer vem antes (a carestia não semeia o pão)
            if (store < provision) continue;
            double shortfall = Math.Clamp(1.0 - store / (2 * provision), 0, 1);
            boost[city] = 1.0 + ag.DearthSowBoost * shortfall;
        }
        return boost;
    }

    /// <summary>A fazenda toma mais uma mão só se a terra dela ainda paga o que essa mão come (AD-149): com a terra toda
    /// semeada, o braço a mais só aumenta o rendimento com retorno decrescente. Fazenda sem limite de terra: sempre.</summary>
    public static bool LandNeedsHands(WorldState world, Workplace workplace)
    {
        if (!world.AgricultureRules.Enabled || workplace.LocationType.Id != DefaultFarmLocationTypeId) return true;
        if (world.FindCropAt(workplace.Location) is not { ArableSeed: > 0 } field) return true;
        if (field.Status == CropStatus.Mature && world.AgricultureRules.WholeVillageReaps) return true; // a ceifa chama todos
        // a folha inteira é teto das mãos que trabalham e o ganho de mais uma cai com as mãos: se paga com a folha toda, paga
        // (caminho barato; consultado em cada avaliação de emprego)
        if (world.AgricultureRules.LandTakesAnotherHand(field.ArableSeed, workplace.Employees.Count)) return true;
        return world.AgricultureRules.LandTakesAnotherHand(field.ArableSeed, ToolMechanic.WorkingHands(world, workplace));
    }

    /// <summary>Passada a ceifa (AD-149), a fazenda solta as mãos que a terra não paga, das contratadas por último (as da
    /// ceifa) para as mais antigas. Devolve quem saiu, em ordem. Fora da ceifa e sem limite de terra, ninguém.</summary>
    public static List<Npc>? HandsPastTheHarvest(WorldState world, Workplace workplace)
    {
        var ag = world.AgricultureRules;
        if (!ag.Enabled || !ag.WholeVillageReaps || workplace.LocationType.Id != DefaultFarmLocationTypeId) return null;
        if (world.FindCropAt(workplace.Location) is not { ArableSeed: > 0 } field || field.Status == CropStatus.Mature) return null;
        int hands = ToolMechanic.WorkingHands(world, workplace);
        List<Npc>? released = null;
        for (int i = workplace.Employees.Count - 1; i >= 0 && hands > 0 && !ag.LandTakesAnotherHand(field.ArableSeed, hands - 1); i--)
        {
            if (world.FindNpc(workplace.Employees[i]) is not { IsAlive: true } npc
                || !LivingWorld.Simulation.Population.Family.HouseholdCare.HasShift(world, npc, world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)))) continue;
            (released ??= []).Add(npc);
            hands--;
        }

        return released;
    }

    private static long StoredIn(CityId city, List<(Workplace Farm, CropBatch Field)> farms, bool seed = true)
    {
        long stored = 0;
        foreach (var (farm, field) in farms)
            if (farm.City == city) stored += field.Barn + (seed ? field.SeedReserve : 0);
        return stored;
    }

    /// <summary>#1206: entre a ceifa e a semeadura, com o celeiro na metade do que a mesa precisa para não morrer, a fome come da semente até completar a parte
    /// da mesa. Trancada, uma vila de 32 morreu inteira ao lado de quatro mil grãos.</summary>
    private static void OpenSeedForTheTable(
        WorldState world, AgricultureRules ag, Workplace farm, CropBatch field, List<(Workplace Farm, CropBatch Field)> farms, Dictionary<CityId, long> residents)
    {
        if (field.SeedReserve <= 0) return;
        long barn = StoredIn(farm.City, farms, seed: false);
        long table = Relief.DearthKitchen.TableGrain(world, farm.City, farms, residents.GetValueOrDefault(farm.City), DaysToNextHarvest(world, ag, field));
        if (barn * 2 < table) field.StoreBarn(field.TakeSeed(table - barn));
    }

    private static void Sow(
        WorldState world, AgricultureRules ag, Workplace farm, CropBatch field, List<(Workplace Farm, CropBatch Field)> farms,
        IReadOnlyList<Npc> workers, SkillsRules? skills, Dictionary<CityId, long> residents, Dictionary<CityId, int> farmsPerCity,
        Dictionary<CityId, double> dearthBoost)
    {
        // sem relha de ferro o arado de pau lavra menos terra por dia (AD-144)
        long sowCapacity = (long)Math.Floor(workers.Count * ag.SowPerWorkerDay * ToolMechanic.OutputFactor(world, farm, workers.Count)
            * Climate.WeatherNow.DaylightFactor(world)); // AD-180: no dia curto o arado anda menos horas
        long wanted = Math.Min(SeedTarget(ag, farm, field, residents, farmsPerCity, dearthBoost) - field.LastSeedSown, sowCapacity);
        if (wanted > 0 && Relief.DearthKitchen.On(world)) // #1206: na fome a mesa fica com o que leva a cidade até a ceifa
            wanted = Math.Min(wanted, StoredIn(farm.City, farms) - Relief.DearthKitchen.TableGrain(world, farm.City, farms, residents.GetValueOrDefault(farm.City), DaysToNextHarvest(world, ag, field)));
        if (wanted <= 0) return;

        // semente guardada primeiro, depois o grão do próprio celeiro, depois o que sobra nas outras fazendas da cidade
        long seed = field.TakeSeed(wanted);
        seed += field.TakeBarn(wanted - seed);
        foreach (var (other, otherField) in farms)
        {
            if (seed >= wanted) break;
            if (other.Id == farm.Id || other.City != farm.City) continue;
            long spare = Math.Max(0, otherField.SeedReserve - Math.Max(0, SeedTarget(ag, other, otherField, residents, farmsPerCity, dearthBoost) - otherField.LastSeedSown));
            long fromOther = otherField.TakeSeed(Math.Min(spare, wanted - seed));
            fromOther += otherField.TakeBarn(wanted - seed - fromOther);
            PayForGrain(world, farm, other, fromOther); // AD-190: a semente da outra fazenda é comprada dela
            seed += fromOther;
        }

        if (seed <= 0) return;
        double skill = 1.0 + ag.SkillYieldWeight * AverageSkill(workers, skills);
        skill *= ag.LandIntensity(field.ArableSeed, ToolMechanic.WorkingHands(world, farm)); // AD-149: braços a mais na terra cheia
        field.Sow(seed, (long)Math.Round(seed * 1000.0 * skill));
        world.RecordResourceConsumed(new ResourceType(world.EconomyRules.FoodResourceId), seed); // a semente sai do estoque para a terra
    }

    /// <summary>Habilidade média (0–1) dos lavradores presentes no ofício da profissão deles; sem regras de habilidade, 0.</summary>
    private static double AverageSkill(IReadOnlyList<Npc> workers, SkillsRules? skills)
    {
        if (skills is null) return 0;
        double sum = 0;
        int mapped = 0;
        foreach (var npc in workers)
        {
            if (!skills.SkillByProfession.TryGetValue(npc.Profession.Id, out var skillType)) continue;
            sum += npc.Skills.Get(skillType);
            mapped++;
        }

        return mapped == 0 ? 0 : sum / mapped / skills.Cap;
    }

    private static void Harvest(
        WorldState world, TickContext ctx, AgricultureRules ag, Workplace farm, CropBatch field, IReadOnlyList<Npc> workers,
        ResourceType food, Dictionary<CityId, long> residents, Dictionary<CityId, int> farmsPerCity)
    {
        long tick = ctx.CurrentTick;
        long shed = RoundStochastic(field.Standing * ag.ShatterLossPerDay, ctx, "shatter", farm.Id.Value, tick);
        field.LoseStanding(shed); // grão em pé ainda não é produção (só o ceifado conta): não entra como perda de estoque

        double labor = 0;
        foreach (var npc in workers)
            labor += AttributeMechanic.StrengthMultiplier(world, npc) * BodyMechanic.WorkCapacityMultiplier(world, npc)
                * world.OntogenyRules.FineMotorWorkFactor(npc.Development) // AD-163: a mão ainda inábil ceifa menos
                * LivingWorld.Simulation.Invention.Transport.ReapingGain(world, workers, npc, farm.Location); // #179: quem tem carro tira o feixe da roça mais depressa
        labor *= ToolMechanic.OutputFactor(world, farm, workers.Count); // sem foice e sega a ceifa anda devagar (AD-144)
        // AD-180: grão molhado não se corta (o que fica em pé debulha); a luz do dia limita a jornada
        labor *= Climate.WeatherNow.CanReap(world, farm.Location) ? Climate.WeatherNow.DaylightFactor(world) : 0;
        long reaped = field.Reap((long)Math.Floor(labor * ag.ReapPerWorkerDay));
        if (reaped > 0)
        {
            world.RecordResourceProduced(food, reaped);
            long seedMissing = Math.Max(0, SeedTarget(ag, farm, field, residents, farmsPerCity) - field.SeedReserve);
            // #191: quem ceifa com fome come do que ceifou
            long meals = Relief.DearthKitchen.FromTheReaping(world, farm, field, reaped, seedMissing, residents.GetValueOrDefault(farm.City), ag.MaxHarvestDays);
            long toSeed = Math.Min(reaped - meals, seedMissing);
            field.StoreSeed(toSeed);
            // AD-149: com a vila toda na ceifa, a parte em espécie vai às casas da turma inteira da ceifa (quem a fazenda tomou),
            // não só às de quem estava com a foice na mão na hora da passada do dia
            var gang = ag.WholeVillageReaps ? ToolMechanic.Hands(world, farm) : workers;
            long toHomes = ShareWithReapers(world, ag, gang, food, (long)Math.Floor((reaped - toSeed - meals) * ag.ReaperShare));
            field.StoreBarn(reaped - toSeed - toHomes);
        }

        long hoursPerDay = world.CurrentDate.Calendar.HoursPerDay;
        if (field.Standing <= 0 || tick - field.MatureAtTick >= ag.MaxHarvestDays * hoursPerDay)
            field.LayFallow();
    }

    /// <summary>Parte em espécie de quem ceifou (AD-135): a casa de cada ceifeiro presente guarda grão para os meses seguintes,
    /// até <see cref="AgricultureRules.HomeStorePerMember"/> por morador, dentro da parte do dia. É a tulha da família
    /// camponesa; o resto vai ao celeiro da fazenda e à venda. Devolve o que foi para as casas.</summary>
    private static long ShareWithReapers(WorldState world, AgricultureRules ag, IReadOnlyList<Npc> workers, ResourceType food, long share)
    {
        if (share <= 0 || ag.HomeStorePerMember <= 0) return 0;
        long given = 0;
        var seen = new HashSet<HouseholdId>();
        foreach (var npc in workers.OrderBy(n => n.Id.Value))
        {
            if (given >= share) break;
            if (npc.Household is not { } id || !seen.Add(id) || world.FindHousehold(id) is not { } home) continue;
            long room = home.Members.Count * ag.HomeStorePerMember - home.Stock.GetValueOrDefault(food);
            long give = Math.Min(room, share - given);
            if (give <= 0) continue;
            home.Deposit(food, give);
            given += give;
        }

        return given;
    }

    /// <summary>A venda da fazenda é abastecida do celeiro (o próprio e, faltando, o das outras fazendas da cidade) até alguns
    /// dias de consumo de quem mora na cidade, dentro da capacidade do estoque.</summary>
    private static void StockShop(
        WorldState world, EconomyRules econ, AgricultureRules ag, Workplace farm, CropBatch field,
        List<(Workplace Farm, CropBatch Field)> farms, Dictionary<CityId, long> residents, ResourceType food, long seedMissing, bool plenty)
    {
        long Missing(Workplace stall) => Math.Min(econ.CapacityOf(food, stall.LocationType),
            ag.ShopStockDaysPerPerson * Math.Max(1, residents.GetValueOrDefault(farm.City))) - stall.Stock.GetValueOrDefault(food);
        long missing = Missing(farm);
        // racionamento: o celeiro solta por dia no máximo o que dura até a próxima colheita; em ano normal não aperta, na
        // carestia todos comem menos em vez de comer tudo e morrer juntos semanas depois
        long cityBarn = 0, cityMissing = 0;
        int sharing = 0;
        foreach (var (other, otherField) in farms)
        {
            if (other.City != farm.City) continue;
            cityBarn += otherField.Barn;
            cityMissing += Math.Max(0, Missing(other));
            sharing++;
        }
        long days = DaysToNextHarvest(world, ag, field);
        // #1197: a ração do dia é uma só para a cidade. Cada fazenda soltava a ração inteira: com três, a cidade comia o triplo do que durava até
        // a colheita, e o celeiro acabava meses antes dela. Se a ração cobre o que todas as vendas pedem, ninguém divide nada.
        if (Relief.DearthKitchen.On(world) && cityMissing > cityBarn / days) cityBarn /= sharing;
        long ration = Math.Max(1, cityBarn / days);
        // AD-182 (08c item 148): a venda sabe que o celeiro está racionando (o vendedor reparte a compra; ver DearthSaleDays)
        farm.SetRationedSale(ag.DearthSaleDays > 0 && missing > ration);
        long pot = Relief.DearthKitchen.Open(world, farm, missing > ration, cityBarn, seedMissing, plenty ? 1 : days); // #191: a parte da ração do dia que vira refeição
        // #192: com o campo já semeado, o que sobrou da semente volta ao celeiro e entra na ração de amanhã. Trancada até o outono seguinte, a vila de
        // quarenta pessoas morria até a última com 1.700 grãos guardados ao lado
        if (pot > 0 && field.SeedReserve > 0 && field.Status == CropStatus.Growing && field.LastSeedSown > 0 && !ag.IsSowingMonth(world.SeasonDate().Month))
            field.StoreBarn(field.TakeSeed(field.SeedReserve));
        missing = Math.Min(missing, Math.Max(0, ration - pot));
        if (missing <= 0) return;

        long taken = field.TakeBarn(missing);
        foreach (var (other, otherField) in farms)
        {
            if (taken >= missing) break;
            if (other.Id == farm.Id || other.City != farm.City) continue;
            long fromOther = otherField.TakeBarn(missing - taken);
            PayForGrain(world, farm, other, fromOther); // AD-190: o grão da outra fazenda é comprado dela
            taken += fromOther;
        }

        // celeiro vazio: a fome come a semente do ano que vem (o que só acontece entre a colheita e a semeadura)
        if (taken < missing && !ag.SeedKeptFromSale)
            taken += field.TakeSeed(missing - taken);

        if (taken > 0)
            farm.Deposit(food, taken, econ);
    }

    /// <summary>#168: o que há nos celeiros da cidade além do que ela come, com todos à mesa, até a próxima colheita. Zero quando o celeiro raciona.</summary>
    internal static long BarnSurplus(WorldState world, Workplace farm, CropBatch field)
    {
        var ag = world.AgricultureRules;
        long barns = 0, residents = 0;
        foreach (var other in world.Workplaces)
            if (other.City == farm.City && !other.Closed && other.LocationType.Id == farm.LocationType.Id && world.FindCropAt(other.Location) is { } crop) barns += crop.Barn;
        foreach (var household in world.Households)
            if (household.City == farm.City) residents += household.Members.Count;
        double perDay = ag.HandKeepPerYear / (double)(world.Calendar.DaysPerMonth * world.Calendar.MonthsPerYear);
        return Math.Max(0, barns - (long)Math.Ceiling(residents * perDay * DaysToNextHarvest(world, ag, field)));
    }

    /// <summary>AD-190: a venda (ou a semeadura) que tira grão do celeiro de outra fazenda da cidade paga a ela o preço de hoje da
    /// própria venda, até o caixa que tem. Antes o grão passava de graça e o dinheiro da venda ficava só com a fazenda perto das
    /// casas: a da borda (AD-185) produzia para o celeiro comum, não vendia, deixava de pagar a folha (WageUnpaid de 57 a 1.103
    /// por ano na metrópole, seed 2), perdia as mãos, semeava menos e a cidade passava fome com terra parada.</summary>
    internal static void PayForGrain(WorldState world, Workplace buyer, Workplace seller, long units)
    {
        if (units <= 0 || !world.AgricultureRules.PayForCityGrain) return;
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        long price = Math.Max(1, buyer.Prices.GetValueOrDefault(food, world.EconomyRules.PriceFloor.GetValueOrDefault(food.Id, 1)));
        long pay = Math.Min(buyer.Treasury.Amount, units * price);
        if (pay <= 0 || !buyer.TryDebitTreasury(new Money(pay)).IsSuccess) return;
        seller.CreditTreasury(new Money(pay));
    }

    /// <summary>Dias até a próxima colheita esperada: o meio do mês esperado da colheita; com a lavoura madura, ou ainda em pé
    /// depois do mês esperado (atrasada), meio mês. A lavoura que só pode amadurecer (mês do dia longo) mas ainda não chegou ao
    /// mês esperado conta até o meio dele (AD-140): antes contava meio mês e soltava o celeiro três vezes mais rápido em julho,
    /// esvaziando-o antes da ceifa de agosto.</summary>
    internal static long DaysToNextHarvest(WorldState world, AgricultureRules ag, CropBatch field)
    {
        var cal = world.CurrentDate.Calendar;
        var season = world.SeasonDate();
        int month = season.Month;
        bool standing = field.Status == CropStatus.Growing && field.LastSeedSown > 0 && month < ag.FailMonth;
        if (field.Status == CropStatus.Mature || (standing && month >= Math.Max(ag.EarliestRipeningMonth, ag.ExpectedHarvestMonth)))
            return cal.DaysPerMonth / 2;
        int months = (ag.ExpectedHarvestMonth - month + cal.MonthsPerYear) % cal.MonthsPerYear;
        if (months == 0) months = cal.MonthsPerYear;
        return Math.Max(1, months * (long)cal.DaysPerMonth - season.Day + cal.DaysPerMonth / 2);
    }

    /// <summary>Ratos, mofo e caruncho: perda mensal do celeiro e da semente equivalente à perda anual da regra.</summary>
    private static void SpoilStores(WorldState world, TickContext ctx, AgricultureRules ag, Workplace farm, CropBatch field, ResourceType food)
    {
        if (ag.BarnLossPerYear <= 0) return;
        double monthly = MonthlyRate(ag.BarnLossPerYear);
        long tick = ctx.CurrentTick;
        monthly *= Circulation.CityPurseSystem.GranaryLossFactor(world, farm, tick); // #168: o celeiro reformado guarda melhor
        LogLost(ctx, farm, food, field.TakeBarn(RoundStochastic(field.Barn * monthly, ctx, "barn-loss", farm.Id.Value, tick)));
        LogLost(ctx, farm, food, field.TakeSeed(RoundStochastic(field.SeedReserve * monthly, ctx, "seed-loss", farm.Id.Value, tick)));
    }

    /// <summary>Taxa mensal que, composta por 12 meses, dá a perda anual.</summary>
    internal static double MonthlyRate(double annual) =>
        annual >= 1 ? 1 : 1 - DeterministicMath.Exp(DeterministicMath.Log(1 - annual) / 12.0);

    /// <summary>Arredonda para baixo e soma 1 com probabilidade igual à fração: sem viés, e estoque pequeno também perde.</summary>
    internal static long RoundStochastic(double value, TickContext ctx, string purpose, long id, long tick)
    {
        if (value <= 0) return 0;
        long whole = (long)Math.Floor(value);
        double fraction = value - whole;
        if (fraction <= 0) return whole;
        return whole + (ctx.DrawFor(purpose, unchecked(id * 1_000_003L + tick)) < fraction ? 1 : 0);
    }

    private static Dictionary<CityId, long> ResidentsByCity(WorldState world)
    {
        var byCity = new Dictionary<CityId, long>();
        foreach (var household in world.Households)
            byCity[household.City] = byCity.GetValueOrDefault(household.City) + household.Members.Count;
        return byCity;
    }

    private static void LogLost(TickContext ctx, Workplace farm, ResourceType food, long lost)
    {
        if (lost > 0)
            ctx.LogEvent(WorldEventKind.ResourceLost, $"{farm.Id.Value}|{food.Id}|{lost}", sourceSystem: SystemName);
    }

    /// <summary>AD-191: reserva de fundação por morador (<see cref="AgricultureRules.BarnReserveYears"/> × o que se come num ano).</summary>
    internal static long FoundingReservePerPerson(AgricultureRules ag) =>
        ag.BarnReserveYears > 0 ? (long)Math.Round(ag.BarnReserveYears * ag.HandKeepPerYear) : 0;

    /// <summary>Do primeiro dia do ano da estação ao meio do mês esperado da colheita.</summary>
    private static long DaysFromMidwinterToHarvest(WorldCalendar cal, AgricultureRules ag) =>
        Math.Max(1, (ag.ExpectedHarvestMonth == 0 ? cal.MonthsPerYear : ag.ExpectedHarvestMonth) * (long)cal.DaysPerMonth + cal.DaysPerMonth / 2);

    /// <summary>Grau-dia que a lavoura juntou do meio do inverno até hoje, pela média do clima: zero no mundo que começa em janeiro no norte;
    /// no sul ele começa no verão, com o trigo quase maduro.</summary>
    private static double GrownSinceMidwinter(WorldState world, AgricultureRules ag)
    {
        var (cal, season) = (world.Calendar, world.SeasonDate());
        int today = season.Month * cal.DaysPerMonth + season.Day, year = cal.DaysPerMonth * cal.MonthsPerYear;
        if (today == 0 || world.ClimateRules.Weather is not { Enabled: true } weather) return 0;
        double sum = 0;
        for (int d = 0; d < today; d++)
            sum += Math.Max(0, weather.MeanTempAt(weather.SeasonalDay(d + 0.5, year), cal.DaysPerMonth, cal.MonthsPerYear) - ag.BaseTemperature);
        return sum;
    }

    /// <summary>Estado inicial declarado do mundo novo (AD-135), como a despensa inicial: o trigo foi semeado no outono anterior
    /// pelos lavradores que a vila tem, e o celeiro guarda o bastante para chegar à colheita. Fazenda construída depois nasce em
    /// pousio e semeia com semente das outras fazendas da cidade.</summary>
    public static void SeedFirstAgriculturalYear(WorldState world)
    {
        var ag = world.AgricultureRules;
        if (!ag.Enabled || !world.EconomyRules.Enabled) return;
        double grown = ag.InitialDevelopment + GrownSinceMidwinter(world, ag);
        var farmsByCity = world.Workplaces.Where(w => w.LocationType.Id == DefaultFarmLocationTypeId)
            .OrderBy(w => w.Id.Value).GroupBy(w => w.City).ToList();
        foreach (var group in farmsByCity)
        {
            long residents = world.Npcs.Count(npc => npc.IsAlive && npc.City == group.Key);
            int count = group.Count();
            foreach (var farm in group)
            {
                var field = FieldOf(world, farm);
                if (field.Status != CropStatus.Fallow || field.Barn > 0) continue;
                long seed = residents / count * ag.SeedPerResident;
                if (ag.SownHectaresPerFounder > 0) // AD-149: a terra da vila, demarcada na fundação
                    field.SetArable((long)Math.Round(residents / (double)count * ag.SownHectaresPerFounder * ag.SeedPerHectare));
                field.StartSeason();
                field.Sow(seed, seed * 1000);
                field.Develop(grown);
                // o celeiro chega à colheita: a conta da regra é a de quem começa no meio do inverno; no sul janeiro já é o verão da ceifa
                long provision = (long)Math.Round(ag.InitialProvisionPerPerson * (DaysToNextHarvest(world, ag, field) / (double)DaysFromMidwinterToHarvest(world.Calendar, ag)));
                // AD-191: a vila fundada guarda, além do que leva à colheita, a reserva que a venda espera ver no celeiro
                // (BarnReserveYears do que se come num ano): sem ela a primeira safra ruim era carestia, furto em massa e banimento
                field.StoreBarn(residents / count * (provision + FoundingReservePerPerson(ag)));
            }
        }
    }
}
