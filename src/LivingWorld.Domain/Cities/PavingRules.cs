using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cities;

/// <summary>Quem descobre como calçar a rua (AD-176; #175: separado da emergência antiga, que saiu). Bloco <c>Paving</c> do cenário; ausente =
/// ninguém descobre. Vale também para o saber de cavar poço (#194) e para a técnica de construção (#218). As contas da obra e do chão continuam em <see cref="StreetRules"/>.</summary>
/// <param name="Enabled">Alguém pode descobrir a técnica.</param>
/// <param name="AxisMax">Teto de cada eixo da técnica; o de habilidade diz se ela chega à pedra.</param>
/// <param name="MinSkill">Habilidade (0–100) que alguém da cidade precisa ter.</param>
/// <param name="SpreadAffinity">Confiança + afeto entre duas pessoas que leva a técnica de uma cidade à outra.</param>
public sealed record PavingRules(bool Enabled, int AxisMax = 7, double MinSkill = 20, double SpreadAffinity = 10)
{
    public static PavingRules Disabled { get; } = new(false);
    public static PavingRules Default { get; } = new(true);

    public Result<PavingRules> Validate() =>
        AxisMax <= 0 ? Result<PavingRules>.Fail("AxisMax: deve ser > 0")
        : MinSkill is < 0 or > 100 ? Result<PavingRules>.Fail("MinSkill: de 0 a 100")
        : Result<PavingRules>.Ok(this);
}
