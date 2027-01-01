using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#314: onde a pessoa dorme em casa. Quem o motor põe para dormir (a rotina, a hora de deitar, a volta à cama de madrugada) deitava na célula do último
/// uso (o vaso, a mesa da cozinha, a TV): a ocupação horária só levava à cama quem estava fora do prédio. Agora o sono começa na peça de dormir: a cama com lugar
/// (<see cref="ObjectUseDef.Sleeps"/>: a de casal leva dois), senão a peça onde se cochila (o sofá). Quem o sono crítico pega sentado na peça de cochilar
/// (abaixo de <c>NeedCritical.below.sleep</c>) não levanta: cochila ali. O corpo conduzido anda até a cama pelo uso <c>sleep</c> (<see cref="ObjectUsage"/>).
/// Sem estado novo: o lugar é a célula do corpo dentro da casa, e a peça é a que a cobre.</summary>
public static class SleepPlace
{
    /// <summary>Uma peça de dormir da casa: o índice na mobília, o descritor e o uso que dá o lugar (a cama: o que delega a dormir; o sofá: o que tem <c>sleeps</c>).</summary>
    public readonly record struct Spot(int Piece, ObjectDescriptor Descriptor, ObjectUseDef Use)
    {
        /// <summary>A cama (o uso delega a dormir), e não a peça onde se cochila.</summary>
        public bool IsBed => Use.Action == (int)ActionType.Sleep;
    }

    /// <summary>Põe quem começou a dormir em casa na peça de dormir (a pessoa que ninguém conduz, ou o corpo conduzido no livre-arbítrio, com as necessidades do catálogo). Verdadeiro se o corpo ficou numa peça de dormir.
    /// #284: o corpo conduzido que a vontade própria pôs para dormir (a ordem "à toa" do jogador) dormia onde estava, fora do prédio até a passada de ocupação (sem ouvir barulho); a ordem do jogador segue dele.</summary>
    public static bool Settle(WorldState world, Npc npc, TickContext? ctx = null)
    {
        if (npc.ControllerId is not null && npc.ControlledAction is not (null or ActionType.Idle) || npc.ExtraNeeds is null || world.ObjectCatalog is not { } catalog) return false;
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { Dwelling: { } dwelling } household) return false;
        if (npc.CurrentLocation != household.Location && Players.PlayerGround.InsideBuilding(world, npc) != dwelling.Value) return false; // #316: em casa é também a célula da casa em que o corpo anda (o guarda-roupa da troca para o pijama), não só a da porta
        if (world.FindBuilding(dwelling) is not { Position: not null } home) return false;
        var pieces = HomeFurniture.Of(home, catalog);
        bool eachHasOwn = catalog.FamilyBedsFor(home) is not null; // #516: a cama é a da pessoa, e não a primeira com lugar
        var own = eachHasOwn ? FamilyBeds.VacantBedOf(world, npc, household, home) : null; // #894: ou outra, se alguém que não é o cônjuge ainda dorme nela
        pieces = HomeFurniture.Of(home, catalog); // a casa pode ter ganhado uma cama
        if (Under(world, home, catalog, pieces, npc) is { } here && (here.IsBed ? eachHasOwn ? here.Piece == own?.Piece : !BesideAnotherFamily(world, home, catalog, pieces, here.Piece, npc) : Exhausted(world, npc)))
            return Put(world, npc, home, here, ctx); // já está na cama (voltou a dormir) ou o sono crítico o pegou no sofá: fica
        if (own is { } bed && Put(world, npc, home, bed, ctx)) return true;

        for (int pass = eachHasOwn ? 1 : 0; pass < 2; pass++) // a cama com lugar primeiro; sem ela, onde se cochila
            for (int i = 0; i < pieces.Count; i++)
                if (SpotOf(catalog, pieces, i) is { } spot && spot.IsBed == (pass == 0) && Taken(world, home, catalog, pieces, i, npc) < spot.Use.SleepPlaces && !BesideAnotherFamily(world, home, catalog, pieces, i, npc))
                    return Put(world, npc, home, spot, ctx);
        if (eachHasOwn || world.HouseholdsIn(home.Id).Count > 1) // sem leito nem sofá: o pedaço de chão dele, e não a célula do último uso
        {
            var (_, floor, cell) = BuildingOccupancySystem.Place(npc.Id, home, false, catalog, BuildingOccupancySystem.SleeperRank(world, npc, home, false));
            PutAt(world, npc, home, floor, cell, ctx);
        }

        return false;
    }

    /// <summary>A mobília da casa de <paramref name="npc"/> mudou (a cama trocada pela boa, movida, vendida): quem da casa dorme fora de uma peça de dormir vai para a que ficou.</summary>
    public static void AfterFurnitureChange(WorldState world, Npc npc)
    {
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { Dwelling: { } dwelling } || world.FindBuilding(dwelling) is not { } home) return;
        foreach (var family in world.HouseholdsIn(home.Id))
            foreach (var id in family.Members)
                if (world.FindNpc(id) is { IsAlive: true, CurrentAction: ActionType.Sleep, ExtraNeeds: not null } sleeper && Of(world, home, sleeper) is null) Settle(world, sleeper);
    }

    /// <summary>#1367: o uso conjunto <paramref name="useId"/> é deitar com alguém numa cama (o uso escondido de uma peça em que se dorme).</summary>
    internal static bool LiesTogether(WorldState world, string useId)
    {
        if (world.ObjectCatalog is not { } catalog) return false;
        for (int o = 0; o < catalog.Objects.Count; o++)
        {
            if (catalog.Objects[o].Uses is not { } uses) continue;
            bool bed = false, here = false;
            for (int u = 0; u < uses.Count; u++)
            {
                bed |= uses[u].Action == (int)ActionType.Sleep;
                here |= uses[u].Hidden && uses[u].Id == useId;
            }

            if (bed && here) return true;
        }

        return false;
    }

    /// <summary>A peça de dormir sob quem dorme (a cama ou o sofá), ou nula; para o cliente desenhar o corpo nela e com a pose do uso.</summary>
    public static Spot? Of(WorldState world, Building building, Npc npc) =>
        npc.CurrentAction == ActionType.Sleep && world.ObjectCatalog is { } catalog ? Under(world, building, catalog, HomeFurniture.Of(building, catalog), npc) : null;

    /// <summary>O lugar de dormir da peça <paramref name="i"/> (a cama antes do cochilo), ou nulo.</summary>
    internal static Spot? SpotOf(ObjectCatalog catalog, IReadOnlyList<HomePiece> pieces, int i) => SpotsOf(catalog, pieces)[i];

    /// <summary>A peça de dormir de cada peça da casa (nula: não é de dormir). Guardada por mobília já planejada (a lista muda quando a casa ou o catálogo muda): quem procura a sua cama pergunta de todas. Derivado, fora do hash.</summary>
    internal static Spot?[] SpotsOf(ObjectCatalog catalog, IReadOnlyList<HomePiece> pieces)
    {
        if (Spots.TryGetValue(pieces, out var known) && ReferenceEquals(known.Catalog, catalog)) return known.All;
        var all = new Spot?[pieces.Count];
        for (int i = 0; i < all.Length; i++) all[i] = Find(catalog, pieces, i);
        Spots.AddOrUpdate(pieces, new Known(catalog, all));
        return all;
    }

    private sealed record Known(ObjectCatalog Catalog, Spot?[] All);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<HomePiece>, Known> Spots = [];

    private static Spot? Find(ObjectCatalog catalog, IReadOnlyList<HomePiece> pieces, int i)
    {
        if (pieces[i].Spot is null || catalog.Find(pieces[i].Id) is not { Uses: { } uses } descriptor) return null;
        ObjectUseDef? doze = null;
        for (int u = 0; u < uses.Count; u++)
        {
            if (uses[u].Action == (int)ActionType.Sleep && uses[u].SleepPlaces > 0) return new Spot(i, descriptor, uses[u]);
            if (doze is null && uses[u].Sleeps > 0) doze = uses[u];
        }

        return doze is null ? null : new Spot(i, descriptor, doze);
    }

    /// <summary>A peça de dormir cuja pegada cobre a célula do corpo dentro do prédio, ou nula.</summary>
    private static Spot? Under(WorldState world, Building building, ObjectCatalog catalog, IReadOnlyList<HomePiece> pieces, Npc npc)
    {
        if (npc.Interior is not { } inside || inside.Building != building.Id) return null;
        for (int i = 0; i < pieces.Count; i++)
            if (pieces[i].Spot is { } at && at.Floor == inside.Floor.Value && Covers(catalog, pieces, i, inside.LocalCell) && SpotOf(catalog, pieces, i) is { } spot)
                return spot;
        return null;
    }

    private static bool Covers(ObjectCatalog catalog, IReadOnlyList<HomePiece> pieces, int piece, CellCoord cell)
    {
        var known = Bodies.GetValue(pieces, static all => new CellCoord[]?[all.Count]);
        if (known[piece] is not { } cells)
        {
            var at = pieces[piece].Spot!.Value;
            known[piece] = cells = [.. FurnitureBody.Of(catalog.Find(pieces[piece].Id), at.Cell, at.Facing).Cells];
        }

        return Array.IndexOf(cells, cell) >= 0;
    }

    /// <summary>As células de cada peça, por mobília já planejada (a lista muda quando a casa muda): a pergunta corre a cada um que se deita. Derivado, fora do hash.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<HomePiece>, CellCoord[]?[]> Bodies = [];

    /// <summary>Quantos da casa (de todas as famílias dela), fora <paramref name="self"/> e <paramref name="spouse"/>, já dormem na peça (ou vão até ela pelo uso, o corpo conduzido).</summary>
    internal static int Taken(WorldState world, Building home, ObjectCatalog catalog, IReadOnlyList<HomePiece> pieces, int piece, Npc self, LivingWorld.Domain.Shared.NpcId? spouse = null)
    {
        int count = 0;
        var at = pieces[piece].Spot!.Value;
        var families = world.HouseholdsIn(home.Id);
        for (int f = 0; f < families.Count; f++) // por índice: a conta corre a cada um que se deita, sem alocar
        {
            var members = families[f].Members;
            for (int i = 0; i < members.Count; i++)
            {
                if (members[i] == self.Id || members[i] == spouse || world.FindNpc(members[i]) is not { IsAlive: true } other) continue;
                if (other.BodyTask is { Action: ObjectUsage.Action } task && task.Building == home.Id.Value && task.Piece == piece) count++;
                else if (other.CurrentAction == ActionType.Sleep && other.Interior is { } inside && inside.Building == home.Id && inside.Floor.Value == at.Floor
                         && Covers(catalog, pieces, piece, inside.LocalCell)) count++;
            }
        }

        return count;
    }

    /// <summary>#1367: já dorme na peça alguém de outra família do prédio, que não é o cônjuge: a cama de casal só se divide com a gente de casa.</summary>
    private static bool BesideAnotherFamily(WorldState world, Building home, ObjectCatalog catalog, IReadOnlyList<HomePiece> pieces, int piece, Npc self)
    {
        var families = world.HouseholdsIn(home.Id);
        if (families.Count < 2) return false;
        var at = pieces[piece].Spot!.Value;
        for (int f = 0; f < families.Count; f++)
        {
            if (families[f].Id == self.Household) continue;
            var members = families[f].Members;
            for (int i = 0; i < members.Count; i++)
                if (members[i] != self.Spouse && world.FindNpc(members[i]) is { IsAlive: true } other
                    && (other.BodyTask is { Action: ObjectUsage.Action } task && task.Building == home.Id.Value && task.Piece == piece
                        || other.CurrentAction == ActionType.Sleep && other.Interior is { } inside && inside.Building == home.Id && inside.Floor.Value == at.Floor && Covers(catalog, pieces, piece, inside.LocalCell))) return true;
        }

        return false;
    }

    /// <summary>O sono abaixo da linha crítica do dado (<c>NeedCritical.below.sleep</c>): quem está assim não levanta do sofá para ir à cama.</summary>
    private static bool Exhausted(WorldState world, Npc npc) =>
        CriticalNeeds.RulesOf(world) is { } rules && rules.Below.TryGetValue("sleep", out double line)
        && (HomeLife.Value(world, npc, "sleep", world.CurrentDate.TotalMilliseconds) ?? 100) < line;

    /// <summary>O corpo no lugar do uso da peça (o mesmo de quem a usa: o meio da cama, o assento do sofá). #325: com <paramref name="ctx"/>, o caminho até ela abre as portas e faz os passos (quem vai deitar com o outro já dormindo).</summary>
    private static bool Put(WorldState world, Npc npc, Building home, Spot spot, TickContext? ctx)
    {
        if (ObjectUsage.Resolve(world, home.Id.Value, spot.Piece, spot.Use.Id) is not { IsSuccess: true, Value: { } target }) return false;
        var origin = home.Position!.Value;
        var local = new CellCoord(target.Cell.X - origin.X, target.Cell.Y - origin.Y);
        return PutAt(world, npc, home, new FloorLevel(target.Floor), local, ctx);
    }

    private static bool PutAt(WorldState world, Npc npc, Building home, FloorLevel floor, CellCoord local, TickContext? ctx)
    {
        if (npc.Interior is { } inside && inside.Building == home.Id && inside.Floor == floor && inside.LocalCell == local) return true;
        if (ctx is not null && npc.Interior is { } from && from.Building == home.Id) Doors.Trip(world, ctx, npc, home, from.Floor.Value, from.LocalCell, floor.Value, local);
        return InteriorEntry.TryEnter(world, npc, home.Id, floor, local).IsSuccess;
    }
}
