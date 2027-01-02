using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Presence;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>Ajuda mútua, <c>Daily</c>: parentes e gente de afeto socorrem a casa que passa fome sem ter com o
/// que comprar. Quem ajuda é decidido pelo caráter — a probabilidade diária cresce com o altruísmo e com a
/// proximidade (parente > afeto), e só se dá o que passa da própria reserva, uma fração maior para os mais
/// generosos. Egoístas deixam parentes passarem necessidade; generosos se empobrecem pelos seus.
/// O dinheiro só muda de carteira (nada é cunhado) e cada ajuda grava um evento com a origem.
/// Consumidor causal: a carteira recebida vira compra de comida pela decisão de abastecimento.</summary>
[LivingCapability("RELATIONSHIPS")]
[RunsAfter(typeof(RelationshipSystem))]
public sealed class MutualAidSystem : ISimulationSystem
{
    public const string SystemName = "population-mutual-aid";

    /// <summary>Dias de despensa abaixo dos quais a casa é considerada em necessidade.</summary>
    private const int NeedyStockDays = 1;
    /// <summary>Dias de compra que a casa precisa ter em carteira para não ser socorrida.</summary>
    private const int NeedyWalletDays = 4;
    /// <summary>Dias de compra que a ajuda tenta devolver à casa (uma semana).</summary>
    private const int RelieveDays = 7;
    /// <summary>Dias de gasto próprio que o ajudante preserva antes de dar qualquer coisa.</summary>
    private const int HelperReserveDays = 14;
    /// <summary>Afeto mínimo (0–100) para quem não é parente se sentir chamado a ajudar.</summary>
    private const double MinimumAffection = 50;
    private const int MaxCandidatesPerHousehold = 40;

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    public void Tick(WorldState world, TickContext ctx) => AttendAll(world, ctx, world.Households.OrderBy(h => h.Id.Value));

    /// <summary>#187: o recado chegou; quem ouviu decide na hora se socorre a casa que pediu, se ela ainda precisa.</summary>
    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (evt.Payload?.Split('|') is not ["recado", var house, var receiver]
            || world.FindNpc(new NpcId(long.Parse(receiver, System.Globalization.CultureInfo.InvariantCulture))) is not { IsAlive: true } npc
            || LivingWorld.Simulation.Invention.Messages.Arrive(world, ctx, new HouseholdId(long.Parse(house, System.Globalization.CultureInfo.InvariantCulture)), npc) is null) return;
        if (world.FindHousehold(new HouseholdId(long.Parse(house, System.Globalization.CultureInfo.InvariantCulture))) is { } needy) AttendAll(world, ctx, [needy], npc);
    }

    private void AttendAll(WorldState world, TickContext ctx, IEnumerable<Household> households, Npc? only = null)
    {
        var economy = world.EconomyRules;
        if (!economy.Enabled) return;

        long unitPrice = Math.Max(1, economy.PriceFloor.GetValueOrDefault(economy.FoodResourceId, 1));
        long dailyCostPerPerson = 2 * unitPrice; // comida + água, uma unidade de cada por dia
        var food = new ResourceType(economy.FoodResourceId);
        var water = new ResourceType(economy.WaterResourceId);
        long day = ctx.CurrentTick / world.CurrentDate.Calendar.HoursPerDay;
        _alms.Clear();
        bool waterByHand = WaterErrand.On(world); // #202: a água entre casas só anda com alguém
        if (waterByHand && only is null) Encounters.Prune(world, ctx.CurrentTick);
        if (only is null) LivingWorld.Simulation.Invention.Messages.Prune(world, ctx.CurrentMs);

        foreach (var household in households)
        {
            // #153: primeiro se a casa precisa (quase nenhuma precisa), contando sem lista; só então a lista e as buscas
            long count = 0;
            for (int m = 0; m < household.Members.Count; m++)
                if (world.FindNpc(household.Members[m]) is { IsAlive: true }) count++;
            if (count == 0) continue;

            if (waterByHand && WaterErrand.MustAsk(world, household)) AskForWater(world, ctx, household, AliveMembers(world, household, count), day, only);
            bool scarce = economy.FoodIn(household.Stock) + LivingWorld.Simulation.Objects.Shortfall.DryFood(world, household) < count * NeedyStockDays // #360: o arroz e feijão da despensa é comida
                          || household.Stock.GetValueOrDefault(water) < count * NeedyStockDays;
            if (scarce) Attend(world, ctx, household, count, unitPrice, dailyCostPerPerson, day, food, water, only);
        }

        GiveAlms(world, ctx);
    }

    /// <summary>A casa em necessidade: a água de quem não pode buscar, a moeda da casa na mão de quem compra e, se ainda falta, a ajuda dos seus.</summary>
    private void Attend(
        WorldState world, TickContext ctx, Household household, long count, long unitPrice, long dailyCostPerPerson, long day, ResourceType food, ResourceType water, Npc? only)
    {
        var members = AliveMembers(world, household, count);
        // AD-185: a casa sem ninguém que possa buscar água (só crianças pequenas, gente de cama) recebe a água dos seus
        if (!WaterErrand.On(world) && household.Stock.GetValueOrDefault(water) < count * NeedyStockDays && LivingWorld.Simulation.Economy.Supply.WaterFetch.On(world)
            && LivingWorld.Simulation.Economy.Supply.WaterFetch.NoFetcher(world, household))
            RelieveWater(world, ctx, household, members, day, water, only);

        var atHand = AtHand(world, members); // #165: a moeda da casa é a de quem está solto

        // Quem faz as compras da casa: o chefe se for adulto ou idoso, senão o primeiro adulto ou idoso, senão o chefe.
        var recipient = AsksFor(world, household, atHand);
        // AD-191: quem compra pela casa é quem tem o marco de comprar (o chefe primeiro); a moeda de quem não compra vai a ele
        bool purse = world.FamilyRules.Pressure is { PurseToShopper: true };
        if (purse && !CanBuy(world, recipient) && atHand.Where(m => IsGrown(world, m) && m.Service is null).FirstOrDefault(m => CanBuy(world, m)) is { } shopper)
            recipient = shopper;
        ShareWithinHousehold(world, atHand, recipient, count * dailyCostPerPerson * RelieveDays, dailyCostPerPerson,
            keepNothingIfCannotBuy: purse);

        // AD-191: só conta a moeda de quem sabe comprar
        long wallets = purse ? atHand.Where(m => CanBuy(world, m) && m.Service is null).Sum(m => m.Wallet.Amount) : atHand.Where(m => m.Service is null).Sum(m => m.Wallet.Amount);
        // AD-166: moeda sem comida à venda ao alcance não alimenta; a casa conta como sem recurso e a ajuda vai em comida
        bool moneyBuysFood = world.FamilyRules.Pressure is not { AidSeesFoodForSale: true } pressure
                             || FoodForSaleWithin(world, household, food, pressure.AidMarketReachHours);
        // AD-182 (08c item 149): moeda na mão de quem não sabe comprar não alimenta; a ajuda vai em comida
        if (moneyBuysFood && world.FamilyRules.Pressure is { AidSeesWhoCanBuy: true } && !SomeoneCanBuy(world, atHand))
            moneyBuysFood = false;
        if (moneyBuysFood && wallets >= count * dailyCostPerPerson * NeedyWalletDays) return;

        // a moeda que falta para a semana (≤ 0 na casa com moeda e sem comida à venda: aí só a comida é socorro)
        long deficit = count * dailyCostPerPerson * RelieveDays - wallets;
        RelieveHousehold(world, ctx, household, members, recipient, deficit, dailyCostPerPerson, unitPrice, day, food, moneyBuysFood, only);
    }

    /// <summary>#165: os moradores que podem sair com a própria moeda. A carteira de quem está preso não compra pão, nem recebe a dos outros; a boca dele
    /// segue na conta (a casa manda a comida à cadeia). Todos, se ninguém está solto.</summary>
    private static List<Npc> AtHand(WorldState world, List<Npc> members)
    {
        if (!members.Exists(m => world.IsHeld(m.Id))) return members;
        var free = members.FindAll(m => !world.IsHeld(m.Id));
        return free.Count > 0 ? free : members;
    }

    private static List<Npc> AliveMembers(WorldState world, Household household, long count)
    {
        var members = new List<Npc>((int)count);
        foreach (var id in household.Members)
            if (world.FindNpc(id) is { IsAlive: true } member) members.Add(member);
        return members;
    }

    /// <summary>Pedidos de esmola do dia (quem recebe, quanto falta para a semana, a casa e a comida de um dia dela), em ordem de casa. Só vive dentro do tick.</summary>
    private readonly List<Ask> _alms = [];

    private readonly record struct Ask(Npc Recipient, long Deficit, Household House, long DayCost);

    /// <summary>#1426: as cidades de mercado ao alcance de quem faz as compras da casa (<c>AidMarketReachHours</c>; sem a regra, qualquer distância), fora a dela: a que completa a esmola é a mais próxima cuja
    /// <paramref name="quota"/> de hoje cobre <paramref name="need"/>; se nenhuma cobre, a de maior cota. Um povoado recém-fundado, sem tesouro, continua assim na órbita da vila de onde saiu.</summary>
    internal static LivingWorld.Domain.Cities.City? NeighbourGiver(WorldState world, Household household, long need, Func<LivingWorld.Domain.Cities.City, long> quota)
    {
        var near = new SortedDictionary<Guid, (long Distance, long Market, CellCoord At, LivingWorld.Domain.Cities.City City)>();
        foreach (var market in world.Workplaces)
        {
            if (market.Prices.Count == 0 || market.City == household.City || world.FindCity(market.City) is not { } city || quota(city) <= 0) continue;
            long distance = Math.Abs(market.Location.X - household.Location.X) + Math.Abs(market.Location.Y - household.Location.Y);
            if (!near.TryGetValue(city.Id.Value, out var known) || distance < known.Distance || (distance == known.Distance && market.Id.Value < known.Market))
                near[city.Id.Value] = (distance, market.Id.Value, market.Location, city);
        }

        LivingWorld.Domain.Cities.City? richest = null;
        foreach (var (_, _, at, city) in near.Values.OrderBy(n => n.Distance).ThenBy(n => n.Market))
        {
            if (world.FamilyRules.Pressure is { } pressure && LivingWorld.Simulation.Cities.Streets.StreetRoutes.Ticks(world, household.Location, at) > pressure.AidMarketReachHours) continue;
            if (quota(city) >= need) return city;
            if (richest is null || quota(city) > quota(richest)) richest = city;
        }

        return richest;
    }

    private static bool CanBuy(WorldState world, Npc npc) =>
        !world.OntogenyRules.Enabled || world.OntogenyRules.IsEligible(npc.Development, LivingWorld.Domain.Behavior.ActionType.Buy);

    /// <summary>AD-182: algum morador tem o marco de comprar (o desenvolvimento dele não barra a compra).</summary>
    private static bool SomeoneCanBuy(WorldState world, List<Npc> members)
    {
        foreach (var m in members)
            if (m.Service is null && world.OntogenyRules.IsEligible(m.Development, LivingWorld.Domain.Behavior.ActionType.Buy)) return true;
        return false;
    }

    /// <summary>Quem fala pela casa: o chefe se for crescido, senão o primeiro crescido da família (#192: não o criado), senão o chefe; de quem está solto (#165).</summary>
    private static Npc AsksFor(WorldState world, Household household, List<Npc> members)
    {
        members = AtHand(world, members);
        var head = members.FirstOrDefault(m => m.Id == household.Head) ?? members[0];
        return IsGrown(world, head) && head.Service is null ? head : members.FirstOrDefault(m => IsGrown(world, m) && m.Service is null) ?? head;
    }

    private static bool IsGrown(WorldState world, Npc npc) =>
        world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) != LivingWorld.Domain.Population.Body.LifeStage.Child;

    /// <summary>Com a despensa vazia, o dinheiro da casa vai para quem compra (AD-128): cada morador passa o que excede a
    /// própria reserva de poucos dias (a criança passa tudo) até cobrir a semana da casa. Antes cada carteira era só de
    /// quem a tinha, e um adulto morria de fome ao lado de um filho com moedas que não sabia gastar.</summary>
    private static void ShareWithinHousehold(
        WorldState world, List<Npc> members, Npc recipient, long target, long dailyCostPerPerson, bool keepNothingIfCannotBuy = false)
    {
        foreach (var donor in members.OrderBy(m => m.Id.Value))
        {
            long missing = target - recipient.Wallet.Amount;
            if (missing <= 0) return;
            if (donor.Id == recipient.Id || donor.Service is not null || donor.ControllerId is not null) continue; // #192: a soldada do criado é dele; #1088: a carteira de quem um jogador conduz só abre por ordem dele

            // quem não sabe comprar não guarda reserva para si (AD-191): a moeda só alimenta na mão de quem compra
            long keep = IsGrown(world, donor) && !(keepNothingIfCannotBuy && !CanBuy(world, donor)) ? dailyCostPerPerson * NeedyWalletDays : 0;
            long give = Math.Min(missing, donor.Wallet.Amount - keep);
            if (give <= 0 || !donor.TryDebitWallet(new Money(give)).IsSuccess) continue;
            recipient.CreditWallet(new Money(give));
        }
    }

    /// <summary>Algum mercado a até <paramref name="reachHours"/> de caminho da casa tem comida em estoque com preço, e a casa não
    /// está esperando para voltar a uma banca que achou vazia (AD-148). Só para casas carentes, uma vez por dia.</summary>
    private static bool FoodForSaleWithin(WorldState world, Household household, ResourceType food, int reachHours)
    {
        if (world.NeedsRules.Provisioning.FoodStallRetryHours > 0 && world.CurrentDate.TotalHours < household.FoodStallRetryTick)
            return false;
        var markets = world.EconomyCatalog.MarketLocationTypeIds;
        foreach (var market in world.Workplaces)
        {
            if (!markets.Contains(market.LocationType.Id) || market.Stock.GetValueOrDefault(food) <= 0
                || !market.Prices.TryGetValue(food, out var price) || price <= 0) continue;
            if (LivingWorld.Simulation.Cities.Streets.StreetRoutes.Ticks(world, household.Location, market.Location) <= reachHours) // AD-176: pela rota
                return true;
        }
        return false;
    }

    private void RelieveHousehold(
        WorldState world, TickContext ctx, Household household, List<Npc> members, Npc recipient,
        long deficit, long dailyCostPerPerson, long unitPrice, long day, ResourceType food, bool moneyBuysFood, Npc? only = null)
    {
        if (only is null) world.InventionTally.AidAsked++;
        bool kinAid = world.FamilyRules.Pressure?.KinFoodAid == true;
        // AD-166: quem socorre manda comida da despensa acima da reserva dela (parente ou gente de afeto)
        bool surplusFood = world.FamilyRules.Pressure is { FoodAidFromSurplus: true };
        int reserveDays = surplusFood ? world.FamilyRules.Pressure!.FoodAidReserveDays : HelperReserveDays;
        var memberIds = members.Select(m => m.Id).ToHashSet();
        var candidates = new SortedSet<NpcId>(Comparer<NpcId>.Create((a, b) => a.Value.CompareTo(b.Value)));
        foreach (var member in members)
        {
            if (member.MotherId is { } mother) { candidates.Add(mother); if (kinAid) AddParentsOf(world, mother, candidates); }
            if (member.FatherId is { } father) { candidates.Add(father); if (kinAid) AddParentsOf(world, father, candidates); }
            if (member.Spouse is { } spouse) candidates.Add(spouse);
            foreach (var contact in world.RelationshipTargetsOf(member.Id))
                candidates.Add(contact);
        }
        // AD-178: a linhagem (mesmo nome de família na cidade) também é chamada, além do parentesco que a genealogia guarda
        var names = world.FamilyRules.Names;
        if (names.LineageAidCloseness > 0)
            foreach (var other in world.AliveNpcIndex.Alive)
                if (other.City == household.City && !memberIds.Contains(other.Id) && Naming.NameBonds.LineageOfAny(other, members))
                    candidates.Add(other.Id);

        // AD-145: a comida que falta para a semana; a família de origem manda da própria despensa o que passa da reserva dela
        long foodNeed = Math.Max(0, members.Count * (long)RelieveDays - household.Stock.GetValueOrDefault(food) - LivingWorld.Simulation.Objects.Shortfall.DryFood(world, household));
        var fedFrom = new HashSet<HouseholdId>();
        int considered = 0;
        double aidLeft = LivingWorld.Simulation.Crime.Fame.AidLeft(world, members, ctx.CurrentTick); // #165: a má fama da casa
        if (only is not null) candidates.IntersectWith([only.Id]); // #187: quem acabou de ouvir
        foreach (var helperId in candidates)
        {
            if ((deficit <= 0 && (moneyBuysFood || foodNeed <= 0)) || considered >= MaxCandidatesPerHousehold) break;
            if (memberIds.Contains(helperId)) continue;
            if (world.FindNpc(helperId) is not { IsAlive: true, ControllerId: null } helper) continue; // #1088: dar é escolha de quem conduz ("Emprestar", a despensa)
            var stage = world.LifeStageRules.LifeStageOf(helper.AgeYears(world.CurrentDate));
            bool kin = kinAid ? IsKinOf(world, helper, members) : ClosenessTo(world, helper, members) >= 1.0;
            // parente idoso (avô, avó) também socorre a casa dos seus; quem não é parente, só o adulto
            if (stage == LivingWorld.Domain.Population.Body.LifeStage.Child
                || (stage == LivingWorld.Domain.Population.Body.LifeStage.Elder && !(kin && kinAid)))
                continue;

            double closeness = kin ? 1.0 : ClosenessTo(world, helper, members);
            string? why = null; // AD-183: o motivo do nome fica no evento
            if (closeness < names.LineageAidCloseness && Naming.NameBonds.LineageOfAny(helper, members))
                (closeness, why) = (names.LineageAidCloseness, "linhagem"); // AD-178: "é dos nossos"
            if (closeness <= 0) continue;
            // #187: quem mora longe só ajuda se soube (o recado chegou, a pé ou pelo meio que alguém inventou)
            if (!LivingWorld.Simulation.Invention.Messages.Knows(world, ctx, household, recipient, helper, out long? heard)) continue;
            considered++;

            long surplus = helper.Wallet.Amount - HelperReserve(world, helper, dailyCostPerPerson);
            long spareFood = foodNeed > 0 && (surplusFood || (kinAid && kin)) ? SpareFood(world, helper, household, fedFrom, food, reserveDays) : 0;
            if (surplus < dailyCostPerPerson && spareFood <= 0) continue;

            double altruism = helper.Personality.Altruism / 100.0;
            double chance = altruism * (0.4 + 0.6 * closeness) * aidLeft;
            // AD-138: quem foi ajudado retribui mais (a esta casa, sobretudo) — a lembrança da ajuda é o consumidor
            chance *= 1 + world.NeedsRules.Psyche.ReciprocityGain
                * LivingWorld.Simulation.Cognition.PsycheMechanic.Gratitude(world, helper, members, ctx.CurrentTick);
            // AD-178: o xará socorre a casa do homenageado (e o homenageado a do xará) com mais vontade
            if (names.NamesakeAidGain > 0 && Naming.NameBonds.NamesakeOfAny(world, helper, members))
                (chance, why) = (chance * (1 + names.NamesakeAidGain), "xara");
            chance *= LivingWorld.Simulation.Cultures.CultureMechanic.PersonFactor(world, static m => m.AidGive, helper) * LivingWorld.Simulation.Cultures.PeopleOpinions.Factor(world, helper, recipient); // #115
            // Uma rolagem por (ajudante, dia): o mesmo fluxo atende, em ordem de id, as casas que precisam.
            var rng = ctx.StreamFor("mutual-aid", helper.Id.Value * 1_000_003L + day);
            if (rng.NextDouble() >= chance) continue;

            if (spareFood > 0 && world.FindHousehold(helper.Household!.Value) is { } origin)
            {
                long sent = Math.Min(foodNeed, (long)Math.Ceiling(spareFood * (0.3 + 0.5 * altruism)));
                if (sent > 0 && origin.Withdraw(food, sent).IsSuccess)
                {
                    household.Deposit(food, sent);
                    fedFrom.Add(origin.Id);
                    foodNeed -= sent;
                    deficit -= sent * unitPrice; // a comida que chegou é a que não precisa ser comprada
                    Thank(world, ctx, recipient, helper);
                    ctx.LogEvent(WorldEventKind.AidGiven, $"{helper.Id.Value}|{recipient.Id.Value}|{sent}|food{(why is null ? "" : "|" + why)}", sourceSystem: SystemName, causeEventId: heard);
                }
                if (deficit <= 0 && (moneyBuysFood || foodNeed <= 0)) break;
            }

            if (surplus < dailyCostPerPerson || deficit <= 0) continue;
            long give = Math.Min(deficit, (long)Math.Floor(surplus * (0.15 + 0.35 * altruism)));
            if (give <= 0) continue;
            if (!helper.TryDebitWallet(new Money(give)).IsSuccess) continue;

            recipient.CreditWallet(new Money(give));
            deficit -= give;
            Thank(world, ctx, recipient, helper);
            ctx.LogEvent(WorldEventKind.AidGiven, $"{helper.Id.Value}|{recipient.Id.Value}|{give}{(why is null ? "" : "||" + why)}", sourceSystem: SystemName, causeEventId: heard);
        }

        if (foodNeed > 0 && (!moneyBuysFood || deficit > 0) && world.FamilyRules.Pressure is { NeighbourAidHouses: > 0 } neighbourRules)
            (foodNeed, deficit) = NeighboursFeed(world, ctx, household, memberIds, recipient, foodNeed, deficit, unitPrice, day, food,
                fedFrom, reserveDays, neighbourRules.NeighbourAidHouses, only);
        if (only is not null) return; // #187: a esmola é do dia, não do recado

        // #116: a caixa comum da organização de quem mora ali, antes da esmola da cidade
        if (world.Organizations is not null && deficit > 0)
            deficit = LivingWorld.Simulation.Organizations.OrganizationMechanic.Relieve(world, ctx, members, recipient, deficit, SystemName);
        if (deficit <= 0 || AtHand(world, members).Where(m => m.Service is null).Sum(m => m.Wallet.Amount) >= members.Count * dailyCostPerPerson) return; // #192: a soldada do criado não tira a esmola da casa
        _alms.Add(new Ask(recipient, deficit, household, members.Count * dailyCostPerPerson));
    }

    /// <summary>AD-190: as <paramref name="houses"/> casas mais perto da necessitada na mesma cidade (distância de quadra, empate
    /// pelo id), que ainda não mandaram hoje, decidem pelo altruísmo de quem cuida delas (o primeiro adulto ou idoso, pelo id)
    /// com a chance da ajuda sem laço (altruísmo × 0,4, mais a gratidão) e mandam da despensa o que passa da reserva. Devolve a
    /// comida e a moeda que ainda faltam.</summary>
    private static (long FoodNeed, long Deficit) NeighboursFeed(
        WorldState world, TickContext ctx, Household household, HashSet<NpcId> memberIds, Npc recipient, long foodNeed, long deficit,
        long unitPrice, long day, ResourceType food, HashSet<HouseholdId> fedFrom, int reserveDays, int houses, Npc? only)
    {
        var near = new List<(long Distance, long Id, Household House)>();
        foreach (var other in world.Households)
        {
            if (other.Id == household.Id || other.IsEmpty || other.City != household.City || fedFrom.Contains(other.Id)
                || other.Stock.GetValueOrDefault(food) <= Math.Max(1, other.Members.Count) * (long)reserveDays) continue;
            long d = Math.Abs(other.Location.X - household.Location.X) + Math.Abs(other.Location.Y - household.Location.Y);
            near.Add((d, other.Id.Value, other));
        }
        near.Sort((a, b) => a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance) : a.Id.CompareTo(b.Id));
        for (int i = 0; i < near.Count && i < houses && foodNeed > 0; i++)
        {
            var house = near[i].House;
            Npc? helper = null;
            foreach (var id in house.Members.OrderBy(m => m.Value))
                if (!memberIds.Contains(id) && world.FindNpc(id) is { IsAlive: true, Service: null } m && IsGrown(world, m) && !LivingWorld.Simulation.Players.BodyCare.IsOwn(m)) { helper = m; break; } // #192: quem dá da despensa é a família
            if (helper is null || (only is not null && helper != only)) continue; // #187: só quem acabou de ouvir
            if (!LivingWorld.Simulation.Invention.Messages.Knows(world, ctx, household, recipient, helper, out long? heard)) continue; // #187: o vizinho longe também precisa ser avisado
            long spare = house.Stock.GetValueOrDefault(food) - Math.Max(1, house.Members.Count) * (long)reserveDays;
            if (spare <= 0) continue;
            double altruism = helper.Personality.Altruism / 100.0;
            double chance = altruism * 0.4 * (1 + world.NeedsRules.Psyche.ReciprocityGain
                * LivingWorld.Simulation.Cognition.PsycheMechanic.Gratitude(world, helper, [recipient], ctx.CurrentTick));
            chance *= LivingWorld.Simulation.Cultures.CultureMechanic.PersonFactor(world, static m => m.AidGive, helper) * LivingWorld.Simulation.Cultures.PeopleOpinions.Factor(world, helper, recipient); // #115
            if (ctx.StreamFor("neighbour-aid", helper.Id.Value * 1_000_003L + day).NextDouble() >= chance) continue;
            long sent = Math.Min(foodNeed, (long)Math.Ceiling(spare * (0.3 + 0.5 * altruism)));
            if (sent <= 0 || !house.Withdraw(food, sent).IsSuccess) continue;
            household.Deposit(food, sent);
            fedFrom.Add(house.Id);
            foodNeed -= sent;
            deficit -= sent * unitPrice;
            Thank(world, ctx, recipient, helper);
            ctx.LogEvent(WorldEventKind.AidGiven, $"{helper.Id.Value}|{recipient.Id.Value}|{sent}|food|vizinho", sourceSystem: SystemName, causeEventId: heard);
        }
        return (foodNeed, deficit);
    }

    /// <summary>#202: a casa sem quem busque água pede aos seus. A mesma gente e a mesma vontade de <see cref="RelieveWater"/>, menor com a
    /// distância; quem quer ajudar marca uma ida (ele ou outro da casa dele leva), e a despensa só muda quando a água chega.</summary>
    private static void AskForWater(WorldState world, TickContext ctx, Household household, List<Npc> members, long day, Npc? only)
    {
        long need = WaterErrand.Missing(world, household);
        if (need <= 0) return;
        if (only is null) world.InventionTally.AidAsked++;
        var memberIds = members.Select(m => m.Id).ToHashSet();
        var asked = new HashSet<HouseholdId>();
        foreach (var helperId in KnownTo(world, members))
        {
            if (need <= 0) break;
            if (only is not null && helperId != only.Id) continue; // #187: quem acabou de ouvir
            if (memberIds.Contains(helperId) || world.FindNpc(helperId) is not { IsAlive: true } helper || !IsGrown(world, helper) || LivingWorld.Simulation.Players.BodyCare.IsOwn(helper)) continue;
            if (helper.Household is not { } origin || origin == household.Id || asked.Contains(origin)
                || world.FindHousehold(origin) is not { IsHomeless: false } from) continue;
            double closeness = IsKinOf(world, helper, members) ? 1.0 : ClosenessTo(world, helper, members);
            double chance = closeness <= 0 ? 0 : helper.Personality.Altruism / 100.0 * (0.4 + 0.6 * closeness) * WaterErrand.Nearness(world, from, household);
            chance *= LivingWorld.Simulation.Cultures.CultureMechanic.PersonFactor(world, static m => m.AidGive, helper) * LivingWorld.Simulation.Cultures.PeopleOpinions.Factor(world, helper, members[0]); // #1262: a cultura pesa na água como na comida
            if (chance <= 0 || !LivingWorld.Simulation.Invention.Messages.Knows(world, ctx, household, AsksFor(world, household, members), helper, out _)) continue; // #187: quem mora longe só acode se soube
            if (ctx.OneShot($"presence-water:{helper.Id.Value}:{household.Id.Value}:{day}").NextDouble() >= chance) continue;
            asked.Add(origin);
            need -= WaterErrand.PromiseFrom(world, from, helper, household, need, ctx.CurrentTick);
        }
    }

    /// <summary>Pais, cônjuge e conhecidos dos moradores, em ordem de id.</summary>
    private static SortedSet<NpcId> KnownTo(WorldState world, List<Npc> members)
    {
        var known = new SortedSet<NpcId>(Comparer<NpcId>.Create((a, b) => a.Value.CompareTo(b.Value)));
        foreach (var member in members)
        {
            if (member.MotherId is { } mother) known.Add(mother);
            if (member.FatherId is { } father) known.Add(father);
            if (member.Spouse is { } spouse) known.Add(spouse);
            foreach (var contact in world.RelationshipTargetsOf(member.Id)) known.Add(contact);
        }
        return known;
    }

    /// <summary>AD-185: parente ou gente de afeto (adulto, como no socorro de comida) manda da despensa dele a água que passa de
    /// <see cref="WaterAidReserveDays"/> dias dos moradores dele, pela mesma vontade (altruísmo × proximidade) e o mesmo sorteio por
    /// ajudante e dia, até a semana da casa. Uma remessa por casa de origem por dia.</summary>
    private static void RelieveWater(WorldState world, TickContext ctx, Household household, List<Npc> members, long day, ResourceType water, Npc? only)
    {
        long need = members.Count * (long)RelieveDays - household.Stock.GetValueOrDefault(water);
        if (need <= 0) return;
        if (only is null) world.InventionTally.AidAsked++;
        var memberIds = members.Select(m => m.Id).ToHashSet();
        var candidates = KnownTo(world, members);
        var sentFrom = new HashSet<HouseholdId>();
        foreach (var helperId in candidates)
        {
            if (need <= 0) break;
            if (only is not null && helperId != only.Id) continue; // #187: quem acabou de ouvir
            if (memberIds.Contains(helperId) || world.FindNpc(helperId) is not { IsAlive: true } helper || !IsGrown(world, helper) || LivingWorld.Simulation.Players.BodyCare.IsOwn(helper)) continue;
            if (helper.Household is not { } origin || origin == household.Id || !sentFrom.Add(origin)
                || world.FindHousehold(origin) is not { } from) { continue; }
            long spare = from.Stock.GetValueOrDefault(water) - Math.Max(1, from.Members.Count) * (long)WaterAidReserveDays;
            double closeness = IsKinOf(world, helper, members) ? 1.0 : ClosenessTo(world, helper, members);
            long? heard = null; // #187: quem mora longe só manda água se soube
            if (closeness <= 0 || !LivingWorld.Simulation.Invention.Messages.Knows(world, ctx, household, AsksFor(world, household, members), helper, out heard) || spare <= 0) { sentFrom.Remove(origin); continue; }
            double chance = helper.Personality.Altruism / 100.0 * (0.4 + 0.6 * closeness) * LivingWorld.Simulation.Cultures.CultureMechanic.PersonFactor(world, static m => m.AidGive, helper) * LivingWorld.Simulation.Cultures.PeopleOpinions.Factor(world, helper, members[0]); // #1262
            var rng = ctx.StreamFor("water-aid", helper.Id.Value * 1_000_003L + day);
            if (rng.NextDouble() >= chance) { sentFrom.Remove(origin); continue; }
            long sent = Math.Min(need, spare);
            if (!from.Withdraw(water, sent).IsSuccess) continue;
            household.Deposit(water, sent);
            need -= sent;
            world.InventionTally.WaterAidGiven++;
            world.InventionTally.WaterAidUnits += sent;
            Thank(world, ctx, members[0], helper);
            ctx.LogEvent(WorldEventKind.AidGiven, $"{helper.Id.Value}|{members[0].Id.Value}|{sent}|water", sourceSystem: SystemName, causeEventId: heard);
        }
        // sem gota em casa e ninguém dos seus mandou: o vizinho mais perto com água sobrando acode (sem sorteio: ninguém deixa
        // a criança sozinha ou o doente de cama morrer de sede ao lado)
        if (need <= 0 || household.Stock.GetValueOrDefault(water) > 0) return;
        Household? neighbour = null;
        long bestDistance = long.MaxValue;
        foreach (var other in world.Households)
        {
            if (other.Id == household.Id || other.IsEmpty || other.City != household.City
                || other.Stock.GetValueOrDefault(water) - Math.Max(1, other.Members.Count) * (long)WaterAidReserveDays <= 0) continue;
            long d = Math.Abs(other.Location.X - household.Location.X) + Math.Abs(other.Location.Y - household.Location.Y);
            if (d < bestDistance || (d == bestDistance && neighbour is not null && other.Id.Value < neighbour.Id.Value)) { neighbour = other; bestDistance = d; }
        }
        if (neighbour is null) return;
        long? told = null; // #187: o vizinho longe também precisa ser avisado
        if (!LivingWorld.Simulation.Invention.Messages.Near(world, household.Location, neighbour.Location)
            && (neighbour.Members.Select(world.FindNpc).FirstOrDefault(m => m is { IsAlive: true, Service: null } && IsGrown(world, m)) is not { } minder
                || (only is not null && minder != only)
                || !LivingWorld.Simulation.Invention.Messages.Knows(world, ctx, household, AsksFor(world, household, members), minder, out told))) return;
        if (only is not null && told is null) return;
        long give = Math.Min(Math.Max(1, members.Count) * 2L, neighbour.Stock.GetValueOrDefault(water) - Math.Max(1, neighbour.Members.Count) * (long)WaterAidReserveDays);
        if (give <= 0 || !neighbour.Withdraw(water, give).IsSuccess) return;
        household.Deposit(water, give);
        world.InventionTally.WaterAidGiven++;
        world.InventionTally.WaterAidUnits += give;
        ctx.LogEvent(WorldEventKind.AidGiven, $"casa-{neighbour.Id.Value}|{members[0].Id.Value}|{give}|water", sourceSystem: SystemName, causeEventId: told);
    }

    /// <summary>AD-185: dias de água dos próprios moradores que a casa de quem socorre guarda antes de mandar.</summary>
    private const int WaterAidReserveDays = 3;

    internal static void Thank(WorldState world, TickContext ctx, Npc recipient, Npc helper)
    {
        var gratitude = world.GetOrCreateRelationship(new RelationshipKey(recipient.Id, helper.Id), ctx.CurrentTick);
        gratitude.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
        gratitude.MarkContact(ctx.CurrentTick);
    }

    /// <summary>Pais de <paramref name="parentId"/> (os avós de quem pede) entram na lista de quem pode socorrer (AD-145).</summary>
    private static void AddParentsOf(WorldState world, NpcId parentId, SortedSet<NpcId> into)
    {
        if (world.FindNpc(parentId) is not { } parent) return;
        if (parent.MotherId is { } m) into.Add(m);
        if (parent.FatherId is { } f) into.Add(f);
    }

    /// <summary>Comida que a casa de quem socorre pode mandar hoje (AD-145; AD-166 com a reserva da regra): o que passa de
    /// <paramref name="reserveDays"/> dias dos moradores dela. Uma remessa por casa de origem por dia; a própria casa necessitada não conta.</summary>
    private static long SpareFood(WorldState world, Npc helper, Household needy, HashSet<HouseholdId> fedFrom, ResourceType food, int reserveDays)
    {
        if (helper.Household is not { } id || id == needy.Id || fedFrom.Contains(id) || world.FindHousehold(id) is not { } origin) return 0;
        return origin.Stock.GetValueOrDefault(food) - Math.Max(1, origin.Members.Count) * (long)reserveDays;
    }

    /// <summary>Esmola da cidade (AD-128), racionada (AD-145): a casa que continua sem um dia de compra na carteira depois de
    /// parentes e amigos pede ao tesouro o que falta para a semana. O tesouro só se enche na virada do mês (imposto e dízimo), então
    /// a cidade reparte o caixa pelos dias que faltam até lá: cada pedido do dia leva a mesma fração do que falta, até a cota do
    /// dia. Antes a primeira casa a pedir levava a semana inteira e o tesouro secava no meio do mês. A moeda só muda de dono;
    /// tesouro vazio, não há esmola. Sem <c>RationedAlms</c>, a cota é o caixa inteiro, e quem pede primeiro leva o que falta.
    /// #1426: a casa que não levou da cidade dela nem a comida de um dia (o povoado com umas moedas no cofre dava migalhas por anos, e a cidade ao lado nunca era chamada) recebe de uma vizinha o que falta para
    /// esse dia, do que sobrou da cota depois dos pobres de lá. Se ninguém tem, ela fica com o que levou.</summary>
    private void GiveAlms(WorldState world, TickContext ctx)
    {
        if (_alms.Count == 0) return;
        bool rationed = world.FamilyRules.Pressure?.RationedAlms == true;
        long daysLeft = rationed ? Math.Max(1, world.CurrentDate.Calendar.DaysPerMonth - world.CurrentDate.Day) : 1;
        var left = new Dictionary<CityId, long>(); // a cota do dia é uma só: o que a cidade já deu aos seus não se dá de novo aos de fora
        long Quota(LivingWorld.Domain.Cities.City city) => left.TryGetValue(city.Id, out long coins) ? coins : left[city.Id] = (city.Treasury.Amount + daysLeft - 1) / daysLeft;

        var asks = new List<(int Index, LivingWorld.Domain.Cities.City City, long Coins)>();
        for (int i = 0; i < _alms.Count; i++)
            if (world.FindCity(_alms[i].House.City) is { } own) asks.Add((i, own, _alms[i].Deficit));
        var given = new long[_alms.Count];
        Ration(world, ctx, asks, given, left, Quota, rationed);

        asks.Clear();
        for (int i = 0; i < _alms.Count; i++)
        {
            long goal = world.FamilyRules.Pressure is null ? _alms[i].Deficit : Math.Min(_alms[i].DayCost, _alms[i].Deficit), need = goal - given[i];
            if (need > 0 && NeighbourGiver(world, _alms[i].House, need, Quota) is { } neighbour) asks.Add((i, neighbour, need));
        }

        Ration(world, ctx, asks, given, left, Quota, rationed);
        _alms.Clear();
    }

    /// <summary>Cada cidade reparte a cota que ainda tem hoje pelos pedidos feitos a ela, e soma em <paramref name="given"/> o que cada casa levou.</summary>
    private void Ration(WorldState world, TickContext ctx, List<(int Index, LivingWorld.Domain.Cities.City City, long Coins)> asks, long[] given, Dictionary<CityId, long> left,
        Func<LivingWorld.Domain.Cities.City, long> quota, bool rationed)
    {
        foreach (var city in asks.Select(a => a.City).DistinctBy(c => c.Id).OrderBy(c => c.Id.Value).ToList())
        {
            long asked = 0;
            foreach (var ask in asks)
                if (ask.City.Id == city.Id) asked += ask.Coins;
            long budget = Math.Min(asked, quota(city));
            if (budget <= 0) continue;
            foreach (var (index, giver, coins) in asks)
            {
                if (giver.Id != city.Id) continue;
                long give = Math.Min(city.Treasury.Amount, rationed ? (long)Math.Ceiling(coins * (double)budget / asked) : coins);
                if (give <= 0 || !city.TryDebitTreasury(new Money(give)).IsSuccess) continue;
                given[index] += give;
                left[city.Id] = Math.Max(0, left[city.Id] - give);
                var recipient = _alms[index].Recipient;
                recipient.CreditWallet(new Money(give));
                world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: 0, spending: give);
                ctx.LogEvent(WorldEventKind.AidGiven, $"city-{city.Id.Value}|{recipient.Id.Value}|{give}", sourceSystem: SystemName);
            }
        }
    }

    /// <summary>1 para parente; senão afeto (0–1) a partir do mínimo; 0 se não há laço que chame à ajuda.</summary>
    private static double ClosenessTo(WorldState world, Npc helper, List<Npc> members)
    {
        double best = 0;
        foreach (var member in members)
        {
            if (IsKin(helper, member)) return 1.0;
            if (world.Relationships.TryGetValue(new RelationshipKey(helper.Id, member.Id), out var relation)
                && relation.Affection >= MinimumAffection)
                best = Math.Max(best, relation.Affection / 100.0);
        }
        return best;
    }

    /// <summary>Parente de algum morador: pais, filhos, cônjuge, irmãos e, pela genealogia, avós e netos (AD-145).</summary>
    private static bool IsKinOf(WorldState world, Npc helper, List<Npc> members)
    {
        foreach (var member in members)
            if (IsKin(helper, member) || IsGrandparent(world, helper, member) || IsGrandparent(world, member, helper)) return true;
        return false;
    }

    private static bool IsGrandparent(WorldState world, Npc elder, Npc young)
    {
        foreach (var parentId in new[] { young.MotherId, young.FatherId })
            if (parentId is { } id && world.FindNpc(id) is { } parent && (parent.MotherId == elder.Id || parent.FatherId == elder.Id))
                return true;
        return false;
    }

    private static bool IsKin(Npc a, Npc b) =>
        a.MotherId == b.Id || a.FatherId == b.Id || b.MotherId == a.Id || b.FatherId == a.Id
        || a.Spouse == b.Id || b.Spouse == a.Id
        || (a.MotherId is { } motherA && motherA == b.MotherId)
        || (a.FatherId is { } fatherA && fatherA == b.FatherId);

    private static long HelperReserve(WorldState world, Npc helper, long dailyCostPerPerson)
    {
        long dependants = helper.Household is { } id && world.FindHousehold(id) is { } own
            ? Math.Max(1, own.Members.Count)
            : 1;
        return dependants * dailyCostPerPerson * HelperReserveDays;
    }
}
