using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Observation;

public enum ScopeKind { World, City, Building }

/// <summary>Espelha <c>SpaceId</c> do cliente (World / City / Building) — mesmo vocabulário,
/// sem tradução na API.</summary>
public readonly record struct SpaceScope(ScopeKind Kind, CityId? CityId = null, BuildingId? BuildingId = null)
{
    public static SpaceScope World() => new(ScopeKind.World);

    public static SpaceScope City(CityId cityId) => new(ScopeKind.City, cityId);

    public static SpaceScope Building(CityId cityId, BuildingId buildingId) =>
        new(ScopeKind.Building, cityId, buildingId);
}

/// <summary>União dos escopos de toda fonte de observação ativa — não-canônico, não entra no
/// hash do mundo.</summary>
/// <remarks>#365 (AD-304): a API escreve (POST de escopo, purga do heartbeat) noutra thread enquanto a simulação lê. Quem
/// escreve muda o dicionário sob a trava e publica uma cópia imutável (vetor novo, troca atômica da referência); quem lê só
/// lê a referência publicada, sem trava e sem alocar. O tick fixa o vetor no começo (<see cref="PinForTick"/>): a escrita
/// que chega no meio do tick vale a partir do próximo, e o tick inteiro vê um estado só.</remarks>
public sealed class ObservationRegistry
{
    private readonly object _writeLock = new();
    private readonly Dictionary<string, SpaceScope> _scopesBySource = new(StringComparer.Ordinal); // só sob _writeLock
    private volatile SpaceScope[] _published = [];
    private volatile SpaceScope[]? _pinned; // escrito só pela thread do tick

    public void SetScope(string sourceId, SpaceScope scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        lock (_writeLock)
        {
            _scopesBySource[sourceId] = scope;
            Publish();
        }
    }

    public void ClearScope(string sourceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        lock (_writeLock)
        {
            if (_scopesBySource.Remove(sourceId)) Publish();
        }
    }

    /// <summary>Escopos ativos sem copiar: quem decide o nível de detalhe de um NPC consulta isto a cada decisão. Dentro do
    /// tick, o vetor fixado no começo dele; fora, o último publicado.</summary>
    internal ReadOnlySpan<SpaceScope> ActiveScopes => View;

    /// <summary>O tick começa: fixa o estado publicado agora para o tick inteiro (só a thread do tick chama).</summary>
    internal void PinForTick() => _pinned = _published;

    /// <summary>O tick acabou: a leitura volta a ver o último estado publicado.</summary>
    internal void UnpinTick() => _pinned = null;

    /// <summary>Verdadeiro se qualquer fonte ativa enquadra o lugar do <paramref name="npc"/>
    /// (união).</summary>
    public bool IsObserved(Npc npc, WorldState world)
    {
        ArgumentNullException.ThrowIfNull(npc);
        ArgumentNullException.ThrowIfNull(world);

        foreach (var scope in View)
        {
            if (ScopeCoversNpc(scope, npc, world))
                return true;
        }

        return false;
    }

    private SpaceScope[] View => _pinned ?? _published;

    // Só sob _writeLock. A ordem do vetor não muda o resultado (a leitura é uma união).
    private void Publish() => _published = [.. _scopesBySource.Values];

    private static bool ScopeCoversNpc(SpaceScope scope, Npc npc, WorldState world) => scope.Kind switch
    {
        ScopeKind.World => true,
        ScopeKind.City => scope.CityId is { } cityId && npc.City == cityId,
        ScopeKind.Building => scope.BuildingId is { } buildingId
            && scope.CityId is { } cityId
            && npc.Interior is { Building: var occupiedBuilding }
            && occupiedBuilding == buildingId
            && world.FindBuilding(buildingId) is { City: var buildingCity }
            && buildingCity == cityId,
        _ => false,
    };
}
