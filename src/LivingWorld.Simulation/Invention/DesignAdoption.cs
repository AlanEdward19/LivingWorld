using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Invention;

/// <summary>O que uma cidade ou uma cultura "tem" (#175): os designs que alguém vivo dela sabe fazer e os que existem nas casas dela. Nada é
/// guardado: quando o último que sabia morre e a última peça se acaba, ela deixa de ter; quem se muda ou é absorvido leva o saber junto.</summary>
public static class DesignAdoption
{
    /// <summary>O que uma cultura tem de um design: quantos sabem, em quantas cidades há quem saiba ou peça, e quantas peças.</summary>
    public readonly record struct Hold(int Knowers, int Cities, int Items);

    /// <summary>Por cidade, os designs que ela tem.</summary>
    public static Dictionary<CityId, HashSet<int>> ByCity(WorldState world)
    {
        var byCity = new Dictionary<CityId, HashSet<int>>();
        if (world.Invention is not { } ledger) return byCity;
        foreach (var known in ledger.Known)
            if (world.FindNpc(new NpcId(known.NpcId)) is { IsAlive: true } npc) Add(npc.City, known.DesignId);
        foreach (var item in ledger.Items)
            if (world.FindHousehold(new HouseholdId(item.HouseholdId)) is { } home) Add(home.City, item.DesignId);
        return byCity;

        void Add(CityId city, int design)
        {
            if (!byCity.TryGetValue(city, out var set)) byCity[city] = set = [];
            set.Add(design);
        }
    }

    /// <summary>Os designs que a cultura tem agora, por id: a pessoa conta pela cultura dela, a peça pela de quem mora na casa.</summary>
    public static SortedDictionary<int, Hold> OfCulture(WorldState world, CultureId culture)
    {
        var holds = new SortedDictionary<int, Hold>();
        if (world.Invention is not { } ledger) return holds;
        var cities = new Dictionary<int, HashSet<CityId>>();
        foreach (var known in ledger.Known)
            if (world.FindNpc(new NpcId(known.NpcId)) is { IsAlive: true } npc && npc.Culture == culture) Count(known.DesignId, npc.City, 1, 0);
        foreach (var item in ledger.Items)
            if (world.FindHousehold(new HouseholdId(item.HouseholdId)) is { } home
                && home.Members.Any(m => world.FindNpc(m) is { IsAlive: true } npc && npc.Culture == culture)) Count(item.DesignId, home.City, 0, 1);
        return holds;

        void Count(int design, CityId city, int knowers, int items)
        {
            if (!cities.TryGetValue(design, out var seen)) cities[design] = seen = [];
            seen.Add(city);
            var hold = holds.GetValueOrDefault(design);
            holds[design] = new Hold(hold.Knowers + knowers, seen.Count, hold.Items + items);
        }
    }
}
