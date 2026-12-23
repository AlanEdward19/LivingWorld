using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>#516: a cama de cada um na casa de família, pelo dado (<c>FamilyBeds</c> do catálogo de objetos). O casal divide a cama que dorme dois; cada um dos outros moradores
/// tem a sua, na ordem de quem chegou à casa há mais tempo (o id), a mesma toda noite. Quem não tem lugar põe uma cama a mais (a enxerga) na hora de deitar, até o máximo do dado:
/// a família que cresce ganha a cama quando precisa dela, e a cama fica (<see cref="Building.FamilyBeds"/>). Vale igual para o NPC e para o corpo do jogador que o motor põe para
/// dormir. Sem a regra no dado, nada muda.</summary>
public static class FamilyBeds
{
    /// <summary>Põe na casa as camas de que a família precisa (o começo do mundo, com a gente já morando nela).</summary>
    public static void Furnish(WorldState world, Household household)
    {
        if (household.Dwelling is not { } dwelling || world.FindBuilding(dwelling) is not { } home) return;
        for (int i = 0; i < household.Members.Count; i++)
            if (world.FindNpc(household.Members[i]) is { IsAlive: true } npc) PieceOf(world, npc, household, home);
    }

    /// <summary>O lugar em que <paramref name="npc"/> se deita na cama dele (andar e célula local); nulo sem a regra no dado, fora da casa dele ou sem cama que caiba.</summary>
    public static FurnitureSpot? SpotOf(WorldState world, Npc npc, Building home)
    {
        if (world.ObjectCatalog?.FamilyBedsFor(home.BuildingTypeId) is null || home.Position is not { } origin) return null;
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } household || household.Dwelling != home.Id) return null;
        if (PieceOf(world, npc, household, home) is not { } bed) return null;
        var known = Lying.GetValue(HomeFurniture.Of(home, world.ObjectCatalog), static pieces => new FurnitureSpot?[pieces.Count]);
        if (known[bed.Piece] is { } same) return same;
        if (ObjectUsage.Resolve(world, home.Id.Value, bed.Piece, bed.Use.Id) is not { IsSuccess: true, Value: { } target }) return null;
        var spot = new FurnitureSpot(target.Floor, new CellCoord(target.Cell.X - origin.X, target.Cell.Y - origin.Y), 0);
        known[bed.Piece] = spot;
        return spot;
    }

    /// <summary>Onde o corpo se deita em cada peça, por mobília já planejada (a lista muda quando a casa muda): a conta do ponto de uso não se refaz a cada noite de cada pessoa. Derivado, fora do hash.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<HomePiece>, FurnitureSpot?[]> Lying = [];

    /// <summary>#182: o descanso (0 a 1) de quem mora na casa e não tem leito nela, porque todas as camas que cabem já têm dono: ele dorme no chão. Só lê; nulo para quem tem leito, sem
    /// <c>floorRest</c> no dado e enquanto a casa ainda pode ganhar uma cama (a dele entra quando ele se deita).</summary>
    public static double? FloorRestOf(WorldState world, Npc npc, Household household) =>
        household.Dwelling is { } dwelling && FullHouse(world, dwelling) is var (home, rest) && PieceOf(world, npc, household, home) is null ? rest : null;

    /// <summary>#182: a parte dos moradores do prédio que dorme no chão (0 a 1): a casa sem leito para todos é uma casa apinhada (<c>Quarter.HomeSqualor</c>).</summary>
    public static double FloorShare(WorldState world, Building house)
    {
        if (FullHouse(world, house.Id) is not var (home, _)) return 0;
        int people = 0, floor = 0;
        foreach (var household in world.HouseholdsIn(home.Id))
        {
            for (int i = 0; i < household.Members.Count; i++)
            {
                if (world.FindNpc(household.Members[i]) is not { IsAlive: true } npc) continue;
                people++;
                if (PieceOf(world, npc, household, home) is null) floor++;
            }
        }

        return people == 0 ? 0 : floor / (double)people;
    }

    /// <summary>A casa que já não ganha cama nenhuma (chegou ao máximo do dado) e o descanso do chão dela; nulo nas outras: a pergunta de toda noite sai aqui, sem olhar a mobília.</summary>
    private static (Building Home, double FloorRest)? FullHouse(WorldState world, BuildingId id) =>
        world.ObjectCatalog is { FamilyBeds: not null } catalog && world.FindBuilding(id) is { FamilyBeds: > 0 } home
        && catalog.FamilyBedsFor(home.BuildingTypeId) is { FloorRest: { } rest } rule && home.FamilyBeds >= rule.Max ? (home, rest) : null;

    /// <summary>A cama do morador; se todas têm dono e ainda cabe, põe mais uma na casa. Nulo sem a regra ou sem lugar para mais uma.</summary>
    private static SleepPlace.Spot? PieceOf(WorldState world, Npc npc, Household household, Building home) => PlaceOf(world, npc, household, home).Bed;

    /// <summary>A cama do morador na casa dele (<see cref="SpotOf"/> dá o lugar do corpo nela); nulo se ele não tem leito.</summary>
    internal static SleepPlace.Spot? BedOf(WorldState world, Npc npc, Household household, Building home) => household.Dwelling == home.Id ? PieceOf(world, npc, household, home) : null;

    /// <summary>A vez (0, 1, 2...) de <paramref name="npc"/> entre os do prédio que não têm leito: cada um no seu pedaço de chão, também com duas famílias na casa. Nulo sem a regra ou para quem tem leito.</summary>
    internal static int? FloorTurnOf(WorldState world, Npc npc, Household household, Building home) =>
        household.Dwelling == home.Id && PlaceOf(world, npc, household, home) is { Bed: null, FloorTurn: >= 0 and var turn } ? turn : null;

    /// <summary>A conta é do prédio inteiro, não do domicílio: os recém-casados que foram morar com os pais dormem noutra cama, e não na dos donos. Cada cama de casal leva um casal, na ordem em que as
    /// famílias chegaram à casa; a que sobra é de um chefe sozinho. Os outros têm uma cama cada, família por família, e depois das camas o chão, um lugar para cada um.</summary>
    private static (SleepPlace.Spot? Bed, int FloorTurn) PlaceOf(WorldState world, Npc npc, Household household, Building home)
    {
        if (world.ObjectCatalog is not { } catalog || catalog.FamilyBedsFor(home.BuildingTypeId) is not { } rule) return (null, -1);
        var families = world.HouseholdsIn(home.Id);
        int couples = 0, sharers = 0;
        for (int f = 0; f < families.Count; f++)
        {
            if (families[f].IsEmpty) continue;
            sharers++;
            if (families.Count > 1 && SharersOf(world, families[f]).Second is not null) couples++; // com uma família só a ordem não importa
        }

        while (true)
        {
            var pieces = HomeFurniture.Of(home, catalog);
            int doubles = 0;
            for (int i = 0; i < pieces.Count && doubles < sharers; i++)
                if (IsDouble(catalog, pieces, i)) doubles++;
            var (own, mine) = TurnOf(world, npc, household, families, couples, doubles);
            int before = 0, shared = 0;
            for (int i = 0; i < pieces.Count; i++)
            {
                if (SleepPlace.SpotOf(catalog, pieces, i) is not { IsBed: true } spot) continue;
                if (shared < doubles && spot.Use.SleepPlaces > 1) { if (shared++ == own) return (spot, -1); }
                else if (own < 0 && before++ == mine) return (spot, -1);
            }

            if (home.FamilyBeds >= rule.Max) return (null, Math.Max(0, mine - before));
            home.FamilyBeds++;
            world.TouchBuildings();
        }
    }

    private static bool IsDouble(ObjectCatalog catalog, IReadOnlyList<HomePiece> pieces, int i) => SleepPlace.SpotOf(catalog, pieces, i) is { IsBed: true, Use.SleepPlaces: > 1 };

    /// <summary>A cama de casal do morador (a ordem dela entre as <paramref name="doubles"/> que têm dono, ou -1) ou, sem ela, quantos do prédio escolhem cama antes dele.</summary>
    private static (int Double, int Turn) TurnOf(WorldState world, Npc npc, Household household, IReadOnlyList<Household> families, int couples, int doubles)
    {
        int couple = 0, alone = couples, turn = 0;
        for (int f = 0; f < families.Count; f++)
        {
            var family = families[f];
            if (family.IsEmpty) continue;
            var (first, second) = SharersOf(world, family);
            int order = second is not null ? couple++ : alone++;
            bool hasDouble = order < doubles;
            var members = family.Members;
            if (family.Id != household.Id)
            {
                turn += hasDouble ? members.Count - (second is null ? 1 : 2) : members.Count;
                continue;
            }

            if (npc.Id == first || npc.Id == second) return hasDouble ? (order, 0) : (-1, npc.Id == first ? turn : turn + 1);
            if (!hasDouble) turn += second is null ? 1 : 2; // sem a cama de casal, os dois entram na conta dos outros
            for (int i = 0; i < members.Count; i++)
                if (members[i].Value < npc.Id.Value && members[i] != first && members[i] != second) turn++;
            return (-1, turn);
        }

        return (-1, turn);
    }

    /// <summary>Quem divide a cama de casal: o chefe da casa e o cônjuge que mora com ele; sem isso, o primeiro casal da casa; sem casal, o chefe sozinho.</summary>
    private static (NpcId First, NpcId? Second) SharersOf(WorldState world, Household household)
    {
        if (SpouseAtHome(world, household, household.Head) is { } own) return (household.Head, own);
        var members = household.Members;
        for (int i = 0; i < members.Count; i++)
            if (SpouseAtHome(world, household, members[i]) is { } other) return (members[i], other);
        return (household.Head, null);
    }

    private static NpcId? SpouseAtHome(WorldState world, Household household, NpcId id)
    {
        if (world.FindNpc(id) is not { IsAlive: true, Spouse: { } spouse }) return null;
        var members = household.Members;
        for (int i = 0; i < members.Count; i++)
            if (members[i] == spouse) return world.FindNpc(spouse) is { IsAlive: true } ? spouse : null;
        return null;
    }
}
