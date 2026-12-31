using System.Text.Json.Serialization;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — estranhamento e descoberta da posse (AD-197f).
public sealed partial class WorldState
{
    /// <summary>Quem estranhou qual corpo. Nulo enquanto ninguém estranhou ninguém: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PossessionLedger? Possession { get; private set; }

    /// <summary>O livro, criado na primeira vez que alguém estranha; marca o hash como sujo (quem chama vai mudar o livro).</summary>
    internal PossessionLedger PossessionBook()
    {
        Possession ??= new PossessionLedger();
        CanonicalHashCache.MarkPropertyDirty(nameof(Possession));
        return Possession;
    }

    private (SkillsRules Basis, PossessionRite Rite, SkillsRules All)? _trades;

    /// <summary>#208: as habilidades de ofício deste mundo: as de <paramref name="basis"/> e, onde se trata possessão, a do ofício de
    /// quem trata — aprendida em casa, com um mestre, na prática e esquecida como as outras. Sem a regra, <paramref name="basis"/>. Já com os
    /// ofícios próprios e nascidos do mundo (<see cref="SkillsFor"/>, #96).</summary>
    internal SkillsRules TradesOf(SkillsRules basis)
    {
        basis = SkillsFor(basis);
        if (CultureModel is null || Players.Possession.Rite is not { } rite) return basis;
        if (_trades is not { } known || !ReferenceEquals(known.Basis, basis) || known.Rite != rite)
            _trades = known = (basis, rite, basis.WithTrade(rite.Profession, new SkillType(rite.Skill)));
        return known.All;
    }

    /// <summary>Restaura do snapshot.</summary>
    internal void RestorePossession(PossessionLedger? ledger)
    {
        Possession = ledger;
        TrimPossession();
    }

    /// <summary>Livro vazio não fica (ninguém reparou, ninguém aprendeu): o mundo salvo não o traz, e o hash seria outro ao reabrir (#1059).</summary>
    internal void TrimPossession()
    {
        if (Possession is not ({ Suspicions.Count: > 0 } or { Lore.Count: > 0 } or { Rites.Count: > 0 })) Possession = null;
        CanonicalHashCache.MarkPropertyDirty(nameof(Possession));
    }
}
