using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;

namespace LivingWorld.Simulation.Behavior.Decision;

/// <summary>AD-197c (ADR-0050, decisão 2): onde está quem viaja num instante qualquer. A viagem guarda saída (com a fase da hora)
/// e chegada; a pose entre as duas é calculada pelo tempo ao longo da rota real (a mesma da projeção), não guardada: o viajante
/// passa pelas células do caminho no ritmo do relógio. <see cref="Npc.CurrentLocation"/> segue sendo a origem até a chegada, como a
/// decisão sempre leu. AD-197h: no passo fino o relógio põe a pose de cada viajante no índice dos vivos (<see cref="Refresh"/>), e
/// percepção, testemunha e encontro (<see cref="AliveNpcIndex.At"/>) o veem na célula do caminho.</summary>
public static class TravelPose
{
    /// <summary>#660: a perna gravada de hora em hora (<c>SetHourlyLeg</c>: mais de uma hora, chegada em hora cheia). A célula das horas do
    /// meio decide quem se encontra (#353), então ela segue pela escada de sempre; a perna do passo fino vai em diagonal. A forma é da
    /// perna, não do passo do mundo: quem está no meio do caminho quando o passo troca segue do ponto onde está, e o mundo reaberto
    /// chega à mesma célula.</summary>
    public static bool HourlyLeg(Npc npc) => npc.TravelLegTo is not null && npc.TravelLegEndMs % WorldMillis.PerHour == 0
        && npc.TravelLegEndMs - npc.ActionStartedAtMs > WorldMillis.PerHour;

    /// <summary>Célula do NPC no instante <paramref name="atMs"/>: a do lugar onde está, fora de viagem; a da rota, em viagem.</summary>
    public static CellCoord CellAt(WorldState world, Npc npc, long atMs) => CellAt(world, npc, atMs, MarketIndex.BuildForTick(world));

    /// <summary>#210: onde está quem viaja com perna gravada, também no mundo que anda de hora em hora (sem procurar o destino).</summary>
    internal static CellCoord OnLeg(WorldState world, Npc npc, long atMs) =>
        npc.CurrentAction == ActionType.Travel && npc.TravelLegTo is { } to ? Along(world, npc, to, npc.TravelLegEndMs, atMs) : npc.CurrentLocation;

    private static CellCoord CellAt(WorldState world, Npc npc, long atMs, MarketIndex markets)
    {
        if (npc.CurrentAction != ActionType.Travel) return npc.CurrentLocation;
        if (npc.TravelLegTo is { } planned) return Along(world, npc, planned, npc.TravelLegEndMs, atMs); // AD-197h: a perna gravada
        if (BehaviorDecisionSystem.TravelDestinationFor(world, npc, markets) is not { } to || to == npc.CurrentLocation)
            return npc.CurrentLocation;
        long? end = world.FineTime
            ? BehaviorDecisionSystem.TravelArrivalMs(world, npc, markets) // AD-197h: o caminho em ms
            : BehaviorDecisionSystem.TravelArrivalTick(world, npc, markets) is { } arrival ? arrival * WorldMillis.PerHour + npc.ActionPhaseMs : null;
        if (end is not { } endMs) return npc.CurrentLocation;

        return Along(world, npc, to, endMs, atMs);
    }

    /// <summary>A célula da rota de <see cref="Npc.TravelOrigin"/> a <paramref name="to"/> na fração do tempo entre a saída e
    /// <paramref name="endMs"/>.</summary>
    private static CellCoord Along(WorldState world, Npc npc, CellCoord to, long endMs, long atMs)
    {
        long startMs = npc.ActionStartedAtMs;
        var from = npc.TravelOrigin; // #614: de onde o corpo partiu
        if (to == from || atMs <= startMs || endMs <= startMs) return from;
        if (atMs >= endMs) return to;
        var path = TripPath(world, npc, to);
        if (path.Count == 0) return from;
        long index = (path.Count - 1) * (atMs - startMs) / (endMs - startMs);
        return path[(int)Math.Clamp(index, 0, path.Count - 1)];
    }

    /// <summary>As células da viagem em curso: a gravada de hora em hora (<see cref="HourlyLeg"/>) segue a pé pela escada de antes, mesmo que um
    /// poder apareça no meio dela (#660); as outras, as do voo ou as do chão (ADR-0073: quem voa vai por cima).</summary>
    internal static IReadOnlyList<CellCoord> TripPath(WorldState world, Npc npc, CellCoord to) => LivingWorld.Simulation.Fire.FireExit.RouteOf(world, npc, to)
        ?? LivingWorld.Simulation.Invention.Transport.CellsFor(world, npc, npc.TravelOrigin, to, HourlyLeg(npc)) // #1221: com carga, pelo lado menos íngreme
        ?? (HourlyLeg(npc) // #210: quem foge do fogo sai pela porta
        ? PathOf(world, npc.TravelOrigin, to, stairs: true)
        : LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.TripCells(world, npc, npc.TravelOrigin, to));

    /// <summary>A rota real entre dois lugares, guardada por par (depende só do mapa e da rede de ruas, que o carimbo de rotas
    /// acompanha): o viajante não refaz o caminho a cada tick fino.</summary>
    internal static IReadOnlyList<CellCoord> PathOf(WorldState world, CellCoord from, CellCoord to, bool stairs = false)
    {
        var stamp = LivingWorld.Simulation.Cities.Streets.StreetRoutes.Stamp(world);
        var cache = world.PosePaths;
        int shafts = world.Mines?.Shafts ?? 0;
        if (cache.Stamp != stamp || cache.Shafts != shafts || cache.Paths.Count > 4096)
        {
            cache.Paths.Clear();
            cache.Stamp = stamp;
            cache.Shafts = shafts;
        }
        if (!cache.Paths.TryGetValue((from, to, stairs), out var path))
            cache.Paths[(from, to, stairs)] = path = LivingWorld.Simulation.Cities.Streets.StreetRoutes.PathOf(world, from, to, stairs);
        return path;
    }

    /// <summary>AD-197h: põe no índice dos vivos a pose de agora de cada viajante. #353: de hora em hora também, para quem está numa ida de
    /// mais de uma hora (a perna gravada na saída): nas horas do meio a pessoa está no caminho, não na origem. O relógio chama antes de
    /// qualquer sistema do tick. Sai da perna gravada no viajante quando ele decidiu (destino e chegada,
    /// canônicos), não de destino e caminho refeitos a cada tick: barato, e o mesmo depois de reabrir o mundo. Fora do hash.</summary>
    public static void Refresh(WorldState world)
    {
        var index = world.AliveNpcIndex;
        bool fine = world.FineTime;
        long now = world.CurrentDate.TotalMilliseconds;
        var cache = world.PosePaths;
        if (!ReferenceEquals(cache.Index, index) || cache.Steps.Count > 4096)
        {
            cache.Steps.Clear(); // índice novo (mundo reaberto): as poses são postas de novo
            cache.Index = index;
        }
        if (!fine)
        {
            // #353: de hora em hora, só a ida de horas (a perna gravada na saída); quem chegou ou mudou de ação sai da lista
            // #660: quem saiu no passo fino e segue no caminho também anda de hora em hora (como no mundo reaberto); antes a pose parava
            // onde o passo fino a deixou até a chegada
            if (index.TrackingTravellers)
                foreach (var npc in index.Travellers())
                    if (npc.TravelLegTo is not null && !LivingWorld.Simulation.Extraordinary.Mechanics.ExtraordinaryLocomotion.Resolve(world, npc).HasModifier) index.NoteHourlyLeg(npc); // quem anda por poder avança passo a passo de hora em hora
            index.StopTrackingTravellers();
            var legs = index.HourlyLegs;
            for (int i = legs.Count - 1; i >= 0; i--)
            {
                var npc = legs[i];
                if (!npc.IsAlive || npc.CurrentAction != ActionType.Travel || npc.TravelLegTo is null) legs.RemoveAt(i);
            }
            foreach (var npc in legs) Place(world, index, cache, npc, now);
            index.PrunePoses();
            return;
        }
        MarketIndex? markets = null;
        foreach (var npc in index.Travellers()) // AD-197l: só quem viaja, sem varrer os vivos
        {
            if (npc.TravelLegTo is null)
            {
                // AD-197i: quem já viajava quando o mundo passou ao passo fino (saiu de hora em hora, sem perna) ganha a perna agora,
                // do estado canônico deste instante (destino e caminho em ms desde a saída); gravada, vale também depois de reabrir.
                // Sem destino fora daqui (ou andando por poder): perna parada no lugar, para não refazer a conta a cada tick
                markets ??= MarketIndex.BuildForTick(world);
                var fresh = BehaviorDecisionSystem.TravelLegFresh(world, npc, markets);
                var leg = fresh ?? (npc.CurrentLocation, npc.ActionStartedAtMs);
                npc.SetTravelLeg(leg.To, leg.EndMs);
                // #607: e o despertar vem para a chegada em ms: o da hora em hora (a hora cheia, ou o fim da ação) deixava a pessoa horas parada no fim da perna
                // #151: quem saiu à toa sem ter aonde ir (de hora em hora) não chega a lugar nenhum: olha em volta já, pela regra da rua, em vez de esperar a hora cheia "em viagem"
                long wake = fresh is not null ? leg.EndMs : BehaviorDecisionSystem.OutdoorsWakeMs(world, npc, now);
                if (world.PendingWakeMsOf(npc.Id.Value) is { } pending && wake < pending) world.ReplaceNpcWakeAtMs(npc.Id.Value, Math.Max(now, wake));
            }
            Place(world, index, cache, npc, now);
        }
        index.PrunePoses();
    }

    /// <summary>A pose de agora do viajante com perna (AD-197l: antes do próximo instante de troca a célula é a mesma: nada a refazer).</summary>
    private static void Place(WorldState world, AliveNpcIndex index, WorldState.PosePathCache cache, Npc npc, long now)
    {
        var to = npc.TravelLegTo!.Value;
        long startMs = npc.ActionStartedAtMs, endMs = npc.TravelLegEndMs;
        long id = npc.Id.Value;
        if (cache.Steps.TryGetValue(id, out var step) && now < step.NextMs && step.StartMs == startMs && step.EndMs == endMs
            && step.From == npc.TravelOrigin && step.To == to)
            return;
        var (cell, next) = Step(world, npc, to, endMs, now);
        index.SetPose(npc, cell);
        cache.Steps[id] = new WorldState.PoseStep(startMs, npc.TravelOrigin, to, endMs, next);
    }

    /// <summary>A célula de agora (a mesma de <see cref="Along"/>) e o primeiro instante em que ela muda.</summary>
    private static (CellCoord Cell, long NextMs) Step(WorldState world, Npc npc, CellCoord to, long endMs, long atMs)
    {
        long startMs = npc.ActionStartedAtMs;
        var from = npc.TravelOrigin;
        if (to == from || endMs <= startMs) return (from, long.MaxValue);
        if (atMs <= startMs) return (from, startMs + 1);
        if (atMs >= endMs) return (to, long.MaxValue);
        var path = TripPath(world, npc, to);
        if (path.Count < 2) return (path.Count == 0 ? from : path[0], endMs);
        long span = endMs - startMs, segments = path.Count - 1;
        long index = Math.Clamp(segments * (atMs - startMs) / span, 0, segments);
        long next = index >= segments ? endMs : startMs + ((index + 1) * span + segments - 1) / segments;
        return (path[(int)index], Math.Min(next, endMs));
    }

    /// <summary>Distância de Chebyshev (em células) entre as poses de dois NPCs agora.</summary>
    public static int Reach(WorldState world, Npc a, Npc b)
    {
        CellCoord pa = world.AliveNpcIndex.PoseOf(a) ?? a.CurrentLocation;
        CellCoord pb = world.AliveNpcIndex.PoseOf(b) ?? b.CurrentLocation;
        return Math.Max(Math.Abs(pa.X - pb.X), Math.Abs(pa.Y - pb.Y));
    }
}
