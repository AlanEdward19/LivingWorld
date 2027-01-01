using System.Runtime.CompilerServices;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Economy.Supply;

/// <summary>Água de beber da natureza (AD-135), <c>Daily</c>: a casa a até <c>MaxWalkTicks</c> de caminhada de um rio, lago ou
/// fonte (célula com <see cref="MapCell.HasWater"/>) enche a despensa de água dali, sem mercado e sem pagar. Antes a água só
/// existia como mercadoria, e quem morava longe do mercado morria de sede ao lado de um rio. A água entra como produzida
/// (a conservação fecha) e é consumida por <c>Eat</c>; com a despensa cheia, a decisão de abastecimento não manda ninguém
/// comprar água. Uma passada por casa por dia; a distância até a água é calculada uma vez por célula do mapa.</summary>
[LivingCapability("NATURAL_WATER", Consumers = ["behavior.eat", "behavior.provisioning"])]
public sealed class NaturalWaterSystem : ISimulationSystem
{
    public const string SystemName = "natural-water";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    private static readonly ConditionalWeakTable<WorldMap, Dictionary<CellCoord, long>> WalkTicks = new();

    public void Tick(WorldState world, TickContext ctx)
    {
        var rules = world.NaturalWaterRules;
        if (!rules.Enabled || !world.EconomyRules.Enabled) return;
        // AD-185: com a ida de verdade, a despensa só enche com o que alguém trouxe (WaterFetch); aqui só se limpa o razão das idas
        if (WaterFetch.On(world)) { WaterFetch.Prune(world); return; }

        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        foreach (var household in world.Households.OrderBy(h => h.Id.Value))
        {
            if (household.IsEmpty || WalkToWater(world, household.Location, rules.SearchRadiusCells) > rules.MaxWalkTicks)
                continue;
            long missing = household.Members.Count * (long)rules.DaysOfSupply - household.Stock.GetValueOrDefault(water);
            if (missing <= 0) continue;
            // AD-180: na seca o riacho e a fonte minguam; a casa leva só o que corre (o resto, no poço pago ou no mercado)
            double flow = LivingWorld.Simulation.Climate.WeatherNow.SpringYield(world, household.Location);
            if (flow < 1) missing = Math.Min(missing, (long)Math.Floor(household.Members.Count * flow) + 1);
            household.Deposit(water, missing);
            world.RecordResourceProduced(water, missing);
        }
    }

    private sealed class RoutedWalk
    {
        public (long, int, bool) Stamp;
        public readonly Dictionary<(CellCoord, int), (CellCoord Cell, long Ticks)> ByHome = [];
    }

    private static readonly ConditionalWeakTable<WorldState, RoutedWalk> RoutedWalks = new();


    /// <summary>AD-176: horas pela rota real (rede de caminhos, prédios no caminho) até a água mais próxima no raio; sem a rua de
    /// verdade, a reta de antes. Memo por casa, refeito quando a rede ou os obstáculos mudam.</summary>
    public static long WalkToWater(WorldState world, CellCoord home, int radius) =>
        !world.StreetsOn ? WalkToWater(world.Map, home, radius) : NearestWater(world, home, radius)?.Ticks ?? long.MaxValue;

    /// <summary>AD-185: a célula d'água mais perto em linha reta no raio (empate: a de menor linha, depois coluna) e as horas a pé até
    /// ela pela rota real; nulo se não há. Memo por (célula, raio), refeito quando as rotas mudam: função pura do mundo.</summary>
    public static (CellCoord Cell, long Ticks)? NearestWater(WorldState world, CellCoord home, int radius)
    {
        var map = world.Map;
        if (!world.StreetsOn)
        {
            (CellCoord, long)? straight = null;
            foreach (var (_, cell) in WaterIndex.Within(map, home, radius))
            {
                long t = TravelTicksCache.Between(map, home, cell);
                if (straight is not { } s || t < s.Item2) straight = (cell, t);
            }
            return straight;
        }
        var memo = RoutedWalks.GetOrCreateValue(world);
        var stamp = LivingWorld.Simulation.Cities.Streets.StreetRoutes.Stamp(world);
        if (memo.Stamp != stamp) { memo.ByHome.Clear(); memo.Stamp = stamp; }
        if (memo.ByHome.TryGetValue((home, radius), out var known)) return known.Ticks == long.MaxValue ? null : known;
        var candidates = WaterIndex.Within(map, home, radius);
        // AD-185: a água que se conhece é a mais perto em linha reta (o rio que se vê); a rota até ela dá as horas. Uma rota por casa
        // em vez de uma por célula d'água do raio (a busca pela rota mais curta entre todas custava metade do roteamento do mundo).
        (CellCoord Cell, long Ticks) best = (home, long.MaxValue);
        if (candidates.Count > 0)
        {
            var source = OpenSource(world, home, candidates);
            best = (source, LivingWorld.Simulation.Cities.Streets.StreetRoutes.Ticks(world, home, source));
        }
        memo.ByHome[(home, radius)] = best;
        return best.Ticks == long.MaxValue ? null : best;
    }

    /// <summary>#674 (AD-428): a poça dentro do quintal cercado de outra casa não é fonte de ninguém de fora: vale a primeira que não é; se todas são, a mais perto.</summary>
    private static CellCoord OpenSource(WorldState world, CellCoord home, List<(int D2, CellCoord Cell)> candidates)
    {
        foreach (var (_, cell) in candidates)
            if (LivingWorld.Simulation.Cities.Streets.StreetRoutes.YardOwnerAt(world, cell) is not { } owner
                || LivingWorld.Simulation.Players.PlayerGround.BuildingIdAt(world, home) == owner) return cell;
        return candidates[0].Cell;
    }

    /// <summary>Horas de caminhada da célula até a água mais próxima no raio; <see cref="long.MaxValue"/> se não houver.</summary>
    public static long WalkToWater(WorldMap map, CellCoord home, int radius)
    {
        var memo = WalkTicks.GetValue(map, _ => new Dictionary<CellCoord, long>());
        lock (memo)
            if (memo.TryGetValue(home, out long known)) return known;

        long best = long.MaxValue;
        foreach (var (_, cell) in WaterIndex.Within(map, home, radius))
            best = Math.Min(best, TravelTicksCache.Between(map, home, cell));

        lock (memo)
            memo[home] = best;
        return best;
    }
}

/// <summary>#637 (AD-411): as células com água do mapa, por pedaço de <see cref="Chunk"/> células (a água do mapa não muda). Com a água rara
/// (riacho e nascentes), a busca da água mais perto num raio de dezenas de células olha só os pedaços do raio, não cada célula do quadrado.</summary>
internal static class WaterIndex
{
    private const int Chunk = 16;

    /// <summary>A pressa: na busca sem rua (a hora a pé pelo mapa, uma rota por célula d'água) só as mais perto em linha reta contam.</summary>
    public const int NearestConsidered = 8;

    private static readonly ConditionalWeakTable<WorldMap, Dictionary<(int, int), List<CellCoord>>> ByMap = new();

    /// <summary>As células com água no quadrado de raio <paramref name="radius"/> em volta de <paramref name="home"/>, da mais perto em linha
    /// reta para a mais longe (empate: menor linha, depois coluna), no máximo <see cref="NearestConsidered"/>.</summary>
    public static List<(int D2, CellCoord Cell)> Within(WorldMap map, CellCoord home, int radius)
    {
        var chunks = ByMap.GetValue(map, Build);
        // as mais perto guardadas em ordem enquanto se olha (o riacho tem centenas de células no raio: nada de lista de todas)
        var found = new List<(int D2, CellCoord Cell)>(NearestConsidered + 1);
        for (int cy = FloorDiv(home.Y - radius, Chunk); cy <= FloorDiv(home.Y + radius, Chunk); cy++)
            for (int cx = FloorDiv(home.X - radius, Chunk); cx <= FloorDiv(home.X + radius, Chunk); cx++)
            {
                if (!chunks.TryGetValue((cx, cy), out var cells)) continue;
                foreach (var cell in cells)
                {
                    int dx = cell.X - home.X, dy = cell.Y - home.Y;
                    if (Math.Abs(dx) > radius || Math.Abs(dy) > radius) continue;
                    var entry = (dx * dx + dy * dy, cell);
                    if (found.Count == NearestConsidered && !Before(entry, found[^1])) continue;
                    int at = found.Count;
                    while (at > 0 && Before(entry, found[at - 1])) at--;
                    found.Insert(at, entry);
                    if (found.Count > NearestConsidered) found.RemoveAt(NearestConsidered);
                }
            }
        return found;
    }

    /// <summary>A ordem da busca: menor distância², depois menor linha, depois menor coluna.</summary>
    private static bool Before((int D2, CellCoord Cell) a, (int D2, CellCoord Cell) b) =>
        a.D2 != b.D2 ? a.D2 < b.D2 : a.Cell.Y != b.Cell.Y ? a.Cell.Y < b.Cell.Y : a.Cell.X < b.Cell.X;

    private static Dictionary<(int, int), List<CellCoord>> Build(WorldMap map)
    {
        var chunks = new Dictionary<(int, int), List<CellCoord>>();
        foreach (var cell in map.Cells)
        {
            if (!map.IsFresh(cell)) continue;
            var key = (FloorDiv(cell.Coord.X, Chunk), FloorDiv(cell.Coord.Y, Chunk));
            if (!chunks.TryGetValue(key, out var list)) chunks[key] = list = [];
            list.Add(cell.Coord);
        }
        return chunks;
    }

    private static int FloorDiv(int a, int b) => a >= 0 ? a / b : (a - b + 1) / b;
}
