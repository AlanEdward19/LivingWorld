using System.Runtime.CompilerServices;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Economy.Market;

/// <summary>Mercado mais próximo por célula de origem. A visão do tick cobre só as origens existentes
/// no início do tick (NPCs vivos e workplaces); o cálculo em si é função pura de (mapa, origem,
/// conjunto de mercados) e fica memoizado entre ticks enquanto o conjunto de mercados não muda, calculado
/// na primeira pergunta por célula (#153: antes, por toda origem do tick, a cada hora).</summary>
public sealed class MarketIndex
{
    private readonly Memo _memo;
    private readonly Workplace[] _markets;
    private readonly WorldState _world;

    private MarketIndex(Memo memo, Workplace[] markets, WorldState world)
    {
        _memo = memo;
        _markets = markets;
        _world = world;
    }

    /// <summary>#163: as bancas do mundo, em ordem de id.</summary>
    public int Count => _markets.Length;

    public Workplace this[int index] => _markets[index];

    public int IndexOf(Workplace market) => Array.IndexOf(_markets, market);

    /// <summary>Mercado mais próximo que de fato tem algo a vender (estoque e preço de pelo menos um dos
    /// <paramref name="resources"/>; estoque sem preço é só sobra de outra coisa, não é venda); ir ao mercado mais perto que está vazio não alimenta ninguém.
    /// Sem nenhum com estoque, cai no mais próximo.</summary>
    public Workplace? NearestSelling(CellCoord origin, params ResourceType[] resources)
    {
        Workplace? best = null;
        long bestTicks = long.MaxValue;
        long bestId = long.MaxValue;
        for (int m = 0; m < _markets.Length; m++)
        {
            var market = _markets[m];
            bool sells = false;
            foreach (var resource in resources)
                if (market.Stock.GetValueOrDefault(resource) > 0
                    && market.Prices.TryGetValue(resource, out var price) && price > 0) { sells = true; break; }
            if (!sells) continue;

            long ticks = TicksTo(origin, m); // AD-176: pela rota
            if (ticks < bestTicks || (ticks == bestTicks && market.Id.Value < bestId))
            {
                bestTicks = ticks;
                bestId = market.Id.Value;
                best = market;
            }
        }
        return best ?? NearestTo(origin);
    }

    /// <summary>Mesma busca de <see cref="NearestSelling(CellCoord, ResourceType[])"/> para dois recursos, sem alocar o
    /// array de parâmetros (a reposição da despensa consulta isso a cada despertar).</summary>
    public Workplace? NearestSelling(CellCoord origin, ResourceType first, ResourceType second)
    {
        var row = RowOf(origin);
        Workplace? best = null;
        long bestTicks = long.MaxValue;
        long bestId = long.MaxValue;
        for (int m = 0; m < _markets.Length; m++)
        {
            var market = _markets[m];
            // #1466 (custo): as horas já sabidas que não vencem dispensam olhar o estoque
            long ticks = row.IsEmpty ? -1 : row[m];
            if (ticks > bestTicks || (ticks == bestTicks && market.Id.Value > bestId)) continue;
            if (!Sells(market, first) && !Sells(market, second)) continue;
            if (ticks < 0) ticks = TicksTo(origin, m);
            if (ticks < bestTicks || (ticks == bestTicks && market.Id.Value < bestId))
            {
                bestTicks = ticks;
                bestId = market.Id.Value;
                best = market;
            }
        }

        return best ?? NearestTo(origin);
    }

    /// <summary>As horas a pé de uma célula à banca <paramref name="index"/>: a conta de <c>StreetRoutes.Ticks</c>. #1466 (custo): a despensa pergunta
    /// isso a cada despertar, da mesma casa às mesmas bancas; a resposta fica guardada enquanto nenhuma rota pode ter mudado, e a hora
    /// inteira que o piso e o teto do caminho já dão (<see cref="KnownTicks"/>) dispensa a busca.</summary>
    public long TicksTo(CellCoord origin, int index)
    {
        var row = RowOf(origin);
        var to = _markets[index].Location;
        if (row.IsEmpty) return LivingWorld.Simulation.Cities.Streets.StreetRoutes.Ticks(_world, origin, to);
        if (row[index] < 0) row[index] = KnownTicks(_world, origin, to) ?? LivingWorld.Simulation.Cities.Streets.StreetRoutes.Ticks(_world, origin, to);
        return row[index];
    }

    /// <summary>As horas guardadas da célula a cada banca (-1: ainda não se sabe). Vazia quando não há o que guardar: sem rua, célula fora do
    /// mapa ou o cache de rotas desligado.</summary>
    private Span<long> RowOf(CellCoord origin)
    {
        int cell = _memo.CellOf(origin);
        if (cell < 0 || !_world.StreetsOn || _world.RouteCacheOff || !ReferenceEquals(_markets, _memo.Markets)) return default;
        return _memo.TicksRow(cell, LivingWorld.Simulation.Cities.Streets.StreetRoutes.Stamp(_world));
    }

    private static bool Sells(Workplace market, ResourceType resource) =>
        market.Stock.GetValueOrDefault(resource) > 0 && market.Prices.TryGetValue(resource, out var price) && price > 0;

    public Workplace? NearestTo(CellCoord origin)
    {
        return InView(origin) ? NearestFrom(origin) : null;
    }

    /// <summary>Um mercado na própria célula, e nenhum outro mais perto: a célula é um mercado. #153: a pergunta de toda célula em que alguém conversa, respondida sem rota onde não há mercado.</summary>
    public bool IsMarketAt(CellCoord cell)
    {
        foreach (var market in _markets)
            if (market.Location == cell) return NearestFrom(cell)?.Location == cell;
        return false;
    }

    // a visão do tick: onde havia gente no começo dele, ou há um local de trabalho
    private bool InView(CellCoord origin)
    {
        if (_world.AliveNpcIndex.OccupiedAt(_world.AliveNpcIndex.MarketMark, origin)) return true;
        foreach (var workplace in _world.Workplaces)
            if (workplace.Location == origin) return true;
        return false;
    }

    /// <summary>#495: o mais perto de qualquer célula, na visão do tick ou fora dela (a casa de quem está fora, sem ninguém nela). <see cref="NearestTo"/> só responde pelas origens do tick e dava nulo
    /// para a casa vazia: a folga de quem estava no largo perdia a opção do mercado e sorteava outra coisa que em casa, e o Seu Tomás ia e voltava a cada 10 min. É a mesma função pura de (mapa, rotas,
    /// mercados) da visão, guardada no mesmo memo: a resposta não depende de quem perguntou antes.</summary>
    public Workplace? NearestFrom(CellCoord origin)
    {
        var memo = _memo;
        int i = memo.CellOf(origin);
        if (i < 0)
        {
            if (!memo.OffNearest.TryGetValue(origin, out var off)) memo.OffNearest[origin] = off = NearestMarket(_world, origin, memo.Markets);
            return off;
        }
        if (memo.Known[i] != memo.Valid)
        {
            memo.Nearest[i] = NearestMarket(_world, origin, memo.Markets);
            memo.Known[i] = memo.Valid;
        }
        return memo.Nearest[i];
    }

    /// <summary>AD-187: o mais perto por célula num vetor do tamanho do mapa (sem hash); célula fora do mapa (não deveria haver) na tabela à parte.</summary>
    private sealed class Memo
    {
        public WorldMap? Map;
        public (long, int, bool) Routes;
        public Workplace[] Markets = [];
        public CellCoord[] MarketLocations = [];
        public int W, H;
        public Workplace?[] Nearest = [];
        /// <summary>#469: o mais perto da célula vale quando a marca dela é a da tabela de agora (<see cref="Valid"/>): a rota que muda
        /// troca a marca em vez de zerar dois vetores do tamanho do mapa (a mesma resposta; no mapa em metros eram 630 KB zerados por vez).
        /// Um byte por célula, como antes: a marca dá a volta a cada 255 trocas, e aí o vetor é zerado.</summary>
        public byte[] Known = [];
        public byte Valid = 1;
        public readonly Dictionary<CellCoord, Workplace?> OffNearest = new();

        // #1466: uma linha de horas por célula que já perguntou, uma coluna por banca (-1: ainda não se sabe)
        private readonly Dictionary<int, int> _rowOf = [];
        private long[] _ticks = [];
        private (long, int, bool) _ticksRoutes;
        private Workplace[]? _ticksMarkets;

        public Span<long> TicksRow(int cell, (long, int, bool) routes)
        {
            if (_ticksRoutes != routes || !ReferenceEquals(_ticksMarkets, Markets))
            {
                _rowOf.Clear();
                (_ticksRoutes, _ticksMarkets) = (routes, Markets);
            }
            if (!_rowOf.TryGetValue(cell, out int row))
            {
                _rowOf[cell] = row = _rowOf.Count;
                int end = (row + 1) * Markets.Length;
                if (_ticks.Length < end) Array.Resize(ref _ticks, Math.Max(end, _ticks.Length * 2));
                _ticks.AsSpan(row * Markets.Length, Markets.Length).Fill(-1);
            }
            return _ticks.AsSpan(row * Markets.Length, Markets.Length);
        }

        public int CellOf(CellCoord c) => c.X >= 0 && c.Y >= 0 && c.X < W && c.Y < H ? c.Y * W + c.X : -1;
    }

    private static readonly ConditionalWeakTable<WorldState, Memo> Memos = new();

    public static MarketIndex BuildForTick(WorldState world)
    {
        var catalog = world.EconomyCatalog;
        var map = world.Map;
        var memo = Memos.GetOrCreateValue(world);
        var routes = LivingWorld.Simulation.Cities.Streets.StreetRoutes.Stamp(world);
        if (!ReferenceEquals(memo.Map, map) || memo.Routes != routes || !MarketsUnchanged(world, memo))
        {
            memo.Routes = routes;
            var markets = world.Workplaces
                .Where(w => catalog.MarketLocationTypeIds.Contains(w.LocationType.Id))
                .OrderBy(w => w.Id.Value)
                .ToArray();
            memo.Map = map;
            memo.Markets = markets;
            memo.MarketLocations = markets.Select(m => m.Location).ToArray();
            if (memo.W != map.Width || memo.H != map.Height)
            {
                memo.W = map.Width; memo.H = map.Height;
                int n = memo.W * memo.H;
                memo.Nearest = new Workplace?[n]; memo.Known = new byte[n]; memo.Valid = 1;
            }
            else
            {
                if (memo.Valid == byte.MaxValue) { Array.Clear(memo.Known); memo.Valid = 1; } else memo.Valid++;
            }
            memo.OffNearest.Clear();
        }

        world.AliveNpcIndex.Mark(world.AliveNpcIndex.MarketMark); // #153: a visão do tick, sem percorrer os vivos nem os locais de trabalho

        return new MarketIndex(memo, memo.Markets, world);
    }

    /// <summary>Compara o conjunto atual de mercados com o memo sem alocar. Só vale quando
    /// <see cref="WorldState.Workplaces"/> está em ordem de Id (o normal); do contrário devolve false
    /// e o chamador reconstrói pelo caminho que ordena.</summary>
    private static bool MarketsUnchanged(WorldState world, Memo memo)
    {
        var marketTypes = world.EconomyCatalog.MarketLocationTypeIds;
        int found = 0;
        long lastId = long.MinValue;
        foreach (var workplace in world.Workplaces)
        {
            if (workplace.Id.Value < lastId) return false;
            lastId = workplace.Id.Value;
            if (!marketTypes.Contains(workplace.LocationType.Id)) continue;
            if (found >= memo.Markets.Length
                || !ReferenceEquals(memo.Markets[found], workplace)
                || memo.MarketLocations[found] != workplace.Location)
                return false;
            found++;
        }
        return found == memo.Markets.Length;
    }

    private static Workplace? NearestMarket(WorldState world, CellCoord origin, Workplace[] markets)
    {
        Workplace? best = null;
        long bestTicks = long.MaxValue;
        long bestId = long.MaxValue;
        foreach (var market in markets)
        {
            // AD-287 (#245): o piso do custo (sem buscar a rota) já não vence o melhor: a rota nem é calculada. Ticks = max(1, ⌈custo⌉) e
            // o piso não passa do custo, então o mercado não ganharia (no empate perde pelo id); a escolha é a mesma.
            if (best is not null && world.StreetsOn && origin != market.Location
                && LivingWorld.Simulation.Cities.Streets.StreetRoutes.CostFloor(world, origin, market.Location) is { } floor
                && Math.Max(1, (long)Math.Ceiling(floor)) is var least
                && (least > bestTicks || (least == bestTicks && market.Id.Value > bestId)))
                continue;
            // #214: o piso e o teto do custo na mesma hora inteira (o normal na vila, a minutos do mercado): Ticks = max(1, ⌈custo⌉) fica
            // entre os dois, então é essa hora, sem buscar a rota
            long ticks = KnownTicks(world, origin, market.Location)
                ?? LivingWorld.Simulation.Cities.Streets.StreetRoutes.Ticks(world, origin, market.Location);
            if (ticks < bestTicks || (ticks == bestTicks && market.Id.Value < bestId))
            {
                bestTicks = ticks;
                bestId = market.Id.Value;
                best = market;
            }
        }
        return best;
    }

    private static long? KnownTicks(WorldState world, CellCoord origin, CellCoord destination)
    {
        if (!world.StreetsOn || origin == destination
            || LivingWorld.Simulation.Cities.Streets.StreetRoutes.CostFloor(world, origin, destination) is not { } floor
            || LivingWorld.Simulation.Cities.Streets.StreetRoutes.CostCeiling(world, origin, destination) is not { } ceiling)
            return null;
        long least = Math.Max(1, (long)Math.Ceiling(floor)), most = Math.Max(1, (long)Math.Ceiling(ceiling));
        return least == most ? least : null;
    }
}
