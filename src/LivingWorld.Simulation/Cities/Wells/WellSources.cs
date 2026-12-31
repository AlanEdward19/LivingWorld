using System.Runtime.CompilerServices;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;

namespace LivingWorld.Simulation.Cities.Wells;

/// <summary>De onde a casa tira água: a célula, as horas de ida pela rota (sem arredondar), o poço (nulo = a natureza) e se é o do
/// próprio quintal (sem viagem).</summary>
internal readonly record struct WaterSource(CellCoord Cell, double Hours, long Ticks, Well? Well, bool Own);

/// <summary>#194: o poço como fonte de água. Quem busca escolhe a mais barata entre a água da natureza e os poços de que pode tirar: a ida e
/// a volta pela rota, no valor da hora do lugar, mais o que o dono cobra. Função pura do mundo; a escolha de cada célula fica num memo
/// refeito quando a rota muda ou um poço nasce, some, seca ou muda de regra.</summary>
internal static class WellSources
{
    /// <summary>Poços comparados pela rota: os mais perto em linha reta.</summary>
    private const int Considered = 4;

    private sealed class Memo
    {
        public (long, int, bool) Stamp;
        public long Version = -1;
        public GroundLedger? Ground;
        public readonly Dictionary<(CellCoord, long, bool), WaterSource?> Best = [];
        public readonly Dictionary<CellCoord, Well> ByCell = [];
        public readonly Dictionary<long, Well> ByBuilding = [];
        /// <summary>O cântaro mais caro de cada cidade onde alguém cobra.</summary>
        public readonly Dictionary<Guid, long> TopPrice = [];
    }

    private static readonly ConditionalWeakTable<WorldState, Memo> Memos = new();

    public static bool Any(WorldState world) => world.Ground?.Wells is { Count: > 0 };

    /// <summary>Muda quando o que se sabe dos poços muda: o carimbo dos caches que leem a fonte da casa.</summary>
    public static long Version(WorldState world) => world.Ground?.Wells is { Count: > 0 } ? world.Ground.WellVersion : -1;

    /// <summary>Um poço nasceu, sumiu, secou, encheu ou mudou de regra.</summary>
    public static void Changed(WorldState world)
    {
        world.Ground!.WellVersion++;
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }

    /// <summary>#1338: a casa saiu do mundo (queimou vazia, caiu, a obra foi largada) e o lote voltou a ser da cidade: o poço do quintal dela passa a ser de
    /// todos, e a cidade o mantém se vale. Sem isto ele ficava preso a uma casa que não existe, e ninguém o consertava nunca mais.</summary>
    internal static void HouseGone(WorldState world, long building)
    {
        if (world.Ground?.Wells is not { } wells) return;
        bool changed = false;
        foreach (var well in wells)
        {
            if (well.Building != building) continue;
            (well.Building, well.Access, well.Price) = (-1, WellAccess.Free, 0);
            changed = true;
        }
        if (changed) Changed(world);
    }

    private static Memo Of(WorldState world)
    {
        var memo = Memos.GetOrCreateValue(world);
        var ground = world.Ground!;
        var stamp = StreetRoutes.Stamp(world);
        if (memo.Stamp == stamp && memo.Version == ground.WellVersion && ReferenceEquals(memo.Ground, ground)) return memo;
        (memo.Stamp, memo.Version, memo.Ground) = (stamp, ground.WellVersion, ground);
        memo.Best.Clear();
        memo.ByCell.Clear();
        memo.ByBuilding.Clear();
        memo.TopPrice.Clear();
        foreach (var well in ground.Wells!)
        {
            memo.ByCell.TryAdd(well.Cell, well);
            if (!well.IsPublic) memo.ByBuilding.TryAdd(well.Building, well);
            if (well.Access == WellAccess.Paid) memo.TopPrice[well.City] = Math.Max(well.Price, memo.TopPrice.GetValueOrDefault(well.City));
        }
        return memo;
    }

    /// <summary>O poço naquela célula, com ou sem água; nulo se não há.</summary>
    public static Well? At(WorldState world, CellCoord cell) =>
        Any(world) ? Of(world).ByCell.GetValueOrDefault(cell) : null;

    /// <summary>O poço do quintal daquela casa.</summary>
    public static Well? OfBuilding(WorldState world, long building) =>
        Any(world) ? Of(world).ByBuilding.GetValueOrDefault(building) : null;

    /// <summary>A fonte de uma casa (a do quintal primeiro). <paramref name="pays"/>: pode pagar o cântaro de quem cobra.</summary>
    public static WaterSource? For(WorldState world, Household home, bool pays) =>
        For(world, home.Location, home.Dwelling?.Value ?? -1, pays);

    /// <summary>A casa tem com que pagar o cântaro mais caro da cidade (a conta que escolhe entre pagar e ir mais longe vem depois).</summary>
    public static bool CanPay(WorldState world, Household home)
    {
        if (!Any(world)) return false;
        long price = Of(world).TopPrice.GetValueOrDefault(home.City.Value);
        return price > 0 && PavingDecision.MeansOf(world, home.Id.Value) >= price;
    }

    /// <summary>A fonte mais barata a partir de uma célula, no alcance da regra da água (<c>RadiusCells</c>, <c>MaxWalkHours</c>).</summary>
    public static WaterSource? For(WorldState world, CellCoord from, long building, bool pays)
    {
        var memo = Of(world);
        if (building >= 0 && memo.ByBuilding.TryGetValue(building, out var own) && !own.Dry) return new(own.Cell, 0, 0, own, true);
        if (memo.Best.TryGetValue((from, building, pays), out var known)) return known;
        var rules = world.NaturalWaterRules.Fetch;
        WaterSource? best = null;
        double bestCost = double.MaxValue;
        double hourValue = HourValue(world);
        if (NaturalWaterSystem.NearestWater(world, from, rules.RadiusCells) is { } spring && spring.Ticks <= rules.MaxWalkHours)
        {
            double hours = StreetRoutes.CostOf(world, from, spring.Cell).Cost;
            best = new(spring.Cell, hours, spring.Ticks, null, false);
            bestCost = 2 * hours * hourValue;
        }
        Span<int> near = stackalloc int[Considered];
        int count = Nearest(world, from, rules.RadiusCells, pays, near);
        for (int i = 0; i < count; i++)
        {
            var well = world.Ground!.Wells![near[i]];
            long price = well.Access == WellAccess.Paid ? well.Price : 0;
            // #1466 (custo): o piso do caminho já não vence a melhor fonte, ou já passa do que se anda: a rota não é buscada
            if (StreetRoutes.CostFloor(world, from, well.Cell) is { } floor && (2 * floor * hourValue + price >= bestCost || Math.Ceiling(floor) > rules.MaxWalkHours)) continue;
            double hours = StreetRoutes.CostOf(world, from, well.Cell).Cost;
            double cost = 2 * hours * hourValue + price;
            if (cost >= bestCost) continue;
            long ticks = StreetRoutes.Ticks(world, from, well.Cell);
            if (ticks > rules.MaxWalkHours) continue;
            best = new(well.Cell, hours, ticks, well, false);
            bestCost = cost;
        }
        memo.Best[(from, building, pays)] = best;
        return best;
    }

    /// <summary>Os poços com água de que se pode tirar, dos mais perto em linha reta (empate: menor id): os índices em
    /// <paramref name="near"/>, já em ordem; devolve quantos.</summary>
    private static int Nearest(WorldState world, CellCoord from, int radius, bool pays, Span<int> near)
    {
        var wells = world.Ground!.Wells!;
        Span<int> far = stackalloc int[near.Length];
        int count = 0;
        for (int w = 0; w < wells.Count; w++)
        {
            var well = wells[w];
            if (well.Dry || well.Access == WellAccess.Private || (well.Access == WellAccess.Paid && !pays)) continue;
            int dx = well.X - from.X, dy = well.Y - from.Y;
            if (Math.Abs(dx) > radius || Math.Abs(dy) > radius) continue;
            int d2 = dx * dx + dy * dy, at = count;
            while (at > 0 && (d2 < far[at - 1] || (d2 == far[at - 1] && well.Id < wells[near[at - 1]].Id))) at--;
            if (at == near.Length) continue;
            if (count < near.Length) count++;
            for (int i = count - 1; i > at; i--) (near[i], far[i]) = (near[i - 1], far[i - 1]);
            (near[at], far[at]) = (w, d2);
        }
        return count;
    }

    /// <summary>O valor de uma hora no lugar: o jornal do dia pelas horas da jornada.</summary>
    public static double HourValue(WorldState world) =>
        PavingDecision.DayWage(world) / (double)Math.Max(1, world.StreetRules.CrewHoursPerDay);

    /// <summary>Unidades de um cântaro cheio (o vaso da casa).</summary>
    public static int TripUnits(WorldState world) =>
        Math.Max(1, world.NaturalWaterRules.Fetch.VesselMl / Math.Max(1, world.InventionRules?.UnitMlOf(world.EconomyRules.WaterResourceId) ?? 1000));

    /// <summary>Quem está no poço tira até <paramref name="want"/> unidades: sai do nível dele e, se o dono cobra e a pessoa não é da casa, ela
    /// paga o cântaro ao dono (a moeda troca de mão). Quem chegou e não pode pagar tira assim mesmo: a escolha de ir já pesou isso, e
    /// ninguém nega um cântaro a quem está com o balde na mão. O poço que não enche mais um cântaro seca até voltar a encher.</summary>
    public static long Draw(WorldState world, Npc npc, Household? home, Well well, long want)
    {
        long units = Math.Min(want, well.Level);
        if (units > 0)
        {
            well.Level -= units;
            well.Drawn += units;
            if (well is { Access: WellAccess.Paid, Price: > 0, IsPublic: false } && home?.Dwelling?.Value != well.Building
                && Owner(world, well) is { } owner && world.FindNpc(owner.Head) is { IsAlive: true } head && Charge(world, npc, home, well.Price))
            {
                head.CreditWallet(new Money(well.Price));
                well.Income += well.Price;
            }
            world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
        }
        if (!well.Dry && well.Level < TripUnits(world)) MarkDry(world, well);
        return units;
    }

    /// <summary>Sem um cântaro de água: ninguém mais vai a ele (o evento sai no passo do dia, com a causa).</summary>
    private static void MarkDry(WorldState world, Well well)
    {
        well.Dry = true;
        Changed(world);
    }

    private static bool Charge(WorldState world, Npc npc, Household? home, long price)
    {
        if (npc.Wallet.Amount >= price) return npc.TryDebitWallet(new Money(price)).IsSuccess;
        if (home is null) return false;
        foreach (var id in home.Members.OrderBy(m => m.Value))
            if (world.FindNpc(id) is { IsAlive: true } member && member.Wallet.Amount >= price && !world.IsHeld(id)) return member.TryDebitWallet(new Money(price)).IsSuccess;
        return false;
    }

    /// <summary>A casa dona do poço do quintal: a família mais antiga que mora lá; nula se ninguém mora (ou se é da cidade).</summary>
    public static Household? Owner(WorldState world, Well well)
    {
        if (well.IsPublic) return null;
        Household? owner = null;
        foreach (var home in world.Households)
            if (!home.IsEmpty && home.Dwelling?.Value == well.Building && (owner is null || home.Id.Value < owner.Id.Value)) owner = home;
        return owner;
    }
}
