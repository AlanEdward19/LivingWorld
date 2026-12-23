namespace LivingWorld.Domain.Invention;

/// <summary>A carga como coisa física (#176): dado do cenário, ligado pelo bloco <c>Invention.Cargo</c>; ausente = o mundo de antes, com o
/// mesmo hash. Com o bloco: cada peça está num lugar só (na casa, com quem a leva, na banca ou no chão) e só serve a quem a tem; o que
/// vai nas mãos e o que vai no recipiente é um inventário só; o que escorre derrama no caminho quando o recipiente é aberto; o que
/// estraga dura mais no recipiente fechado. Valores padrão e fontes em <c>docs/domain/invention-cargo.md</c>.</summary>
public sealed record CargoRules
{
    /// <summary>Quanto do líquido de um recipiente aberto se perde por quilômetro andado em chão calçado (‰, taxa do decaimento). O passo
    /// humano (~2 Hz) fica perto da frequência própria do líquido num balde (Mayer e Krechetnikov, 2012): por isso derrama; a taxa por
    /// quilômetro é escolha do modelo, sem medida de campo.</summary>
    public int OpenSpillPmPerKm { get; init; } = 50;

    /// <summary>Quanto o chão sem calçamento multiplica a perda (‰): o passo irregular balança mais.</summary>
    public int SoftGroundSpillPm { get; init; } = 1500;

    /// <summary>Parte da perda do aberto que o recipiente fechado ainda tem (‰): a junta que abre não veda por completo.</summary>
    public int ClosedSpillPm { get; init; } = 50;

    /// <summary>Quanto do estrago da despensa resta no que se guarda em recipiente fechado (‰): sem inseto, roedor nem umidade.</summary>
    public int ClosedSpoilagePm { get; init; } = 300;

    /// <summary>Quanto da abertura (‰) a tampa precisa cobrir para fechar.</summary>
    public int LidCoverPm { get; init; } = 900;

    /// <summary>As regras da invenção com esta carga ligada.</summary>
    public InventionRules ApplyTo(InventionRules rules) => rules with { Cargo = this };

    /// <summary>Erro do dado (com o nome do campo) ou nulo.</summary>
    public string? Validate(InventionRules rules)
    {
        _ = rules;
        if (OpenSpillPmPerKm is < 0 or > 1000) return "Cargo.OpenSpillPmPerKm: de 0 a 1000";
        if (SoftGroundSpillPm is < 0 or > 10_000) return "Cargo.SoftGroundSpillPm: de 0 a 10000";
        if (ClosedSpillPm is < 0 or > 1000) return "Cargo.ClosedSpillPm: de 0 a 1000";
        if (ClosedSpoilagePm is < 0 or > 1000) return "Cargo.ClosedSpoilagePm: de 0 a 1000";
        if (LidCoverPm is < 1 or > 1000) return "Cargo.LidCoverPm: de 1 a 1000";
        return null;
    }
}
