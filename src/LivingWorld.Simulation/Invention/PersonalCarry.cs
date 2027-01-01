using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Invention;

/// <summary>O que a pessoa leva consigo (AD-147). A despensa fica em casa: quem está a mais de uma hora de caminho só come e bebe
/// do que leva (ou volta). De mãos nuas cabe pouco (<see cref="Domain.Invention.InventionRules.HandsVolumeMl"/>) e nada que escorra;
/// o recipiente da casa (um <see cref="Domain.Invention.Design"/> que cumpre a sonda de conter) dá volume, parede estanque e, se se
/// prende ao corpo, deixa as mãos livres. O peso é sempre o teto da carga a pé (<c>FootCarryKg</c>). Ao sair de casa a pessoa leva o
/// que a sede e a fome vão pedir até voltar, sem deixar a casa sem; com sede ou fome crítica longe de casa, bebe e come do que leva
/// antes de tudo; em casa, o que sobrou volta para a despensa. Tudo por evento (saída, chegada, decisão): nenhuma varredura.</summary>
public static class PersonalCarry
{
    /// <summary>Espaço para levar: peso de conteúdo (g), volume seco (ml), a parte estanque dele (ml) e o recipiente (item; 0 = mãos).</summary>
    internal readonly record struct Room(long WeightG, long DryMl, long WetMl, long ItemId = 0, bool Worn = false);

    /// <summary>AD-157b: a comida comida antes da hora (desjejum, ceia) só quando a fome chegaria a este déficit (o crítico da decisão);
    /// a água, mais barata (o poço é de todos), já na urgência.</summary>
    internal const int MealAheadDeficit = 80;

    /// <summary>AD-157b: em casa, sem urgência, come quem tem a fome a partir deste déficit (a hora da refeição, um pouco antes da
    /// urgência de 70 do cenário). Escolha sem fonte.</summary>
    internal const int MealTimeDeficit = LivingWorld.Domain.Behavior.NeedsRules.DefaultMealTimeDeficit;

    /// <summary>AD-157b: a refeição em casa de quem foi beber leva comida só a partir desta fome (déficit). Escolha sem fonte.</summary>
    internal const int AppetiteDeficit = 40;

    /// <summary>AD-157 (backlog 05 item 12c): o recipiente é de quem o leva. Quem está fora usa o que levou; quem está em casa, o
    /// melhor que ninguém da casa levou (vários saindo, cada um com o seu, e o último de mãos nuas).</summary>
    internal static Room RoomOf(WorldState world, Npc npc)
    {
        var rules = world.InventionRules!;
        long body = Math.Max(0, rules.FootCarryKg * 1000L - (npc.Arms?.Grams ?? 0)); // #201: a criança ocupa a carga
        long itemId = 0;
        var carrier = npc.Household is { } h ? Gear.CarrierOf(world, npc, h.Value, out itemId) : default;
        if (!carrier.Exists) return new Room(body, rules.HandsVolumeMl, 0);
        long hands = carrier.Worn ? rules.HandsVolumeMl : 0; // segurar o recipiente ocupa as mãos
        long weight = Math.Min(body - carrier.MassG, carrier.CapacityG + hands * rules.WaterDensityKgM3 / 1000);
        return new Room(Math.Max(0, weight), hands + carrier.InnerMl, carrier.WatertightMl, itemId, carrier.Worn);
    }

    /// <summary>A despensa não alcança: a casa (não sem-teto) fica a mais de uma hora de caminho de onde a pessoa está.</summary>
    public static bool PantryOutOfReach(WorldState world, Npc npc, Household home)
    {
        if (!world.InventionOn || !world.InventionRules!.PantryNeedsPresence || home.IsHomeless || npc.CurrentLocation == home.Location)
            return false;
        return FarFromHome(world, npc, home, npc.CurrentLocation, outbound: false);
    }

    /// <summary>Mais de uma hora entre a casa e <paramref name="cell"/> (de lá para casa, ou de casa para lá se
    /// <paramref name="outbound"/>). AD-151/157: a mesma pergunta volta várias vezes (ao acordar, ao comer, ao escolher onde comer,
    /// ao sair); a resposta só muda com o lugar da casa, as peças da casa (embarcação) ou o passo do mundo (o fino conta o chão do lote), e fica
    /// guardada até um deles mudar (antes, só na hora: 30% das perguntas refaziam a conta). Chave inteira (casa, célula, sentido).
    /// Só memória: não entra no snapshot nem no hash.</summary>
    private static bool FarFromHome(WorldState world, Npc npc, Household home, CellCoord cell, bool outbound)
    {
        var memo = world.Invention!.ReachMemo;
        long touches = world.Invention.Touches;
        int craft = world.InventionRules!.Cargo is null ? 0 : Gear.CraftOf(world, npc, home.Id.Value).SpeedMmS; // #176: a resposta muda com quem tem a embarcação
        long id = home.Id.Value;
        bool keyed = id is >= 0 and < (1L << 29);
        long key = ((outbound ? 1L : 0L) << 61) | (id << 32) | ((long)(ushort)cell.X << 16) | (ushort)cell.Y;
        if (keyed && memo.TryGetValue(key, out var known) && known.Home == home.Location && known.City == npc.City
            && known.Touches == touches && known.Craft == craft && known.Fine == world.FineTime)
            return known.Out;
        // AD-180: "longe" é distância, não o chão do dia; AD-187: sem buscar a rota quando o piso dela já passa de uma hora
        bool far = outbound
            ? Mobility.FartherThan(world, npc, home.Location, cell, 1.0, 1)
            : Mobility.FartherThan(world, npc, cell, home.Location, 1.0, 1);
        if (!keyed) return far;
        if (memo.Count >= 8192) memo.Clear();
        memo[key] = new ReachKnown(home.Location, npc.City, touches, far, craft, world.FineTime);
        return far;
    }

    /// <summary>AD-157b: o passo do passeio (ócio e conversa; andar no trabalho fica como está) com a despensa em casa. O sorteado vale se fica ao
    /// alcance da despensa; se sairia dele, a pessoa não dá o passo; quem já está fora volta um passo para perto de casa. Antes, o
    /// passeio ao acaso levava gente para longe sem nada (85% das voltas para comer saíam de célula sem local nenhum).</summary>
    internal static CellCoord? StrollStep(WorldState world, Npc npc, LivingWorld.Domain.Behavior.ActionType action, ReadOnlySpan<CellCoord> candidates, int index)
    {
        var picked = candidates[index];
        if (action == LivingWorld.Domain.Behavior.ActionType.Work || !world.InventionOn || !world.InventionRules!.PantryNeedsPresence || npc.Household is not { } h
            || world.FindHousehold(h) is not { IsHomeless: false } home || picked == home.Location)
            return picked;
        bool fromOutside = npc.CurrentLocation != home.Location && FarFromHome(world, npc, home, npc.CurrentLocation, outbound: false);
        if (!fromOutside)
            return FarFromHome(world, npc, home, picked, outbound: false) ? null : picked;
        long best = long.MaxValue;
        CellCoord? closer = null;
        long here = Distance2(npc.CurrentLocation, home.Location);
        foreach (var c in candidates)
        {
            long d = Distance2(c, home.Location);
            if (d < here && d < best) { best = d; closer = c; }
        }
        return closer;
    }

    private static long Distance2(CellCoord a, CellCoord b)
    {
        long dx = a.X - b.X, dy = a.Y - b.Y;
        return dx * dx + dy * dy;
    }

    /// <summary>AD-151: a saída deixa a despensa para trás quando o destino fica a mais de uma hora de casa (a medida de
    /// <see cref="PantryOutOfReach"/>). Perto, a pessoa come em casa; arrumar a carga só tiraria da despensa para devolver na volta
    /// (e custava a conta da carga em toda saída).</summary>
    public static bool LeavesPantryBehind(WorldState world, Npc npc, Household home, CellCoord destination) =>
        !home.IsHomeless && destination != home.Location && FarFromHome(world, npc, home, destination, outbound: true);

    /// <summary>Unidades para manter a necessidade acima da linha de urgência por <paramref name="hours"/>: cada unidade a leva ao
    /// nível que ela dá e dura até cair de novo à linha.</summary>
    internal static int UnitsFor(int value, double decayPerHour, long hours, int line, int level)
    {
        if (decayPerHour <= 0 || value - decayPerHour * hours >= line) return 0;
        double untilLine = Math.Max(0, (value - line) / decayPerHour);
        double perUnit = Math.Max(1, (level - line) / decayPerHour);
        return (int)Math.Ceiling((hours - untilLine) / perUnit);
    }

    /// <summary>Ao sair de casa: leva a água e a comida que a sede e a fome vão pedir até voltar (<paramref name="hoursAway"/>).</summary>
    public static void PackForTrip(WorldState world, Npc npc, Household home, long hoursAway, long now) =>
        PackForTrip(world, npc, home, hoursAway, hoursAway, now, 0);

    /// <summary>Ao sair de casa: leva a água para <paramref name="waterHours"/> e a comida para <paramref name="foodHours"/> (AD-157: quem
    /// tem a refeição no trabalho leva só para o caminho), no que couber (água só no volume estanque, primeiro, porque mata antes).
    /// Quem fica come primeiro: a casa guarda, de cada outro morador, o que ele vai comer e beber enquanto a pessoa está fora (pelo
    /// menos uma unidade por dia). Levando algo, o recipiente sai com a pessoa e fica dela até voltar (backlog 05 item 12c).</summary>
    public static void PackForTrip(WorldState world, Npc npc, Household home, long waterHours, long foodHours, long now, long roundTripTicks)
    {
        long hoursAway = Math.Max(waterHours, foodHours);
        if (hoursAway <= 0 || home.IsHomeless) return;
        var needs = world.NeedsRules;
        var econ = world.EconomyRules;
        var rules = world.InventionRules!;
        int line = 100 - needs.UrgencyThreshold;
        var water = new ResourceType(econ.WaterResourceId);
        var food = new ResourceType(econ.FoodResourceId);
        int waterLevel = ObjectUse.ConsumeLevel(world, water, ObjectEffectTargets.Thirst);
        int foodLevel = ObjectUse.ConsumeLevel(world, food, ObjectEffectTargets.Hunger);
        int wantWater = UnitsFor(npc.ThirstAt(now), needs.ThirstDecayPerHour, waterHours, line, waterLevel);
        int wantFood = UnitsFor(npc.HungerAt(now), needs.HungerDecayPerHour, foodHours, line, foodLevel);
        var forArms = LivingWorld.Simulation.Population.Family.ChildCare.UnitsForArms(world, npc, waterHours, foodHours, line, waterLevel, foodLevel, now); // #201
        wantWater += forArms.Water;
        wantFood += forArms.Food;
        if (wantWater == 0 && wantFood == 0) return;

        var ledger = world.Invention!;
        wantWater -= ledger.CarriedQuantity(npc.Id.Value, water.Id);
        wantFood -= ledger.CarriedQuantity(npc.Id.Value, food.Id);
        if (wantWater <= 0 && wantFood <= 0) return;
        long days = Math.Max(1, (hoursAway + world.Calendar.HoursPerDay - 1) / world.Calendar.HoursPerDay);
        long keepWater = 0, keepFood = 0;
        foreach (var memberId in home.Members)
        {
            if (memberId == npc.Id || world.FindNpc(memberId) is not { IsAlive: true } other || other.CarriedBy == npc.Id.Value) continue;
            keepWater += Math.Max(days, UnitsFor(other.ThirstAt(now), needs.ThirstDecayPerHour, hoursAway, line, waterLevel));
            keepFood += Math.Max(days, UnitsFor(other.HungerAt(now), needs.HungerDecayPerHour, hoursAway, line, foodLevel));
        }
        // AD-157b: o desjejum. Quem vai ficar fora mais do que a fome e a sede esperam come e bebe em casa antes de sair (do que
        // sobra depois da reserva dos outros), em vez de partir e voltar com fome; leva só o que ainda faltar.
        // Quem tem onde levar água (parte estanque) a leva na parte estanque em vez de beber antes (o pedido do dono: levar a água)
        var room = RoomOf(world, npc);
        bool carriesWater = rules.IsLiquid(water.Id) && room.WetMl >= rules.UnitMlOf(water.Id);
        if (wantWater > 0 && !carriesWater && npc.ThirstAt(now) - needs.ThirstDecayPerHour * waterHours < 100 - MealAheadDeficit && home.Stock.GetValueOrDefault(water) > keepWater && npc.ThirstAt(now) < waterLevel && home.Withdraw(water, 1).IsSuccess)
        {
            npc.SetThirst(waterLevel, now);
            world.RecordResourceConsumed(water, 1);
            world.InventionTally.DrankBeforeLeaving++;
            wantWater = UnitsFor(npc.ThirstAt(now), needs.ThirstDecayPerHour, waterHours, line, waterLevel) + forArms.Water - ledger.CarriedQuantity(npc.Id.Value, water.Id);
        }
        // a comida é cara: só come antes quem chegaria à fome crítica fora (a unidade inteira gasta antes da hora esvaziava a despensa)
        // #410: no mundo dos usos (eatByUse) o desjejum é o uso da casa (a antecipação do plano), não a unidade tirada da despensa na saída
        bool foodCritical = wantFood > 0 && npc.HungerAt(now) - needs.HungerDecayPerHour * foodHours < 100 - MealAheadDeficit && !LivingWorld.Simulation.Objects.CriticalNeeds.EatsByUse(world, npc);
        var meal = foodCritical ? LivingWorld.Simulation.Behavior.Resolvers.FoodResolver.ResolveMeal(world, home) : default;
        if (foodCritical && meal.Id > 0 && home.Stock.GetValueOrDefault(meal) > (meal == food ? keepFood : 0) && npc.HungerAt(now) < foodLevel
            && home.Withdraw(meal, 1).IsSuccess)
        {
            npc.SetHunger(Math.Max(npc.HungerAt(now), ObjectUse.ConsumeLevel(world, meal, ObjectEffectTargets.Hunger)), now);
            world.RecordResourceConsumed(meal, 1);
            world.InventionTally.AteBeforeLeaving++;
            if (npc.ExtraNeeds is not null) world.InventionTally.PantryMealsBesideUses++; // #410
            wantFood = UnitsFor(npc.HungerAt(now), needs.HungerDecayPerHour, foodHours, line, foodLevel) + forArms.Food - ledger.CarriedQuantity(npc.Id.Value, food.Id);
        }
        if (wantWater <= 0 && wantFood <= 0) return;
        long weight = room.WeightG, dry = room.DryMl, wet = room.WetMl;
        if (rules.Cargo is not null) // #176: o que já vai com a pessoa ocupa o mesmo corpo
            weight = Math.Max(0, weight - ledger.CarriedGrams(npc.Id.Value, rules));
        long cutMl = 0, wantedMl = 0;
        bool cutLiquid = false;

        int Take(ResourceType resource, int want, long volume, long keep)
        {
            if (want <= 0) return 0;
            long unitMl = rules.UnitMlOf(resource.Id), unitG = rules.UnitGramsOf(resource.Id);
            long spare = home.Stock.GetValueOrDefault(resource) - keep;
            long n = Math.Min(Math.Min(want, spare), Math.Min(volume / unitMl, weight / unitG));
            long fitting = Math.Max(0, Math.Min(want, spare));
            wantedMl += fitting * unitMl;
            if (n < fitting) { cutMl += (fitting - Math.Max(0, n)) * unitMl; cutLiquid |= rules.IsLiquid(resource.Id); }
            if (n <= 0 || !home.Withdraw(resource, n).IsSuccess) return 0;
            ledger.Carry(npc.Id.Value, resource.Id, (int)n);
            weight -= n * unitG;
            dry -= n * unitMl;
            wet -= n * unitMl;
            return (int)n;
        }

        int took = Take(water, wantWater, rules.IsLiquid(water.Id) ? wet : dry, keepWater);
        took += Take(food, wantFood, rules.IsLiquid(food.Id) ? wet : dry, keepFood);
        // #176: o que a viagem pedia, a casa tinha e não coube: a ida e a volta que isso custa vira o problema de carregar
        if (rules.Cargo is not null && cutMl > 0 && roundTripTicks > 0 && npc.AgeYears(world.CurrentDate) >= rules.MinInventorAgeYears)
        {
            Frustrate(world, npc, (int)Math.Min(int.MaxValue / 4, roundTripTicks * 60 * cutMl / wantedMl), (int)Math.Min(int.MaxValue / 4, cutMl), cutLiquid);
            world.InventionTally.LunchesCut++;
        }
        if (took == 0) return;
        if (room.ItemId != 0 && ledger.HeldBy(npc.Id.Value) != room.ItemId) Seize(world, npc, room.ItemId);
        if (room.ItemId != 0) { world.InventionTally.PackTripsWithCarrier++; if (room.Worn) world.InventionTally.PackTripsWorn++; } // AD-182 (113): só medida
        world.InventionTally.PackTrips++;
        world.InventionTally.PackUnits += took;
    }

    /// <summary>AD-182 (08c item 111): quem sai para comprar leva o recipiente da casa (o que já leva, ou o melhor que ninguém da casa
    /// levou) mesmo sem arrumar lanche: antes, perto de casa, o recipiente ficava livre e outro morador podia sair com ele no meio da
    /// compra, e a carga de quem comprava caía para os braços.</summary>
    public static void TakeCarrierToMarket(WorldState world, Npc npc, Household home)
    {
        var rules = world.InventionRules!;
        if (!rules.MarketTrip.HoldsCarrier || home.IsHomeless) return;
        var ledger = world.Invention!;
        if (rules.Cargo is null && ledger.HeldBy(npc.Id.Value) != 0) return;
        var carrier = Gear.CarrierOf(world, npc, home.Id.Value, out long itemId);
        if (itemId == 0 || ledger.Holds(npc.Id.Value, itemId)) return;
        Seize(world, npc, itemId);
        world.InventionTally.MarketCarrierHeld++;
        if (carrier.Worn) world.InventionTally.PackTripsWorn++;
    }

    /// <summary>Pega o recipiente: troca o que levava ou, com as peças num lugar só (#176), junta ao veículo que já puxa.</summary>
    private static void Seize(WorldState world, Npc npc, long itemId)
    {
        if (world.InventionRules!.Cargo is null) world.Invention!.Hold(npc.Id.Value, itemId);
        else world.Invention!.HoldAlso(npc.Id.Value, itemId);
    }

    /// <summary>AD-182: quem só leva o recipiente vazio e está a caminho do mercado ou comprando (fora da célula da casa) segura o
    /// recipiente até a compra acabar; a volta para casa o devolve.</summary>
    public static bool HoldsForMarket(WorldState world, Npc npc, Household home) =>
        world.InventionRules!.MarketTrip.HoldsCarrier && npc.CurrentLocation != home.Location
        && (npc.CurrentAction == ActionType.Buy || (npc.CurrentAction == ActionType.Travel && npc.TravelPurpose == ActionType.Buy));

    /// <summary>Em casa: o que sobrou do que levou volta para a despensa, e o recipiente volta para a casa.</summary>
    public static void Unpack(WorldState world, Npc npc, Household home)
    {
        var ledger = world.Invention!;
        Gear.Settle(world, npc, home);
        ledger.Unlead(npc.Id.Value); // #179: o animal ao curral, a compra ao chão
        ledger.Hold(npc.Id.Value, 0);
        Leavings.OnUnpack(world, npc); // AD-168: o recipiente de um espólio que trouxe sem usar
        int i = ledger.CarriedIndex(npc.Id.Value, int.MinValue);
        i = i >= 0 ? i : ~i;
        while (i < ledger.Carried.Count && ledger.Carried[i].NpcId == npc.Id.Value)
        {
            var load = ledger.Carried[i];
            if (load.Owner != Hands.Pack) { i++; continue; } // #176: o que vai nas mãos (o material da obra) não é da despensa
            home.Deposit(new ResourceType(load.ResourceId), load.Quantity);
            world.InventionTally.PackReturned += load.Quantity;
            ledger.Carry(load.NpcId, load.ResourceId, -load.Quantity);
        }
    }

    /// <summary>#1452: de que linha sai o que se come ou bebe: o que ela leva primeiro e, no corpo que um jogador conduz, o que ele pôs na mão. Nulo = não tem.
    /// Quem o motor conduz não come da mão: o que vai nela é carga de um trabalho.</summary>
    private static byte? From(InventionLedger ledger, Npc npc, int resource) =>
        ledger.CarriedQuantity(npc.Id.Value, resource) > 0 ? Hands.Pack
        : npc.ControllerId is not null && ledger.Carried.Count > 0 && ledger.CarriedIndex(npc.Id.Value, resource, Hands.Own) >= 0 ? Hands.Own : null;

    /// <summary>#1452: o corpo conduzido tem na mão algo de comer ou beber.</summary>
    internal static bool InHand(WorldState world, Npc npc) =>
        npc.ControllerId is not null && world.Invention is { Carried.Count: > 0 } ledger && ledger.HandsIndex(npc.Id.Value) is >= 0 and var i
        && ledger.Carried[i].Owner == Hands.Own && world.EconomyRules is var econ
        && (ledger.Carried[i].ResourceId == econ.WaterResourceId || ledger.Carried[i].ResourceId == econ.FoodResourceId
            || econ.FreshFoodResourceId > 0 && ledger.Carried[i].ResourceId == econ.FreshFoodResourceId);

    /// <summary>Come e bebe do que leva: uma unidade de cada recurso cuja necessidade passou do <paramref name="deficit"/>.</summary>
    public static bool ConsumeFromPack(WorldState world, Npc npc, long tick, double deficit)
    {
        var econ = world.EconomyRules;
        var ledger = world.Invention!;
        bool any = false;
        var water = new ResourceType(econ.WaterResourceId);
        if (100 - npc.ThirstAt(tick) > deficit && From(ledger, npc, water.Id) is { } drinkFrom)
        {
            ledger.Carry(npc.Id.Value, water.Id, -1, drinkFrom);
            npc.SetThirst(Math.Max(npc.ThirstAt(tick), ObjectUse.ConsumeLevel(world, water, ObjectEffectTargets.Thirst)), tick);
            world.RecordResourceConsumed(water, 1);
            world.InventionTally.PackDrunk++;
            any = true;
        }
        var food = new ResourceType(econ.FoodResourceId);
        if (econ.FreshFoodResourceId > 0 && From(ledger, npc, econ.FreshFoodResourceId) is not null) food = new ResourceType(econ.FreshFoodResourceId); // #176: o fresco primeiro
        if (100 - npc.HungerAt(tick) > deficit && From(ledger, npc, food.Id) is { } eatFrom && !LivingWorld.Simulation.Economy.Relief.DearthKitchen.Spoken(world, npc.Id.Value, food.Id)) // #191: o da panela é de quem espera
        {
            ledger.Carry(npc.Id.Value, food.Id, -1, eatFrom);
            npc.SetHunger(Math.Max(npc.HungerAt(tick), ObjectUse.ConsumeLevel(world, food, ObjectEffectTargets.Hunger)), tick);
            world.RecordResourceConsumed(food, 1);
            world.InventionTally.PackEaten++;
            any = true;
        }
        return any;
    }

    /// <summary>O que levar resolve a necessidade urgente de agora (sede com água no que leva, fome com comida).</summary>
    public static bool PackServes(WorldState world, Npc npc, long tick, double urgencyThreshold)
    {
        var ledger = world.Invention!;
        if (!ledger.CarriesAnything(npc.Id.Value) && !InHand(world, npc)) return false;
        var econ = world.EconomyRules;
        return (100 - npc.ThirstAt(tick) > urgencyThreshold && From(ledger, npc, econ.WaterResourceId) is not null)
            || (100 - npc.HungerAt(tick) > urgencyThreshold && ((From(ledger, npc, econ.FoodResourceId) is not null
                    && !LivingWorld.Simulation.Economy.Relief.DearthKitchen.Spoken(world, npc.Id.Value, econ.FoodResourceId))
                || (econ.FreshFoodResourceId > 0 && From(ledger, npc, econ.FreshFoodResourceId) is not null)));
    }

    /// <summary>Sede ou fome urgente longe de casa sem nada no que leva: o tempo de voltar vira frustração do problema de carregar.</summary>
    public static void FeltAway(WorldState world, Npc npc, long ticksHome)
    {
        var rules = world.InventionRules!;
        if (ticksHome <= 0 || npc.AgeYears(world.CurrentDate) < rules.MinInventorAgeYears) return;
        var econ = world.EconomyRules;
        bool thirst = npc.ThirstAt(world.CurrentDate.TotalHours) <= npc.HungerAt(world.CurrentDate.TotalHours);
        int needMl = rules.UnitMlOf(econ.WaterResourceId) + rules.UnitMlOf(econ.FoodResourceId);
        Frustrate(world, npc, (int)Math.Min(int.MaxValue / 4, ticksHome * 60), needMl, thirst && rules.IsLiquid(econ.WaterResourceId));
        world.InventionTally.AwayFrustrations++;
    }

    /// <summary>A compra cortada pelo que cabe (AD-143): o que ficou no mercado custa outra ida e volta, na proporção do cortado.
    /// AD-153 (<see cref="Domain.Invention.InventionRules.WholeTripsForCut"/>): uma ida e volta inteira para cada carga que ficou.</summary>
    public static void FeltCargoCut(WorldState world, Npc npc, Household home, CellCoord market, long cutG, long carriedG)
    {
        var rules = world.InventionRules!;
        if (cutG <= 0 || npc.AgeYears(world.CurrentDate) < rules.MinInventorAgeYears) return;
        long trip = 2 * Mobility.HouseholdTicks(world, home, home.Location, market) * 60;
        long minutes = rules.WholeTripsForCut
            ? trip * ((cutG + Math.Max(1, carriedG) - 1) / Math.Max(1, carriedG))
            : trip * cutG / Math.Max(1, carriedG + cutG);
        if (minutes <= 0) return;
        Frustrate(world, npc, (int)Math.Min(int.MaxValue / 4, minutes), (int)Math.Min(int.MaxValue / 4, cutG * 1000 / rules.WaterDensityKgM3), false);
        world.InventionTally.CargoFrustrations++;
    }

    internal static void Frustrate(WorldState world, Npc npc, int minutes, int needMl, bool liquid, bool closed = false)
    {
        var ledger = world.Invention!;
        int index = ledger.CarryMindIndex(npc.Id.Value);
        var mind = index >= 0 ? ledger.CarryMinds[index] : new InventionMind(npc.Id.Value, 0, 0, 0, 0, Domain.Invention.FailureMode.None, null, 0);
        ledger.PutCarryMind(mind with
        {
            FrustrationMinutes = (int)Math.Min(int.MaxValue / 2, (long)mind.FrustrationMinutes + minutes),
            NeedMl = Math.Max(mind.NeedMl, needMl),
            NeedsLiquid = mind.NeedsLiquid || liquid,
            NeedsClosed = mind.NeedsClosed || closed,
        });
    }

    /// <summary>Quem morreu ou saiu: o que levava fica com a casa (se ainda há casa) e a mente se vai. AD-168: na morte
    /// (<paramref name="ctx"/> dado), quem morreu longe de casa deixa a carga e o recipiente no chão (<see cref="Leavings"/>).</summary>
    internal static void Forget(WorldState world, long npcId, Scheduling.TickContext? ctx = null, long? cause = null)
    {
        var ledger = world.Invention!;
        LivingWorld.Simulation.Population.Presence.Encounters.Forget(world, npcId);
        LivingWorld.Simulation.Economy.Supply.WaterFetch.Forget(world, npcId); // AD-185: a ida de água acaba com a pessoa
        ledger.RemoveFisher(npcId); // #176
        ledger.Unlead(npcId); // #179: o animal volta sozinho ao curral que conhece
        int mind = ledger.CarryMindIndex(npcId);
        if (mind >= 0) ledger.RemoveCarryMind(mind);
        if (ctx is not null && Leavings.Drop(world, ctx, npcId, cause)) return;
        ledger.Hold(npcId, 0); // o recipiente fica com a casa
        if (!ledger.CarriesOrHolds(npcId)) return;
        var home = world.FindNpc(new LivingWorld.Domain.Shared.NpcId(npcId)) is { Household: { } h } ? world.FindHousehold(h) : null;
        int i = ledger.CarriedIndex(npcId, int.MinValue);
        i = i >= 0 ? i : ~i;
        while (i < ledger.Carried.Count && ledger.Carried[i].NpcId == npcId)
        {
            var load = ledger.Carried[i];
            // AD-157b: sem casa a quem voltar (morreu sozinho, a casa se desfez), a carga se perde com a pessoa: vai ao razão de
            // consumido para nada sumir da conta do mundo
            if (home is { IsEmpty: false })
            {
                home.Deposit(new ResourceType(load.ResourceId), load.Quantity); // casa desfeita não guarda nada
                if (Hands.Kind(load.Owner) == Hands.Work) world.RecordResourceProduced(new ResourceType(load.ResourceId), load.Quantity); // volta à conta (AD-195)
            }
            else if (Hands.Kind(load.Owner) != Hands.Work) world.RecordResourceConsumed(new ResourceType(load.ResourceId), load.Quantity);
            ledger.Carry(npcId, load.ResourceId, -load.Quantity, load.Owner);
        }
    }
}
