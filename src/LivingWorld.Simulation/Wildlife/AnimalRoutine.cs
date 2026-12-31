using LivingWorld.Domain.Ecology;
using LivingWorld.Domain.Fauna;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Population;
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

    /// <summary>O lugar e a atividade agora. <paramref name="people"/>: quem está na rua, para o bicho perceber (nulo = ninguém).</summary>
    public static (CellCoord Cell, AnimalActivity? Activity) Now(WorldState world, Animal animal, long tick, PeopleNearby? people)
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
        if (people?.Nearest(cell, body.AlertCells) is not { } person) return (cell, activity);
        // quem tem toca ou moita à mão às vezes se agacha e espera passar; os outros correm, e o encurralado se encolhe
        bool crouches = medium == AnimalMedium.Land && body.Shelter > 0 && Roll(animal.Id.Value, Slot(world, animal, tick), 92) < 0.35;
        if (!crouches && Escape(world, body, cell, person) is { } safe) return (safe, AnimalActivity.Flee);
        return (cell, medium == AnimalMedium.Land ? AnimalActivity.Hide : activity);
    }

    /// <summary>O lugar serve à espécie: o meio, a casa que não está em cima, a distância do mar. <paramref name="strict"/>: também o terreno de que gosta.</summary>
    public static bool Fits(WorldState world, SpeciesBody body, CellCoord cell, bool strict = true)
    {
        if (!world.Map.TryGetCell(cell, out var here)) return false;
        var habitat = body.Habitat;
        switch (habitat?.Medium ?? AnimalMedium.Land)
        {
            case AnimalMedium.Water when !here.HasWater: return false;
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
            if (Fits(world, body, own)) return own;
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
                animal.Position.X + (int)Math.Floor((Roll(who, slot, 2 * k) * 2 - 1) * (range + 0.999)),
                animal.Position.Y + (int)Math.Floor((Roll(who, slot, 2 * k + 1) * 2 - 1) * (range + 0.999)));
            if (Fits(world, body, cell)) return cell;
            if (loose is null && Fits(world, body, cell, strict: false)) loose = cell;
        }
        return loose ?? animal.Position;
    }

    /// <summary>Para onde corre de <paramref name="person"/>: em linha reta para longe, ou de lado se ali não dá; nulo = encurralado, fica.</summary>
    private static CellCoord? Escape(WorldState world, SpeciesBody body, CellCoord at, CellCoord person)
    {
        int dx = at.X - person.X, dy = at.Y - person.Y;
        if (dx == 0 && dy == 0) dx = 1;
        double length = Math.Sqrt(dx * dx + dy * dy), run = body.AlertCells + 3;
        foreach (var (cos, sin) in new[] { (1.0, 0.0), (0.7, 0.7), (0.7, -0.7), (0.0, 1.0), (0.0, -1.0) })
        {
            var to = new CellCoord(
                person.X + (int)Math.Round((dx * cos - dy * sin) / length * run),
                person.Y + (int)Math.Round((dx * sin + dy * cos) / length * run));
            if (Fits(world, body, to, strict: false)) return to;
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
