namespace LivingWorld.Domain.Cities.Buildings;

/// <summary>#218: com que técnica cada parte do prédio foi feita. Nulo no prédio = tudo do jeito de antes de qualquer invenção (fora do
/// snapshot e do hash).</summary>
public sealed class BuildingFabric
{
    public List<FabricPart> Parts { get; set; } = [];

    public FabricPart? Of(string part)
    {
        foreach (var p in Parts)
            if (p.Part == part) return p;
        return null;
    }

    public int LevelOf(string part) => Of(part)?.Level ?? 0;

    /// <summary>A parte refeita entra no lugar da de antes, na ordem das partes por nome.</summary>
    public void Set(FabricPart made)
    {
        Parts.RemoveAll(p => p.Part == made.Part);
        Parts.Add(made);
        Parts.Sort((a, b) => string.CompareOrdinal(a.Part, b.Part));
    }
}

/// <summary>Uma parte do prédio: o nível da técnica, a tecnologia de que ela vem (vetor, cidade que a achou) e quando ficou pronta.</summary>
public sealed class FabricPart
{
    public string Part { get; set; } = "";
    public int Level { get; set; }
    public string Tech { get; set; } = "";
    public long DoneTick { get; set; }
}
