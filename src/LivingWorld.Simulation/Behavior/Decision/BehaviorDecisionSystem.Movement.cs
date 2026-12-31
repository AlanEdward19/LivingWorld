using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Behavior.Decision;

// Parte de BehaviorDecisionSystem — passos reais e passeio ambiente.
public sealed partial class BehaviorDecisionSystem
{
    private static void MoveTracked(Npc npc, CellCoord destination, long tick, GroundOccupancy occupancy)
    {
        occupancy.Remove(npc.CurrentLocation);
        npc.MoveTo(destination, tick);
        occupancy.Add(destination);
    }

    /// <summary>#317: o vendaval faz largar a ida ou o canteiro. A pessoa passa a estar onde o corpo está (a célula do caminho, a do canteiro) e o que
    /// escolher começa dali, agora; <see cref="Npc.CurrentLocation"/> é a origem da ida até a chegada, e dela a pessoa saltaria. Quem voa segue.</summary>
    private static void StandWhereTheBodyIs(WorldState world, Npc npc, long now, long nowMs, GroundOccupancy occupancy)
    {
        if (npc.ControllerId is not null || npc.ControlledAction is not null || LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.AirOf(world, npc) is not null) return;
        CellCoord here;
        RoadSoFar? road = null;
        if (npc.CurrentAction == ActionType.Travel)
        {
            if (npc.TravelLegTo is not { } to || to == npc.CurrentLocation || npc.TravelLegEndMs <= nowMs) return;
            here = TravelPose.CellAt(world, npc, nowMs);
            road = RoadOf(world, npc);
            npc.SetCurrentActionAtMs(ActionType.Idle, nowMs);
        }
        else if (LivingWorld.Simulation.Climate.Gales.AtOpenPost(world, npc)) here = LivingWorld.Simulation.Players.PlayerGround.PoseOf(world, npc);
        else return;
        npc.ExitBuilding();
        var from = npc.CurrentLocation;
        if (here != from) MoveTracked(npc, here, now, occupancy);
        if (npc.Arms is not null && here != from) LivingWorld.Simulation.Population.Family.ChildCare.OnMoved(world, npc, from, here, now, occupancy); // #201: a do colo para com quem a leva
        PayRoad(world, null, npc, road);
    }

    /// <summary>#614: quem está num prédio com o corpo em <paramref name="to"/> (o canteiro da roça), outra célula que a do lugar, passa a estar ali. Falso para os demais.</summary>
    private static bool StandsAlready(WorldState world, Npc npc, CellCoord to, long now, GroundOccupancy occupancy)
    {
        if (npc.Interior is null || to == npc.CurrentLocation || LivingWorld.Simulation.Players.PlayerGround.PoseOf(world, npc) != to
            || LivingWorld.Simulation.Extraordinary.Mechanics.ExtraordinaryLocomotion.Resolve(world, npc).HasModifier) return false;
        var from = npc.CurrentLocation;
        npc.ExitBuilding();
        MoveTracked(npc, to, now, occupancy);
        if (npc.Arms is not null) LivingWorld.Simulation.Population.Family.ChildCare.OnMoved(world, npc, from, to, now, occupancy); // #201: a do colo para com quem a leva
        return true;
    }

    /// <summary>#201: viu ou ouviu alguém ao passar por <paramref name="cell"/> e parou ali: larga a ida e paga o trecho andado.</summary>
    internal static void StopOnTheWay(WorldState world, Npc npc, CellCoord cell, long now, long nowMs)
    {
        var road = RoadOf(world, npc);
        npc.SetCurrentActionAtMs(ActionType.Idle, nowMs);
        var from = npc.CurrentLocation;
        npc.ExitBuilding();
        if (cell != from)
        {
            npc.MoveTo(cell, now);
            LivingWorld.Simulation.Population.Family.ChildCare.Follow(world, npc, from, now);
        }
        PayRoad(world, null, npc, road is { } walked ? walked with { Here = cell } : null);
    }

    private static string AmbientPurpose(ActionType action) => action switch
    {
        ActionType.Idle => "ambient-Idle",
        ActionType.Socialize => "ambient-Socialize",
        ActionType.Work => "ambient-Work",
        _ => "ambient",
    };

    /// <summary>AD-192 (08c 146): passos do passeio entre o começo e o fim da ação pelo relógio — os múltiplos de 1/<paramref name="perHour"/>
    /// horas que caem no intervalo —, então à toa (2 h) e conversar (3 h) andam o mesmo por hora; determinístico, sem sorteio.</summary>
    internal static int AmbientSteps(long startedAt, long now, double perHour)
    {
        if (perHour <= 0 || now <= startedAt) return 0;
        return (int)Math.Min(8, Math.Floor(now * perHour) - Math.Floor(startedAt * perHour));
    }

    /// <summary>#469 (AD-345): a pessoa está na própria casa: na célula de dormir da família (a casa tem prédio) ou noutra célula da planta dele.
    /// Sem prédio de moradia (sem-teto, mundo sem prédios) ninguém está "dentro de casa". A célula de casa primeiro: é onde quase todos estão.</summary>
    internal static bool AtHomeIndoors(WorldState world, Npc npc)
    {
        if (npc.Household is not { } h || world.FindHousehold(h) is not { Dwelling: { } dwelling } home) return false;
        if (npc.CurrentLocation == home.Location) return true;
        return world.FindBuilding(dwelling) is { Position: { } origin } building
            && BuildingLayoutCache.Of(building).CoversGround(new CellCoord(npc.CurrentLocation.X - origin.X, npc.CurrentLocation.Y - origin.Y));
    }

    private static void MoveOneAmbientStep(
        WorldState world, Npc npc, TickContext ctx, long tick, ActionType action, GroundOccupancy occupancy,
        Dictionary<CityId, long> cityPopulationCache, Dictionary<CityId, CityBounds> cityBoundsCache, int stepIndex = 0)
    {
        // #371: quem está dentro de um prédio não dá o passo à toa da rua: o passo levava a célula para fora da casa com o corpo ainda lá dentro (no sofá, de pijama), e a passada horária
        // o punha na rua no meio do uso; no posto (a lavoura, a oficina), o passo da lida tirava a célula do posto e a passada horária o soltava do prédio. Sair do prédio é a ida (a viagem tira dele na saída)
        if (npc.Interior is not null || npc.CarriedBy is not null) return; // #201: a pequena no colo não anda por conta
        if (world.Stranded is not null && LivingWorld.Simulation.Population.Family.StrandedChildren.Holds(world, npc)) return; // nem a que ficou só
        if (LivingWorld.Simulation.Climate.Gales.Threat(world) > 0) return; // #317: no vendaval ninguém sai a passo
        // #469 (AD-345): em casa (qualquer célula da planta da própria casa), à toa ou conversando, a pessoa não dá o passo da rua: andar pela casa é do interior (a cama,
        // os objetos) e sair é a ida (o passeio de #242). Com a casa em metros o passo caía noutra célula da mesma casa, e deitar virava uma ida de 1,5 m de volta à cama
        // Só no mundo sem a vida de casa do sandbox (visitas, objetos): lá quem está em casa já está posto no interior (a regra de cima) e o resto segue como era
        if (action != ActionType.Work && !DoorbellVisits(world) && AtHomeIndoors(world, npc)) return;
        // ResolveGrownBounds realimenta os boxes de overflow das
        // próprias buildings da cidade, então o passeio ambiente já respeita os bounds crescidos
        // em vez do teto só-população de antes.
        CityBounds? homeBounds = null;
        if (world.FindCity(npc.City) is { } city)
        {
            if (!cityBoundsCache.TryGetValue(city.Id, out var cached))
            {
                cached = CityOccupancy.ResolveCoreBounds(
                    world, city, PopulationOf(world, city.Id, cityPopulationCache)); // AD-192: o passeio fica no miolo
                cityBoundsCache[city.Id] = cached;
            }
            homeBounds = cached;
        }

        // Vizinhos válidos em ordem (Y, X) crescente — o próprio laço dy→dx já gera essa ordem.
        Span<CellCoord> neighbors = stackalloc CellCoord[8];
        int count = 0;
        bool yards = LivingWorld.Simulation.Cities.Streets.StreetRoutes.YardsAround(world, npc.CurrentLocation); // uma pergunta por passo, e não duas por vizinha
        var cars = LivingWorld.Simulation.Objects.CarWalk.Taken(world); // #1417
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                var cell = new CellCoord(npc.CurrentLocation.X + dx, npc.CurrentLocation.Y + dy);
                if (!world.Map.TryGetCell(cell, out _)) continue;
                if (world.IsExtraordinaryConstructCell(cell)) continue;
                if (homeBounds is { } bounds && !bounds.Contains(cell)) continue;
                // #324: o passo à toa não entra na casa de outra família (o mesmo do #286 para o fim do passeio): a parede geminada não leva o corpo de quem está em casa
                // para dentro da casa do vizinho, onde a passada horária o deixava ao tirá-lo do prédio
                if (OthersDwelling(world, npc, cell)) continue;
                if (yards && LivingWorld.Simulation.Cities.Streets.StreetRoutes.OthersYard(world, npc, cell)) continue; // #674: nem entra no quintal do vizinho
                if (yards && LivingWorld.Simulation.Cities.Streets.StreetRoutes.FenceBetween(world, npc.CurrentLocation, cell)) continue; // #684: nem pula a cerca do próprio
                if (cars is not null && cars(cell)) continue; // #1417: nem sobe no carro parado
                neighbors[count++] = cell;
            }

        // Passeio ambiente é a única fonte de posições "livres" (sem destino declarado como
        // household/workplace, que legitimamente hospedam vários NPCs na mesma célula) — por
        // isso preferimos vizinhos desocupados aqui (LIVE-POLISH: NPCs se empilhando
        // visualmente). Em população densa isso pode esvaziar TODOS os 8 vizinhos de uma vez —
        // o NPC precisa continuar andando em vez de travar, então cai pra "qualquer vizinho
        // válido" quando não sobra nenhum livre.
        Span<CellCoord> free = stackalloc CellCoord[8];
        int freeCount = 0;
        for (int i = 0; i < count; i++)
            if (!occupancy.Contains(neighbors[i]))
                free[freeCount++] = neighbors[i];

        var candidates = freeCount > 0 ? free[..freeCount] : neighbors[..count];
        if (candidates.Length == 0) return;

        // Sorteio derivado de (ação, NPC, tick), sem stream guardado: o stream por NPC ficava no snapshot para sempre,
        // inclusive o de quem já morreu, e a chave em texto era montada a cada passo (#157, AD-127).
        double draw = ctx.DrawFor(AmbientPurpose(action), unchecked(npc.Id.Value * 1_000_003L + tick + stepIndex * 7_919L));
        int index = Math.Min((int)(draw * candidates.Length), candidates.Length - 1);
        // AD-157b: com a despensa em casa, o passeio fica ao alcance dela (quem passeia não sai sem comida para longe)
        if (LivingWorld.Simulation.Invention.PersonalCarry.StrollStep(world, npc, action, candidates, index) is not { } step) return;
        // #388: o passo à toa que cruza a porta de casa para a rua (a soleira, o quintal da frente) também é sair: no frio, o agasalho por cima, como em toda saída
        if (npc.Wardrobe is not null && LeavesHome(world, npc, step) && !LeavesHome(world, npc, npc.CurrentLocation))
            LivingWorld.Simulation.Objects.Wardrobe.Door(world, npc, world.CurrentDate.TotalMilliseconds, to: step);
        if (npc.Wardrobe is not null && LivingWorld.Simulation.Objects.Wardrobe.StaysInFromCold(world, npc, npc.CurrentLocation, step)) return; // #388: sem agasalho, fica no abrigo
        var from = npc.CurrentLocation;
        MoveTracked(npc, step, tick, occupancy);
        if (npc.Arms is not null) LivingWorld.Simulation.Population.Family.ChildCare.OnMoved(world, npc, from, step, tick, occupancy); // #201
    }
}
