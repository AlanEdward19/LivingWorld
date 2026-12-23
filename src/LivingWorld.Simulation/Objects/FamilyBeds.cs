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

    /// <summary>#894: onde quem chega se deita agora (<see cref="VacantBedOf"/>), andar e célula. Nulo: o chão.</summary>
    internal static FurnitureSpot? VacantSpotOf(WorldState world, Npc npc, Building home)
    {
        if (world.ObjectCatalog is not { } catalog || catalog.FamilyBedsFor(home.BuildingTypeId) is null || home.Position is not { } origin) return null;
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } household) return null;
        return VacantBedOf(world, npc, household, home) is { } bed ? LyingOn(world, home, catalog, origin, bed) : null;
    }

    /// <summary>#894: a cama em que quem chega se deita agora: a dele, que só divide com o próprio cônjuge. Se outro ainda dorme nela (a conta mudou com ele deitado), até a noite seguinte vale uma cama de
    /// solteiro vazia, ou a que falta na casa (quem está na dele vai precisar de uma). A cama de casal dos outros ele não toma, mesmo vazia: os donos ainda vão deitar. Nulo: sem leito agora.</summary>
    internal static SleepPlace.Spot? VacantBedOf(WorldState world, Npc npc, Household household, Building home)
    {
        if (world.ObjectCatalog is not { } catalog || BedOf(world, npc, household, home) is not { } own) return null;
        var pieces = HomeFurniture.Of(home, catalog);
        if (SleepPlace.Taken(world, home, catalog, pieces, own.Piece, npc, own.Use.SleepPlaces > 1 ? npc.Spouse : null) == 0) return own;
        while (true)
        {
            var spots = SleepPlace.SpotsOf(catalog, pieces);
            for (int i = 0; i < spots.Length; i++)
                if (spots[i] is { IsBed: true, Use.SleepPlaces: 1 } other && SleepPlace.Taken(world, home, catalog, pieces, i, npc) == 0) return other;
            if (home.FamilyBeds >= catalog.FamilyBedsFor(home.BuildingTypeId)!.Max) return null;
            home.FamilyBeds++;
            world.TouchBuildings();
            pieces = HomeFurniture.Of(home, catalog);
        }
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

    /// <summary>#182: o descanso (0 a 1) de quem dorme no chão de casa: quem não tem leito nela, porque todas as camas que cabem já têm dono, e quem tem o seu, mas o achou ocupado e se deitou no chão esta
    /// noite (<see cref="VacantBedOf"/>). Só lê; nulo para os outros, sem <c>floorRest</c> no dado e enquanto a casa ainda pode ganhar uma cama (a dele entra quando ele se deita).</summary>
    public static double? FloorRestOf(WorldState world, Npc npc, Household household)
    {
        if (household.Dwelling is not { } dwelling) return null;
        if (FullHouse(world, dwelling) is not { } full) return null; // enquanto cabe mais uma cama ninguém fica sem
        foreach (var id in full.OnFloor)
            if (id == npc.Id) return full.FloorRest;
        if (npc.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Sleep || npc.Interior is not { } inside || inside.Building != dwelling) return null;
        foreach (var bed in full.Beds)
            if (bed.Cell == inside.LocalCell && bed.Floor == inside.Floor.Value) return null; // o caso de quase toda noite, sem procurar o móvel sob o corpo
        return world.FindBuilding(dwelling) is { } home && SleepPlace.Of(world, home, npc) is null ? full.FloorRest : null;
    }

    /// <summary>#182: a parte dos moradores do prédio que dorme no chão (0 a 1): a casa sem leito para todos é uma casa apinhada (<c>Quarter.HomeSqualor</c>).</summary>
    public static double FloorShare(WorldState world, Building house) =>
        FullHouse(world, house.Id) is { People: > 0 } full ? full.OnFloor.Length / (double)full.People : 0;

    /// <summary>A casa que já não ganha cama nenhuma (chegou ao máximo do dado): o descanso do chão dela, quantos moram ali e quem não tem leito. Guardado por casa, porque a pergunta corre várias vezes por
    /// pessoa a cada hora; refeito quando muda a casa, a mobília ou a gente dela (<see cref="Stamp"/>). Derivado, fora do hash.</summary>
    private sealed class Sleepers
    {
        public Stamp At;
        public double FloorRest;
        public int People;
        public NpcId[] OnFloor = [];
        public FurnitureSpot[] Beds = [];
        public IReadOnlyList<HomePiece>? Furniture;
    }

    /// <summary>De quando é a conta: o mundo, o catálogo, a casa (camas postas e obra) e os contadores do processo que andam quando muda uma planta, uma moradia ou quem mora com quem.</summary>
    private readonly struct Stamp(WorldState world, ObjectCatalog catalog, Building home)
    {
        private readonly WorldState _world = world;
        private readonly ObjectCatalog _catalog = catalog;
        private readonly (int Beds, int Edit) _home = (home.FamilyBeds, home.Edit?.Version ?? -1);
        private readonly (long Layouts, long Homes, long Residents) _process = (Building.LayoutVersion, Household.LocationVersion, Household.ResidentsVersion);

        public bool Same(in Stamp other) => ReferenceEquals(_world, other._world) && ReferenceEquals(_catalog, other._catalog)
            && _home.Beds == other._home.Beds && _home.Edit == other._home.Edit
            && _process.Residents == other._process.Residents && _process.Homes == other._process.Homes && _process.Layouts == other._process.Layouts;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Building, Sleepers> SleepersByHome = [];

    /// <summary>Quem dorme no chão da casa cheia; nulo nas outras: a pergunta de toda noite sai aqui, sem olhar a mobília.</summary>
    private static Sleepers? FullHouse(WorldState world, BuildingId id)
    {
        if (world.ObjectCatalog is not { FamilyBeds: not null } catalog || world.FindBuilding(id) is not { FamilyBeds: > 0 } home) return null;
        // lido antes de contar: a mudança no meio da conta a refaz na próxima pergunta
        var now = new Stamp(world, catalog, home);
        if (SleepersByHome.TryGetValue(home, out var known) && known.At.Same(now)) return known;
        if (catalog.FamilyBedsFor(home.BuildingTypeId) is not { FloorRest: { } rest } rule || home.FamilyBeds < rule.Max) return null;

        int people = 0, floor = 0, all = 0;
        var families = world.HouseholdsIn(home.Id);
        for (int f = 0; f < families.Count; f++) all += families[f].Members.Count;
        Span<NpcId> onFloor = all <= 64 ? stackalloc NpcId[64] : new NpcId[all];
        for (int f = 0; f < families.Count; f++)
        {
            var members = families[f].Members;
            for (int i = 0; i < members.Count; i++)
            {
                if (world.FindNpc(members[i]) is not { IsAlive: true } npc) continue;
                people++;
                if (PieceOf(world, npc, families[f], home) is null) onFloor[floor++] = npc.Id;
            }
        }

        known ??= SleepersByHome.GetOrCreateValue(home);
        if (!onFloor[..floor].SequenceEqual(known.OnFloor)) known.OnFloor = onFloor[..floor].ToArray(); // quase sempre os mesmos: a mudança foi noutra casa
        var pieces = HomeFurniture.Of(home, catalog);
        if (!ReferenceEquals(known.Furniture, pieces)) (known.Furniture, known.Beds) = (pieces, BedsOf(world, home, catalog, pieces));
        (known.At, known.FloorRest, known.People) = (now, rest, people);
        return known;
    }

    /// <summary>Onde o corpo se deita em cada cama da casa.</summary>
    private static FurnitureSpot[] BedsOf(WorldState world, Building home, ObjectCatalog catalog, IReadOnlyList<HomePiece> pieces)
    {
        var beds = new List<FurnitureSpot>();
        foreach (var spot in SleepPlace.SpotsOf(catalog, pieces))
            if (spot is { IsBed: true } bed && home.Position is { } origin && LyingOn(world, home, catalog, origin, bed) is { } at) beds.Add(at);
        return [.. beds];
    }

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
            var spots = SleepPlace.SpotsOf(catalog, pieces);
            for (int i = 0; i < spots.Length; i++) free[i] = spots[i] is { IsBed: true };
            var (piece, floorTurn) = Choose(world, npc, household, families, spots, free);
            if (piece >= 0) return (spots[piece], -1);
            if (floorTurn < 0 || home.FamilyBeds >= rule.Max) return (null, floorTurn);
            home.FamilyBeds = Math.Min(rule.Max, home.FamilyBeds + floorTurn + 1); // a dele e a de quem escolhe antes dele
            world.TouchBuildings();
        }
    }

    /// <summary>O índice da cama do morador ou, sem cama, quantos do prédio ficam no chão antes dele (-1 e -1: não mora ali).</summary>
    private static (int Piece, int FloorTurn) Choose(WorldState world, Npc npc, Household household, IReadOnlyList<Household> families, SleepPlace.Spot?[] spots, Span<bool> free)
    {
        int onFloor = 0;
        for (int f = 0; f < families.Count; f++)
        {
            var family = families[f];
            if (family.IsEmpty) continue;
            var (first, second) = SharersOf(world, family);
            int shared = -1;
            for (int i = 0; i < free.Length && shared < 0; i++)
                if (free[i] && spots[i] is { Use.SleepPlaces: > 1 }) shared = i;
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
