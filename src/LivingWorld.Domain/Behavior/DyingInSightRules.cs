namespace LivingWorld.Domain.Behavior;

/// <summary>#1214: o que faz quem vê de perto alguém à beira da morte (saúde no limite). Um doente não é uma ameaça: ninguém larga o pão por causa
/// dele, só não fica à toa ao lado.</summary>
public sealed record DyingInSightRules
{
    /// <summary>Quem vai comer, comprar, trabalhar, pedir comida ou já está onde dorme segue no que ia fazer; quem está à toa ou conversando se
    /// afasta. Falso = todos fogem (um doente na célula da banca parava o trabalho e a compra da cidade inteira).</summary>
    public bool NecessitiesGoOn { get; init; } = true;

    /// <summary>Ninguém é posto para fora da própria casa pelo doente que mora ali ou ao lado.</summary>
    public bool NobodyFleesHome { get; init; } = true;

    public static DyingInSightRules Default { get; } = new();

    public static DyingInSightRules Legacy { get; } = new() { NecessitiesGoOn = false, NobodyFleesHome = false };
}
