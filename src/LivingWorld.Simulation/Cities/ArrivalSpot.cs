using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Cities;

/// <summary>#225 (AD-333): onde aparece quem chega à cidade agora (o personagem criado, recém-chegado de fora ou parente que se junta à casa):
/// na rua, à soleira da porta do lugar onde vai dormir, olhando para fora. O lugar é, pela ordem, a casa da família dele, a pensão da cidade
/// (prédio de hospedagem; a de diária antes da de aluguel, a mais perto do centro) e, sem nenhuma, o prédio do centro (o largo). Da soleira, a célula de rua
/// livre mais perto (sem gente, fora de prédio, no mapa): quem chega não nasce dentro do prédio nem sobre outra pessoa. Regra do mundo, lida do
/// estado, sem sorteio; quem assume uma pessoa que já existe continua onde ela está (aqui só passa quem é criado).</summary>
public static class ArrivalSpot
{
    /// <summary>Até quantas células da soleira se procura a rua livre.</summary>
    public const int SearchRadius = 6;

    /// <summary>A célula onde <paramref name="npc"/> aparece e o rumo da porta para fora (zero sem porta). <paramref name="npc"/> ainda pode não estar no mundo.</summary>
    public static (CellCoord Cell, CellCoord Facing) For(WorldState world, Npc npc)
    {
        var (anchor, facing) = Anchor(world, npc);
        return (FreeStreetCell(world, npc, anchor, facing) ?? anchor, facing);
    }

    /// <summary>A rua livre mais perto de <paramref name="cell"/> (#1166: quem atravessa chega ao mesmo lugar do outro lado); nulo = nenhuma ao alcance.</summary>
    internal static CellCoord? Near(WorldState world, Npc npc, CellCoord cell) => FreeStreetCell(world, npc, cell, default);

    /// <summary>A soleira do lugar onde a pessoa vai dormir e o rumo para fora da porta; sem prédio, o centro da cidade (rumo zero).</summary>
    public static (CellCoord Doorstep, CellCoord Facing) Anchor(WorldState world, Npc npc)
    {
        var center = world.FindCity(npc.City)?.Location ?? npc.CurrentLocation;
        if ((Sleeps(world, npc) ?? Central(world, center)) is { } building && PlayerGround.DoorOf(building) is { } door)
            return (door.Doorstep, new CellCoord(door.Doorstep.X - door.Door.X, door.Doorstep.Y - door.Door.Y));
        return (center, default);
    }

    /// <summary>Sem casa nem pensão: o prédio do centro da cidade (o que cobre o centro, senão o concluído mais perto dele): quem chega para no largo, à porta dele.</summary>
    private static Building? Central(WorldState world, CellCoord center)
    {
        if (BuildingGroundIndex.Covering(world, center) is { } covering) return covering;
        long now = world.CurrentDate.TotalHours;
        Building? best = null;
        (long Distance, long Id) bestKey = (long.MaxValue, long.MaxValue);
        foreach (var building in world.Buildings)
        {
            if (building.Position is not { } at || building.CompletedAtTick > now) continue;
            var key = ((long)Math.Max(Math.Abs(at.X - center.X), Math.Abs(at.Y - center.Y)), building.Id.Value);
            if (key.CompareTo(bestKey) < 0) { best = building; bestKey = key; }
        }
        return best;
    }

    /// <summary>O prédio onde a pessoa vai dormir: a moradia da família, senão a pensão da cidade; nulo sem nenhum dos dois posicionado.</summary>
    public static Building? Sleeps(WorldState world, Npc npc)
    {
        if (npc.Household is { } h && world.FindHousehold(h)?.Dwelling is { } dwelling && world.FindBuilding(dwelling) is { Position: not null } home)
            return home;
        var center = world.FindCity(npc.City)?.Location ?? npc.CurrentLocation;
        var recipes = world.CityCatalog.BuildingRecipes;
        Building? best = null;
        (int Rank, long Distance, long Id) bestKey = (int.MaxValue, long.MaxValue, long.MaxValue);
        foreach (var building in world.Buildings)
        {
            if (building.City != npc.City || building.Position is not { } at || !recipes.TryGetValue(building.BuildingTypeId, out var recipe)
                || recipe.Lodging is not { } lodging) continue;
            var key = (lodging.NightlyRate > 0 ? 0 : 1, (long)Math.Max(Math.Abs(at.X - center.X), Math.Abs(at.Y - center.Y)), building.Id.Value);
            if (key.CompareTo(bestKey) < 0) { best = building; bestKey = key; }
        }
        return best;
    }

    /// <summary>A célula de rua livre mais perto de <paramref name="from"/> (anel a anel; no mesmo anel, a mais à frente da porta, depois a ordem fixa).</summary>
    private static CellCoord? FreeStreetCell(WorldState world, Npc npc, CellCoord from, CellCoord facing)
    {
        for (int r = 0; r <= SearchRadius; r++)
        {
            CellCoord? best = null;
            long bestAhead = long.MinValue;
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                    var cell = new CellCoord(from.X + dx, from.Y + dy);
                    if (!Free(world, npc, cell)) continue;
                    long ahead = (long)dx * facing.X + (long)dy * facing.Y; // à frente da porta, não colado na parede ao lado
                    if (ahead > bestAhead) { best = cell; bestAhead = ahead; }
                }
            if (best is not null) return best;
        }
        return null;
    }

    private static bool Free(WorldState world, Npc npc, CellCoord cell) =>
        world.Map.TryGetCell(cell, out _) && PlayerGround.BuildingIdAt(world, cell) is null
        && PlayerGround.CrowdAt(world, npc, cell, 0, null, out _) == 0;
}
