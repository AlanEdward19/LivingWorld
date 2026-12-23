using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Naming;

namespace LivingWorld.Simulation.Cities.Houses;

/// <summary>#186: como o povo chama a casa aberta e como o observador a lê. A palavra do que ela faz sai da língua da cultura de quem
/// atende (a mesma palavra para o mesmo verbo em toda a cultura) com o nome próprio dessa pessoa; a descrição se compõe do que rende,
/// do maior para o menor. Não há lista de estabelecimentos: outra mistura dá outra descrição.</summary>
internal static class HouseNaming
{
    /// <summary>O nome próprio: a palavra da cultura para o que mais rende e o primeiro nome de quem atende.</summary>
    public static string NameOf(WorldState world, HouseAct act, Npc keeper)
    {
        // sorteio de uso único por cultura e verbo: a palavra não muda e nenhum stream fica no snapshot
        var rng = world.Rng.OneShot($"house-word|{keeper.Culture.Id}|{(int)act}");
        string word = CultureNaming.Of(world, keeper.Culture).NewPlaceName(rng);
        int cut = keeper.Name.IndexOf(' ');
        return $"{word} de {(cut > 0 ? keeper.Name[..cut] : keeper.Name)}";
    }

    /// <summary>O que a casa é para quem olha: o que mais rende primeiro, e o resto que ela também faz; com oficina no mesmo prédio, o
    /// ofício entra na conta.</summary>
    public static string Describe(WorldState world, Building building)
    {
        int trades = 0;
        foreach (var w in world.Workplaces)
            if (w.Building == building.Id && !w.Closed) trades++;
        return Describe(world, building, trades);
    }

    /// <summary>A mesma descrição com os ofícios abertos no prédio já contados.</summary>
    public static string Describe(WorldState world, Building building, int trades)
    {
        var parts = new List<string>();
        if (building.Open is { } open)
        {
            var dominant = open.Dominant;
            parts.Add(Word(dominant));
            foreach (var act in Enum.GetValues<HouseAct>())
                if (act != dominant && Does(open, act)) parts.Add(Word(act));
        }
        if (trades > 0 && (parts.Count > 0 || trades > 1 || CityOccupancy.IsDwelling(world, building.BuildingTypeId)))
            parts.Add(trades == 1 ? "ofício" : $"{trades} ofícios");
        return parts.Count == 0 ? "" : "casa de " + string.Join(", ", parts.Take(parts.Count - 1)) + (parts.Count > 1 ? " e " : "") + parts[^1];
    }

    private static bool Does(OpenHouse open, HouseAct act) => act switch
    {
        HouseAct.Bed => open.Beds > 0,
        HouseAct.Meal => open.Seats > 0,
        _ => open.Year[(int)act] + open.Month[(int)act] > 0,
    };

    private static string Word(HouseAct act) => act switch
    {
        HouseAct.Bed => "pouso",
        HouseAct.Meal => "mesa",
        _ => "venda",
    };
}
