using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Behavior.Decision;

// Parte de BehaviorDecisionSystem — efeitos da ação concluída: comer, comprar, dormir, poder.
public sealed partial class BehaviorDecisionSystem
{
    private static void ApplyActionEffect(
        WorldState world, Npc npc, ActionType action, MarketIndex marketIndex, long tick, TickContext ctx)
    {
        switch (action)
        {
            case ActionType.Eat:
                ApplyFoodPlan(world, npc, marketIndex, tick, primary: ActionType.Eat, ctx);
                LivingWorld.Simulation.Objects.MoodMechanic.OnAction(world, npc, action, world.CurrentDate.TotalMilliseconds); // #262
                break;
            case ActionType.Sleep:
                ApplySleep(world, npc, tick);
                LivingWorld.Simulation.Objects.MoodMechanic.OnAction(world, npc, action, world.CurrentDate.TotalMilliseconds, npc.ExtraNeeds is null ? 0 : LivingWorld.Simulation.Objects.BedQuality.Factor(world, npc) - 1); // #262; #275: a cama melhor paga em humor
                break;
            case ActionType.Socialize:
                ApplySocialize(world, npc, tick, ctx);
                break;
            case ActionType.Buy:
                ApplyFoodPlan(world, npc, marketIndex, tick, primary: ActionType.Buy, ctx);
                break;
            case ActionType.UsePower:
                ApplyUsePower(world, npc, tick, ctx);
                break;
            case ActionType.Steal:
                TheftResolver.Resolve(world, npc, tick, ctx);
                break;
        }
    }

    /// <summary>Executa o PendingPowerInvocation via motor extraordinário e registra
    /// <see cref="WorldEventKind.PowerInvoked"/> com proveniência.</summary>
    private static void ApplyUsePower(WorldState world, Npc npc, long tick, TickContext ctx)
    {
        var pending = npc.PendingPowerInvocation;
        npc.PendingPowerInvocation = null;
        if (pending is null) return;

        // Decisão (raiz) + PowerInvoked com CauseEventId apontando pra ela.
        long decisionEventId = ctx.LogEvent(
            WorldEventKind.PowerInvoked,
            $"{npc.Id.Value}|{pending.PowerId}|decision",
            SystemName,
            causeEventId: null);

        long powerInvokedId = ctx.LogEvent(
            WorldEventKind.PowerInvoked,
            $"{npc.Id.Value}|{pending.PowerId}|{pending.MechanicToken}",
            SystemName,
            causeEventId: decisionEventId);

        NpcId targetId = pending.SuggestedTarget ?? npc.Id;
        CellCoord? targetCell = null;
        if (pending.MechanicToken.StartsWith("npc.teleport", StringComparison.Ordinal))
            targetCell = ResolveTeleportTargetCell(world, npc);

        var invocation = new ExtraordinaryInvocation(
            world.NextEventId,
            npc.Id,
            pending.PowerId,
            targetId,
            Resolution: null,
            TargetCell: targetCell,
            Origin: ExtraordinaryInvocationOrigin.Authored);

        ExtraordinaryInvocationEngine.Invoke(world, ctx, invocation, causeEventId: powerInvokedId);
        LivingWorld.Simulation.Extraordinary.Afterlife.Resurrection.AfterAttempt(world, ctx, targetId); // #217
        _ = tick;
    }

    private static CellCoord? ResolveTeleportTargetCell(WorldState world, Npc npc)
    {
        // Destino adjacente vazio preferido; senão a própria célula (Invoke pode falhar — ok).
        foreach (var delta in new (int X, int Y)[] { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1) })
        {
            var candidate = new CellCoord(npc.CurrentLocation.X + delta.X, npc.CurrentLocation.Y + delta.Y);
            if (!world.Map.TryGetCell(candidate, out _)) continue;
            if (world.IsExtraordinaryConstructCell(candidate)) continue;
            if (world.Npcs.Any(o => o.IsAlive && o.CurrentLocation == candidate)) continue;
            return candidate;
        }

        return npc.CurrentLocation;
    }

    /// <summary>#606: a noite que a luz encurta também descansa. Quem deixa a cama antes do fim da ação (a hora de acordar, a fome) recupera do que falta para o teto do lugar
    /// de descanso a parte das horas dormidas; antes não recuperava nada, porque o sono só subia com a ação inteira. O hóspede paga a diária se dormiu metade dela, e a cama fica paga até a hora em que a noite dele acabaria.
    /// No mundo em que o sono já sobe enquanto se dorme (<c>SleepRecoverPerHour</c>) não há o que acertar.</summary>
    internal static void RestForHoursSlept(WorldState world, Npc npc, ActionCatalog catalog, long tick, long nowMs)
    {
        if (npc.SleepRecoverPerHour > 0) return;
        double hours = LivingWorld.Simulation.Objects.ObjectUse.DurationHours(world, npc, ActionType.Sleep, catalog);
        double share = (nowMs - npc.ActionStartedAtMs) / (double)WorldMillis.PerHour / hours;
        if (!(share > 0) || RestWhereHeSleeps(world, npc) is not { } rest) return;
        double best = rest.RecoveryEfficiency;
        if (rest.Kind == RestPlaceKind.Lodging)
        {
            if (GuestLodging.FindRoom(world, npc, world.FindHousehold(npc.Household!.Value)!.Location) is not { } room
                || !(room.Paid || share >= 0.5 && GuestLodging.TryCharge(world, npc, room))) best = world.RestPlaceCatalog.GroundEfficiency;
            else if (!room.Paid) npc.SetPaidNight(new PaidNight(room.Building.Id.Value, npc.ActionStartedAtMs + (long)(hours * WorldMillis.PerHour)));
        }
        int before = npc.SleepAt(tick);
        double missing = 100 * best - before;
        if (missing > 0) npc.SetSleep(before + (int)(missing * Math.Min(1, share)), tick);
    }

    /// <summary>O lugar de descanso, se é ali que ele dorme. Quem passou da noite que pagou e não tem com que pagar outra descansa como no
    /// chão: a cama já não é dele, mas o sono não se perde. Nulo: dorme fora do lugar dele, e não descansa.</summary>
    private static RestPlaceRef? RestWhereHeSleeps(WorldState world, Npc npc)
    {
        var rest = RestPlaceResolver.Resolve(world, npc);
        if (AtRestPlace(world, npc, rest)) return rest;
        return GuestLodging.SleptInto(npc) ? new RestPlaceRef(RestPlaceKind.Ground, 0, npc.CurrentLocation, world.RestPlaceCatalog.GroundEfficiency) : null;
    }

    internal static void ApplySleep(WorldState world, Npc npc, long tick)
    {
        if (RestWhereHeSleeps(world, npc) is not { } rest) return;
        if (npc.SleepRecoverPerHour > 0) // #270: o sono já subiu aos poucos enquanto dormia; ao fim da ação só o teto do lugar de descanso vale (nada de salto)
        {
            if (npc.SleepAt(tick) > 100 * rest.RecoveryEfficiency) npc.SetSleep((int)(100 * rest.RecoveryEfficiency), tick);
            return;
        }

        // Diária de hospedagem (lodging-and-rent): paga ao fim da noite; sem pagar, dorme no chão onde está.
        if (rest.Kind == RestPlaceKind.Lodging
            && !(GuestLodging.FindRoom(world, npc, world.FindHousehold(npc.Household!.Value)!.Location) is { } room && GuestLodging.TryCharge(world, npc, room)))
        {
            npc.SetSleep((int)(100 * world.RestPlaceCatalog.GroundEfficiency), tick);
            return;
        }

        npc.SetPaidNight(null); // dormiu até o fim: a noite paga acabou
        npc.SetSleep((int)(100 * rest.RecoveryEfficiency), tick);
    }

    /// <summary>Falha local tenta alternativa (Buy↔Eat/estoque) antes de
    /// <see cref="IntentStatus.Invalidated"/>.</summary>
    private static void ApplyFoodPlan(
        WorldState world, Npc npc, MarketIndex marketIndex, long tick, ActionType primary, TickContext ctx) =>
        ResolveFoodPlan(world, npc, marketIndex, tick, primary, ctx);

    /// <summary>Resolve Buy/Eat com alternativas; retorna o status final do Intent quando
    /// um plano alimentar estava em curso (para testes).</summary>
    internal static IntentStatus? ResolveFoodPlan(
        WorldState world, Npc npc, MarketIndex marketIndex, long tick, ActionType primary, TickContext? ctx = null)
    {
        EnsureFoodIntent(npc, primary, tick);

        bool primaryOk = primary == ActionType.Buy
            ? TryApplyBuy(world, npc, marketIndex, ctx)
            : TryApplyEat(world, npc, tick);

        if (primaryOk)
        {
            // AD-146: comprar não é beber. Quem fechou a compra com sede ou fome crítica bebe e come do que a casa tem; antes a
            // compra que dava certo (a água que completa a meta, um ou dois por ida) encerrava o plano e a pessoa sem moeda para a
            // comida voltava a comprar de duas em duas horas, até morrer de sede com água em casa.
            if (primary == ActionType.Buy && HasCriticalSurvivalNeed(npc, tick))
                TryApplyEat(world, npc, tick, justBought: true);
            if (npc.IntentStatus == IntentStatus.Active)
                npc.CompleteIntent();
            return npc.IntentStatus;
        }

        bool alternativeOk = primary == ActionType.Buy
            ? TryApplyEat(world, npc, tick)
            : TryApplyBuy(world, npc, marketIndex, ctx);

        if (alternativeOk)
        {
            if (npc.IntentStatus == IntentStatus.Active)
                npc.CompleteIntent();
            return npc.IntentStatus;
        }

        if (npc.IntentStatus == IntentStatus.Active)
            npc.InvalidateIntent();
        return npc.IntentStatus;
    }

    /// <summary>Fome ou sede além do déficit crítico (<see cref="CriticalDeficit"/>): o corpo não espera a próxima decisão.</summary>
    private static bool HasCriticalSurvivalNeed(Npc npc, long tick) =>
        100 - npc.ThirstAt(tick) > CriticalDeficit || 100 - npc.HungerAt(tick) > CriticalDeficit;

    private static void EnsureFoodIntent(Npc npc, ActionType foodAction, long tick)
    {
        if (npc.IntentStatus == IntentStatus.Active
            && npc.CurrentIntent is ActionType.Buy or ActionType.Eat)
            return;

        npc.SetIntent(foodAction, tick);
    }

    /// <summary><paramref name="justBought"/>: quem acabou de comprar come do que comprou, mesmo longe de casa (AD-147).</summary>
    internal static bool TryApplyEat(WorldState world, Npc npc, long tick, bool justBought = false)
    {
        bool fed = TryApplyEatCore(world, npc, tick, justBought);
        if (fed && npc.ExtraNeeds is not null)
        {
            LivingWorld.Simulation.Objects.HomePlan.NoteServed(world, npc, "hunger", world.CurrentDate.TotalMilliseconds); // #278: comeu pelo caminho do mundo: "já almocei hoje" vale (o sandbox: o parceiro)
            LivingWorld.Simulation.Objects.HomeLife.Kidney(world, npc, world.CurrentDate.TotalMilliseconds); // #301: bebeu com a refeição do mundo: a água entra na conta da bexiga
        }
        return fed;
    }

    private static bool TryApplyEatCore(WorldState world, Npc npc, long tick, bool justBought)
    {
        var econ = world.EconomyRules;
        if (!econ.Enabled)
        {
            npc.SetHunger(100, tick);
            npc.SetThirst(100, tick);
            return true;
        }

        // AD-134: o lactente mama; no desmame, parte das refeições já é papa da despensa. Sem leite, só a papa (com risco).
        // #161: a mãe com tristeza pós-parto deixa passar parte das mamadas que ninguém da casa cobre
        bool nursed = !LivingWorld.Simulation.Health.PostpartumCare.MissesFeed(world, npc, tick)
            && LivingWorld.Simulation.Health.Lactation.TryNurse(world, npc, tick);
        if (nursed && TakesMilkThisFeed(world, npc, tick))
        {
            npc.SetHunger(100, tick);
            npc.SetThirst(100, tick);
            return true;
        }

        if (LivingWorld.Simulation.Economy.Relief.DearthKitchen.TryServe(world, npc, tick)) return true; // #191: a panela do celeiro

        var household = npc.Household is { } householdId ? world.FindHousehold(householdId) : null;
        // AD-147: a despensa fica em casa. Longe dela, come e bebe do que leva; sem isso, só a ração da oficina onde trabalha
        if (household is not null && !justBought && LivingWorld.Simulation.Invention.PersonalCarry.PantryOutOfReach(world, npc, household))
        {
            bool packed = LivingWorld.Simulation.Invention.PersonalCarry.ConsumeFromPack(world, npc, tick, world.NeedsRules.UrgencyThreshold);
            bool rationed = false;
            if (!packed)
            {
                var ration = new ResourceType(econ.FoodResourceId);
                if (TryRation(world, npc, ration))
                {
                    world.PurchaseTally.FoodRationsAway++;
                    var eats = SelfCare.ChildToFeedHere(world, household, npc, tick) ?? npc; // #1358
                    eats.SetHunger(Math.Max(eats.HungerAt(tick), ObjectUse.ConsumeLevel(world, ration, ObjectEffectTargets.Hunger)), tick);
                    world.RecordResourceConsumed(ration, 1);
                    rationed = true;
                }
                var drink = new ResourceType(econ.WaterResourceId);
                if (TryRation(world, npc, drink))
                {
                    npc.SetThirst(Math.Max(npc.ThirstAt(tick), ObjectUse.ConsumeLevel(world, drink, ObjectEffectTargets.Thirst)), tick);
                    world.RecordResourceConsumed(drink, 1);
                    rationed = true;
                }
            }
            if (!packed && !rationed) world.InventionTally.CriticalAwayFromPack++;
            return packed || rationed;
        }
        if (household is not null && !justBought && !LivingWorld.Simulation.Population.Family.ChildCare.SomeoneServes(world, household, npc, tick)) return false; // #201: a pequena não se serve sozinha
        bool fed = false;
        var meal = household is null ? new ResourceType(econ.FoodResourceId) : FoodResolver.ResolveMeal(world, household);
        // AD-157b: com a despensa em casa (e a hora da refeição), quem foi só beber não come a ração inteira sem fome; antes a sede,
        // que vem a cada dia, levava uma ração a cada vez e a despensa das casas pobres esvaziava (fome nas seeds pobres)
        bool appetite = !(world.InventionOn && world.InventionRules!.PantryNeedsPresence)
            || 100 - npc.HungerAt(tick) >= LivingWorld.Simulation.Invention.PersonalCarry.AppetiteDeficit;
        appetite = appetite && !SelfCare.LeavesForChild(world, household, npc, tick); // #1358
        bool ownMeal = appetite && meal.Id > 0 && household?.Withdraw(meal, 1).IsSuccess == true;
        if (appetite && !ownMeal && LivingWorld.Simulation.Economy.Supply.WaterFetch.DrawMealFromTable(world, household) is { } shared)
        {
            meal = shared; // AD-184: a mesa de quem divide o teto
            ownMeal = true;
        }
        if (appetite && meal.Id > 0 && (ownMeal || TryRation(world, npc, meal)))
        {
            var eats = ownMeal ? npc : SelfCare.ChildToFeedHere(world, household, npc, tick) ?? npc; // #1358: a ração do trabalho
            eats.SetHunger(Math.Max(eats.HungerAt(tick), ObjectUse.ConsumeLevel(world, meal, ObjectEffectTargets.Hunger)), tick);
            world.RecordResourceConsumed(meal, 1);
            if (npc.ExtraNeeds is not null) world.InventionTally.PantryMealsBesideUses++; // #410
            fed = true;
        }

        var water = new ResourceType(econ.WaterResourceId);
        if (household?.Withdraw(water, 1).IsSuccess == true || LivingWorld.Simulation.Economy.Supply.WaterFetch.DrawFromPot(world, household, water)
            || TryRation(world, npc, water))
        {
            npc.SetThirst(Math.Max(npc.ThirstAt(tick), ObjectUse.ConsumeLevel(world, water, ObjectEffectTargets.Thirst)), tick);
            world.RecordResourceConsumed(water, 1);
            fed = true;
        }

        if (nursed && !fed)
        {
            // sem papa na despensa, o peito ainda cobre a refeição
            npc.SetHunger(100, tick);
            npc.SetThirst(100, tick);
            fed = true;
        }

        return fed;
    }

    /// <summary>No exclusivo toda mamada alimenta; no desmame, a parte do leite cai com a idade (sorteio por bebê e tick).</summary>
    private static bool TakesMilkThisFeed(WorldState world, Npc baby, long tick)
    {
        double share = LivingWorld.Simulation.Health.Lactation.MilkShare(world, baby, tick);
        if (share >= 1.0) return true;
        if (share <= 0.0) return false;
        return world.Rng.DrawFor("weaning", unchecked(baby.Id.Value * 1_000_003L + tick)) < share;
    }

    /// <summary>Ração do empregador: quem está no próprio local de trabalho e a despensa de casa não tem o que comer ou
    /// beber retira uma unidade do estoque da oficina (o poço e o celeiro da propriedade). Sem isso o lavrador morria de
    /// sede ao lado de mil de água por estar sem moeda no bolso. Só serve quem está lá e só o que a oficina tem.
    /// AD-151: a comida é parte do pagamento (salário "com comida"): vai à caderneta do local ao preço da venda e sai do próximo
    /// salário (<see cref="Economy.Labor.WagePaymentSystem"/>); sem salário no ofício ou com a caderneta no teto, não há refeição. A
    /// água do poço da propriedade segue livre, como o poço da aldeia (<c>DrawFromWell</c>).</summary>
    internal static bool TryRation(WorldState world, Npc npc, ResourceType resource)
    {
        if (npc.Employer is not { } employerId || world.FindWorkplace(employerId) is not { } workplace) return false;
        if (workplace.Location != npc.CurrentLocation) return false;
        var econ = world.EconomyRules;
        bool isFood = resource.Id == econ.FoodResourceId;
        if (isFood && econ.NoWorkMeal) return false;
        long charge = isFood && !econ.FreeWorkRation ? Economy.Labor.Payroll.BoardCharge(world, workplace, npc, resource) : 0;
        if (charge < 0) { world.PurchaseTally.BoardRefused++; return false; }
        if (!workplace.Withdraw(resource, 1).IsSuccess) return false;
        if (charge > 0)
        {
            workplace.AddBoard(npc.Id, charge);
            world.PurchaseTally.BoardCharged += charge;
        }
        if (isFood) world.PurchaseTally.FoodRations++; else world.PurchaseTally.WaterRations++;
        return true;
    }

    private static bool TryApplyBuy(WorldState world, Npc npc, MarketIndex marketIndex, TickContext? ctx)
    {
        if (!world.EconomyRules.Enabled) return false;
        var market = NearestEssentialsMarket(world, npc, marketIndex);
        if (market is null) return false; // vendedor indisponível
        if (market.Location != npc.CurrentLocation) return false; // comprar é estar no mercado, não pedir de longe
        LivingWorld.Simulation.Cognition.BiasMechanic.SawPrice(world, npc, market, marketIndex); // #163: quem está na banca vê o preço
        if (npc.Household is not { } householdId || world.FindHousehold(householdId) is not { } household)
            return false;

        var econ = world.EconomyRules;
        bool bought = false;
        var tally = world.PurchaseTally;
        tally.Attempts++;
        // AD-143: com água entre a casa e o mercado, leva-se só o que cabe (a pé ou na peça da casa); e quem precisa de com que
        // atravessar olha o que está exposto
        long cargo = LivingWorld.Simulation.Invention.InventionMarket.CargoGrams(world, household, market.Location, npc);
        long cargoStart = cargo, cut = 0;
        long leftFood = 0, leftWater = 0; // AD-182 (08c item 147): o que a carga deixou na banca, por recurso
        if (world.InventionOn) LivingWorld.Simulation.Invention.InventionMarket.AtMarket(world, ctx ?? new TickContext(world, world.Rng, world.Scheduler), npc, household, market);
        // AD-185: a casa que traz a água da fonte (não mais longe que o mercado) só compra a água que ainda cabe na carga depois da
        // comida, e o que não coube não fica devendo na banca (antes a água da meta passava da carga, a ida contava como cortada
        // ×8 e a casa voltava ao mercado pelo resto)
        bool waterFromSource = WaterFromSource(world, household, market);
        foreach (var resourceId in new[] { econ.FoodResourceId, econ.WaterResourceId })
        {
            var resource = new ResourceType(resourceId);
            if (!market.Prices.TryGetValue(resource, out var unitPrice) || unitPrice <= 0) continue;

            // Água é bem comum: quem não tem uma moeda para pagar ainda enche o balde no poço da aldeia (a oficina que a
            // tira da terra), em vez de morrer de sede ao lado dela. Comida continua paga.
            if (resourceId == econ.WaterResourceId && npc.Wallet.Amount < unitPrice)
            {
                bool drew = DrawFromWell(world, market, household, resource, ref cargo, ref cut);
                if (drew) tally.WaterFromWell++;
                bought |= drew;
                continue;
            }
            bool isFood = resourceId == econ.FoodResourceId;
            if (isFood)
            {
                tally.FoodPantryUnitsBefore += household.Stock.GetValueOrDefault(resource);
                tally.FoodPantryMembers += household.Members.Count;
                if (npc.Wallet.Amount < unitPrice) tally.FoodNoMoney++;
            }

            // Compra de domicílio, como uma ida real ao mercado: cobre ~4 dias de cada membro
            // (mínimo 10) e, com o mercado longe de casa, a ida e a volta; limitada ao que a carteira paga.
            int purchaseDays = PurchaseDaysFor(
                Mobility.HouseholdTicks(world, household, household.Location, market.Location),
                world.CurrentDate.Calendar.HoursPerDay);
            // AD-138: quem passou fome compra para mais dias
            purchaseDays = (int)Math.Ceiling(purchaseDays * LivingWorld.Simulation.Cognition.PsycheMechanic.HoardFactor(world, npc, world.CurrentDate.TotalHours)
                * LivingWorld.Simulation.Cognition.BiasMechanic.PatienceOf(world, npc)); // #163: e quem desconta o futuro, para menos
            // AD-145: compra o que falta para a meta, não a meta inteira por cima do que já há. Antes cada ida ao mercado por
            // comida trazia a água da meta de novo, e a casa ao lado do rio (que já bebe de graça) juntava milhares de água.
            long quantity = Math.Max(MinimumPurchaseQuantity, household.Members.Count * purchaseDays)
                + (isFood ? LivingWorld.Simulation.Cities.Houses.OpenHouses.Larder(world, household, purchaseDays) : 0); // #186: e o que ela serve a quem vem de fora
            if (isFood) quantity = (long)Math.Ceiling(quantity * LivingWorld.Simulation.Economy.Market.CraftPricing.DemandShare(world, market, unitPrice)); // #170: caro, compra menos
            var provisioning = world.NeedsRules.Provisioning;
            if (provisioning.TopUp || world.FamilyRules.Pressure?.TopUpPurchases == true) quantity -= (isFood ? econ.FreshIn(household.Stock) : 0) + LivingWorld.Simulation.Objects.FoodSpoilage.UsableStock(world, household, resourceId, world.CurrentDate.TotalMilliseconds); // #322: o estragado não conta como o que já há
            if (quantity <= 0) { if (isFood) tally.FoodTargetMet++; continue; }
            if (isFood) tally.FoodWantedUnits += quantity;
            // AD-182 (08c item 148): na carestia o vendedor reparte: cada compra leva no máximo a ração de poucos dias da casa
            if (isFood && market.RationedSale && world.AgricultureRules.DearthSaleDays > 0)
            {
                long cap = (long)Math.Max(1, household.Members.Count) * world.AgricultureRules.DearthSaleDays;
                if (quantity > cap) { quantity = cap; tally.FoodDearthCapped++; }
            }
            long wanted = quantity;
            quantity = Math.Max(1, Math.Min(quantity, npc.Wallet.Amount / unitPrice));
            if (isFood && quantity < wanted) tally.FoodWalletCapped++;
            // AD-148: a banca com menos que a compra vende o que tem (antes a transação falhava inteira e a pessoa voltava sem nada)
            if (provisioning.BuyWhatIsThere && market.Stock.GetValueOrDefault(resource) < quantity)
            {
                if (isFood) { tally.FoodStockShort++; tally.MarketFoodAtShort += market.Stock.GetValueOrDefault(resource); }
                else tally.WaterStockShort++;
                quantity = market.Stock.GetValueOrDefault(resource);
            }
            // AD-148: banca de comida vazia para quem podia pagar: a casa não volta de hora em hora
            if (isFood && market.Stock.GetValueOrDefault(resource) <= 0 && npc.Wallet.Amount >= unitPrice && provisioning.FoodStallRetryHours > 0)
                household.FoundFoodStallEmpty(world.CurrentDate.TotalHours, provisioning.FoodStallRetryHours, provisioning.FoodStallMaxRetryHours);
            if (quantity <= 0) continue;
            if (waterFromSource && !isFood && cargo != long.MaxValue)
                quantity = Math.Min(quantity, cargo / world.InventionRules!.UnitGramsOf(resourceId));
            if (quantity <= 0) continue;
            long beforeFit = quantity;
            quantity = LivingWorld.Simulation.Invention.InventionMarket.Fit(world, resourceId, quantity, ref cargo, ref cut);
            if (isFood && quantity < beforeFit) tally.FoodCargoCut++;
            if (isFood) leftFood = beforeFit - quantity; else leftWater = beforeFit - quantity;
            if (quantity <= 0) continue;
            var tx = new TransactionContext(
                npc.Wallet, market.Treasury, market.Stock.GetValueOrDefault(resource),
                household.Stock.GetValueOrDefault(resource), resource, unitPrice, quantity);

            if (!MarketTransaction.Execute(tx).IsSuccess)
            {
                if (market.Stock.GetValueOrDefault(resource) < quantity)
                {
                    if (isFood) { tally.FoodStockShort++; tally.MarketFoodAtShort += market.Stock.GetValueOrDefault(resource); }
                    else tally.WaterStockShort++;
                }
                continue;
            }
            if (isFood) { tally.FoodBought++; tally.FoodUnits += quantity; household.BoughtFood(); }
            else { tally.WaterBought++; tally.WaterUnits += quantity; }

            var price = new Money(unitPrice * quantity);
            npc.TryDebitWallet(price);
            market.Withdraw(resource, quantity);
            market.CreditTreasury(price);
            household.Deposit(resource, quantity);
            bought = true;
            NoteTrade(world, npc, market, resource, quantity, price.Amount);
            LivingWorld.Simulation.Objects.FoodSpoilage.Bought(world, npc, resource, quantity, price.Amount); // #322: a parte fresca da compra tem validade; a compra entra na conta da casa
        }

        // #1223: a comida levou a moeda (ou não havia nenhuma) e a água do banho ficou por pagar: ajuda na banca em troca dela
        if (LivingWorld.Simulation.Objects.WashWork.RuleOf(world) is not null)
            bought |= LivingWorld.Simulation.Objects.WashWork.Begin(world, ctx ?? new TickContext(world, world.Rng, world.Scheduler), npc, market);
        if (!bought) tally.AttemptsNothingBought++;
        // AD-147: o que ficou no mercado por não caber é frustração de carregar; o recipiente de quem compra é visto por quem está ali
        if (world.InventionOn)
        {
            if (cut > 0) LivingWorld.Simulation.Invention.PersonalCarry.FeltCargoCut(world, npc, household, market.Location, cut, cargoStart - cargo);
            LivingWorld.Simulation.Invention.InventionMarket.NoteTrip(world, household, market.Location, cargoStart, cargo, cut); // AD-153
            if (cargoStart != long.MaxValue) LivingWorld.Simulation.Invention.Transport.Bought(world, npc, household, market.Location, cargoStart - cargo); // #179: a compra pesa na volta
            if (cut > 0 && world.InventionRules!.MarketTrip.ReturnByLeftUnits)
            {
                world.Invention!.SetLeftUnitsAtMarket(household.Id.Value, econ.FoodResourceId, leftFood);
                world.Invention.SetLeftUnitsAtMarket(household.Id.Value, econ.WaterResourceId, leftWater);
            }
            // o veículo de terra (AD-153) chama mais a atenção que o recipiente
            if ((world.Invention!.CarryMinds.Count > 0 || world.InventionRules!.Cargo is not null)
                && (world.Invention.BestHauler(household.Id.Value, world.InventionRules!) is { Exists: true } hauler ? hauler.DesignId
                    : world.Invention.BestCarrier(household.Id.Value, world.InventionRules!) is { Exists: true } carrier ? carrier.DesignId : 0) is > 0 and var seen)
                LivingWorld.Simulation.Invention.InventionIntake.SightedCarrier(world, npc, market.Location, seen);
        }
        return bought;
    }

    /// <summary>Dias de despensa que uma compra cobre: o mínimo de sempre, ou a meta mais a ida e a volta (e uma folga) quando
    /// o mercado fica longe de casa, limitado a <see cref="MaxProvisionDays"/>.</summary>
    internal static int PurchaseDaysFor(long homeTicks, int hoursPerDay)
    {
        double tripDays = 2.0 * homeTicks / hoursPerDay;
        return (int)Math.Min(MaxProvisionDays, Math.Max(PurchaseDaysOfSupply, Math.Ceiling(ProvisionTargetDays + tripDays) + ProvisionSlackDays));
    }

    private static bool IsWell(WorldState world, Workplace shop, ResourceType water) =>
        world.EconomyCatalog.Recipes.TryGetValue(shop.LocationType.Id, out var recipe) && recipe.Outputs.ContainsKey(water.Id);

    /// <summary>Poço da aldeia: sem dinheiro, a casa leva água para uns dias de graça, só o que o estoque da oficina tem, e só de
    /// uma oficina cuja receita produz água (um mercado qualquer não dá água). O estoque muda de lugar (oficina para despensa),
    /// nada some nem nasce, e a retirada entra no livro de trocas com valor 0 (não é venda, mas é movimento).</summary>
    private static bool DrawFromWell(
        WorldState world, Workplace well, LivingWorld.Domain.Population.Family.Household household, ResourceType water, ref long cargo, ref long cut)
    {
        if (!IsWell(world, well, water)) return false;

        // só enche o que falta: casa com a água dos próximos dias não esvazia o estoque do dono do poço
        long wanted = Math.Max(WellMinimumDraw, household.Members.Count * WellDaysOfSupply) - household.Stock.GetValueOrDefault(water);
        long quantity = Math.Min(well.Stock.GetValueOrDefault(water), wanted);
        if (quantity > 0) quantity = LivingWorld.Simulation.Invention.InventionMarket.Fit(world, water.Id, quantity, ref cargo, ref cut);
        if (quantity <= 0 || !well.Withdraw(water, quantity).IsSuccess) return false;

        household.Deposit(water, quantity);
        world.RecordTrade(well.Id, water, world.CurrentDate.TotalHours / world.CurrentDate.Calendar.HoursPerDay, quantity, 0);
        return true;
    }

    /// <summary>Conversar só mata a vontade de convívio com alguém (AD-138): sem ninguém por perto, a necessidade social continua
    /// e a solidão sobe (pesa no humor e na esperança de achar alguém da próxima vez); com alguém, ela se alivia. Mundo sem regras
    /// de vínculo (ninguém é avaliado) ou com a regra desligada mantém o efeito antigo.</summary>
    internal static void ApplySocialize(WorldState world, Npc npc, long tick, TickContext ctx)
    {
        var psyche = world.NeedsRules.Psyche;
        bool? company = SocializeWithSomeoneNearby(world, npc, tick, ctx);
        if (company == true) world.InventionTally.SocializedWithCompany++;
        else if (company == false) CountAlone(world, npc, tick);
        if (npc.CurrentIntent == ActionType.Socialize)
        {
            if (npc.IntentStatus == IntentStatus.Active)
            {
                world.InventionTally.IntentsCompleted++;
                if (company == true) world.InventionTally.TripsFoundCompany++; // #398 (só medida): a ida que achou alguém
                else if (company == false) world.InventionTally.TripsFoundNobody++;
            }
            npc.CompleteIntent(); // AD-186: a ida atrás de companhia acabou
        }
        if (company != false || !psyche.SocializeNeedsCompany)
            npc.SetSocial(100, tick);
        if (!psyche.Enabled || company is null) return;
        if (company == true)
        {
            if (npc.Psyche is { Loneliness: > 0 } p && tick < p.CalmFromTick)
                LivingWorld.Simulation.Cognition.PsycheMechanic.Feel(world, npc, tick, default, loneliness: -psyche.LonelinessReliefPerContact);
        }
        else
            LivingWorld.Simulation.Cognition.PsycheMechanic.Feel(world, npc, tick, default, loneliness: psyche.LonelinessPerSolitude);
    }

    /// <summary>AD-186 (só medida): a conversa sem ninguém e o porquê de a pessoa não ter saído atrás de alguém.</summary>
    private static void CountAlone(WorldState world, Npc npc, long tick)
    {
        var t = world.InventionTally;
        t.SocializedAlone++;
        if (npc.Household is not { } h || world.FindHousehold(h) is not { } home) { t.AloneAway++; return; }
        switch (WhyNotSeeking(world, npc, home, tick))
        {
            case SeekGate.Away: t.AloneAway++; break;
            case SeekGate.Content: t.AloneContent++; break;
            case SeekGate.NotLonely: t.AloneNotLonely++; break;
            default: t.AloneNowhere++; break;
        }
    }

    /// <summary>Quem socializa conversa com alguém que está por perto (AD-128): entre os vizinhos, o de quem mais gosta ou com
    /// quem mais combina. É assim que gente de oficinas e casas diferentes passa a se conhecer. Ninguém por perto: nada.</summary>
    private static bool? SocializeWithSomeoneNearby(WorldState world, Npc npc, long tick, TickContext ctx)
    {
        if (world.FamilyRules.Bonds is not { } bonds) return null;
        var gossip = world.NeedsRules.Psyche.GossipOrDefault;
        if (gossip.TalkWithoutPartner) return null;

        ulong salt = (ulong)(ctx.DrawFor("socialize", unchecked(npc.Id.Value * 1_000_003L + tick)) * (1UL << 53));
        int radius = bonds.SocializeRadius;

        // Desconhecidos: uma amostra pequena de quem está por perto, escolhida pelo menor hash (não depende da ordem dos
        // baldes do índice espacial, que muda ao reidratar). Numa multidão ninguém avalia a multidão inteira.
        var strangers = new NearbySample.People();
        int sampled = NearbySample.Of(world, npc, salt, radius, strangers);

        Npc? best = null;
        double bestAppeal = double.NegativeInfinity;
        var leaning = LivingWorld.Simulation.Cognition.SocialLeaning.Of(world, npc, tick);
        double ownAppeal = LivingWorld.Simulation.Behavior.Needs.InnerNeeds.OwnAppeal(world, npc); // #147: quem sente falta dos seus os procura
        double bestAffection = 0;
        // #144: o extrovertido se interessa por quem não conhece e puxa conversa; o introvertido fica com os seus
        double outgoing = (npc.Personality.Extroversion - 50) / 50.0;
        Npc? newFace = null;
        double newFaceAppeal = double.NegativeInfinity;
        void Consider(Npc other, double affection, bool stranger = false)
        {
            double chance = (LivingWorld.Domain.Cities.Spatial.StableHash.Mix(other.Id.Value ^ (long)salt) >> 11) * (1.0 / (1UL << 53));
            double appeal = affection
                + 50.0 * LivingWorld.Domain.Population.Family.SocialBondRules.Likability(npc.Personality, other.Personality, world.NeedsRules.Psyche.PersonalityOrDefault.GapScale)
                + 20.0 * chance
                + leaning.AppealToward(world, npc, other, affection, tick)
                + (stranger ? gossip.StrangerPull * outgoing : 0.0);
            if (ownAppeal > 0 && (affection > 0 || LivingWorld.Simulation.Population.Family.RelationshipSystem.IsKin(npc, other))) appeal += ownAppeal;
            if (stranger && (appeal > newFaceAppeal || (appeal == newFaceAppeal && newFace is not null && other.Id.Value < newFace.Id.Value)))
            {
                newFaceAppeal = appeal;
                newFace = other;
            }
            if (appeal > bestAppeal || (appeal == bestAppeal && best is not null && other.Id.Value < best.Id.Value))
            {
                bestAppeal = appeal;
                bestAffection = affection;
                best = other;
            }
        }

        for (int k = 0; k < sampled; k++)
        {
            var known = world.FindRelationship(npc.Id, strangers[k]!.Id);
            Consider(strangers[k]!, known?.Affection ?? 0.0, stranger: known is null);
        }

        // Conhecidos que estão por perto entram sempre: quem tem amigo ao lado conversa com o amigo.
        var targets = world.RelationshipTargetsOf(npc.Id);
        var owned = world.RelationshipsFrom(npc.Id);
        var (index, from) = (world.AliveNpcIndex, npc.CurrentLocation);
        for (int i = 0; i < targets.Count; i++)
            if (index.MayBeWithin(targets[i], from, radius)
                && world.FindNpc(targets[i]) is { IsAlive: true } friend && friend.City == npc.City
                && Math.Abs(friend.CurrentLocation.X - npc.CurrentLocation.X) <= radius
                && Math.Abs(friend.CurrentLocation.Y - npc.CurrentLocation.Y) <= radius)
                Consider(friend, owned![i].Affection);

        if (best is null) return false;
        if (world.NeedsRules.Catalog is not null) // #147: a conversa alimenta os dois
        {
            LivingWorld.Simulation.Behavior.Needs.InnerNeeds.OnCompany(world, npc, best, bestAffection);
            LivingWorld.Simulation.Behavior.Needs.InnerNeeds.OnCompany(world, best, npc, bestAffection);
        }
        // AD-186: quem recebeu visita em casa (o visitante está fora da casa dele, o anfitrião na dele) conversou também: a falta de
        // gente dele passa e ele não sai atrás de outro
        if (world.NeedsRules.Psyche.SeekCompany && npc.Household is { } vh && world.FindHousehold(vh) is { } visitorHome
            && npc.CurrentLocation != visitorHome.Location && best.Household is { } bh && world.FindHousehold(bh) is { } hostHome
            && best.CurrentLocation == hostHome.Location)
        {
            best.SetSocial(100, tick);
            if (world.NeedsRules.Psyche.Enabled && best.Psyche is { Loneliness: > 0 } bp && tick < bp.CalmFromTick)
                LivingWorld.Simulation.Cognition.PsycheMechanic.Feel(world, best, tick, default, loneliness: -world.NeedsRules.Psyche.LonelinessReliefPerContact);
        }
        var type = LivingWorld.Domain.Population.Family.RelationshipEventType.Conversation;
        LivingWorld.Simulation.Population.Family.RelationshipSystem.Bond(world, world.FamilyRules, bonds, tick, npc, best, sameHousehold: false, type);
        LivingWorld.Simulation.Population.Family.RelationshipSystem.Bond(world, world.FamilyRules, bonds, tick, best, npc, sameHousehold: false, type);
        if (npc.ExtraNeeds is not null || best.ExtraNeeds is not null) // #258: a higiene baixa de quem fala pesa no laço de quem ouve, entre NPCs também
        {
            long nowMs = world.CurrentDate.TotalMilliseconds;
            LivingWorld.Simulation.Objects.HomeLife.WeighBond(world, npc, best, nowMs);
            LivingWorld.Simulation.Objects.HomeLife.WeighBond(world, best, npc, nowMs);
        }
        if (outgoing > 0 && newFace is not null && newFace.Id != best.Id
            && (LivingWorld.Domain.Cities.Spatial.StableHash.Mix(npc.Id.Value ^ (long)(salt >> 1)) >> 11) * (1.0 / (1UL << 53)) < outgoing * gossip.GreetChance)
        {
            LivingWorld.Simulation.Population.Family.RelationshipSystem.Bond(world, world.FamilyRules, bonds, tick, npc, newFace, sameHousehold: false, type);
            LivingWorld.Simulation.Population.Family.RelationshipSystem.Bond(world, world.FamilyRules, bonds, tick, newFace, npc, sameHousehold: false, type);
        }
        npc.LastTalk = (best.Id, tick); // #144: só apresentação
        best.LastTalk = (npc.Id, tick);
        if (npc.CurrentAction == ActionType.Socialize) world.CognitionLog.NoteTalk(npc.Id, tick - world.Calendar.HoursPerDay, best.Id);
        LivingWorld.Simulation.Cognition.Gossip.Converse(world, npc, best, tick, ctx); // #144: a conversa pode levar uma notícia
        return true;
    }

    /// <summary>Registra a compra que fechou: soma ao agregado do dia da oficina, e o comprador passa a ter relação de
    /// negócio com quem atende (Trade). O primeiro contato do par vira evento, na hora seguinte, pelo
    /// <c>TradeLedgerSystem</c>. Sem atendente presente, só o livro.</summary>
    internal static void NoteTrade(WorldState world, Npc buyer, Workplace market, ResourceType resource, long quantity, long value)
    {
        long hours = world.CurrentDate.TotalHours;
        world.RecordTrade(market.Id, resource, hours / world.CurrentDate.Calendar.HoursPerDay, quantity, value);

        var attendant = LivingWorld.Simulation.Economy.Trade.TradeLedgerSystem.AttendantAt(world, market);
        if (attendant is null || attendant.Id == buyer.Id) return;

        var key = new LivingWorld.Domain.Population.Family.RelationshipKey(buyer.Id, attendant.Id);
        bool firstContact = !world.Relationships.ContainsKey(key);
        var relationship = world.GetOrCreateRelationship(key, hours);
        relationship.ApplyEvent(LivingWorld.Domain.Population.Family.RelationshipEventType.Trade, world.FamilyRules);
        relationship.MarkContact(hours);
        if (firstContact)
            world.PendingTradeContacts.Add(new(buyer.Id, attendant.Id, market.Id, resource.Id, value));
    }

    private static ActionType RefineForLocation(WorldState world, Npc npc, ActionType candidate, MarketIndex marketIndex) => candidate switch
    {
        ActionType.UsePower => ActionType.UsePower,
        ActionType.Sleep when SleepDestinationOf(world, npc) is { } dest && dest != npc.CurrentLocation => ActionType.Travel,
        ActionType.Work when WorkDestinationOf(world, npc) is { } dest && dest != npc.CurrentLocation => ActionType.Travel,
        ActionType.Buy when BuyDestinationOf(world, npc, marketIndex) is { } dest && dest != npc.CurrentLocation => ActionType.Travel,
        ActionType.Eat when EatDestinationOf(world, npc) is { } dest && dest != npc.CurrentLocation => ActionType.Travel, // AD-147
        // AD-157b: fora do turno, quem está longe da despensa volta para casa (o fim do dia é em casa, não à toa perto da lavoura)
        ActionType.Idle or ActionType.Socialize when OffShiftFarFromPantry(world, npc) => ActionType.Travel,
        // AD-186: quem quer conversar e não tem ninguém por perto vai aonde há alguém; #242: e quem está de folga vai para casa, ao largo,
        // ao mercado, à casa de um conhecido ou a um passeio curto (a escolha é do estado dela), não fica à toa onde o turno acabou
        ActionType.Idle or ActionType.Socialize when OutingDestinationOf(world, npc, candidate, marketIndex) is { } outing && outing != npc.CurrentLocation => ActionType.Travel,
        _ when RelocationDestinationOf(world, npc) is { } relocation && relocation != npc.CurrentLocation => ActionType.Travel,
        _ => candidate,
    };
}
