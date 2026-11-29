using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Objects;

/// <summary>#274: a luz que acende sozinha, pelo motor e por dado (<see cref="AutoLightRules"/>). Quem está acordado num cômodo escuro (pela luz do dia do motor, com folga antes do pôr e depois do nascer do sol) tem a luz do
/// cômodo acesa, seja NPC livre, visitante ou o corpo do jogador, desde que a conta de luz da casa esteja em dia (<see cref="CareerWork.BlockedUse(WorldState, long, ObjectUseDef)"/>). Ela se apaga quando o cômodo fica sem
/// ninguém acordado, quando todos dormem ou quando o dia chega. A escolha do jogador pelo interruptor vale por <c>HoldMin</c> (o motor não a desfaz). Roda a cada tick, mas só olha ao cruzar um múltiplo de <c>CheckEveryMin</c> minutos de mundo;
/// sem o bloco <c>AutoLight</c> no catálogo, ou sem tempo no mundo, nada roda. O cliente só desenha o que o livro de luzes diz.</summary>
public static class RoomLighting
{
    /// <summary>É escuro dentro de casa agora: antes do nascer do sol (mais a folga) ou depois do pôr (menos a folga). Mesma luz do dia do motor de <see cref="HomeTending.IsDark(WorldState)"/>, com minutos de precisão.</summary>
    public static bool IsDarkIndoors(WorldState world, int marginMin)
    {
        if (world.Weather is not { Day: >= 0 } ledger) return false;
        long perDay = (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;
        double hour = world.CurrentDate.TotalMilliseconds % perDay / (double)WorldMillis.PerHour * 24.0 / world.Calendar.HoursPerDay;
        double half = ledger.DaylightMinutes / 120.0, margin = marginMin / 60.0;
        return hour < 12 - half + margin || hour >= 12 + half - margin;
    }

    public static void Tick(WorldState world)
    {
        if (world.ObjectCatalog is not { Needs.AutoLight: { } rules } catalog || world.Weather is null) return;
        long now = world.CurrentDate.TotalMilliseconds, every = Math.Max(1, rules.CheckEveryMin) * 60_000L;
        if (now / every == (now - Math.Max(1, world.TickDeltaMs)) / every) return;
        world.PruneLightHolds(now);
        bool dark = IsDarkIndoors(world, rules.DarkMarginMin);
        var awake = Occupants(world, catalog);
        var ledger = world.Lights;

        // apaga: de dia, ou sem ninguém acordado no cômodo da luz (a escolha do jogador, ainda valendo, fica)
        if (ledger is { On.Count: > 0 })
            foreach (var light in ledger.On.ToList())
            {
                if (ledger.IsHeld(light.Building, light.Piece, now)) continue;
                if (dark && awake.TryGetValue(light.Building, out var rooms) && RoomOfPiece(world, catalog, light.Building, light.Piece) is { } room && rooms.Contains(room)) continue;
                world.SetLight(light.Building, light.Piece, false);
            }

        if (!dark) return;
        foreach (var building in awake.Keys.Order())
        {
            if (world.FindBuilding(new BuildingId(building)) is not { } home || OwnerOf(world, home) is not { } household) continue;
            var pieces = HomeFurniture.Of(home, catalog);
            foreach (var room in awake[building].Order(StringComparer.Ordinal))
            {
                int lit = -1, first = -1;
                for (int i = 0; i < pieces.Count; i++)
                {
                    if (pieces[i].Spot is not { } spot || catalog.Find(pieces[i].Id) is not { } descriptor || HomeTending.LightUse(descriptor, true) is null) continue;
                    if (HomeFurniture.RoomOf(home, catalog, spot) != room) continue;
                    if (world.LightIsOn(building, i)) lit = i;
                    else if (first < 0 && !(world.Lights?.IsHeld(building, i, now) ?? false)) first = i;
                }

                if (lit >= 0 || first < 0) continue; // já há luz no cômodo, ou só há luz que o jogador apagou de propósito
                if (HomeTending.LightUse(catalog.Find(pieces[first].Id)!, true) is { } use && CareerWork.BlockedUse(world, household, use) is null) world.SetLight(building, first, true);
            }
        }
    }

    /// <summary>Os cômodos com alguém acordado, por prédio: corpo do jogador, visitante ou morador (quem está dormindo não conta).</summary>
    private static Dictionary<long, HashSet<string>> Occupants(WorldState world, ObjectCatalog catalog)
    {
        var map = new Dictionary<long, HashSet<string>>();
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.Interior is not { } inside || npc.CurrentAction == ActionType.Sleep || PlayerGround.InsideBuilding(world, npc) is not { } id || id != inside.Building.Value) continue;
            if (world.FindBuilding(inside.Building) is not { } building || BuildingRooms.Of(building, catalog).RoomAt(inside.Floor.Value, inside.LocalCell)?.Kind is not { } room) continue;
            if (!map.TryGetValue(id, out var rooms)) map[id] = rooms = [];
            rooms.Add(room);
        }

        return map;
    }

    private static string? RoomOfPiece(WorldState world, ObjectCatalog catalog, long building, int piece)
    {
        if (world.FindBuilding(new BuildingId(building)) is not { } home) return null;
        var pieces = HomeFurniture.Of(home, catalog);
        return piece >= 0 && piece < pieces.Count && pieces[piece].Spot is { } spot ? HomeFurniture.RoomOf(home, catalog, spot) : null;
    }

    private static long? OwnerOf(WorldState world, Building home)
    {
        foreach (var household in world.Households)
            if (household.Dwelling == home.Id) return household.Id.Value;
        return null;
    }
}
