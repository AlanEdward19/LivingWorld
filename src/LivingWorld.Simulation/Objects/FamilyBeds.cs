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
        return PieceOf(world, npc, household, home) is { } bed ? LyingOn(world, home, world.ObjectCatalog, origin, bed) : null;
    }

    /// <summary>#894: onde quem chega se deita agora: a cama dele; se outro ainda dorme nela (a conta mudou com ele deitado), a primeira cama vazia, até a noite seguinte. Nulo: o chão.</summary>
    internal static FurnitureSpot? VacantSpotOf(WorldState world, Npc npc, Building home)
    {
        if (world.ObjectCatalog is not { } catalog || catalog.FamilyBedsFor(home.BuildingTypeId) is null || home.Position is not { } origin) return null;
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } household || household.Dwelling != home.Id) return null;
        if (PieceOf(world, npc, household, home) is not { } bed) return null;
        var pieces = HomeFurniture.Of(home, catalog);
        if (SleepPlace.Taken(world, home, catalog, pieces, bed.Piece, npc) < bed.Use.SleepPlaces) return LyingOn(world, home, catalog, origin, bed);
        for (int i = 0; i < pieces.Count; i++)
            if (SleepPlace.SpotOf(catalog, pieces, i) is { IsBed: true } other && SleepPlace.Taken(world, home, catalog, pieces, i, npc) == 0) return LyingOn(world, home, catalog, origin, other);
        return null;
    }

    private static FurnitureSpot? LyingOn(WorldState world, Building home, ObjectCatalog catalog, CellCoord origin, SleepPlace.Spot bed)
    {
        var known = Lying.GetValue(HomeFurniture.Of(home, catalog), static pieces => new FurnitureSpot?[pieces.Count]);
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
        household.Dwelling is { } dwelling && FullHouse(world, dwelling) is var (home, rest) && Array.IndexOf(SleepersOf(world, home).OnFloor, npc.Id) >= 0 ? rest : null;

    /// <summary>#182: a parte dos moradores do prédio que dorme no chão (0 a 1): a casa sem leito para todos é uma casa apinhada (<c>Quarter.HomeSqualor</c>).</summary>
    public static double FloorShare(WorldState world, Building house)
    {
        if (FullHouse(world, house.Id) is not var (home, _)) return 0;
        var sleepers = SleepersOf(world, home);
        return sleepers.People == 0 ? 0 : sleepers.OnFloor.Length / (double)sleepers.People;
    }

    /// <summary>Quem mora na casa cheia e não tem leito nela, guardado por casa: a pergunta corre várias vezes por pessoa a cada hora. Refeito quando muda a mobília, a ordem das famílias, um morador, um
    /// casal ou alguém morre (<see cref="ResidentsKey"/>). Derivado, fora do hash.</summary>
    private sealed record Sleepers(WorldState World, IReadOnlyList<HomePiece> Pieces, ulong Key, int People, NpcId[] OnFloor);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Building, Sleepers> SleepersByHome = [];

    private static Sleepers SleepersOf(WorldState world, Building home)
    {
        var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
        var families = world.HouseholdsIn(home.Id);
        ulong key = ResidentsKey(world, families);
        if (SleepersByHome.TryGetValue(home, out var known) && known.Key == key && ReferenceEquals(known.Pieces, pieces) && ReferenceEquals(known.World, world)) return known;
        int people = 0;
        var onFloor = new List<NpcId>();
        for (int f = 0; f < families.Count; f++)
        {
            var members = families[f].Members;
            for (int i = 0; i < members.Count; i++)
            {
                if (world.FindNpc(members[i]) is not { IsAlive: true } npc) continue;
                people++;
                if (PieceOf(world, npc, families[f], home) is null) onFloor.Add(npc.Id);
            }
        }

        SleepersByHome.AddOrUpdate(home, known = new Sleepers(world, pieces, key, people, [.. onFloor]));
        return known;
    }

    /// <summary>A gente da casa resumida num número: as famílias na ordem, o chefe, cada morador, se vive e com quem é casado (tudo o que decide a cama de cada um, além da mobília).</summary>
    private static ulong ResidentsKey(WorldState world, IReadOnlyList<Household> families)
    {
        ulong key = 14695981039346656037UL;
        for (int f = 0; f < families.Count; f++)
        {
            var family = families[f];
            Add(-family.Id.Value - 1); // o negativo separa uma família da outra
            Add(family.Head.Value);
            var members = family.Members;
            for (int i = 0; i < members.Count; i++)
            {
                Add(members[i].Value);
                Add(world.FindNpc(members[i]) is { IsAlive: true } npc ? npc.Spouse?.Value ?? -1 : -2);
            }
        }

        return key;

        void Add(long value) => key = LivingWorld.Domain.Cities.Spatial.StableHash.Mix((long)(key ^ (ulong)value) + 1);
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

    /// <summary>A conta é do prédio inteiro, família por família na ordem em que chegaram à casa: quem já morava ali não troca de cama, e o hóspede fica com o que sobra. Em cada família, o casal (ou o
    /// chefe sozinho) fica com a primeira cama de casal livre e cada um dos outros com a primeira cama livre; depois das camas, o chão, um lugar para cada um.</summary>
    private static (SleepPlace.Spot? Bed, int FloorTurn) PlaceOf(WorldState world, Npc npc, Household household, Building home)
    {
        if (world.ObjectCatalog is not { } catalog || catalog.FamilyBedsFor(home.BuildingTypeId) is not { } rule) return (null, -1);
        var families = world.HouseholdsIn(home.Id);
        int count = HomeFurniture.Of(home, catalog).Count; // a cama a mais não muda o número de peças: o lugar dela já estava reservado
        Span<bool> free = count <= 256 ? stackalloc bool[count] : new bool[count];
        while (true)
        {
            var pieces = HomeFurniture.Of(home, catalog);
            for (int i = 0; i < pieces.Count; i++) free[i] = SleepPlace.SpotOf(catalog, pieces, i) is { IsBed: true };
            var (piece, floorTurn) = Choose(world, npc, household, families, catalog, pieces, free);
            if (piece >= 0) return (SleepPlace.SpotOf(catalog, pieces, piece), -1);
            if (floorTurn < 0 || home.FamilyBeds >= rule.Max) return (null, floorTurn);
            home.FamilyBeds = Math.Min(rule.Max, home.FamilyBeds + floorTurn + 1); // a dele e a de quem escolhe antes dele
            world.TouchBuildings();
        }
    }

    /// <summary>O índice da cama do morador ou, sem cama, quantos do prédio ficam no chão antes dele (-1 e -1: não mora ali).</summary>
    private static (int Piece, int FloorTurn) Choose(WorldState world, Npc npc, Household household, IReadOnlyList<Household> families, ObjectCatalog catalog, IReadOnlyList<HomePiece> pieces, Span<bool> free)
    {
        int onFloor = 0;
        for (int f = 0; f < families.Count; f++)
        {
            var family = families[f];
            if (family.IsEmpty) continue;
            var (first, second) = SharersOf(world, family);
            int shared = -1;
            for (int i = 0; i < free.Length && shared < 0; i++)
                if (free[i] && SleepPlace.SpotOf(catalog, pieces, i) is { Use.SleepPlaces: > 1 }) shared = i;
            if (shared >= 0) free[shared] = false;
            int couple = second is null ? 1 : 2;
            var members = family.Members;
            bool mine = family.Id == household.Id;
            int before = shared >= 0 ? members.Count - couple : members.Count; // quantos da família escolhem uma cama só sua (antes dele, se é a dele)
            if (mine)
            {
                bool shares = npc.Id == first || npc.Id == second;
                if (shares && shared >= 0) return (shared, -1);
                before = shares ? npc.Id == first ? 0 : 1 : shared >= 0 ? 0 : couple; // sem a cama de casal, os dois entram na conta dos outros
                for (int i = 0; i < members.Count && !shares; i++)
                    if (members[i].Value < npc.Id.Value && members[i] != first && members[i] != second) before++;
            }

            for (int i = 0; i < free.Length; i++)
            {
                if (!free[i]) continue;
                if (before == 0) { if (mine) return (i, -1); break; }
                free[i] = false;
                before--;
            }

            onFloor += before;
            if (mine) return (-1, onFloor);
        }

        return (-1, -1);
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
