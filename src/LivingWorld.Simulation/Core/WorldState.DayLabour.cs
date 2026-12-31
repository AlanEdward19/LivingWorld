using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Economy.Labor.Daily;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — trabalho por dia e tempo parado (#172). As regras moram em EconomyRules.DayLabour.
public sealed partial class WorldState
{
    private DayLabourLedger? _dayLabour;

    /// <summary>Tratos por dia e quem está parado. Nulo sem nenhum: omitido do snapshot e do hash (o mundo de antes fica com o mesmo hash).</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DayLabourLedger? DayLabour => _dayLabour is { IsEmpty: false } ? _dayLabour : null;

    internal DayLabourLedger DayLabourBook => _dayLabour ??= new DayLabourLedger();

    /// <summary>O trabalho por dia usa o jornal e as horas da obra (<c>StreetRules</c>).</summary>
    internal bool DayLabourOn => EconomyRules is { Enabled: true, DayLabour: not null } && StreetsOn;

    /// <summary>Restaura o livro guardado no snapshot (ausente = ninguém por dia nem parado).</summary>
    public void RestoreDayLabour(DayLabourLedger? ledger)
    {
        _dayLabour = ledger;
        CanonicalHashCache.MarkPropertyDirty(nameof(DayLabour));
    }
}
