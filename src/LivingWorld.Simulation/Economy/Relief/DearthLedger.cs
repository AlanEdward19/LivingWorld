using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Economy.Relief;

/// <summary>A cozinha de um celeiro no dia (#191): quando abriu, as refeições que ele pode servir e as que já serviu.</summary>
public sealed record KitchenDay(long Workplace, long Budget, long Served, long Opened);

/// <summary>Uma boca chamada hoje por esta cozinha.</summary>
public sealed record CalledMouth(long Npc, long Workplace);

/// <summary>A última refeição da panela desta pessoa.</summary>
public sealed record FedMouth(long Npc, long Tick);

/// <summary>Uma casa que comeu do socorro e o último tick em que isso aconteceu.</summary>
public sealed record RelievedHouse(long House, long Tick);

/// <summary>Quem já sabe que a panela deste celeiro acabou hoje.</summary>
public sealed record KitchenOver(long Npc, long Workplace);

/// <summary>As refeições da panela que alguém leva nas mãos para quem não pôde ir.</summary>
public sealed record MealsInHand(long Npc, long Units);

/// <summary>O estado do socorro na carestia: as cozinhas abertas, em ordem de oficina, e as casas socorridas há pouco, em ordem de casa. Em ano
/// normal as duas listas estão vazias e o mundo não guarda nada.</summary>
public sealed class DearthLedger
{
    [JsonInclude] public List<KitchenDay> Kitchens { get; private set; } = [];
    [JsonInclude] public List<RelievedHouse> Relieved { get; private set; } = [];

    /// <summary>Em ordem de pessoa e celeiro; vale até a panela do dia seguinte. Nulo sem ninguém.</summary>
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<KitchenOver>? Over { get; private set; }

    /// <summary>Em ordem de pessoa. Nulo sem ninguém.</summary>
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<MealsInHand>? Hands { get; private set; }

    /// <summary>O rol de quem já comeu, em ordem de pessoa: na panela curta, quem não comeu é chamado antes. Nulo sem ninguém.</summary>
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<FedMouth>? Fed { get; private set; }

    /// <summary>As bocas chamadas hoje, em ordem de pessoa. Nulo quando a panela dá para todos.</summary>
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<CalledMouth>? Roll { get; private set; }

    [JsonIgnore] public bool IsEmpty => Kitchens.Count == 0 && Relieved.Count == 0 && Over is null && Hands is null && Fed is null && Roll is null;

    private static int Order(KitchenOver a, long npc, long workplace) => a.Npc != npc ? a.Npc.CompareTo(npc) : a.Workplace.CompareTo(workplace);

    /// <summary>A posição da notícia, ou o complemento de onde ela entraria.</summary>
    private int OverAt(long npc, long workplace)
    {
        int lo = 0, hi = (Over?.Count ?? 0) - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2, c = Order(Over![mid], npc, workplace);
            if (c == 0) return mid;
            if (c < 0) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    internal bool KnowsOver(long npc, long workplace) => Over is not null && OverAt(npc, workplace) >= 0;

    internal void LearnOver(long npc, long workplace)
    {
        if (OverAt(npc, workplace) is < 0 and var at) (Over ??= []).Insert(~at, new KitchenOver(npc, workplace));
    }

    private int RollAt(long npc)
    {
        int lo = 0, hi = (Roll?.Count ?? 0) - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (Roll![mid].Npc == npc) return mid;
            if (Roll[mid].Npc < npc) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    internal bool OnRoll(long npc) => RollAt(npc) >= 0;

    internal bool HasRoll(long workplace)
    {
        if (Roll is not null) foreach (var r in Roll) if (r.Workplace == workplace) return true;
        return false;
    }

    internal void PutOnRoll(long npc, long workplace)
    {
        if (RollAt(npc) is < 0 and var at) (Roll ??= []).Insert(~at, new CalledMouth(npc, workplace));
    }

    /// <summary>Apaga o rol deste celeiro e o dos que ainda vão abrir hoje (a manhã corre em ordem de id): o de ontem não tira ninguém do de hoje.</summary>
    internal void ClearRoll(long workplace)
    {
        if (Roll is null) return;
        Roll.RemoveAll(r => r.Workplace >= workplace);
        if (Roll.Count == 0) Roll = null;
    }

    private int FedAt(long npc)
    {
        int lo = 0, hi = (Fed?.Count ?? 0) - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (Fed![mid].Npc == npc) return mid;
            if (Fed[mid].Npc < npc) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    /// <summary>O tick da última refeição, ou -1.</summary>
    internal long LastMeal(long npc) => FedAt(npc) is >= 0 and var at ? Fed![at].Tick : -1;

    internal void Ate(long npc, long tick)
    {
        int at = FedAt(npc);
        if (at >= 0) Fed![at] = new FedMouth(npc, tick);
        else (Fed ??= []).Insert(~at, new FedMouth(npc, tick));
    }

    internal void DropFed(Predicate<FedMouth> gone)
    {
        if (Fed is null) return;
        Fed.RemoveAll(gone);
        if (Fed.Count == 0) Fed = null;
    }

    internal long InHands(long npc)
    {
        if (Hands is null) return 0;
        foreach (var h in Hands) if (h.Npc == npc) return h.Units;
        return 0;
    }

    internal void Take(long npc)
    {
        var hands = Hands ??= [];
        int at = 0;
        while (at < hands.Count && hands[at].Npc < npc) at++;
        if (at < hands.Count && hands[at].Npc == npc) hands[at] = hands[at] with { Units = hands[at].Units + 1 };
        else hands.Insert(at, new MealsInHand(npc, 1));
    }

    internal void DropHands(Predicate<MealsInHand> gone)
    {
        if (Hands is null) return;
        Hands.RemoveAll(gone);
        if (Hands.Count == 0) Hands = null;
    }

    internal int IndexOf(long workplace)
    {
        for (int i = 0; i < Kitchens.Count; i++) if (Kitchens[i].Workplace == workplace) return i;
        return -1;
    }

    /// <summary>Abre (ou fecha, com zero) a cozinha do dia; devolve o que ela serviu no dia anterior.</summary>
    internal void Set(long workplace, long budget, long now)
    {
        int i = IndexOf(workplace);
        if (i >= 0) Kitchens.RemoveAt(i);
        if (Over is not null && Over.RemoveAll(o => o.Workplace == workplace) >= 0 && Over.Count == 0) Over = null; // panela nova, notícia velha
        if (budget <= 0) return;
        int at = 0;
        while (at < Kitchens.Count && Kitchens[at].Workplace < workplace) at++;
        Kitchens.Insert(at, new KitchenDay(workplace, budget, 0, now));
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

/// <summary>Quantas refeições a cozinha deu: comidas no lugar e levadas a quem não podia ir (#191). Só relatório.</summary>
public sealed class DearthMealTally
{
    public long Served { get; set; }
    public long TakenHome { get; set; }
}
