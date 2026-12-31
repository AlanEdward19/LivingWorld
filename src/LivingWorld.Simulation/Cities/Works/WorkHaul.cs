using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Works;

/// <summary>AD-195: quem traz o material anda de verdade (<see cref="LivingWorld.Domain.Cities.StreetRules.HaulersWalk"/>). Enquanto o
/// lote não tem material para uma jornada da turma inteira, alguém da obra (diarista ou ajudante, um por hora, vários ao mesmo tempo)
/// recebe uma viagem: a despensa da casa que encomenda se ela tem o material, senão a banca mais barata de quem vende (paga na hora da
/// carga, com o estoque de quem vende), senão a mata fora da cidade (as horas de cortar, trabalhando lá). O destino de trabalho dele
/// passa a ser a fonte (<see cref="TargetOf"/>, lido por <see cref="SiteWork.DestinationOf"/>): anda pela rota, pega nas mãos o que
/// aguenta pelo peso, volta pela rota e deposita no lote (<c>WorkMaterialArrived</c>). Fome, sede, noite e tempo ruim interrompem como
/// qualquer jornada: a carga fica nas mãos dele até voltar ao lote. Quem sai da obra com a carga a leva para casa.</summary>
[LivingCapability("WORK_HAUL", Events = [], // os eventos de obra são declarados por BUILD_WORKS
    Consumers = ["behavior.work-destination", "economy.wallet", "economy.stock"])]
[RunsAfter(typeof(LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem))]
public sealed class WorkHaulSystem : ISimulationSystem
{
    public const string SystemName = "work-haul";
    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Hourly;

    /// <summary>AD-195: a cada hora as viagens de material andam (pegar na fonte, depositar no lote) e mais alguém sai para buscar.</summary>
    public void Tick(WorldState world, TickContext ctx)
    {
        if (!world.StreetsOn || !world.StreetRules.HaulersWalk || world.Ground is not { } ground) return;
        bool touched = false;
        foreach (var work in ground.Builds)
            if (work.MaterialNeeded > 0 && (work.Hauls.Count > 0 || work.MaterialPlaced + work.MaterialOnSite < work.MaterialNeeded))
            {
                WorkHaul.Tick(world, ctx, work);
                touched = true;
            }
        ground.EarlyIndex = null; // #205: as viagens andaram
        if (touched) world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
        if (!QueueHaul.Walking(world)) return;
        bool queued = false;
        foreach (var city in world.ActiveCities())
            if (WorkQueue.Current(world, city) is { WorkId: not null, SiteX: >= 0 } project
                && world.CityCatalog.BuildingRecipes.TryGetValue(project.BuildingTypeId, out var recipe))
            {
                QueueHaul.Tick(world, ctx, city, project, recipe);
                queued = true;
            }
        if (queued) world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Cities));
    }
}

internal static class WorkHaul
{
    public static bool Walking(WorldState world, BuildWork work) => world.StreetRules.HaulersWalk && work.MaterialNeeded > 0;

    /// <summary>Para onde a viagem leva quem está nela agora: a fonte (indo) ou o lote (voltando com a carga); nulo fora de viagem.</summary>
    public static CellCoord? TargetOf(BuildWork work, Npc npc)
    {
        foreach (var trip in work.Hauls)
            if (trip.Npc == npc.Id.Value)
                return trip.ToolX is { } tx && trip.ToolY is { } ty ? new CellCoord(tx, ty) // #205: passa para pegar a ferramenta
                    : trip.Stage == 0 ? new CellCoord(trip.X, trip.Y) : new CellCoord(work.X, work.Y);
        return null;
    }

    /// <summary>Está na fonte da viagem dele (as horas ali são jornada de obra: o diarista recebe).</summary>
    public static bool AtSource(BuildWork work, Npc npc)
    {
        foreach (var trip in work.Hauls)
            if (trip.Npc == npc.Id.Value) return trip.Stage == 0 && npc.CurrentLocation == new CellCoord(trip.X, trip.Y);
        return false;
    }

    /// <summary>Uma hora da obra: as viagens andam (pegar na fonte, depositar no lote) e, se falta material para a próxima jornada, mais
    /// alguém da turma sai para buscar.</summary>
    public static void Tick(WorldState world, TickContext ctx, BuildWork work)
    {
        if (!Walking(world, work) || world.FindActiveCity(new CityId(work.City)) is not { } city) return;
        var site = new CellCoord(work.X, work.Y);
        var resource = new ResourceType(work.MaterialResource);
        for (int i = work.Hauls.Count - 1; i >= 0; i--)
        {
            var trip = work.Hauls[i];
            var npc = world.FindNpc(new NpcId(trip.Npc));
            if (npc is not { IsAlive: true } || !InWork(work, trip.Npc))
            {
                if (npc is { IsAlive: true } && trip.Stage == 1) KeepLoad(world, npc, resource); // saiu da obra: a carga vai com ele
                Felling.LeaveCut(world, work, trip);
                work.Hauls.RemoveAt(i);
                SiteWork.Touch(world);
                continue;
            }
            if (trip.ToolX is not null)
            {
                if (ctx.CurrentTick - trip.Started > 3L * world.Calendar.HoursPerDay) { Felling.LeaveCut(world, work, trip); work.Hauls.RemoveAt(i); continue; }
                if (!Felling.Collect(world, ctx, city, work, trip, npc)) continue;
            }
            // #205: o conduzido que saiu da árvore largou a ferramenta: na volta, vê de novo se há uma livre
            if (trip is { Stage: 0, Reached: true, Source: "natureza" } && npc.ControllerId is not null && npc.CurrentLocation != new CellCoord(trip.X, trip.Y)
                && Felling.ToolOf(world) is not null) trip.Reached = false;
            if (trip.Stage == 0 && !trip.Reached && npc.CurrentLocation != new CellCoord(trip.X, trip.Y)
                && ctx.CurrentTick - trip.Started > 3L * world.Calendar.HoursPerDay)
            {
                Felling.LeaveCut(world, work, trip);
                work.Hauls.RemoveAt(i); // três dias sem chegar à fonte (não pôde ir): a viagem passa a outro
                continue;
            }
            if (trip is { Stage: 0, Reached: true, Source: "natureza" } && Felling.ToolOf(world) is not null
                && ctx.CurrentTick - trip.Started > (world.Calendar.DaysPerWeek + 1L) * world.Calendar.HoursPerDay)
            {
                // #205: uma semana sem cortar (não voltou à mata): outro vai, e continua o tronco dele
                Felling.LeaveCut(world, work, trip);
                work.Hauls.RemoveAt(i);
                SiteWork.Touch(world);
                continue;
            }
            if (trip.Stage == 0 && npc.CurrentLocation == new CellCoord(trip.X, trip.Y))
            {
                // a ferramenta de agora: a do conduzido não ficou presa no caminho, e outro pode tê-la levado mesmo que o jogador já o tenha soltado
                if (!trip.Reached && trip.Source == "natureza" && (npc.ControllerId is not null || Felling.Taken(world, trip)))
                {
                    Felling.Equip(world, work, trip, npc);
                    if (trip.ToolX is not null) { trip.Started = ctx.CurrentTick; continue; } // há outra: vai buscá-la antes de cortar
                }
                trip.Reached = true;
                if (trip.Source == "natureza")
                {
                    // corta por hora de trabalho na mata e empilha lá (BuildWork.CutStock); leva da pilha a carga cheia quando há, ou o que
                    // tiver ao largar o trabalho (fim da jornada, fome, noite): quem chega encontra o que outro cortou (um corta enquanto o
                    // outro carrega) e ninguém volta de mãos vazias depois de um dia de corte
                    long perUnit = Math.Max(1, trip.GatherHours / Math.Max(1, trip.Units));
                    // #205: sem luz para mais uma hora e a volta, larga e leva o que tem
                    bool working = npc.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Work && Felling.LightToCut(world, npc.CurrentLocation, site);
                    if (working && Felling.ToolOf(world) is not null)
                    {
                        trip.Started = ctx.CurrentTick;
                        Felling.Hour(world, ctx, city, work, trip, npc);
                    }
                    if (trip.ToolX is not null) continue; // a ferramenta acabou: vai buscar outra
                    perUnit = Math.Max(1, trip.GatherHours / Math.Max(1, trip.Units));
                    if (working && ++trip.GatherDone >= perUnit)
                    {
                        // #243: cada unidade sai da madeira da árvore (a mesma que o jogador corta): a árvore esgota e vira toco
                        long ready = trip.GatherDone / perUnit;
                        long got = CutFrom(world, new CellCoord(trip.X, trip.Y), ready);
                        work.CutStock += got;
                        trip.GatherDone = got < ready ? 0 : trip.GatherDone % perUnit;
                        if (got < ready)
                        {
                            // a árvore acabou: segue para a árvore viva mais perto (a mata da obra muda), ou larga a viagem para planejar de novo
                            var felled = new CellCoord(trip.X, trip.Y);
                            if ((Felling.ToolOf(world) is null ? PlayerNature.NearestLive(world, felled, NextTreeRadius)
                                : LiveTree(world, site)) is { } next)
                            {
                                (trip.X, trip.Y, work.WoodsX, work.WoodsY) = (next.X, next.Y, next.X, next.Y);
                                trip.Reached = false;
                                trip.Started = ctx.CurrentTick;
                                if (Felling.ToolOf(world) is not null) Felling.Retime(world, work, trip, npc);
                                continue;
                            }
                            work.WoodsX = -1;
                            if (work.CutStock <= 0) { work.Hauls.RemoveAt(i); continue; }
                        }
                    }
                    if (work.CutStock < trip.Units && (working || work.CutStock <= 0)) continue;
                    if (LivingWorld.Simulation.Invention.Hands.Busy(world, npc)) { Felling.LeaveCut(world, work, trip); work.Hauls.RemoveAt(i); continue; } // a pilha fica na mata para outro
                    Felling.LeaveCut(world, work, trip); // o tronco pela metade espera quem vem depois
                    trip.Units = Math.Min(trip.Units, work.CutStock);
                    work.CutStock -= trip.Units;
                }
                long took = Take(world, ctx, city, work, trip, npc, resource);
                if (took <= 0) { work.Hauls.RemoveAt(i); continue; } // a fonte secou ou quem paga não pode: outra viagem depois
                trip.Units = took;
                trip.Stage = 1;
            }
            else if (trip.Stage == 1 && npc.CurrentLocation == site)
            {
                if (LivingWorld.Simulation.Invention.Hands.LeftAtHome(world, npc, resource.Id)) continue; // #1228: a carga ficou em casa, vem na próxima saída
                var (res, units) = LivingWorld.Simulation.Invention.Hands.Take(world, npc);
                work.Hauls.RemoveAt(i);
                if (res != work.MaterialResource || units <= 0) continue;
                work.MaterialOnSite += units;
                work.LastProgressTick = ctx.CurrentTick; // a carga que chega é andamento da obra
                WorkEvents.Log(ctx, WorldEventKind.WorkMaterialArrived, work.Id, work.City, BuildWorks.TypeOf(work), work.X, work.Y,
                    $"{work.MaterialResource}|{units}|{npc.Id.Value}|{trip.Source}", cause: work.StartEventId);
                Resume(ctx, work);
            }
        }
        Assign(world, ctx, city, work, resource);
    }

    private static bool InWork(BuildWork work, long npc) => work.Crew.Contains(npc) || work.Helpers.Contains(npc);

    /// <summary>Mais alguém sai para buscar, se o lote e o que já vem a caminho não dão para uma jornada da turma.</summary>
    private static void Assign(WorldState world, TickContext ctx, LivingWorld.Domain.Cities.City city, BuildWork work, ResourceType resource)
    {
        long coming = 0;
        foreach (var going in work.Hauls) coming += going.Units;
        long missing = work.MaterialNeeded - work.MaterialPlaced - work.MaterialOnSite - coming;
        if (missing <= 0)
        {
            // #205: ninguém mais sai para cortar: o pedido ao ferreiro acaba, a não ser que alguém ainda corte sem ferramenta
            if (work.ToolShort && !work.Hauls.Exists(t => t is { Stage: 0, Source: "natureza" } && !Felling.HasTool(t))) work.ToolShort = false;
            return;
        }
        int team = Math.Max(1, work.Crew.Count + work.Helpers.Count);
        long day = CeilDiv(work.MaterialNeeded * world.StreetRules.CrewHoursPerDay * team, Math.Max(1, work.HoursTotal));
        // quem não tem material no lote para a jornada vai buscar (o que já vem a caminho ainda não serve à parede): no começo da obra a
        // turma toda carrega; com o lote abastecido, só o que falta (AD-195: antes um só carregava e os outros esperavam parados)
        if (work.MaterialOnSite >= Math.Max(1, day)) return;
        Npc? who = null;
        Npc? led = null; // #205: quem um jogador conduz só vai se está no lote com ordem de trabalhar, e se não há outro
        bool ordered = Felling.ToolOf(world) is not null;
        foreach (var list in (ReadOnlySpan<List<long>>)[work.Crew, work.Helpers])
        {
            foreach (long id in list)
                if (!Hauling(work, id) && world.FindNpc(new NpcId(id)) is { IsAlive: true } npc && !LivingWorld.Simulation.Invention.Hands.Busy(world, npc) && npc.City.Value == work.City
                    && LivingWorld.Simulation.Economy.Supply.Freight.OrderOf(world, id) is null) // #179: quem já vai buscar um frete não tem mãos para isto
                {
                    if (ordered && npc.ControllerId is not null)
                    {
                        if (npc.ControlledAction == LivingWorld.Domain.Behavior.ActionType.Work && npc.CurrentLocation == new CellCoord(work.X, work.Y)) led ??= npc;
                        continue;
                    }
                    who = npc;
                    break;
                }
            if (who is not null) break;
        }
        who ??= led;
        if (who is null) return;
        long units = Math.Min(missing, CapacityUnits(world, who, resource, new CellCoord(work.X, work.Y)));
        var trip = Plan(world, city, work, who, resource, units);
        if (trip is { Source: "natureza" } && Felling.ToolOf(world) is not null)
        {
            var wood = new CellCoord(trip.X, trip.Y);
            if (!Felling.WorthLeaving(world, who.CurrentLocation, wood, new CellCoord(work.X, work.Y))) return; // #205: amanhã, com luz
            Felling.Equip(world, work, trip, who);
            trip.EarlyMinutes = Felling.EarlyMinutes(world, who, wood);
            Felling.TakeUpCut(work, trip);
        }
        if (trip is null)
        {
            if (!work.MaterialShort)
            {
                work.MaterialShort = true;
                WorkEvents.Log(ctx, WorldEventKind.WorkMaterialShort, work.Id, work.City, BuildWorks.TypeOf(work), work.X, work.Y,
                    $"{work.MaterialResource}|{missing + coming}", cause: work.StartEventId);
            }
            return;
        }
        trip.Started = ctx.CurrentTick;
        work.Hauls.Add(trip);
        SiteWork.Touch(world);
    }

    private static bool Hauling(BuildWork work, long npc)
    {
        foreach (var trip in work.Hauls) if (trip.Npc == npc) return true;
        return false;
    }

    /// <summary>A fonte da carga: a despensa da casa que encomenda (se tem), a banca mais barata com estoque que quem paga pode pagar,
    /// ou a mata fora da cidade; nula sem nenhuma.</summary>
    private static HaulTrip? Plan(WorldState world, LivingWorld.Domain.Cities.City city, BuildWork work, Npc who, ResourceType resource, long units)
    {
        var rules = world.StreetRules;
        long home = HomeOf(world, work);
        if (rules.MaterialFromHome && world.FindHousehold(new HouseholdId(home)) is { IsEmpty: false } house && house.Stock.GetValueOrDefault(resource) > 0)
            return new HaulTrip { Npc = who.Id.Value, X = house.Location.X, Y = house.Location.Y, Source = "casa", Units = Math.Min(units, house.Stock[resource]) };
        LivingWorld.Domain.Economy.Workplace? seller = null;
        long price = 0;
        foreach (var w in world.Workplaces)
        {
            if (w.City != city.Id || w.Closed || w.Stock.GetValueOrDefault(resource) < 1 || !w.Prices.TryGetValue(resource, out long p) || p <= 0) continue;
            if (seller is null || p < price || (p == price && w.Id.Value < seller.Id.Value)) { seller = w; price = p; }
        }
        // AD-195: com moeda e estoque na banca, compra o que pode desta carga (antes só comprava a carga cheia, e ia cortar na mata)
        if (seller is not null && rules.BuyPartialLoads)
        {
            long affordable = Math.Min(Math.Min(units, seller.Stock.GetValueOrDefault(resource)), PayableUnits(world, work, price));
            if (affordable > 0)
                return new HaulTrip { Npc = who.Id.Value, X = seller.Location.X, Y = seller.Location.Y, Source = "banca", Seller = seller.Id.Value, Units = affordable };
        }
        else if (seller is not null && seller.Stock.GetValueOrDefault(resource) >= units && WorkMaterial.CanPay(world, work, units * price))
            return new HaulTrip { Npc = who.Id.Value, X = seller.Location.X, Y = seller.Location.Y, Source = "banca", Seller = seller.Id.Value, Units = units };
        if (rules.HouseGatherHours <= 0) return null;
        if (work.WoodsX >= 0 && PlayerNature.TreeAt(world, new CellCoord(work.WoodsX, work.WoodsY)) is not null
            && PlayerNature.Left(world, new CellCoord(work.WoodsX, work.WoodsY), world.CurrentDate.TotalMilliseconds) <= 0)
            work.WoodsX = -1; // #243: a árvore da mata da obra virou toco: a próxima viagem acha outra
        if (work.WoodsX < 0) // a mata da obra é uma só: quem vai depois encontra a pilha de quem cortou antes
        {
            var found = WoodsFor(world, city, new CellCoord(work.X, work.Y), resource, felling: true);
            work.WoodsX = found.X;
            work.WoodsY = found.Y;
        }
        var wood = new CellCoord(work.WoodsX, work.WoodsY);
        return new HaulTrip
        {
            Npc = who.Id.Value,
            X = wood.X,
            Y = wood.Y,
            Source = "natureza",
            Units = units,
            GatherHours = CutHours(world, new CellCoord(work.X, work.Y), wood, units),
        };
    }

    /// <summary>Horas de cortar e preparar <paramref name="units"/> na mata, sem a caminhada. AD-195: <c>HouseGatherHours</c> (AD-184) era o
    /// total de buscar o material da casa na natureza, com as viagens dentro: <c>HouseMaterialUnits / BuildUnitsPerLoad</c> idas e voltas
    /// carregadas. Agora a ida é andada de verdade, então o corte é o total menos essas viagens pela rota deste lote até esta mata
    /// (<c>StreetRoutes.CostOf</c>, a ida com o fator da carga). Sem a regra (<c>CutWithoutWalk</c> desligada), o total como antes.</summary>
    internal static long CutHours(WorldState world, CellCoord site, CellCoord wood, long units)
    {
        var rules = world.StreetRules;
        double total = rules.HouseGatherHours;
        if (rules.CutWithoutWalk)
        {
            long loads = CeilDiv(Math.Max(1, rules.HouseMaterialUnits), Math.Max(1, rules.BuildUnitsPerLoad));
            double trip = StreetRoutes.CostOf(world, site, wood).Cost
                + StreetRoutes.CostOf(world, wood, site).Cost * LivingWorld.Simulation.Emergence.Mobility.LoadFactorOfKg(rules, rules.SiteLoadKg);
            total = Math.Max(rules.HouseMaterialUnits, total - loads * trip); // ao menos uma hora por unidade
        }
        return Math.Max(1, (long)Math.Ceiling(total * units / Math.Max(1, rules.HouseMaterialUnits)));
    }

    private static long PayableUnits(WorldState world, BuildWork work, long price)
    {
        if (price <= 0) return long.MaxValue;
        long means = WorkMaterial.MeansOf(world, work);
        return Math.Max(0, means / price);
    }

    /// <summary>Pega a carga na fonte: tira da despensa, compra da banca (paga quem encomenda) ou corta na mata; devolve o que pegou.</summary>
    private static long Take(WorldState world, TickContext ctx, LivingWorld.Domain.Cities.City city, BuildWork work, HaulTrip trip, Npc npc, ResourceType resource)
    {
        if (LivingWorld.Simulation.Invention.Hands.Busy(world, npc)) return 0; // antes de pagar: de mãos cheias não leva, e a compra sumiria
        long units = Math.Min(trip.Units, CapacityUnits(world, npc, resource, new CellCoord(work.X, work.Y)));
        switch (trip.Source)
        {
            case "casa":
                if (world.FindHousehold(new HouseholdId(HomeOf(world, work))) is not { } house) return 0;
                units = Math.Min(units, house.Stock.GetValueOrDefault(resource));
                if (units <= 0 || !house.Withdraw(resource, units).IsSuccess) return 0;
                world.RecordResourceConsumed(resource, units); // AD-195: da despensa para a obra (como a compra na banca)
                break;
            case "banca":
                if (world.FindWorkplace(new WorkplaceId(trip.Seller)) is not { Closed: false } seller
                    || seller.Stock.GetValueOrDefault(resource) < units || !seller.Prices.TryGetValue(resource, out long price) || price <= 0) return 0;
                long cost = units * price;
                if (!WorkMaterial.Pay(world, ctx, city, work, cost)) return 0;
                seller.Withdraw(resource, units);
                seller.CreditTreasury(new Money(cost));
                world.RecordResourceConsumed(resource, units);
                work.Spent += cost;
                break;
        }
        if (!LivingWorld.Simulation.Invention.Hands.PickUp(world, npc, resource, units, Math.Max(units, npc.CarryCapacity), LivingWorld.Simulation.Invention.Hands.Work).IsSuccess) return 0;
        if (trip.Source == "natureza")
        {
            // AD-195: o material cortado na mata entra na economia ao ser pego e vai direto para a obra
            world.RecordResourceProduced(resource, units);
            world.RecordResourceConsumed(resource, units);
        }
        return units;
    }

    /// <summary>Até onde, em células do lote, a obra procura a árvore viva mais perto (a mata fica fora do contorno da cidade).</summary>
    private const int TreeSearchRadius = 12;

    /// <summary>#205: até onde quem escolhe a árvore a procura (48 m na escala padrão: a mata longe que ainda se vê do lote).</summary>
    private const int ChoiceRadius = 32;

    /// <summary>Até onde, em células, o corte procura outra árvore viva quando a da viagem acaba.</summary>
    private const int NextTreeRadius = 6;

    /// <summary>#243: tira <paramref name="units"/> da madeira da árvore da célula da viagem; devolve quanto saiu. Célula sem árvore do motor
    /// (a mata do mapa, a borda da cidade) corta sem limite, como antes.</summary>
    private static long CutFrom(WorldState world, CellCoord cell, long units) =>
        PlayerNature.TreeAt(world, cell) is null ? units : PlayerNature.Take(world, cell, world.CurrentDate.TotalMilliseconds, units);

    /// <summary>Quanto do material a pessoa aguenta numa viagem: o teto de carga dela e o peso que ainda deixa andar
    /// (<c>CarryMaxKg</c>); ao menos uma unidade.</summary>
    internal static long CapacityUnits(WorldState world, Npc npc, ResourceType resource, CellCoord? to = null)
    {
        var rules = world.StreetRules;
        double grams = world.InventionRules?.UnitGramsOf(resource.Id) is { } g && g > 0
            ? g
            : rules.SiteLoadKg * 1000.0 / Math.Max(1, rules.BuildUnitsPerLoad);
        // #176: o que já vai no recipiente pesa no mesmo corpo
        double pack = world.InventionRules is { Cargo: not null } inv && world.Invention is { } ledger ? ledger.PackGrams(npc.Id.Value, inv) : 0;
        long byWeight = (long)Math.Floor(Math.Max(0, rules.CarryMaxKg * 1000.0 - pack) / Math.Max(1, grams));
        // #179: com o veículo ou o animal que trouxe de casa, o que ele leva; quem ainda está em casa conta com o que pode levar
        if (LivingWorld.Simulation.Invention.Transport.WorkCapacityG(world, npc, to) is > 0 and var means)
            return Math.Max(1, Math.Max(byWeight, (long)(means / Math.Max(1, grams))));
        long byHands = npc.CarryCapacity > 0 ? npc.CarryCapacity : Npc.DefaultCarryCapacity;
        return Math.Max(1, Math.Min(byHands, byWeight));
    }

    /// <summary>A mata mais perto do lote: a célula logo fora dos limites da cidade, do lado mais perto, que se alcança a pé do lote
    /// (água e terreno sem passagem ficam de fora); sem nenhuma, a borda mais perto. Só quem derruba para uma obra (<paramref name="felling"/>)
    /// escolhe a árvore; quem colhe um galho para a bancada vai à mais perto.</summary>
    internal static CellCoord WoodsFor(WorldState world, LivingWorld.Domain.Cities.City city, CellCoord site, ResourceType resource, bool felling = false)
    {
        // #243: a árvore viva mais perto do lote (a mesma que o jogador vê e corta, com madeira que se esgota), alcançável a pé
        if (LiveTree(world, site, felling) is { } live) return live;
        var map = world.Map;
        int tried = 0;
        // a célula mais perto do lote onde o mapa tem o material (a mata de verdade), alcançável a pé
        for (int r = 1; r <= 24 && tried < 6; r++)
            for (int dy = -r; dy <= r && tried < 6; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                    var cell = new CellCoord(site.X + dx, site.Y + dy);
                    if (!map.TryGetCell(cell, out var mapCell) || !mapCell.Resources.Contains(resource) || HillGround.Takes(world, cell)) continue;
                    tried++;
                    if (LivingWorld.Simulation.Behavior.Resolvers.RestPlaceResolver.IsReachable(world, site, cell)) return cell;
                    if (tried >= 6) break;
                }
        return EdgeWoods(world, city, site);
    }

    /// <summary>A árvore viva mais perto do lote que se alcança a pé. #205: com ferramenta no mundo, das seis mais perto, a que custa menos horas
    /// por unidade posta na obra: árvore nova é trabalho para pouca madeira, e vale andar até uma mata melhor.</summary>
    private static CellCoord? LiveTree(WorldState world, CellCoord site, bool felling = true)
    {
        if (!felling || Felling.ToolOf(world) is null) return LiveTrees(world, site, TreeSearchRadius, first: true) is [var nearest, ..] ? nearest : null;
        (CellCoord Tree, double Hours)? best = null;
        foreach (var tree in LiveTrees(world, site, ChoiceRadius))
        {
            double hours = Felling.LoadHours(world, site, tree);
            if (best is not { } b || hours < b.Hours) best = (tree, hours);
        }
        return best?.Tree;
    }

    /// <summary>As árvores com madeira mais perto do lote, em anéis, que se alcançam a pé; das seis primeiras que aparecem, ou só a primeira.</summary>
    internal static List<CellCoord> LiveTrees(WorldState world, CellCoord site, int radius, bool first = false)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        var found = new List<CellCoord>();
        int tried = 0;
        for (int r = 1; r <= radius && tried < 6; r++)
            for (int dy = -r; dy <= r && tried < 6; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                    var tree = new CellCoord(site.X + dx, site.Y + dy);
                    if (PlayerNature.TreeAt(world, tree) is null || PlayerNature.Left(world, tree, now) <= 0 || HillGround.Takes(world, tree)) continue;
                    tried++;
                    if (!LivingWorld.Simulation.Behavior.Resolvers.RestPlaceResolver.IsReachable(world, site, tree)) continue;
                    found.Add(tree);
                    if (first) return found;
                }
        return found;
    }

    /// <summary>Sem mata no mapa por perto: a borda da cidade mais perto, alcançável.</summary>
    private static CellCoord EdgeWoods(WorldState world, LivingWorld.Domain.Cities.City city, CellCoord site)
    {
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, LivingWorld.Simulation.Cities.Queries.CityPopulationQuery.Population(world, city.Id)).Bounds;
        var options = new (int Distance, CellCoord Cell)[]
        {
            (site.X - bounds.Origin.X + 1, new CellCoord(bounds.Origin.X - 1, site.Y)),
            (bounds.Origin.X + bounds.Width - site.X, new CellCoord(bounds.Origin.X + bounds.Width, site.Y)),
            (site.Y - bounds.Origin.Y + 1, new CellCoord(site.X, bounds.Origin.Y - 1)),
            (bounds.Origin.Y + bounds.Height - site.Y, new CellCoord(site.X, bounds.Origin.Y + bounds.Height)),
        };
        CellCoord? first = null;
        foreach (var (_, raw) in options.OrderBy(o => o.Distance).ThenBy(o => o.Cell.X).ThenBy(o => o.Cell.Y))
        {
            var cell = new CellCoord(Math.Clamp(raw.X, 0, world.Map.Width - 1), Math.Clamp(raw.Y, 0, world.Map.Height - 1));
            if (HillGround.Takes(world, cell)) continue;
            first ??= cell;
            if (LivingWorld.Simulation.Behavior.Resolvers.RestPlaceResolver.IsReachable(world, site, cell)) return cell;
        }
        return first ?? site;
    }

    internal static long HomeOf(WorldState world, BuildWork work) =>
        work.Kind == BuildKind.Workshop && world.FindNpc(new NpcId(work.Owner)) is { Household: { } h } ? h.Value : work.Household;

    /// <summary>Quem sai da obra com a carga a leva para a despensa de casa (ou a segura, sem casa).</summary>
    private static void KeepLoad(WorldState world, Npc npc, ResourceType resource)
    {
        if (npc.Household is not { } h || world.FindHousehold(h) is not { } home) return;
        long units = LivingWorld.Simulation.Invention.Hands.TakeBack(world, npc, resource.Id); // #1228: a que ficou pousada em casa também
        if (units <= 0) return;
        home.Deposit(resource, units);
        world.RecordResourceProduced(resource, units); // AD-195: o que era da obra volta à despensa
    }

    /// <summary>Obra pronta ou abandonada: quem estava com carga dela a leva para casa.</summary>
    public static void Release(WorldState world, BuildWork work)
    {
        var resource = new ResourceType(work.MaterialResource);
        foreach (var trip in work.Hauls)
            if (trip.Stage == 1 && world.FindNpc(new NpcId(trip.Npc)) is { IsAlive: true } npc) KeepLoad(world, npc, resource);
        work.Hauls.Clear();
    }

    private static void Resume(TickContext ctx, BuildWork work)
    {
        if (!work.MaterialShort) return;
        work.MaterialShort = false;
        WorkEvents.Log(ctx, WorldEventKind.WorkResumed, work.Id, work.City, BuildWorks.TypeOf(work), work.X, work.Y, "0|material",
            cause: work.StartEventId);
    }

    private static long CeilDiv(long a, long b) => (a + b - 1) / b;
}
