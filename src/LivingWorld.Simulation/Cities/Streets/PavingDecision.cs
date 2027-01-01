using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Streets;

/// <summary>Quem decide e paga o calçamento (AD-176), uma vez por mês e por cidade que sabe calçar (tecnologia de
/// <see cref="PavingTechnique.Category"/> adotada): o trecho de terra batida mais passado da cidade vira obra quando o tempo que
/// ele poupa a quem passa, no horizonte de <see cref="StreetRules.PaybackYears"/>, paga a mão de obra (material tirado do rio ou
/// do terreno pedregoso e trazido pela rota). Paga quem mora de frente (as casas cuja soleira dá no trecho), se puderem; senão
/// o tesouro da cidade (a <i>pavage</i>). Calçamento gasto abaixo de <see cref="StreetRules.RepairBelowPm"/> pede conserto pela
/// mesma regra; sem quem pague, ele se gasta até acabar.</summary>
internal static class PavingDecision
{
    internal static void Monthly(WorldState world, TickContext ctx)
    {
        var ground = world.Ground!;
        if (world.Technologies.Count == 0) return;
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
        {
            if (ground.Works.Any(w => w.City == city.Id.Value)) continue; // uma obra por cidade por vez
            var best = PavingTechnique.BestSurface(world, city.Id);
            if (best == GroundSurface.None) continue;
            TryRepair(world, ctx, city, best);
            if (ground.Works.Any(w => w.City == city.Id.Value)) continue;
            TryPave(world, ctx, city, best);
        }
    }

    /// <summary>Células da cidade: dentro do limite crescido dela.</summary>
    private static LivingWorld.Domain.Cities.Spatial.CityBounds BoundsOf(WorldState world, City city) =>
        CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;

    private static void TryRepair(WorldState world, TickContext ctx, City city, GroundSurface best)
    {
        var ground = world.Ground!;
        var rules = world.StreetRules;
        var bounds = BoundsOf(world, city);
        var cells = new List<int>();
        for (int i = 0; i < ground.Count && cells.Count < rules.MaxCellsPerWork; i++)
        {
            if (ground.PavingAt(i) == GroundSurface.None || ground.ConditionAt(i) >= rules.RepairBelowPm) continue;
            if (rules.Crossing is not null && BridgeDecision.OnWater(StreetRoutes.StateOf(world), ground, i)) continue; // #184: a ponte tem o conserto dela
            if (!bounds.Contains(ground.CellOf(i))) continue;
            cells.Add(i);
        }
        if (cells.Count == 0) return;
        var surface = ground.PavingAt(cells[0]);
        cells.RemoveAll(c => ground.PavingAt(c) != surface);
        if (rules.Crafts is not null && best > surface && Better(world, ctx, city, cells, surface, best)) return; // #218
        var material = MaterialFor(world, city, surface, cells.Count);
        if (material is null) return;
        long hours = 0;
        foreach (int c in cells)
        {
            long full = HoursFor(world, ground.CellOf(c), surface, material.Value.Source);
            if (full < 0) return;
            hours += Math.Max(1, full * (1000 - ground.ConditionAt(c)) / 1000);
        }
        // conserto repõe só a parte gasta do material
        int worn = cells.Sum(c => 1000 - ground.ConditionAt(c));
        var part = material.Value with { Units = (material.Value.Units * worn + cells.Count * 1000 - 1) / Math.Max(1, cells.Count * 1000) };
        Open(world, ctx, city, surface, cells, hours, repair: true, part);
    }

    /// <summary>#218: a rua gasta refeita com a técnica melhor que a cidade aprendeu, se as horas que ela poupa a quem passa pagam a obra.</summary>
    private static bool Better(WorldState world, TickContext ctx, City city, List<int> cells, GroundSurface now, GroundSurface best)
    {
        var rules = world.StreetRules;
        if (MaterialFor(world, city, best, cells.Count) is not { } material) return false;
        var state = StreetRoutes.StateOf(world);
        double gain = StreetRoutes.FactorOf(rules, now) - StreetRoutes.FactorOf(rules, best), saved = 0;
        long hours = 0;
        foreach (int c in cells)
        {
            long h = HoursFor(world, world.Ground!.CellOf(c), best, material.Source);
            if (h < 0) return false;
            hours += h;
            saved += world.Ground.PassesAt(c) * 12.0 * state.Base * state.Terrain[c] * gain;
        }
        long dayWage = DayWage(world);
        if (saved * rules.PaybackYears * dayWage / Math.Max(1, rules.CrewHoursPerDay) < CostOf(hours, dayWage, rules) + material.Units * material.Price) return false;
        int before = world.Ground!.Works.Count;
        Open(world, ctx, city, best, cells, hours, repair: false, material);
        return world.Ground.Works.Count > before;
    }

    private static void TryPave(WorldState world, TickContext ctx, City city, GroundSurface best)
    {
        var ground = world.Ground!;
        var rules = world.StreetRules;
        var bounds = BoundsOf(world, city);
        var candidates = new List<(int Index, int Passes)>();
        for (int i = 0; i < ground.Count; i++)
        {
            if (ground.SurfaceAt(i) != GroundSurface.Dirt || ground.PavingAt(i) != GroundSurface.None) continue;
            int passes = ground.PassesAt(i);
            if (passes <= 0 || !bounds.Contains(ground.CellOf(i))) continue;
            candidates.Add((i, passes));
        }
        if (candidates.Count == 0) return;
        candidates.Sort((a, b) => a.Passes != b.Passes ? b.Passes.CompareTo(a.Passes) : a.Index.CompareTo(b.Index));
        var chosen = candidates.Take(rules.MaxCellsPerWork).ToList();

        // pedra se a técnica e o terreno dão, senão cascalho; sem fonte de material ao alcance, não calça
        var surface = best;
        var material = MaterialFor(world, city, surface, chosen.Count);
        if (material is null && surface == GroundSurface.Stone)
        {
            surface = GroundSurface.Gravel;
            material = MaterialFor(world, city, surface, chosen.Count);
        }
        if (material is null) return;
        long hours = 0;
        double hoursSavedPerYear = 0;
        var state = StreetRoutes.StateOf(world);
        double gain = StreetRoutes.FactorOf(rules, GroundSurface.Dirt) - StreetRoutes.FactorOf(rules, surface)
            + LivingWorld.Simulation.Invention.Transport.PavingGain(world, city.Id, surface); // #179: a carga também anda mais depressa
        foreach (var (index, passes) in chosen)
        {
            long h = HoursFor(world, ground.CellOf(index), surface, material.Value.Source);
            if (h < 0) return;
            hours += h;
            hoursSavedPerYear += passes * 12.0 * state.Base * state.Terrain[index]
                * (gain + StreetRoutes.FactorOf(rules, GroundSurface.Dirt) * MireOf(world, city, passes)); // #244: a lama e o trilho que o calçamento tira
        }
        long dayWage = DayWage(world);
        long cost = CostOf(hours, dayWage, rules) + material.Value.Units * material.Value.Price;
        double hourValue = (double)dayWage / Math.Max(1, rules.CrewHoursPerDay);
        if (hoursSavedPerYear * rules.PaybackYears * hourValue < cost) return; // o tempo poupado não paga a obra
        Open(world, ctx, city, surface, chosen.Select(c => c.Index).ToList(), hours, repair: false, material.Value,
            worthPm: rules.PavingNeed is null ? null : (int)Math.Min(rules.OfferMaxPm, hoursSavedPerYear * rules.PaybackYears * hourValue * 1000 / Math.Max(1, cost)));
    }

    /// <summary>#244: quanto a lama e o trilho do tráfego alongam o passo na terra batida daqui, ao longo do ano (0 = chão seco e firme): a lama
    /// medida na cidade e o trilho que as passagens do mês abrem. O calçamento tira os dois.</summary>
    internal static double MireOf(WorldState world, City city, int passes)
    {
        if (world.StreetRules.PavingNeed is not { } need) return 0;
        double mud = need.Mud && world.Ground!.MudPm is { } known ? known.GetValueOrDefault(city.Id.Value.ToString("N")) / 1000.0 : 0;
        return mud + Math.Min(need.RutMax, need.RutPerPasses * passes / Math.Max(1, need.RutPasses));
    }

    /// <summary>#244: todo mês, a lama de agora (o mesmo fator que alonga a viagem) entra na média do ano de cada cidade.</summary>
    internal static void MeasureMud(WorldState world)
    {
        if (world.StreetRules.PavingNeed is not { Mud: true } || !world.WeatherOn) return;
        foreach (var city in world.ActiveCities())
        {
            if (LivingWorld.Simulation.Climate.WeatherNow.RowAt(world, city.Location) is not { } row) continue;
            int now = (int)Math.Round((LivingWorld.Simulation.Climate.WeatherNow.MudFactor(world.ClimateRules.Weather!, row) - 1) * 1000);
            var known = world.Ground!.MudPm ??= [];
            string key = city.Id.Value.ToString("N");
            int months = Math.Max(1, world.Calendar.MonthsPerYear);
            known[key] = known.TryGetValue(key, out int before) ? (before * (months - 1) + now) / months : now;
        }
    }

    /// <summary>AD-184: abre o trecho de teste da técnica de calçar numa célula (cascalho, o tesouro paga a turma). AD-192 (08d 183): o
    /// cascalho vem do leito pela rota, como na obra de verdade (as idas carregadas somam às horas de tentativa); sem fonte ao alcance,
    /// não abre (falso).</summary>
    internal static bool OpenPrototype(WorldState world, TickContext ctx, City city, int cell, long hours, string trial)
    {
        var ground = world.Ground!;
        var at = ground.CellOf(cell);
        if (world.StreetRules.PrototypeHaulsMaterial)
        {
            long withLay = HoursFor(world, at, GroundSurface.Gravel);
            if (withLay < 0) return false;
            hours += Math.Max(0, withLay - LayHours(world.StreetRules, GroundSurface.Gravel)); // assentar é a própria tentativa
        }
        var work = new PavingWork
        {
            Id = ground.NextWorkId++,
            City = city.Id.Value,
            Surface = GroundSurface.Gravel,
            Cells = [cell],
            HoursTotal = hours,
            HoursLeft = hours,
            StartTick = ctx.CurrentTick,
            LastProgressTick = ctx.CurrentTick,
            Prototype = trial,
            WorthPm = world.StreetRules.PavingNeed is null ? null : world.StreetRules.OfferMaxPm, // #244: uma célula só; sem oferta que suba ninguém testava
        };
        ground.Works.Add(work);
        work.StartEventId = ctx.LogEvent(WorldEventKind.StreetWorkStarted,
            $"{work.Id}|{city.Id.Value}|{work.Surface}|0|1|{hours}|tesouro|{at.X}|{at.Y}|prototipo", sourceSystem: StreetGroundSystem.SystemName);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
        return true;
    }

    internal static long CostOf(long hours, long dayWage, StreetRules rules) =>
        (hours + rules.CrewHoursPerDay - 1) / Math.Max(1, rules.CrewHoursPerDay) * dayWage;

    /// <summary>Jornal de um dia de diarista: a mediana do salário mensal dos ofícios do cenário pelos dias do mês.</summary>
    internal static long DayWage(WorldState world)
    {
        var table = world.EconomyRules.WageByProfession;
        if (!ReferenceEquals(_median.Table, table))
        {
            var wages = table.Values.OrderBy(v => v).ToList();
            _median = (table, wages.Count == 0 ? 0 : wages[wages.Count / 2]);
        }
        return Math.Max(1, _median.Wage / Math.Max(1, world.Calendar.DaysPerMonth));
    }

    // a mediana da última tabela (quem a muda troca a tabela inteira): a obra a pede duas vezes por candidato
    [ThreadStatic] private static (IReadOnlyDictionary<int, long>? Table, long Wage) _median;

    /// <summary>De onde vem o material (AD-176): a pedra, de um mercado que a vende (o recurso da economia, comprado e trazido pela
    /// rota), se o mundo tem esse recurso; senão, como o cascalho, do chão (fonte achada célula a célula). Nulo: não há pedra à
    /// venda bastante quando a economia tem pedra.</summary>
    internal readonly record struct Material(LivingWorld.Domain.Economy.Workplace? Source, long Units, long Price);

    internal static Material? MaterialFor(WorldState world, City city, GroundSurface surface, int cells)
    {
        var rules = world.StreetRules;
        int gravel = GravelResource(world);
        if (surface != GroundSurface.Stone && gravel == 0) return new Material(null, 0, 0);
        var stone = new ResourceType(surface == GroundSurface.Stone ? rules.StoneResourceId : gravel);
        long units = (long)cells * rules.StoneUnitsPerCell;
        // #176: o que a turma tira do leito ou da rocha também tem conta (sem preço); sem a regra, 0 como antes
        var fromGround = new Material(null, gravel > 0 ? units : 0, 0);
        bool economyHasStone = world.Workplaces.Any(w => w.Prices.ContainsKey(stone));
        if (!economyHasStone) return fromGround;
        return Seller(world, city, stone, units) ?? (surface == GroundSurface.Stone ? null : fromGround); // sem cascalho à venda, o do leito
    }

    /// <summary>A banca mais perto, pela rota, que vende <paramref name="units"/> do recurso; nulo sem nenhuma.</summary>
    internal static Material? Seller(WorldState world, City city, ResourceType stone, long units)
    {
        LivingWorld.Domain.Economy.Workplace? best = null;
        double bestCost = double.MaxValue;
        foreach (var market in world.Workplaces.OrderBy(w => w.Id.Value))
        {
            if (market.Stock.GetValueOrDefault(stone) < units || !market.Prices.TryGetValue(stone, out long price) || price <= 0) continue;
            double cost = StreetRoutes.CostOf(world, market.Location, city.Location).Cost;
            if (cost < bestCost) { bestCost = cost; best = market; }
        }
        return best is null ? null : new Material(best, units, best.Prices[stone]);
    }

    /// <summary>#176: o cascalho como recurso da economia (<see cref="LivingWorld.Domain.Invention.CargoRules.GravelResourceId"/>); 0 sem a regra.</summary>
    private static int GravelResource(WorldState world) => world.InventionOn ? world.InventionRules!.Cargo?.GravelResourceId ?? 0 : 0;

    /// <summary>Horas de trabalho de uma célula: assentar mais buscar o material (ida e volta pela rota, <see cref="StreetRules.LoadsPerCell"/>
    /// viagens) no mercado que o vendeu ou na fonte mais perto — água (cascalho do leito) ou terreno pedregoso (pedra). -1 sem fonte.</summary>
    internal static long HoursFor(WorldState world, CellCoord cell, GroundSurface surface, LivingWorld.Domain.Economy.Workplace? from = null)
    {
        var rules = world.StreetRules;
        // #637 (AD-411): o cascalho vem do leito do riacho, que agora é raro e corre na mata da borda: o alcance vai a 100 células (150 m)
        var source = from?.Location ?? NearestSource(world, cell, surface, radius: surface == GroundSurface.Stone ? 40 : 100);
        if (source is not { } s) return -1;
        // AD-179 (item 175): a ida carregada (fonte → trecho) é mais lenta; a volta, de mãos vazias
        double haul = StreetRoutes.CostOf(world, s, cell).Cost * LivingWorld.Simulation.Emergence.Mobility.LoadFactorOfKg(rules, rules.SiteLoadKg)
            + StreetRoutes.CostOf(world, cell, s).Cost;
        return LayHours(rules, surface) + (long)Math.Ceiling(haul * rules.LoadsPerCell);
    }

    /// <summary>Horas de assentar uma célula: pela área dela (#244), ou o número por célula da AD-176 sem a regra.</summary>
    internal static long LayHours(StreetRules rules, GroundSurface surface)
    {
        if (rules.PavingNeed is not { } need) return surface == GroundSurface.Stone ? rules.StoneHoursPerCell : rules.GravelHoursPerCell;
        double perM2 = surface == GroundSurface.Stone ? need.StoneHoursPerM2 : need.GravelHoursPerM2;
        return Math.Max(1, (long)Math.Round(perM2 * WorldScale.CellMeters * WorldScale.CellMeters));
    }

    private static CellCoord? NearestSource(WorldState world, CellCoord cell, GroundSurface surface, int radius)
    {
        var map = world.Map;
        if (surface != GroundSurface.Stone) // a água é rara: o índice dela, não o anel célula a célula
        {
            var near = LivingWorld.Simulation.Economy.Supply.WaterIndex.Within(map, cell, radius);
            return near.Count > 0 ? near[0].Cell : null;
        }
        int stone = world.StreetRules.StoneTerrainId;
        for (int r = 0; r <= radius; r++)
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                    var at = new CellCoord(cell.X + dx, cell.Y + dy);
                    if (!map.TryGetCell(at, out var found)) continue;
                    if (surface == GroundSurface.Stone ? found.Terrain.Id == stone : found.HasWater) return at;
                }
        return null;
    }

    /// <summary>Abre a obra: as casas de frente pagam se todas podem a parte delas; senão o tesouro, se pode; senão não abre.</summary>
    internal static bool Open(WorldState world, TickContext ctx, City city, GroundSurface surface, List<int> cells, long hours, bool repair,
        Material material, int? materialResource = null, bool bridge = false, int? worthPm = null)
    {
        var rules = world.StreetRules;
        long stoneMoney = material.Units * material.Price;
        long cost = CostOf(hours, DayWage(world), rules) + stoneMoney;
        var frontage = FrontageHouseholds(world, cells);
        List<long> payers = [];
        if (frontage.Count > 0 && frontage.All(h => MeansOf(world, h) >= cost / frontage.Count + 1)) payers = frontage;
        else if (city.Treasury.Amount < cost) return false;
        if (material.Source is { } quarry && material.Units > 0)
        {
            // a pedra é comprada já: sai do estoque do mercado (consumida) e o dinheiro vai ao caixa dele
            if (!PayFrom(world, ctx, city, payers, stoneMoney)) return false;
            var stone = new ResourceType(materialResource ?? (surface == GroundSurface.Stone ? rules.StoneResourceId : GravelResource(world)));
            quarry.Withdraw(stone, material.Units);
            world.RecordResourceConsumed(stone, material.Units);
            quarry.CreditTreasury(new Money(stoneMoney));
        }
        if (material.Source is null && material.Units > 0)
        {
            var raw = new ResourceType(surface == GroundSurface.Stone ? rules.StoneResourceId : GravelResource(world));
            world.RecordResourceProduced(raw, material.Units);
            world.RecordResourceConsumed(raw, material.Units);
        }
        var ground = world.Ground!;
        var work = new PavingWork
        {
            Id = ground.NextWorkId++,
            City = city.Id.Value,
            Surface = surface,
            Repair = repair,
            Cells = cells,
            HoursTotal = hours,
            HoursLeft = hours,
            StartTick = ctx.CurrentTick,
            LastProgressTick = ctx.CurrentTick,
            Payers = payers,
            Paid = stoneMoney,
            WorthPm = worthPm,
            Bridge = bridge ? true : null,
        };
        ground.Works.Add(work);
        work.StartEventId = ctx.LogEvent(WorldEventKind.StreetWorkStarted,
            $"{work.Id}|{city.Id.Value}|{surface}|{(repair ? 1 : 0)}|{cells.Count}|{hours}|{(payers.Count == 0 ? "tesouro" : "frente")}|{ground.CellOf(cells[0]).X}|{ground.CellOf(cells[0]).Y}{(bridge ? "|ponte" : "")}",
            sourceSystem: StreetGroundSystem.SystemName);
        return true;
    }

    /// <summary>Debita <paramref name="amount"/> de quem paga a obra (tesouro ou casas de frente em partes iguais); falso sem mexer em
    /// nada se alguém não tem.</summary>
    internal static bool PayFrom(WorldState world, TickContext ctx, City city, List<long> payers, long amount, long? orderer = null)
    {
        if (amount <= 0) return true;
        if (payers.Count == 0)
        {
            if (city.Treasury.Amount < amount || !city.TryDebitTreasury(new Money(amount)).IsSuccess) return false;
            world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: 0, spending: amount);
            return true;
        }
        long share = (amount + payers.Count - 1) / payers.Count;
        foreach (long payer in payers)
            if (MeansOf(world, payer, orderer) < share) return false;
        long paid = 0;
        foreach (long payer in payers)
        {
            long left = Math.Min(share, amount - paid);
            var home = world.FindHousehold(new HouseholdId(payer))!;
            foreach (var member in home.Members.OrderBy(m => m.Value))
            {
                if (left <= 0) break;
                if (world.FindNpc(member) is not { IsAlive: true, Service: null } npc || npc.Wallet.Amount <= 0 || !Spends(npc, orderer)) continue; // #192: a soldada do criado é dele
                long take = Math.Min(left, npc.Wallet.Amount);
                if (!npc.TryDebitWallet(new Money(take)).IsSuccess) continue;
                left -= take;
                paid += take;
            }
        }
        return true;
    }

    /// <summary>Casas cuja soleira dá numa das células (ou ao lado): quem mora de frente para o trecho.</summary>
    internal static List<long> FrontageHouseholds(WorldState world, List<int> cells)
    {
        var state = StreetRoutes.StateOf(world);
        var near = new HashSet<int>();
        foreach (int c in cells)
        {
            near.Add(c);
            int x = c % state.W, y = c / state.W;
            if (x > 0) near.Add(c - 1);
            if (x + 1 < state.W) near.Add(c + 1);
            if (y > 0) near.Add(c - state.W);
            if (y + 1 < state.H) near.Add(c + state.W);
        }
        var buildings = new HashSet<long>();
        for (int k = 1; k < state.Door.Length; k++)
            if (state.Door[k] >= 0 && near.Contains(state.Door[k])) buildings.Add(state.OwnerId[k]);
        return world.Households
            .Where(h => !h.IsEmpty && h.Dwelling is { } d && buildings.Contains(d.Value))
            .Select(h => h.Id.Value).OrderBy(id => id).ToList();
    }

    /// <summary>A casa gasta por conta própria, sem encomenda de ninguém: a carteira de quem um jogador conduz fica de fora.</summary>
    internal const long NobodyOrdered = -1;

    /// <summary>#923: numa obra encomendada por <paramref name="orderer"/>, o dinheiro de quem um jogador conduz só entra se foi ele que a encomendou; nulo: todas as carteiras.</summary>
    private static bool Spends(Npc npc, long? orderer) => orderer is null || npc.ControllerId is null || npc.Id.Value == orderer;

    internal static long MeansOf(WorldState world, long household, long? orderer = null)
    {
        if (world.FindHousehold(new HouseholdId(household)) is not { } home) return 0;
        long sum = 0;
        var members = home.Members; // por índice: a conta roda a cada pergunta pela fonte de água, e o enumerador da interface aloca
        for (int i = 0; i < members.Count; i++)
            if (world.FindNpc(members[i]) is { IsAlive: true, Service: null } npc && Spends(npc, orderer)) sum += npc.Wallet.Amount;
        return sum;
    }
}
