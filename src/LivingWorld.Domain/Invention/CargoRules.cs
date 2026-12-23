namespace LivingWorld.Domain.Invention;

/// <summary>A carga como coisa física (#176): dado do cenário, ligado pelo bloco <c>Invention.Cargo</c>; ausente = o mundo de antes, com o
/// mesmo hash. Com o bloco: cada peça está num lugar só (na casa, com quem a leva, na banca ou no chão) e só serve a quem a tem; o que
/// vai nas mãos e o que vai no recipiente é um inventário só.</summary>
public sealed record CargoRules
{
    /// <summary>Erro do dado (com o nome do campo) ou nulo.</summary>
    public string? Validate(InventionRules rules)
    {
        _ = rules;
        return null;
    }
}
