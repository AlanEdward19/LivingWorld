using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Core;

/// <summary>#1143: duas casas (ids) que dividem o pote de água.</summary>
public sealed record PotPair(long A, long B);

/// <summary>#771: o poder que a pessoa escolheu e ainda não usou.</summary>
public sealed record ChosenPower(NpcId NpcId, LivingWorld.Domain.Extraordinary.PendingPowerInvocation Power);

// Parte de WorldState — o que o mundo salvo no meio do passo fino precisa lembrar para seguir igual (#771).
public sealed partial class WorldState
{
    /// <summary>O último tick foi fino (<see cref="FineTime"/>): a entrada no passo fino, que adianta os despertares de quem já devia ter
    /// saído (#594), já aconteceu. Era memória do relógio: o mundo salvo no meio da hora e reaberto "entrava" de novo e refazia os
    /// despertares. Nulo no mundo de hora em hora, omitido do snapshot e do hash (fica idêntico ao de antes); save antigo abre nulo e a
    /// entrada roda no primeiro tick fino, como sempre rodou ao reabrir.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? InFineStep { get; private set; }

    /// <summary>O relógio anota o passo do tick que vai rodar; <paramref name="fine"/> falso volta a nulo.</summary>
    internal void NoteStep(bool fine)
    {
        bool? now = fine ? true : null;
        if (InFineStep == now) return;
        InFineStep = now;
        CanonicalHashCache.MarkPropertyDirty(nameof(InFineStep));
    }

    /// <summary>A fila de <see cref="PendingTradeContacts"/> no meio da hora: sem ela, o evento da primeira compra sumia do mundo reaberto.
    /// Vazia, sai do snapshot; nunca entra no hash (só a fila de depois da passada da hora existe de hora em hora).</summary>
    [Volatile, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<LivingWorld.Simulation.Economy.Trade.TradeContact>? OpenTradeContacts => PendingTradeContacts.Count > 0 ? PendingTradeContacts : null;

    /// <summary>O valor do trabalho calculado hoje (<see cref="LivingWorld.Simulation.Economy.Labor.LaborValueIndex"/> vale o dia inteiro): o
    /// mundo reaberto à tarde refazia a conta com os preços da tarde e quem procurava emprego escolhia outra vaga. Nulo antes da primeira
    /// consulta do dia; fora do hash.</summary>
    [Volatile, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Simulation.Economy.Labor.LaborOfDay? LaborOfDay => LivingWorld.Simulation.Economy.Labor.LaborValueIndex.OfToday(this);

    /// <summary>Quem divide o pote de água com quem, na conta de hoje (de favor e quem acolhe): quem foi morar de favor depois dela só entra na de
    /// amanhã. Nulo se ninguém a pediu ainda; fora do hash.</summary>
    [Volatile, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PotPair>? PotsOfDay => LivingWorld.Simulation.Economy.Supply.WaterFetch.PotsOfToday(this);

    /// <summary>Os poderes já escolhidos e ainda não usados: entre a escolha e o uso o mundo pode ser salvo, e sem isto quem ia usar o poder
    /// reabria sem saber qual. Nulo quando ninguém está nesse intervalo; fora do hash, como a escolha sempre foi.</summary>
    [Volatile, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ChosenPower>? ChosenPowers
    {
        get
        {
            List<ChosenPower>? chosen = null;
            foreach (var npc in Npcs)
                if (npc.PendingPowerInvocation is { } power) (chosen ??= []).Add(new(npc.Id, power));
            return chosen;
        }
    }

    /// <summary>O que a precognição mostrou nesta hora (<see cref="LivingWorld.Simulation.Extraordinary.Mechanics.ForesightMechanic"/>): vale até a hora
    /// virar, e o mundo reaberto no meio dela decidia sem a visão. Nulo sem visão valendo; fora do hash.</summary>
    [Volatile, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<LivingWorld.Simulation.Extraordinary.Mechanics.ForeseenAction>? ForesightOfHour =>
        LivingWorld.Simulation.Extraordinary.Mechanics.ForesightMechanic.OfThisHour(this);

    internal void RestoreChosenPowers(IEnumerable<ChosenPower> chosen)
    {
        foreach (var (id, power) in chosen)
            if (FindNpc(id) is { } npc) npc.PendingPowerInvocation = power;
    }

    /// <summary>Restaura do snapshot os contadores de auditoria, que contam desde a origem do mundo; ausentes = zerados.</summary>
    internal void RestoreResourceCounters(IReadOnlyDictionary<ResourceType, long>? produced, IReadOnlyDictionary<ResourceType, long>? consumed)
    {
        foreach (var (resource, amount) in produced ?? new Dictionary<ResourceType, long>()) _resourceProduced[resource] = amount;
        foreach (var (resource, amount) in consumed ?? new Dictionary<ResourceType, long>()) _resourceConsumed[resource] = amount;
        CanonicalHashCache.MarkPropertyDirty(nameof(ResourceProduced));
        CanonicalHashCache.MarkPropertyDirty(nameof(ResourceConsumed));
    }
}
