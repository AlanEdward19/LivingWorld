namespace LivingWorld.Domain.Invention;

/// <summary>De onde a natureza dá um material (#176): a madeira das árvores do mapa; a célula com água; a terra seca; o terreno pedregoso.</summary>
public enum MaterialSource
{
    Tree = 0,
    Water = 1,
    Land = 2,
    Rock = 3,
}

/// <summary>Um material da invenção que circula na economia (#176): o recurso que ele é, quanto pesa a unidade, onde nasce, quanto cada
/// célula sustenta (g) e quanto o estoque cresce por mês (‰, logístico; 0 = não volta). A árvore tem a conta dela no mapa.</summary>
public sealed record CargoMaterial(int Material, int Resource, int UnitGrams, MaterialSource Source, int GramsPerCell = 0, int RegrowthPm = 0)
{
    internal string? Validate(int index, InventionRules rules)
    {
        string at = $"Cargo.Materials[{index}]";
        if (rules.Material(Material) is null) return $"{at}.Material: {Material} não é um material da invenção";
        if (Resource <= 0) return $"{at}.Resource: deve ser > 0";
        if (UnitGrams <= 0) return $"{at}.UnitGrams: deve ser > 0";
        if (!Enum.IsDefined(Source)) return $"{at}.Source: valor desconhecido";
        if (GramsPerCell < 0 || (GramsPerCell == 0 && Source != MaterialSource.Tree)) return $"{at}.GramsPerCell: deve ser > 0";
        if (RegrowthPm is < 0 or > 1000) return $"{at}.RegrowthPm: de 0 a 1000";
        return null;
    }
}
