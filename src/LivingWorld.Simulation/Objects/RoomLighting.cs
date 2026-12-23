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
                if (dark && awake.TryGetValue(light.Building, out var occ) && (occ.Anywhere || RoomOfPiece(world, catalog, light.Building, light.Piece) is { } room && occ.Rooms.Contains(room))) continue;
                world.SetLight(light.Building, light.Piece, false);
            }

        if (!dark) return;
        foreach (var building in awake.Keys.Order())
        {
            if (world.FindBuilding(new BuildingId(building)) is not { } home || OwnerOf(world, home) is not { } household) continue;
            var pieces = HomeFurniture.Of(home, catalog);
            var occupied = awake[building];
            if (occupied.Anywhere && !occupied.Rooms.Any() && !HasLight(world, building, pieces, catalog)) // quem está em casa sem posição no prédio (passo de uma hora): acende a primeira luz da casa
                for (int i = 0; i < pieces.Count; i++)
                    if (pieces[i].Spot is not null && catalog.Find(pieces[i].Id) is { } lamp && HomeTending.LightUse(lamp, true) is { } first && !(world.Lights?.IsHeld(building, i, now) ?? false)
                        && FurnitureWear.Refusal(world, building, i, first.Id) is null) // #428: a lâmpada queimada não acende: vale a próxima luz da casa
                    {
                        if (CareerWork.BlockedUse(world, household, first) is null) world.SetLight(building, i, true);
                        break;
                    }

            foreach (var room in occupied.Rooms.Order(StringComparer.Ordinal))
            {
                int lit = -1, first = -1;
                for (int i = 0; i < pieces.Count; i++)
                {
                    if (pieces[i].Spot is not { } spot || catalog.Find(pieces[i].Id) is not { } descriptor || HomeTending.LightUse(descriptor, true) is not { } turnOn) continue;
                    if (HomeFurniture.RoomOf(home, catalog, spot) != room) continue;
                    if (world.LightIsOn(building, i)) lit = i;
                    else if (first < 0 && !(world.Lights?.IsHeld(building, i, now) ?? false) && FurnitureWear.Refusal(world, building, i, turnOn.Id) is null) first = i; // #428: a queimada não acende (outra do cômodo, se houver)
                }

                if (lit >= 0 || first < 0) continue; // já há luz no cômodo, ou só há luz que o jogador apagou de propósito
                if (HomeTending.LightUse(catalog.Find(pieces[first].Id)!, true) is { } use && CareerWork.BlockedUse(world, household, use) is null) world.SetLight(building, first, true);
            }
        }
    }

    /// <summary>#428: o cômodo da peça <paramref name="piece"/> está escuro por luz queimada: é escuro lá fora e o cômodo tem luminária, mas nenhuma acende (todas queimadas). O cômodo sem
    /// luminária no dado não conta (a luz dele não é modelada).</summary>
    public static bool DarkByBurntLight(WorldState world, Building home, int piece, ObjectCatalog catalog, int marginMin)
    {
        var pieces = HomeFurniture.Of(home, catalog);
        if (piece < 0 || piece >= pieces.Count || pieces[piece].Spot is not { } at || world.Food is null || !IsDarkIndoors(world, marginMin)) return false;
        string? room = HomeFurniture.RoomOf(home, catalog, at);
        bool any = false;
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Spot is not { } spot || catalog.Find(pieces[i].Id) is not { } descriptor || HomeTending.LightUse(descriptor, true) is not { } turnOn || HomeFurniture.RoomOf(home, catalog, spot) != room) continue;
            if (FurnitureWear.Refusal(world, home.Id.Value, i, turnOn.Id) is null) return false; // uma luz do cômodo acende
            any = true;
        }

        return any;
    }

    /// <summary>Quem está acordado num prédio: os cômodos onde há alguém e se há quem esteja dentro sem posição no prédio (o morador em casa no passo de uma hora, que não usa móvel agora).</summary>
    private sealed class Occupancy
    {
        public readonly HashSet<string> Rooms = [];
        public bool Anywhere;
    }

    /// <summary>O que a janela mostra na rua: há luz ligada no prédio. Nulo onde o motor não acende luz sozinho (catálogo sem <c>AutoLight</c>, prédio sem luminária ou, #920, sem família: a oficina
    /// e o comércio): aí quem olha decide pela gente acordada dentro.</summary>
    public static bool? LampOn(WorldState world, Building building)
    {
        if (world.ObjectCatalog is not { Needs.AutoLight: not null } catalog) return null;
        var pieces = HomeFurniture.Of(building, catalog);
        for (int i = 0; i < pieces.Count; i++)
            if (pieces[i].Spot is not null && catalog.Find(pieces[i].Id) is { } lamp && HomeTending.LightUse(lamp, true) is not null)
                return HasLight(world, building.Id.Value, pieces, catalog) ? true : OwnerOf(world, building) is null ? null : false;
        return null;
    }

    /// <summary>#921: há gente acordada debaixo do teto do prédio (morador, visita, trabalhador, jogador; <see cref="Players.PlayerGround.InsideBuilding"/>). Quem dorme, está a
    /// caminho ou no quintal não conta. Olha só quem está no prédio e nas células em volta dele, não os vivos do mundo.</summary>
    internal static bool SomeoneAwakeIn(WorldState world, Building building)
    {
        var index = world.AliveNpcIndex;
        long id = building.Id.Value;
        if (AnyAwakeInside(world, index.PeopleIn(id), id)) return true;
        if (building.Position is not { } origin) return false;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (var cell in BuildingLayoutCache.Of(building).GroundCells)
            (minX, maxX, minY, maxY) = (Math.Min(minX, cell.X), Math.Max(maxX, cell.X), Math.Min(minY, cell.Y), Math.Max(maxY, cell.Y));
        if (minX > maxX) return false;
        for (int by = AliveNpcIndex.BlockOf(origin.Y + minY); by <= AliveNpcIndex.BlockOf(origin.Y + maxY); by++)
            for (int bx = AliveNpcIndex.BlockOf(origin.X + minX); bx <= AliveNpcIndex.BlockOf(origin.X + maxX); bx++)
                foreach (var occupied in index.OccupiedInBlock(bx, by)) // no chão sem Interior: quem passou da porta mas ainda não ganhou cômodo
                    if (AnyAwakeInside(world, occupied.Outside, id)) return true;
        return false;
    }

    private static bool AnyAwakeInside(WorldState world, IReadOnlyList<Npc> people, long building)
    {
        for (int i = 0; i < people.Count; i++)
            if (people[i].CurrentAction is not (ActionType.Sleep or ActionType.Travel) && Players.PlayerGround.InsideBuilding(world, people[i]) == building) return true;
        return false;
    }

    private static bool HasLight(WorldState world, long building, IReadOnlyList<HomePiece> pieces, ObjectCatalog catalog)
    {
        for (int i = 0; i < pieces.Count; i++)
            if (pieces[i].Spot is not null && world.LightIsOn(building, i)) return true;
        return false;
    }

    /// <summary>Os prédios com alguém acordado: corpo do jogador, visitante ou morador (quem está dormindo ou a caminho não conta).</summary>
    private static Dictionary<long, Occupancy> Occupants(WorldState world, ObjectCatalog catalog)
    {
        var map = new Dictionary<long, Occupancy>();
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.CurrentAction is ActionType.Sleep or ActionType.Travel || PlayerGround.InsideBuilding(world, npc) is not { } id) continue;
            if (!map.TryGetValue(id, out var occ)) map[id] = occ = new Occupancy();
            if (npc.Interior is { } inside && inside.Building.Value == id)
            {
                if (world.FindBuilding(inside.Building) is { } building && BuildingRooms.Of(building, catalog).RoomAt(inside.Floor.Value, inside.LocalCell)?.Kind is { } room) occ.Rooms.Add(room);
            }
            else occ.Anywhere = true;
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
