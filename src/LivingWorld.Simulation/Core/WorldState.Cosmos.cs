using System.Text.Json.Serialization;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cosmos;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — o universo do mundo (#688, ADR-0067).
public sealed partial class WorldState
{
    private CosmosWorld? _cosmos;

    /// <summary>O bloco <c>Cosmos</c> do cenário. Nulo = mundo sem cosmos: omitido do snapshot e do hash canônico (idênticos aos de antes).
    /// O universo inteiro sai daqui e da semente: nenhuma estrela, órbita ou posição entra no estado.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CosmosRules? CosmosRules { get; private set; }

    /// <summary>A semente do universo, num ponto só: o céu é o mesmo para quem divide a mesma origem, ainda que a vida lá embaixo se separe.</summary>
    internal ulong CosmosSeed => OriginSeed();

    /// <summary>A leitura do universo deste mundo, feita na primeira pergunta (derivada: fora do snapshot e do hash). Nula sem o bloco.</summary>
    internal CosmosWorld? Cosmos => CosmosRules is null ? null
        : _cosmos ??= new CosmosWorld(CosmosRules, CosmosSeed, (ClimateRules.Weather ?? LivingWorld.Domain.Climate.WeatherRules.Default).PlanetOrDefault(), Calendar, Place.LongitudeDeg);

    /// <summary>#311: onde o mundo está no planeta (derivado: fora do snapshot e do hash).</summary>
    internal LivingWorld.Simulation.Climate.WorldPlace Place => _place ??= LivingWorld.Simulation.Climate.WorldPlace.Of(ClimateRules);
    private LivingWorld.Simulation.Climate.WorldPlace? _place;

    /// <summary>#317: o vento de tempestade de hoje, hora a hora (derivado do caminho dela: fora do snapshot e do hash). Todo NPC pergunta por ele.</summary>
    internal LivingWorld.Simulation.Climate.Gales.DayWind? GaleDay { get; set; }

    /// <summary>A poeira no ar, o apagão e até onde a agenda do céu foi feita. Nulo sem o bloco: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SkyLedger? Sky { get; private set; }

    /// <summary>O livro do céu, para mudar: marca o hash como sujo.</summary>
    internal SkyLedger SkyBook()
    {
        Sky ??= new SkyLedger();
        CanonicalHashCache.MarkPropertyDirty(nameof(Sky));
        return Sky;
    }

    internal void RestoreSky(SkyLedger? ledger)
    {
        Sky = CosmosRules is null ? null : ledger;
        CanonicalHashCache.MarkPropertyDirty(nameof(Sky));
    }

    /// <summary>Quantos °C a poeira de impactos tira da média do dia agora; 0 com o ar limpo.</summary>
    internal double DustCoolingC(long ms)
    {
        if (Sky?.Dust is not { } dust || CosmosRules is not { } rules) return 0;
        double total = 0;
        foreach (var veil in dust)
            total += ImpactPhysics.DustCooling(rules.Events.Impacts.Effects, veil.PeakCenti / 100.0, (ms - veil.StartMs) / CosmosEvents.DayMs);
        return total;
    }

    /// <summary>A rede elétrica está no chão por uma tempestade solar e este uso depende dela.</summary>
    internal bool GridDown(string useOrToggle) =>
        Sky is { BlackoutUntilMs: > 0 } sky && sky.BlackoutUntilMs > CurrentDate.TotalMilliseconds && CosmosRules!.Events.Storms.GridUses.Contains(useOrToggle);

    /// <summary>Declara o universo (cenário) ou o restaura do snapshot; nulo ou desligado = mundo sem cosmos.</summary>
    internal void UseCosmos(CosmosRules? rules)
    {
        CosmosRules = rules is { Enabled: true } ? rules : null;
        _cosmos = null;
        CanonicalHashCache.MarkPropertyDirty(nameof(CosmosRules));
    }
}
