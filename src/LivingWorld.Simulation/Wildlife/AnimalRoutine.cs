using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using LivingWorld.Domain.Ecology;
using LivingWorld.Domain.Fauna;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Wildlife;

/// <summary>#1427: onde o bicho está nesta hora e o que faz. A posição salva é a toca (o centro do dia, que o ciclo diário move); o lugar da hora sai
/// de quem ele é e do relógio, sem nada a guardar: dorme na toca, muda de pasto de poucas em poucas horas dentro do seu território, e foge de
/// quem chega perto. A caça e a predação continuam pela conta do dia.</summary>
public static class AnimalRoutine
{
    /// <summary>Horas que o bicho fica no mesmo pasto antes de mudar.</summary>
    private const int HoursPerPlace = 2;
    private const int Tries = 10;

    /// <summary>O lugar e a atividade agora. <paramref name="people"/>: quem está na rua, para o bicho perceber (nulo = ninguém).
    /// <paramref name="fled"/>: para onde ele já correu (<see cref="FleeMemory"/>): a ameaça se mede dali, e não do pasto que ele largou.</summary>
    public static (CellCoord Cell, AnimalActivity? Activity) Now(WorldState world, Animal animal, long tick, PeopleNearby? people, CellCoord? fled = null)
    {
        if (!animal.IsAlive || AnimalBody.BodyOf(world, animal.Species) is not { } body) return (animal.Position, null);
        var activity = AnimalBody.ActivityOf(world, animal, tick);
        var medium = body.Habitat?.Medium ?? AnimalMedium.Land;
        var cell = activity == AnimalActivity.Sleep ? Den(world, body, animal) : Haunt(world, body, animal, tick);
        if (activity is AnimalActivity.Rest or AnimalActivity.Graze)
        {
            if (medium == AnimalMedium.Water) activity = AnimalActivity.Swim;
            else if (medium == AnimalMedium.Air && Roll(animal.Id.Value, Slot(world, animal, tick), 91) < body.Habitat!.FlyingShare) activity = AnimalActivity.Fly;
        }
        if (activity == AnimalActivity.Fly) return (cell, activity);
        if (people is null) return (cell, activity);
        if (fled is { } last && last != cell)
        {
            if (people.Nearest(last, body.AlertCells) is { } chaser)
                return Escape(world, body, animal, last, chaser) is { } on ? (on, AnimalActivity.Flee) : (last, medium == AnimalMedium.Land ? AnimalActivity.Hide : activity);
            // a volta ao pasto não passa por quem o espantou: segue arisco onde parou (a mesma resposta para quem pergunta duas vezes)
            if (!ClearWay(people, last, cell, body.AlertCells)) return (last, AnimalActivity.Flee);
        }
        if (people.Nearest(cell, body.AlertCells) is not { } person) return (cell, activity);
        // quem tem toca ou moita à mão às vezes se agacha e espera passar; os outros correm, e o encurralado se encolhe
        bool crouches = medium == AnimalMedium.Land && body.Shelter > 0 && Roll(animal.Id.Value, Slot(world, animal, tick), 92) < 0.35;
        if (!crouches && Escape(world, body, animal, cell, person) is { } safe) return (safe, AnimalActivity.Flee);
        return (cell, medium == AnimalMedium.Land ? AnimalActivity.Hide : activity);
    }

    /// <summary>O lugar serve à espécie: o meio, a casa que não está em cima, a distância do mar. <paramref name="strict"/>: também o terreno de que gosta.</summary>
    public static bool Fits(WorldState world, SpeciesBody body, CellCoord cell, bool strict = true)
    {
        if (!world.Map.TryGetCell(cell, out var here)) return false;
        var habitat = body.Habitat;
        if (habitat?.Allows(cell.X, cell.Y) == false) return false; // #1371
        switch (habitat?.Medium ?? AnimalMedium.Land)
        {
            case AnimalMedium.Water when !Swims(world, habitat!, here.HasWater, cell): return false;
            case AnimalMedium.Land when here.HasWater: return false;
        }
        if (habitat is not null)
        {
            double sea = world.Map.Geology?.SeaDistanceM(cell) ?? double.PositiveInfinity;
            if (sea > habitat.MaxSeaDistanceM || sea < habitat.MinSeaDistanceM) return false;
            if (strict && habitat.Terrains.Count > 0 && !here.HasWater && !habitat.Terrains.Contains(here.Terrain.Id)) return false;
        }
        return !BuildingGroundIndex.Covered(world, cell);
    }

    /// <summary>A água serve à espécie: tem o fundo de que ela precisa.</summary>
    private static bool Swims(WorldState world, SpeciesHabitat habitat, bool water, CellCoord cell) =>
        water && (habitat.MinWaterDepthM <= 0 || habitat.MinWaterDepthM <= (world.Map.Geology is { } g && g.IsSea(cell) ? g.SeaDepthM(cell) : SpeciesHabitat.FreshDepthM));

    /// <summary>Vai em linha reta de uma célula à outra sem sair do seu meio: o de terra não cruza rio nem mar, o da água não passa por cima da ilha
    /// nem pelo raso. A ave voa por cima.</summary>
    public static bool Reaches(WorldState world, SpeciesBody body, CellCoord from, CellCoord to)
    {
        var medium = body.Habitat?.Medium ?? AnimalMedium.Land;
        if (medium == AnimalMedium.Air) return true;
        int dx = to.X - from.X, dy = to.Y - from.Y, steps = 2 * Math.Max(Math.Abs(dx), Math.Abs(dy)); // de meia em meia célula: não pula a quina
        for (int k = 1; k < steps; k++)
        {
            var cell = new CellCoord(from.X + (int)Math.Round((double)dx * k / steps), from.Y + (int)Math.Round((double)dy * k / steps));
            if (cell == from) continue;
            if (!world.Map.TryGetCell(cell, out var here)) return false;
            if (medium == AnimalMedium.Land ? here.HasWater : !Swims(world, body.Habitat!, here.HasWater, cell)) return false;
        }
        return true;
    }

    private static bool ClearWay(PeopleNearby people, CellCoord from, CellCoord to, int alert)
    {
        int dx = to.X - from.X, dy = to.Y - from.Y, steps = Math.Max(1, Math.Max(Math.Abs(dx), Math.Abs(dy)) / Math.Max(1, alert / 2));
        for (int k = 1; k <= steps; k++)
            if (people.Nearest(new CellCoord(from.X + dx * k / steps, from.Y + dy * k / steps), alert) is not null) return false;
        return true;
    }

    /// <summary>Células do território: as do dado, ou pelo porte (coelho 6, lobo 13).</summary>
    public static int RangeOf(SpeciesBody body) =>
        body.Habitat is { HomeRangeCells: > 0 and var given } ? given : Math.Clamp((int)Math.Sqrt(Math.Sqrt(body.AdultGrams)), 2, 16);

    private static CellCoord Den(WorldState world, SpeciesBody body, Animal animal) => Pick(world, body, animal, animal.Id.Value, -1, Math.Min(2, RangeOf(body)));

    private static CellCoord Haunt(WorldState world, SpeciesBody body, Animal animal, long tick)
    {
        // o bando escolhe junto (a chave é a toca) e se espalha por poucas células; quem anda só escolhe por si
        if (body.Habitat is not { Herd: true }) return Pick(world, body, animal, animal.Id.Value, Slot(world, animal, tick), RangeOf(body));
        long key = animal.Position.X * 100_003L + animal.Position.Y;
        long slot = tick / HoursPerPlace;
        var meet = Pick(world, body, animal, key, slot, RangeOf(body));
        for (int k = 0; k < Tries; k++)
        {
            var own = new CellCoord(meet.X + (int)(Roll(animal.Id.Value, slot, 2 * k) * 5) - 2, meet.Y + (int)(Roll(animal.Id.Value, slot, 2 * k + 1) * 5) - 2);
            if (Fits(world, body, own) && Reaches(world, body, animal.Position, own)) return own;
        }
        return meet;
    }

    /// <summary>Cada um muda de lugar na sua hora: o bairro inteiro não anda no mesmo minuto.</summary>
    private static long Slot(WorldState world, Animal animal, long tick) => (tick + animal.Id.Value % HoursPerPlace) / HoursPerPlace;

    /// <summary>Uma célula do território sorteada por quem escolhe e pela vez: a primeira que serve; na falta, uma do seu meio; senão, a toca.</summary>
    private static CellCoord Pick(WorldState world, SpeciesBody body, Animal animal, long who, long slot, int range)
    {
        CellCoord? loose = null;
        for (int k = 0; k < Tries; k++)
        {
            var cell = new CellCoord(
                animal.Position.X + (int)(Roll(who, slot, 2 * k) * (2 * range + 1)) - range,
                animal.Position.Y + (int)(Roll(who, slot, 2 * k + 1) * (2 * range + 1)) - range);
            bool best = Fits(world, body, cell);
            if ((!best && (loose is not null || !Fits(world, body, cell, strict: false))) || !Reaches(world, body, animal.Position, cell)) continue;
            if (best) return cell;
            loose = cell;
        }
        return loose ?? animal.Position;
    }

    /// <summary>Para onde corre de <paramref name="person"/> quem está em <paramref name="at"/>: sempre para mais longe dela, reto ou aberto para um lado,
    /// sem deixar de vez o seu território; nulo = encurralado, fica.</summary>
    private static CellCoord? Escape(WorldState world, SpeciesBody body, Animal animal, CellCoord at, CellCoord person)
    {
        int dx = at.X - person.X, dy = at.Y - person.Y, far = 3 * RangeOf(body) + body.AlertCells;
        if (dx == 0 && dy == 0) dx = 1;
        double length = Math.Sqrt(dx * dx + dy * dy);
        foreach (double run in new[] { body.AlertCells + 3.0, 3.0 })
            foreach (var (cos, sin) in new[] { (1.0, 0.0), (0.8, 0.6), (0.8, -0.6), (0.35, 0.94), (0.35, -0.94) })
            {
                var to = new CellCoord(
                    at.X + (int)Math.Round((dx * cos - dy * sin) / length * run),
                    at.Y + (int)Math.Round((dx * sin + dy * cos) / length * run));
                if (Math.Max(Math.Abs(to.X - animal.Position.X), Math.Abs(to.Y - animal.Position.Y)) <= far
                    && Fits(world, body, to, strict: false) && Reaches(world, body, at, to)) return to;
            }
        return null;
    }

    /// <summary>Um número de 0 a 1 que sai só de quem, quando e para quê: o mesmo em toda leitura (a mistura do porte do animal).</summary>
    private static double Roll(long who, long when, int salt)
    {
        ulong z = unchecked((ulong)who * 0x9E3779B97F4A7C15UL ^ (ulong)when * 0xD1B54A32D192ED03UL ^ (ulong)(salt + 1) * 0xA24BAED4963EE407UL);
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
        return ((z ^ (z >> 31)) >> 11) * (1.0 / (1UL << 53));
    }
}

/// <summary>#1427: quem está por perto, em quadras: um bicho pergunta pelas nove em volta, não pelo mundo inteiro.</summary>
public sealed class PeopleNearby
{
    private const int Block = 8;
    private readonly Dictionary<(int, int), List<CellCoord>> _blocks = [];

    public PeopleNearby(WorldState world)
    {
        foreach (var npc in world.Npcs)
        {
            if (!npc.IsAlive) continue;
            var at = npc.CurrentLocation;
            if (BuildingGroundIndex.Covered(world, at)) continue; // dentro de casa não assusta ninguém
            var key = (at.X >> 3, at.Y >> 3);
            if (!_blocks.TryGetValue(key, out var list)) _blocks[key] = list = [];
            list.Add(at);
        }
    }

    /// <summary>A pessoa mais perto até <paramref name="cells"/> células (empate: menor linha, depois coluna), ou nula.</summary>
    public CellCoord? Nearest(CellCoord from, int cells)
    {
        if (cells <= 0 || _blocks.Count == 0) return null;
        CellCoord? best = null;
        long bestD2 = (long)cells * cells + 1;
        int reach = (cells + Block - 1) / Block;
        for (int by = (from.Y >> 3) - reach; by <= (from.Y >> 3) + reach; by++)
            for (int bx = (from.X >> 3) - reach; bx <= (from.X >> 3) + reach; bx++)
            {
                if (!_blocks.TryGetValue((bx, by), out var list)) continue;
                foreach (var at in list)
                {
                    long dx = at.X - from.X, dy = at.Y - from.Y, d2 = dx * dx + dy * dy;
                    if (d2 > bestD2 || (d2 == bestD2 && best is { } b && (at.Y, at.X).CompareTo((b.Y, b.X)) >= 0)) continue;
                    (best, bestD2) = (at, d2);
                }
            }
        return bestD2 <= (long)cells * cells ? best : null;
    }
}

/// <summary>#1427: para onde cada bicho espantado correu, enquanto o mundo está aberto. É só do que se mostra: não entra no save nem na conta do dia,
/// e quem reabre o mundo o acha no pasto da hora.</summary>
public sealed class FleeMemory
{
    private static readonly ConditionalWeakTable<WorldState, FleeMemory> Worlds = [];
    private readonly ConcurrentDictionary<long, CellCoord> _fled = [];

    public static FleeMemory Of(WorldState world) => Worlds.GetOrCreateValue(world);

    /// <summary>O lugar e a atividade agora, contando com a fuga em curso.</summary>
    public (CellCoord Cell, AnimalActivity? Activity) Now(WorldState world, Animal animal, long tick, PeopleNearby? people)
    {
        CellCoord? fled = _fled.TryGetValue(animal.Id.Value, out var last) ? last : null;
        var now = AnimalRoutine.Now(world, animal, tick, people, fled);
        if (now.Activity == AnimalActivity.Flee || (fled is { } stays && now.Cell == stays)) _fled[animal.Id.Value] = now.Cell;
        else if (fled is not null) _fled.TryRemove(animal.Id.Value, out _);
        return now;
    }
}
