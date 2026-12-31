using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Economy.Relief;

/// <summary>A cozinha do celeiro na carestia (#191). A ajuda em grão guardada na despensa do pobre virava o alvo do primeiro ladrão, e a ração
/// única do dia não sustentava ninguém (AD-186). Aqui nada fica guardado: quem tem fome, casa vazia e nenhum jeito de comprar anda até o
/// celeiro e come ali, quantas vezes a fome chamar enquanto houver panela; para casa leva só a refeição de quem não pode ir. O grão sai da
/// ração do dia, nunca da semente.</summary>
internal static partial class DearthKitchen
{
    internal static bool On(WorldState world) => world.DearthRules?.Kitchen is not null && world.EconomyRules.Enabled;

    private static ResourceType Food(WorldState world) => new(world.EconomyRules.FoodResourceId);

    /// <summary>De manhã, com o racionamento do dia já calculado: quanto a cozinha deste celeiro pode servir. Pesa as bocas sem comida, a fatia
    /// da ração do dia e a semente que falta guardar. Devolve o que a venda do dia deixa para a panela.</summary>
    internal static long Open(WorldState world, Workplace farm, bool rationing, long cityBarn, long seedMissing, long days)
    {
        if (!On(world)) return 0;
        Forget(world);
        var rules = world.DearthRules!.Kitchen!;
        long budget = 0;
        List<Npc>? mouths = null;
        if (rationing && cityBarn - seedMissing is > 0 and var spare)
        {
            mouths = Mouths(world, farm.City);
            long wanted = (long)Math.Ceiling(mouths.Count * rules.MealsPerMouth) - AlreadyOpen(world, farm);
            // a fatia arredonda para cima, mas nunca passa do que a ração solta (o racionamento é que faz o grão durar)
            long ration = Math.Max(1, cityBarn / Math.Max(1, days));
            long share = Math.Min(ration, (long)Math.Ceiling(spare / (double)Math.Max(1, days) * rules.ShareOfRation));
            budget = Math.Max(0, Math.Min(share, wanted));
        }
        if (budget <= 0 && world.Dearth is null) return 0;
        world.DearthBook.Set(farm.Id.Value, budget, world.CurrentDate.TotalHours);
        CallTheRoll(world, farm, budget, mouths);
        return budget;
    }

    /// <summary>As bocas da cidade sem comida em casa nem moeda para comprar.</summary>
    private static List<Npc> Mouths(WorldState world, CityId city)
    {
        var mouths = new List<Npc>();
        foreach (var home in world.Households)
            if (home.City == city && !home.IsEmpty && InNeed(world, home))
                foreach (var id in home.Members)
                    if (world.FindNpc(id) is { IsAlive: true } m && !Jailed(world, m)) mouths.Add(m);
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.Household is null && npc.City == city && InNeed(world, npc) && !Jailed(world, npc)) mouths.Add(npc);
        return mouths;
    }

    /// <summary>#165: o preso e o asilado não vêm à panela nem estão em casa para receber o prato: comem de quem os guarda, e sem ninguém que os
    /// sustente saem sob palavra (<c>CourtCustody</c>). Contá-los deixaria uma refeição parada por dia. O sequestrado também não (#164).</summary>
    private static bool Jailed(WorldState world, Npc npc) =>
        world.Crime is { AnyHeld: true } crime && (crime.CaptivityOf(npc.Id.Value) is not null || (crime.Court?.AwayFromHome(npc.Id.Value) ?? false));

    /// <summary>O que ainda está em pé nesta fazenda dá a semente que falta e a parte dela da mesa da cidade até o fim da ceifa: só então se come
    /// antes de guardar a semente.</summary>
    private static bool Covers(WorldState world, CropBatch field, long seedMissing, long residents, int farms, long harvestDays) =>
        field.Standing >= seedMissing + (long)Math.Ceiling(residents * world.DearthRules!.Kitchen!.MealsPerMouth / Math.Max(1, farms)) * harvestDays;

    /// <summary>O grão dos celeiros da cidade e quantas fazendas o guardam: a mesa é uma só, e qualquer cozinha serve do celeiro das outras.</summary>
    private static (long Barn, int Farms) Barns(WorldState world, CityId city)
    {
        long barn = 0;
        int farms = 0;
        foreach (var w in world.Workplaces)
            if (w.City == city && world.FindCropAt(w.Location) is { } field)
            {
                barn += field.Barn;
                farms++;
            }
        return (barn, farms);
    }

    /// <summary>Do grão ceifado hoje, o que fica para a panela de quem não tem o que comer, antes de encher a semente. Sem isso a primeira parte da
    /// ceifa ia inteira para a semente, a panela fechava com o trigo maduro no campo, e quem ceifava em jejum deixava metade dele cair.
    /// Se o campo não dá a semente toda e a mesa, a mesa fica com <c>TableShareOfReaping</c> do que se cortou (#1197): com nada, a vila morria
    /// inteira de fome no meio da ceifa e deixava a semente guardada para ninguém.</summary>
    internal static long FromTheReaping(WorldState world, Workplace farm, CropBatch field, long reaped, long seedMissing, long residents, long harvestDays)
    {
        if (seedMissing <= 0 || !On(world)) return 0;
        var rules = world.DearthRules!.Kitchen!;
        var (barn, farms) = Barns(world, farm.City);
        bool covers = Covers(world, field, seedMissing, residents, farms, harvestDays);
        if (!covers && rules.TableShare <= 0 || !OneDayAtMost(rules, barn, residents)) return 0; // já há a comida do dia
        long table = (long)Math.Ceiling(Mouths(world, farm.City).Count * rules.MealsPerMouth / rules.ShareOfRation);
        long most = covers ? reaped : (long)Math.Floor(reaped * rules.TableShare);
        return Math.Min(most, Math.Max(0, table - barn));
    }

    /// <summary>Na ceifa, a panela serve o prato do dia inteiro, sem esticar o grão até a colheita (ela é esta): quando o campo dá para tudo, ou
    /// quando o que há nos celeiros da cidade é só a comida de hoje, separada do que se cortou.</summary>
    internal static bool ServesTheReaping(WorldState world, Workplace farm, CropBatch field, long seedMissing, long residents, long harvestDays)
    {
        if (!On(world)) return false;
        var rules = world.DearthRules!.Kitchen!;
        var (barn, farms) = Barns(world, farm.City);
        return Covers(world, field, seedMissing, residents, farms, harvestDays) || rules.TableShare > 0 && OneDayAtMost(rules, barn, residents);
    }

    /// <summary>#1206: o grão que a mesa da cidade guarda até a próxima ceifa: a refeição de fome de cada boca, sem passar da parte da mesa no grão que
    /// há (no celeiro, na semente e já na terra). Num ano normal o que sobra de semear passa muito disto; na carestia a semeadura levava o último
    /// grão, e a vila inteira morria com o trigo por nascer.</summary>
    internal static long TableGrain(WorldState world, CityId city, List<(Workplace Farm, CropBatch Field)> farms, long residents, long days)
    {
        if (!On(world)) return 0;
        var rules = world.DearthRules!.Kitchen!;
        long grain = 0;
        foreach (var (farm, field) in farms)
            if (farm.City == city) grain += field.Barn + field.SeedReserve + (field.Status == CropStatus.Growing ? field.LastSeedSown : 0);
        return Math.Min((long)Math.Ceiling(residents * rules.FastMeals * days), (long)Math.Floor(grain * rules.TableShare));
    }

    private static bool OneDayAtMost(DearthKitchenRules rules, long barn, long residents) => barn <= (long)Math.Ceiling(residents * rules.MealsPerMouth / rules.ShareOfRation);

    /// <summary>O rol do dia. Com panela para todas as bocas não há rol. Quando não dá, chama tantas quantas refeições há, a começar por quem
    /// está há mais tempo sem comer dela (quem nunca comeu, primeiro): sem isso, quem mora ao lado comeria todo dia a parte de quem mora longe.
    /// O jejum conta mais em quem aguenta menos (a criança, o velho), pela mesma curva do corpo que decide de que idade a fome mata antes.
    /// Só usa o que o celeiro sabe: quem ele serviu e quando.</summary>
    private static void CallTheRoll(WorldState world, Workplace farm, long budget, List<Npc>? mouths)
    {
        var book = world.DearthBook;
        book.ClearRoll(farm.Id.Value);
        if (budget <= 0 || mouths is null || budget + AlreadyOpen(world, farm) >= mouths.Count) return;
        long now = world.CurrentDate.TotalHours;
        var body = world.NeedsRules.Physiology;
        double Wait(Npc npc)
        {
            double endures = body.Enabled ? Math.Max(0.01, body.StarvationSurvivalFactorByAge.At(npc.AgeYears(world.CurrentDate))) : 1;
            long fast = book.LastMeal(npc.Id.Value) is >= 0 and var last ? now - last : world.NeedsRules.StarvationTicks;
            return fast / endures;
        }
        foreach (var (npc, _) in mouths.Where(m => !book.OnRoll(m.Id.Value) && Reached(world, m)).Select(m => (m, Wait(m)))
                     .OrderByDescending(m => m.Item2).ThenBy(m => m.m.Id.Value).Take((int)Math.Min(int.MaxValue, budget)))
            book.PutOnRoll(npc.Id.Value, farm.Id.Value);
    }

    /// <summary>Vem buscar, ou tem em casa quem venha: chamar quem ninguém traz deixaria o prato parado todo dia.</summary>
    private static bool Reached(WorldState world, Npc npc)
    {
        if (CanGo(world, npc)) return true;
        if (npc.Household is not { } h || world.FindHousehold(h) is not { } home) return false;
        foreach (var id in home.Members)
            if (id != npc.Id && world.FindNpc(id) is { } m && CanGo(world, m)) return true;
        return false;
    }

    /// <summary>Hoje a panela é também para esta boca: não há rol na cidade, está nele, ou já passou a hora em que o que sobrou fica para quem vier.</summary>
    internal static bool Called(WorldState world, Npc npc)
    {
        if (world.Dearth is not { Roll: not null } book || book.OnRoll(npc.Id.Value)) return true;
        foreach (var k in book.Kitchens)
            if (RollIsOn(world, book, k)
                && world.FindWorkplace(new WorkplaceId(k.Workplace)) is { } farm && farm.City == npc.City) return false;
        return true;
    }

    /// <summary>As refeições que as fazendas de antes desta (a ordem da manhã é a do id) já abriram hoje na cidade: as mesmas bocas não abrem
    /// duas panelas.</summary>
    private static long AlreadyOpen(WorldState world, Workplace farm)
    {
        if (world.Dearth is not { } book) return 0;
        long open = 0;
        foreach (var k in book.Kitchens)
            if (k.Workplace < farm.Id.Value && world.FindWorkplace(new WorkplaceId(k.Workplace)) is { Closed: false } other && other.City == farm.City) open += k.Budget;
        return open;
    }

    /// <summary>Há cozinha de carestia aberta em algum lugar.</summary>
    internal static bool AnyOpen(WorldState world) => world.Dearth is { Kitchens.Count: > 0 } && On(world);

    /// <summary>Na carestia, por quantos dos dias que faltam para a ceifa esta cidade tem comida (0 a 1): a despensa, em dias por morador, mais a parte
    /// das bocas que a cozinha serve por dia. A ração já é a que dura até a ceifa, sem a semente: celeiro quase vazio, ou que não serve ninguém, dá
    /// quase nada. A casa que come da panela nunca tem despensa, e pesadas só por ela as famílias largavam a cidade do celeiro por outra sem comida.</summary>
    /// <returns>A parte que a cozinha serve e as rações que um morador come até lá; quem chama soma a despensa dividida por elas.</returns>
    internal static (double Served, double RationsEach) FoodUntilHarvest(WorldState world, CityId city)
    {
        double perDay = world.DearthRules!.Kitchen!.MealsPerMouth;
        long days = 1, meals = 0;
        foreach (var k in world.Dearth!.Kitchens)
            if (world.FindWorkplace(new WorkplaceId(k.Workplace)) is { Closed: false } farm && world.FindCropAt(farm.Location) is { } field)
            {
                days = Math.Max(days, Production.CropSystem.DaysToNextHarvest(world, world.AgricultureRules, field));
                if (farm.City == city) meals += k.Budget;
            }
        return (meals > 0 ? meals / Math.Max(1, Mouths(world, city).Count * perDay) : 0, perDay * days);
    }

    /// <summary>As casas socorridas há mais tempo que a memória da regra saem do livro, e com elas quem já não leva a refeição da panela.</summary>
    private static void Forget(WorldState world)
    {
        if (world.Dearth is not { } book) return;
        long now = world.CurrentDate.TotalHours;
        if (book.Fed is not null) // mais tempo que um corpo aguenta: conta como quem nunca comeu dela
            book.DropFed(f => now - f.Tick >= world.NeedsRules.StarvationTicks || world.FindNpc(new NpcId(f.Npc)) is not { IsAlive: true });
        if (book.Hands is not null)
            book.DropHands(h => world.FindNpc(new NpcId(h.Npc)) is not { IsAlive: true } npc || Carried(world, npc) == 0);
        long window = (world.DearthRules?.Theft?.ReliefMemoryDays ?? 0) * (long)world.Calendar.HoursPerDay;
        book.Relieved.RemoveAll(r => now - r.Tick > window);
    }

    /// <summary>A casa não tem o que comer nem como comprar: despensa vazia e nenhuma banca da cidade com comida que a carteira pague.</summary>
    internal static bool InNeed(WorldState world, Household home)
    {
        if (world.EconomyRules.FoodIn(home.Stock) >= 1 || Shortfall.DryFood(world, home) > 0) return false;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true } m && Crime.Theft.CanBuy(world, m, Food(world).Id)) return false;
        return true;
    }

    private static long Carried(WorldState world, Npc npc) => world.Invention?.CarriedQuantity(npc.Id.Value, Food(world).Id) ?? 0;

    /// <summary>Pode ir sozinho ao celeiro: a mesma régua de quem vai sozinho à fonte (idade, já anda fora de casa, não está de cama), e ninguém o
    /// prende (a corte, #165, ou quem o sequestrou, #164). O banido escondido em casa não sai: alguém da casa vai por ele.</summary>
    internal static bool CanGo(WorldState world, Npc npc) =>
        Supply.WaterFetch.CanFetch(world, npc) && !(world.Crime?.Holds(npc.Id.Value) ?? false);

    private static bool InNeed(WorldState world, Npc npc) =>
        Carried(world, npc) < 1
        && (npc.Household is { } h && world.FindHousehold(h) is { } home ? InNeed(world, home) : !Crime.Theft.CanBuy(world, npc, Food(world).Id));

    /// <summary>A lista ainda está sendo chamada: cada prato tem dono e vai da mão de quem serve à de quem come.</summary>
    private static bool RollIsOn(WorldState world, DearthLedger book, KitchenDay kitchen) =>
        world.CurrentDate.TotalHours - kitchen.Opened < world.DearthRules!.Kitchen!.RollHours && book.HasRoll(kitchen.Workplace);

    /// <summary>A panela mais perto, dentro do alcance da regra, que esta pessoa não sabe que acabou. De longe ninguém vê o fundo dela: quem
    /// chega tarde descobre lá (<see cref="TryServe"/>) e conta em casa (<see cref="Hears"/>).</summary>
    private static Workplace? Nearest(WorldState world, Npc npc)
    {
        Workplace? best = null;
        long bestHours = world.DearthRules!.Kitchen!.MaxWalkHours;
        var book = world.Dearth!;
        foreach (var kitchen in book.Kitchens)
        {
            if (book.KnowsOver(npc.Id.Value, kitchen.Workplace)
                || world.FindWorkplace(new WorkplaceId(kitchen.Workplace)) is not { Closed: false } farm || farm.City != npc.City) continue;
            long hours = farm.Location == npc.CurrentLocation ? 0
                : Cities.Streets.StreetRoutes.Ticks(world, npc.CurrentLocation, farm.Location);
            if (hours < bestHours || (best is null && hours == bestHours)) { best = farm; bestHours = hours; }
        }
        return best;
    }

    /// <summary>A panela que acabou é assunto da casa: quem está com alguém da família que já sabe fica sabendo.</summary>
    internal static void Hears(WorldState world, Npc npc)
    {
        if (world.Dearth is not { Over.Count: > 0 } book || npc.Household is not { } h || world.FindHousehold(h) is not { } home) return;
        foreach (var kitchen in book.Kitchens)
        {
            if (kitchen.Served < kitchen.Budget || book.KnowsOver(npc.Id.Value, kitchen.Workplace)) continue;
            foreach (var id in home.Members)
                if (id != npc.Id && book.KnowsOver(id.Value, kitchen.Workplace) && world.FindNpc(id) is { IsAlive: true } m && m.CurrentLocation == npc.CurrentLocation)
                { book.LearnOver(npc.Id.Value, kitchen.Workplace); break; }
        }
    }

    /// <summary>Para onde a fome manda esta pessoa: o celeiro com cozinha, ou a casa com a refeição de quem espera nela (então a oficina é
    /// nula). Nulo = a cozinha não é para ela agora. O caso comum (nenhuma cozinha aberta) sai na primeira linha. Só lê.</summary>
    internal static (CellCoord Cell, long? Workplace)? Calls(WorldState world, Npc npc, long now)
    {
        if (world.Dearth is not { } book || !On(world) || npc.ControlledAction is not null) return null;
        var home = npc.Household is { } h ? world.FindHousehold(h) : null;
        if (book.InHands(npc.Id.Value) > 0 && Carried(world, npc) > 0)
            return home is { IsHomeless: false } && npc.CurrentLocation != home.Location ? (home.Location, null) : null; // leva a refeição a quem não pôde vir
        if (book.Kitchens.Count == 0 || !CanGo(world, npc)) return null; // o pequeno e o doente esperam: alguém da casa vai por eles
        bool hungry = 100 - npc.HungerAt(now) >= world.NeedsRules.MealTimeDeficit && Called(world, npc);
        if (!hungry && (home is null || Housebound(world, home, now, world.NeedsRules.MealTimeDeficit) == 0 || SomeoneWent(world, npc, home))) return null;
        return InNeed(world, npc) && Nearest(world, npc) is { } farm ? (farm.Location, farm.Id.Value) : null;
    }

    /// <summary>Não larga por ela a ida que já começou nem a que a sede mandou (a água, a entrega ao vizinho), salvo à beira da morte: a
    /// mesma linha que faz largar a ida da água.</summary>
    internal static bool Outweighs(WorldState world, Npc npc, long now, ActionType candidate, bool urgent)
    {
        if (candidate != ActionType.Travel) return urgent || candidate != ActionType.Sleep;
        bool started = world.Invention?.WaterTripIndex(npc.Id.Value) >= 0
            || Population.Presence.Encounters.Current(world, npc.Id.Value) is { Stage: not Population.Presence.EncounterStage.Waiting };
        return (!urgent && !started) || (100 - npc.HungerAt(now) >= Supply.WaterFetch.StarvingDeficit && !Supply.WaterFetch.ThirstFirst(world, npc, now));
    }

    /// <summary>A fome a partir da qual vale levar uma refeição para quem espera em casa (quem vai já traz para todos que vão precisar).</summary>
    private static int Waiting(WorldState world) => world.NeedsRules.MealTimeDeficit / 2;

    private static bool Waits(WorldState world, Household home, Npc npc, long now, int deficit) =>
        npc.IsAlive && npc.CurrentLocation == home.Location && 100 - npc.HungerAt(now) >= deficit && !CanGo(world, npc);

    /// <summary>Quantos da casa estão nela com fome e não podem ir ao celeiro: a criança que não vai só, quem está de cama.</summary>
    private static int Housebound(WorldState world, Household home, long now, int deficit)
    {
        int count = 0;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { } m && Waits(world, home, m, now, deficit) && Called(world, m)) count++;
        return count;
    }

    private static bool SomeoneWent(WorldState world, Npc npc, Household home)
    {
        foreach (var id in home.Members)
            if (id != npc.Id && world.FindNpc(id) is { IsAlive: true } m
                && (m is { CurrentAction: ActionType.Travel, TravelPurpose: ActionType.Eat } || (world.Dearth!.InHands(id.Value) > 0 && Carried(world, m) > 0))) return true;
        return false;
    }

    /// <summary>Chegou em casa com a refeição da panela: dá na boca de quem esperava, do mais faminto ao menos. Nada disso passa pela despensa.
    /// Falso = ainda leva a refeição e não chegou.</summary>
    internal static bool Deliver(WorldState world, Npc npc, Household home, long now)
    {
        if (world.Dearth is not { Hands: not null } book || book.InHands(npc.Id.Value) == 0) return true;
        if (npc.CurrentLocation != home.Location && !home.IsHomeless) return Carried(world, npc) == 0;
        for (long left = Math.Min(book.InHands(npc.Id.Value), Carried(world, npc)); left > 0; left--)
        {
            Npc? next = null;
            foreach (var id in home.Members)
                if (world.FindNpc(id) is { } m && Waits(world, home, m, now, Waiting(world)) && (next is null || m.HungerAt(now) < next.HungerAt(now))) next = m;
            if (next is null) break; // ninguém mais espera: o que sobrou fica com a casa
            world.Invention!.Carry(npc.Id.Value, Food(world).Id, -1);
            Feed(world, next, now);
            book.Ate(next.Id.Value, now);
        }
        book.DropHands(h => h.Npc == npc.Id.Value);
        return true;
    }

    private static void Feed(WorldState world, Npc npc, long now)
    {
        npc.SetHunger(Math.Max(npc.HungerAt(now), ObjectUse.ConsumeLevel(world, Food(world), LivingWorld.Domain.Objects.ObjectEffectTargets.Hunger)), now);
        world.RecordResourceConsumed(Food(world), 1);
    }

    /// <summary>Come da panela quem está no celeiro com a cozinha aberta: a de quem não pôde vir de casa vai nas mãos, e uma refeição
    /// para si. O grão sai do celeiro da cidade, a começar pelo daqui. Falso = não era para ele, ou a panela acabou.</summary>
    internal static bool TryServe(WorldState world, Npc npc, long now)
    {
        if (world.Dearth is not { Kitchens.Count: > 0 } book || !On(world)) return false;
        int at = -1;
        for (int i = 0; i < book.Kitchens.Count && at < 0; i++)
            if (world.FindWorkplace(new WorkplaceId(book.Kitchens[i].Workplace)) is { Closed: false } farm
                && farm.Location == npc.CurrentLocation && farm.City == npc.City)
            {
                if (book.Kitchens[i].Served < book.Kitchens[i].Budget) at = i;
                else book.LearnOver(npc.Id.Value, book.Kitchens[i].Workplace); // chegou tarde: agora sabe
            }
        if (at < 0 || !InNeed(world, npc)) return false;
        var kitchen = world.FindWorkplace(new WorkplaceId(book.Kitchens[at].Workplace))!;
        var home = npc.Household is { } h ? world.FindHousehold(h) : null;
        bool ate = false;
        // primeiro a refeição de quem não pôde vir (a criança pequena é quem menos aguenta), depois a própria
        if (home is { IsHomeless: false } && world.InventionOn && Housebound(world, home, now, Waiting(world)) is > 0 and var waiting)
        {
            long unit = Math.Max(1, world.InventionRules!.UnitGramsOf(Food(world).Id));
            long room = Math.Max(0, Invention.PersonalCarry.RoomOf(world, npc).WeightG - world.Invention!.CarriedGrams(npc.Id.Value, world.InventionRules)) / unit;
            for (long k = Math.Min(room, waiting * (long)world.DearthRules!.Kitchen!.MealsForHousebound); k > 0 && Dish(world, book, at, kitchen); k--)
            {
                world.Invention.Carry(npc.Id.Value, Food(world).Id, 1);
                book.Take(npc.Id.Value);
                (world.DearthMeals ??= new()).TakenHome++;
                ate = true;
            }
        }
        ate |= ServesWhoCameAlong(world, npc, home, book, at, kitchen, now); // #1358
        if (100 - npc.HungerAt(now) >= Invention.PersonalCarry.AppetiteDeficit && Called(world, npc) && Dish(world, book, at, kitchen))
        {
            Feed(world, npc, now);
            book.Ate(npc.Id.Value, now);
            (world.DearthMeals ??= new()).Served++;
            ate = true;
        }
        if (ate && home is not null && world.DearthRules!.Theft is not null) book.Remember(home.Id.Value, now);
        return ate;
    }

    /// <summary>Tira uma refeição do celeiro (o da cozinha, senão o de outra fazenda da cidade) e a conta no dia.</summary>
    private static bool Dish(WorldState world, DearthLedger book, int at, Workplace kitchen)
    {
        if (book.Kitchens[at].Served >= book.Kitchens[at].Budget) return false;
        if (world.FindCropAt(kitchen.Location) is not { } field || field.TakeBarn(1) == 0)
        {
            bool found = false;
            foreach (var other in world.Workplaces)
                if (other.City == kitchen.City && other.Id != kitchen.Id && world.FindCropAt(other.Location) is { } far && far.TakeBarn(1) == 1) { found = true; break; }
            if (!found) return false;
        }
        book.Kitchens[at] = book.Kitchens[at] with { Served = book.Kitchens[at].Served + 1 };
        return true;
    }

    /// <summary>As fazendas da cidade com comida da cozinha ao alcance de um ladrão, em ordem de id: a que sobrou por servir hoje, fora da hora do
    /// rol (então nenhum prato fica solto).</summary>
    internal static IEnumerable<Workplace> WithFoodOut(WorldState world, CityId city)
    {
        if (world.Dearth is not { Kitchens.Count: > 0 } book || !On(world)) yield break;
        foreach (var kitchen in book.Kitchens)
            if (kitchen.Served < kitchen.Budget && !RollIsOn(world, book, kitchen) && world.FindWorkplace(new WorkplaceId(kitchen.Workplace)) is { Closed: false } farm && farm.City == city)
                yield return farm;
    }

    /// <summary>Quanto falta servir hoje aqui (e o grão da cidade ainda cobre).</summary>
    internal static long FoodOut(WorldState world, Workplace farm)
    {
        if (world.Dearth is not { } book || book.IndexOf(farm.Id.Value) is not (>= 0 and var at)) return 0;
        long grain = 0;
        foreach (var w in world.Workplaces) if (w.City == farm.City && world.FindCropAt(w.Location) is { } field) grain += field.Barn;
        return Math.Min(grain, book.Kitchens[at].Budget - book.Kitchens[at].Served);
    }

    /// <summary>O ladrão leva comida da cozinha: sai da conta do dia, nunca do que está guardado até a colheita.</summary>
    internal static long Rob(WorldState world, Workplace farm, long units)
    {
        if (world.Dearth is not { } book || book.IndexOf(farm.Id.Value) is not (>= 0 and var at)) return 0;
        long taken = 0;
        while (taken < units && Dish(world, book, at, farm)) taken++;
        return taken;
    }

    /// <summary>O que leva nas mãos da panela é de quem espera em casa: com fome, quem leva não come.</summary>
    internal static bool Spoken(WorldState world, long npc, int resource) =>
        world.Dearth is { Hands: not null } book && resource == world.EconomyRules.FoodResourceId && book.InHands(npc) > 0;

    /// <summary>A casa comeu do socorro há pouco (o furto contra ela é mais grave).</summary>
    internal static bool RelievedLately(WorldState world, Household? home, long now) =>
        home is not null && world.DearthRules?.Theft is { } rules && world.Dearth?.LastRelief(home.Id.Value) is >= 0 and var tick
        && now - tick <= rules.ReliefMemoryDays * (long)world.Calendar.HoursPerDay;
}
