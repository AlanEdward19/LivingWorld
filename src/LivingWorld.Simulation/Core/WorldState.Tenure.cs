using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Economy.Tenure;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — posse de casa e de terra (#171). As regras moram em EconomyRules.Tenure.
public sealed partial class WorldState
{
    private TitleLedger? _titles;

    /// <summary>De quem é cada casa e cada parcela. Nulo sem nenhuma: omitido do snapshot e do hash (o mundo de antes fica com o mesmo hash).</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TitleLedger? Titles => _titles is { IsEmpty: false } ? _titles : null;

    internal TitleLedger TitleBook => _titles ??= new TitleLedger();

    internal bool TenureOn => EconomyRules is { Enabled: true, Tenure: not null };

    /// <summary>Restaura o livro guardado no snapshot (ausente = ninguém é dono de casa nem de terra).</summary>
    public void RestoreTitles(TitleLedger? ledger)
    {
        _titles = ledger;
        CanonicalHashCache.MarkPropertyDirty(nameof(Titles));
    }
}
