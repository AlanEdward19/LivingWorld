using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Economy.Relief;

/// <summary>A cozinha de um celeiro no dia (#191): as refeições que ele pode servir e as que já serviu.</summary>
public sealed record KitchenDay(long Workplace, long Budget, long Served);

/// <summary>Uma casa que comeu do socorro e o último tick em que isso aconteceu.</summary>
public sealed record RelievedHouse(long House, long Tick);

/// <summary>O estado do socorro na carestia: as cozinhas abertas, em ordem de oficina, e as casas socorridas há pouco, em ordem de casa. Em ano
/// normal as duas listas estão vazias e o mundo não guarda nada.</summary>
public sealed class DearthLedger
{
    [JsonInclude] public List<KitchenDay> Kitchens { get; private set; } = [];
    [JsonInclude] public List<RelievedHouse> Relieved { get; private set; } = [];

    [JsonIgnore] public bool IsEmpty => Kitchens.Count == 0 && Relieved.Count == 0;

    internal int IndexOf(long workplace)
    {
        for (int i = 0; i < Kitchens.Count; i++) if (Kitchens[i].Workplace == workplace) return i;
        return -1;
    }

    /// <summary>Abre (ou fecha, com zero) a cozinha do dia; devolve o que ela serviu no dia anterior.</summary>
    internal void Set(long workplace, long budget)
    {
        int i = IndexOf(workplace);
        if (i >= 0) Kitchens.RemoveAt(i);
        if (budget <= 0) return;
        int at = 0;
        while (at < Kitchens.Count && Kitchens[at].Workplace < workplace) at++;
        Kitchens.Insert(at, new KitchenDay(workplace, budget, 0));
    }

    internal void Remember(long house, long tick)
    {
        int at = 0;
        while (at < Relieved.Count && Relieved[at].House < house) at++;
        if (at < Relieved.Count && Relieved[at].House == house) Relieved[at] = new RelievedHouse(house, tick);
        else Relieved.Insert(at, new RelievedHouse(house, tick));
    }

    internal long LastRelief(long house)
    {
        foreach (var r in Relieved) if (r.House == house) return r.Tick;
        return -1;
    }
}
