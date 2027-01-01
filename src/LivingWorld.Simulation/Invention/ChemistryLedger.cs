using System.Text.Json.Serialization;
using LivingWorld.Domain.Invention;

namespace LivingWorld.Simulation.Invention;

/// <summary>Quem vive um problema do corpo que ninguém resolveu (#177): uma linha por pessoa e problema (0 = filhos demais; &gt; 0 = a
/// doença). Frustração em minutos, até quando está ocupado preparando, tentativas, falhas e a última mistura que não serviu.</summary>
public readonly record struct ChemistryMind(
    long NpcId, int Target, int FrustrationMinutes, long BusyUntilTick = 0, int Attempts = 0, int Failures = 0, string? LastTried = null);

/// <summary>Quem usa um preparado todo mês para não engravidar (#177) e com que fidelidade ele é feito (a de quem fornece).</summary>
public readonly record struct PreparationUse(long NpcId, int PreparationId, long SinceTick, short FidelityPm);

/// <summary>O que uma pessoa acha que um preparado faz (#177). Nasce como suspeita, com a esperança de quem o imaginou
/// (<see cref="PriorPm"/>), e só os casos que ela viu a mudam: <see cref="Good"/> de <see cref="Trials"/> deram certo.
/// <see cref="HarmPm"/>: o mal que já viu ele fazer. <see cref="Confirmed"/>: passou por casos bastantes, ou aprendeu de quem confirmou.</summary>
public readonly record struct KnownPreparation(long NpcId, int DesignId, short FidelityPm, DesignOrigin Origin, long SinceTick,
    int PriorPm, int HarmPm = 0, int Trials = 0, int Good = 0, bool Confirmed = false)
{
    /// <summary>Quanto acredita que ajuda (‰): a esperança pesa dois casos.</summary>
    [JsonIgnore] public int PerceivedPm => (2 * PriorPm + 1000 * Good) / (2 + Trials);

    /// <summary>O que pesa na escolha: o efeito percebido, como sai das mãos dela, menos o mal percebido.</summary>
    [JsonIgnore] public int WorthPm => PerceivedPm * FidelityPm / 1000 - HarmPm;
}

/// <summary>#936: quem prepara para alguém: desde quando contam os minutos livres que já deu, quantos foram, e as doses colhidas que guarda (e de quando são).</summary>
public sealed record Preparer(long NpcId, long SinceTick, int Minutes, IReadOnlyList<Ingredient> Stock, long StockTick);

/// <summary>O que a química guarda no mundo (#177, canônico): preparados em que alguém acredita, quem sabe fazer (por pessoa e preparado),
/// quem busca solução (por pessoa e problema), quem usa (por pessoa) e os que se perderam. Nasce com o primeiro problema vivido: sem
/// bloco de química o campo não existe. Só muda por aqui, para a versão do livro andar junto.</summary>
public sealed class ChemistryLedger
{
    public List<Preparation> Preparations { get; init; } = [];
    public List<KnownPreparation> Known { get; init; } = [];
    public List<ChemistryMind> Minds { get; init; } = [];
    public List<PreparationUse> Users { get; init; } = [];
    public List<DesignTombstone> Lost { get; init; } = [];

    /// <summary>#936, por pessoa; nulo até alguém preparar algo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SortedDictionary<long, Preparer>? Preparers { get; set; }

    internal void PutPreparer(Preparer preparer)
    {
        (Preparers ??= [])[preparer.NpcId] = preparer;
        Version++;
    }

    [JsonIgnore] internal long Version { get; private set; }

    internal Preparation? Find(int id)
    {
        foreach (var p in Preparations) if (p.Id == id) return p; // poucos por mundo
        return null;
    }

    internal bool Solves(int target)
    {
        foreach (var p in Preparations) if (p.Target == target) return true;
        return false;
    }

    internal void Add(Preparation preparation)
    {
        if (Find(preparation.Id) is not null) return;
        Preparations.Add(preparation);
        Version++;
    }

    /// <summary>Alguém confirmou a suspeita pela primeira vez: passa a contar como invenção.</summary>
    internal bool Confirm(int id, long tick)
    {
        int i = Preparations.FindIndex(p => p.Id == id);
        if (i < 0 || Preparations[i].ConfirmedTick is not null) return false;
        Preparations[i] = Preparations[i] with { ConfirmedTick = tick };
        Version++;
        return true;
    }

    /// <summary>Ninguém mais sabe: o que foi confirmado deixa lápide; a suspeita largada some.</summary>
    internal void Bury(Preparation preparation, DesignTombstone? stone)
    {
        Preparations.Remove(preparation);
        if (stone is { } s) Lost.Add(s);
        Version++;
    }

    // --- quem sabe ---

    internal int KnownIndex(long npcId, int preparationId)
    {
        int lo = 0, hi = Known.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            var k = Known[mid];
            int cmp = k.NpcId != npcId ? k.NpcId.CompareTo(npcId) : k.DesignId.CompareTo(preparationId);
            if (cmp == 0) return mid;
            if (cmp < 0) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    internal bool Knows(long npcId, int preparationId) => KnownIndex(npcId, preparationId) >= 0;

    /// <summary>Quem já o conhece melhora a mão e guarda o que viu.</summary>
    internal void Learn(KnownPreparation known)
    {
        int i = KnownIndex(known.NpcId, known.DesignId);
        if (i < 0) Known.Insert(~i, known);
        else if (Known[i].FidelityPm < known.FidelityPm || (known.Confirmed && !Known[i].Confirmed))
            Known[i] = Known[i] with { FidelityPm = Math.Max(Known[i].FidelityPm, known.FidelityPm), Confirmed = Known[i].Confirmed || known.Confirmed };
        else return;
        Version++;
    }

    internal void PutKnown(int index, KnownPreparation known)
    {
        if (Known[index] == known) return;
        Known[index] = known;
        Version++;
    }

    internal void Unlearn(long npcId, int preparationId)
    {
        int i = KnownIndex(npcId, preparationId);
        if (i < 0) return;
        Known.RemoveAt(i);
        Version++;
    }

    /// <summary>O preparado em que a pessoa mais confia contra o problema (<see cref="KnownPreparation.WorthPm"/>); padrão = nenhum que valha.</summary>
    internal KnownPreparation KnownFor(long npcId, int target, bool confirmed = false)
    {
        KnownPreparation best = default;
        int i = KnownIndex(npcId, 0);
        for (i = i >= 0 ? i : ~i; i < Known.Count && Known[i].NpcId == npcId; i++)
            if (Known[i].WorthPm > best.WorthPm && (Known[i].Confirmed || !confirmed) && Find(Known[i].DesignId)?.Target == target) best = Known[i];
        return best;
    }

    // --- quem busca solução ---

    internal int MindIndex(long npcId, int target)
    {
        int lo = 0, hi = Minds.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            var m = Minds[mid];
            int cmp = m.NpcId != npcId ? m.NpcId.CompareTo(npcId) : m.Target.CompareTo(target);
            if (cmp == 0) return mid;
            if (cmp < 0) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    internal ChemistryMind MindOf(long npcId, int target)
    {
        int i = MindIndex(npcId, target);
        return i >= 0 ? Minds[i] : new ChemistryMind(npcId, target, 0);
    }

    internal void PutMind(ChemistryMind mind)
    {
        int i = MindIndex(mind.NpcId, mind.Target);
        if (i < 0) Minds.Insert(~i, mind);
        else if (Minds[i] == mind) return;
        else Minds[i] = mind;
        Version++;
    }

    internal void DropMind(long npcId, int target)
    {
        int i = MindIndex(npcId, target);
        if (i < 0) return;
        Minds.RemoveAt(i);
        Version++;
    }

    // --- quem usa ---

    internal int UserIndex(long npcId)
    {
        int lo = 0, hi = Users.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            long id = Users[mid].NpcId;
            if (id == npcId) return mid;
            if (id < npcId) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    internal void PutUser(PreparationUse use)
    {
        int i = UserIndex(use.NpcId);
        if (i < 0) Users.Insert(~i, use);
        else if (Users[i] == use) return;
        else Users[i] = use;
        Version++;
    }

    internal void StopUse(long npcId)
    {
        int i = UserIndex(npcId);
        if (i < 0) return;
        Users.RemoveAt(i);
        Version++;
    }

    /// <summary>Tudo o que era da pessoa sai do livro; devolve os preparados que ela sabia (em ordem de id).</summary>
    internal List<int> Forget(long npcId)
    {
        var forgotten = new List<int>();
        int i = KnownIndex(npcId, 0);
        i = i >= 0 ? i : ~i;
        while (i < Known.Count && Known[i].NpcId == npcId) { forgotten.Add(Known[i].DesignId); Known.RemoveAt(i); }
        int m = MindIndex(npcId, 0);
        m = m >= 0 ? m : ~m;
        bool minds = m < Minds.Count && Minds[m].NpcId == npcId;
        while (m < Minds.Count && Minds[m].NpcId == npcId) Minds.RemoveAt(m);
        if (forgotten.Count > 0 || minds) Version++;
        if (Preparers?.Remove(npcId) == true) Version++;
        StopUse(npcId);
        return forgotten;
    }
}

/// <summary>Contagem de medição da química (volátil: só o relatório lê).</summary>
public sealed class ChemistryTally
{
    public long Attempts, IdeasDiscarded, Suspicions, NoEffect, Poisonous, Inventions, Taught, Lost;
    public long GestationsLost, NewbornsHarmed, Prepared, PreparerMinutes, NoHandsFree;
    public long Treated, FreeSupplies, Sales, SaleCoins, CouldNotPay;
    public long PoisonDeaths, HealthLost;
    public long UseStarts, UseMonths, UseFailures, UseStopsNoSupply, UseStopsIllness, UseStopsOther;
}
