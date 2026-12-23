using System.Text.Json.Serialization;
using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cultures;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — cultura como estado (#115).
public sealed partial class WorldState
{
    /// <summary>Regras de cultura do cenário. Nulo = sem o bloco: omitido do snapshot e do hash, nada muda no mundo.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CultureRules? CultureRules { get; private set; }

    /// <summary>As culturas do mundo e o que cada cidade viveu no ano. Nulo sem o bloco de cultura.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CultureLedger? Cultures { get; private set; }

    /// <summary>As regras ligadas a índices (derivado de <see cref="CultureRules"/>; fora do snapshot). Nulo = cultura desligada.</summary>
    internal CultureModel? CultureModel { get; private set; }

    /// <summary>Liga a cultura (criação do mundo, antes de semear gente) ou restaura o estado guardado (snapshot). Regras
    /// desligadas = nulo. Regra inválida é erro de quem chama: o cenário valida na carga.</summary>
    public void UseCultures(CultureRules? rules, CultureLedger? ledger = null)
    {
        CultureRules = rules is { Enabled: true } ? rules : null;
        CultureModel = null;
        Cultures = null;
        if (CultureRules is not null)
        {
            var model = CultureModel.Create(CultureRules);
            CultureModel = model.IsSuccess ? model.Value! : throw new ArgumentException($"CultureValues.{model.Error}", nameof(rules));
            Cultures = ledger ?? new CultureLedger();
            if (ledger is null)
                foreach (var culture in CultureRules.Cultures) Cultures.Ensure(culture.Culture, CultureModel.InitialOf);
        }
        CanonicalHashCache.MarkPropertyDirty(nameof(CultureRules));
        CanonicalHashCache.MarkPropertyDirty(nameof(Cultures));
    }
}
