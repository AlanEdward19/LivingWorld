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

    /// <summary>Os materiais da invenção como recursos que se colhem, se compram e se gastam. Vazio = a natureza dá sem fim e sem conta,
    /// como sem a regra.</summary>
    public IReadOnlyList<CargoMaterial> Materials { get; init; } =
    [
        new(1, 3, 12_500, MaterialSource.Tree), // madeira: a unidade é a da obra de rua (25 kg por carga, 2 unidades)
        new(2, 21, 5000, MaterialSource.Water, GramsPerCell: 3000, RegrowthPm: 200), // junco: um feixe
        new(3, 22, 4000, MaterialSource.Land, GramsPerCell: 2, RegrowthPm: 20), // couro: uma pele curtida
        new(4, 23, 1000, MaterialSource.Land, GramsPerCell: 50, RegrowthPm: 80), // resina das árvores
        new(5, 5, 12_500, MaterialSource.Rock, GramsPerCell: 500_000), // pedra: não volta
    ];

    /// <summary>Até onde (células em volta da cidade) se colhe junco, pele, resina e pedra, e até onde (células em volta da casa) se
    /// procura árvore.</summary>
    public int GatherRadiusCells { get; init; } = 100;
    public int TreeRadiusCells { get; init; } = 40;

    /// <summary>#1228: quem sai de casa para outra coisa (a fonte, a feira) deixa ali a carga da obra ou do frete e a retoma quando sai para o
    /// trabalho; e a obra da fila que acaba devolve ao largo a de quem estava no caminho. Nulo = sim (e fora do snapshot); falso = a carga nunca sai das mãos.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? SetsLoadDown { get; init; }

    /// <summary>Dias que a encomenda espera por material antes de ser largada.</summary>
    public int MaterialWaitDays { get; init; } = 60;

    /// <summary>O recurso que é o cascalho da obra de rua: comprado de quem vende, senão tirado do leito, sempre na conta do mundo.
    /// 0 = fora da economia, como sem a regra.</summary>
    public int GravelResourceId { get; init; } = 24;

    /// <summary>O peixe como recurso próprio: vem da pescaria de verdade, não do mês. 0 = o peixe é a comida do mundo e sai no mês.</summary>
    public int FishResourceId { get; init; } = 25;

    /// <summary>Peso de uma ração de peixe inteiro (g): a energia da ração de grão (700 g, ~2400 kcal) com carpa crua a 1270 kcal/kg (USDA) e
    /// 60% de parte comestível.</summary>
    public int FishUnitGrams { get; init; } = 3100;

    /// <summary>Quanto do peixe fresco se perde por dia (‰), sem sal nem gelo: dura de dois a três dias.</summary>
    public int FishSpoilagePmPerDay { get; init; } = 300;

    /// <summary>Quanto a ração de peixe vale perto da de grão (‰), com a água cheia; escolha do modelo, sem medida.</summary>
    public int FishValuePm { get; init; } = 1200;

    /// <summary>Até onde (células) se oferece aos vizinhos o peixe que a casa não come.</summary>
    public int FishSaleRadiusCells { get; init; } = 100;

    /// <summary>De que distância (células) quem chega à beira d'água vê a peça de quem pesca (20 células de 1,5 m = 30 m).</summary>
    public int ShoreSightCells { get; init; } = 20;

    /// <summary>Quão marcante é ver uma peça que não se conhecia (0 a 100): abaixo de qualquer acontecimento da vida da família. 0 desliga: o que se vê não
    /// fica nem como lembrança nem como design a copiar.</summary>
    public int SightSalience { get; init; } = 20;

    /// <summary>A economia com o peixe: a comida fresca do mundo, com a taxa de estrago dela.</summary>
    public Economy.EconomyRules ApplyTo(Economy.EconomyRules rules)
    {
        if (!rules.Enabled || FishResourceId == 0 || rules.FreshFoodResourceId == FishResourceId) return rules;
        var spoilage = new SortedDictionary<int, double>(rules.SpoilagePerDayByResource.ToDictionary(r => r.Key, r => r.Value));
        spoilage.TryAdd(FishResourceId, FishSpoilagePmPerDay / 1000.0); // a taxa que a economia do cenário declara vence
        return rules with { FreshFoodResourceId = FishResourceId, SpoilagePerDayByResource = spoilage };
    }

    /// <summary>As regras da invenção com esta carga ligada: cada material ganha o recurso dele, com o peso da unidade; o peixe, o dele.</summary>
    public InventionRules ApplyTo(InventionRules rules)
    {
        if (Materials.Count == 0 && FishResourceId == 0) return rules with { Cargo = this };
        var grams = new SortedDictionary<int, int>(rules.UnitGrams.ToDictionary(g => g.Key, g => g.Value));
        foreach (var m in Materials) grams[m.Resource] = m.UnitGrams;
        if (FishResourceId > 0) grams[FishResourceId] = FishUnitGrams;
        return rules with
        {
            Cargo = this,
            UnitGrams = grams,
            Materials = rules.Materials.Select(m => Materials.FirstOrDefault(c => c.Material == m.Id) is { } c ? m with { ResourceId = c.Resource } : m).ToList(),
        };
    }

    public CargoMaterial? MaterialOf(int material)
    {
        foreach (var m in Materials) if (m.Material == material) return m;
        return null;
    }

    /// <summary>Erro do dado (com o nome do campo) ou nulo.</summary>
    public string? Validate(InventionRules rules)
    {
        if (OpenSpillPmPerKm is < 0 or > 1000) return "Cargo.OpenSpillPmPerKm: de 0 a 1000";
        if (SoftGroundSpillPm is < 0 or > 10_000) return "Cargo.SoftGroundSpillPm: de 0 a 10000";
        if (ClosedSpillPm is < 0 or > 1000) return "Cargo.ClosedSpillPm: de 0 a 1000";
        if (ClosedSpoilagePm is < 0 or > 1000) return "Cargo.ClosedSpoilagePm: de 0 a 1000";
        if (LidCoverPm is < 1 or > 1000) return "Cargo.LidCoverPm: de 1 a 1000";
        for (int i = 0; i < Materials.Count; i++)
        {
            if (Materials[i].Validate(i, rules) is { } error) return error;
            for (int j = 0; j < i; j++)
            {
                if (Materials[j].Material == Materials[i].Material) return $"Cargo.Materials[{i}].Material: {Materials[i].Material} repetido";
                if (Materials[j].Resource == Materials[i].Resource) return $"Cargo.Materials[{i}].Resource: {Materials[i].Resource} repetido";
            }
        }
        if (GatherRadiusCells is < 1 or > 1000) return "Cargo.GatherRadiusCells: de 1 a 1000";
        if (TreeRadiusCells is < 1 or > 200) return "Cargo.TreeRadiusCells: de 1 a 200";
        if (MaterialWaitDays < 1) return "Cargo.MaterialWaitDays: deve ser > 0";
        if (GravelResourceId < 0) return "Cargo.GravelResourceId: deve ser >= 0";
        if (ShoreSightCells is < 0 or > 1000) return "Cargo.ShoreSightCells: de 0 a 1000";
        if (SightSalience is < 0 or > 100) return "Cargo.SightSalience: de 0 a 100";
        if (FishResourceId < 0) return "Cargo.FishResourceId: deve ser >= 0";
        if (FishResourceId > 0 && (FishResourceId == GravelResourceId || Materials.Any(m => m.Resource == FishResourceId))) return $"Cargo.FishResourceId: {FishResourceId} já é outro recurso da carga";
        if (FishUnitGrams < 1) return "Cargo.FishUnitGrams: deve ser > 0";
        if (FishSpoilagePmPerDay is < 0 or > 1000) return "Cargo.FishSpoilagePmPerDay: de 0 a 1000";
        if (FishValuePm < 1) return "Cargo.FishValuePm: deve ser > 0";
        if (FishSaleRadiusCells is < 0 or > 1000) return "Cargo.FishSaleRadiusCells: de 0 a 1000";
        return null;
    }
}
