using LivingWorld.Domain.Geography;

namespace LivingWorld.Domain.Cities.Buildings;

/// <summary>#214 (AD-343, ADR-0052): para que serve o prédio, o que decide o tamanho dele.</summary>
public enum BuildingUse
{
    /// <summary>Casa de família: cresce em vãos (bays) ao longo da cumeeira com quem mora nela e com os meios.</summary>
    Dwelling,

    /// <summary>Oficina de ofício (forja, carpintaria): a bancada, o forno e a turma.</summary>
    Workshop,

    /// <summary>Celeiro da lavoura: guarda a safra, a palha e os bichos; o maior prédio comum da vila.</summary>
    Barn,

    /// <summary>Salão de uso coletivo (estalagem, mercado coberto): muita gente ao mesmo tempo.</summary>
    Hall,
}

/// <summary>#214: quem vai usar o prédio, lido do mundo no momento da obra (o motor dimensiona; o cliente só desenha).</summary>
/// <param name="Occupants">Quem mora (casa) ou trabalha (oficina, celeiro) nele; 0 = desconhecido (casa erguida pela cidade).</param>
/// <param name="Poor">Casa de quem tem pouco (casebre: um vão a menos).</param>
/// <param name="Rich">Casa de quem tem meios (um vão a mais).</param>
public readonly record struct BuildingNeed(BuildingUse Use, int Occupants, bool Poor = false, bool Rich = false);

/// <summary>#214 (AD-343): medidas de planta em metros reais, por uso (dado com padrão; o cenário pode trocar em <c>CityLayout.Sizes</c>).
/// Ordem de grandeza: casas camponesas e de vila da Europa medieval escavadas e medidas (5 a 8 m de vão, 8 a 15 m de comprimento, em vãos de
/// 3 a 5 m), oficinas urbanas de 7 a 10 m, celeiros de dízimo de 9 a 12 m de vão e 15 m ou mais; ver <c>docs/domain/building-size.md</c>.</summary>
/// <param name="TimberSpanMeters">Vão (largura, de parede a parede sob o telhado) da casa de madeira: o comprimento da viga e do caibro.</param>
/// <param name="StoneSpanMeters">Vão da casa de pedra (a parede grossa segura o telhado mais largo): de <c>TimberSpanMeters</c> até este.</param>
/// <param name="HouseBaseLengthMeters">Comprimento da casa de uma ou duas pessoas: dois vãos (sala com lareira e câmara).</param>
/// <param name="LengthPerOccupantMeters">Comprimento a mais por morador além de dois.</param>
/// <param name="HouseMaxLengthMeters">Teto do comprimento da casa comum.</param>
/// <param name="BayMeters">Um vão: o que a casa de quem tem meios ganha e a de quem tem pouco perde.</param>
/// <param name="WorkshopSpanMeters">Vão da oficina (mínimo; cresce até <c>WorkshopSpanMeters</c> + 1,5 m com a turma).</param>
/// <param name="WorkshopLengthMeters">Comprimento da oficina (mínimo; cresce com a turma até o teto da casa comum).</param>
/// <param name="BarnSpanMeters">Vão do celeiro.</param>
/// <param name="BarnLengthMeters">Comprimento do celeiro (mínimo; cresce com quem lavra até <c>BarnMaxLengthMeters</c>).</param>
/// <param name="BarnMaxLengthMeters">Teto do comprimento do celeiro.</param>
/// <param name="WorkersPerBay">Quantos trabalhadores pedem um vão a mais de oficina ou celeiro.</param>
/// <param name="CityRingCells">A folga em volta do limite da cidade (absorção, lote novo, cidade-filha) com prédios em metros: rua de 4,5 m mais
/// quintal da frente e recuo dos dois lados (12 m); a regra da cidade vale se for maior.</param>
/// <param name="ChainCellsPerSqrtPerson">Até onde o limite encadeia a partir do miolo, em células por raiz da população: o lado de uma vila de
/// lotes em metros (~28 células por pessoa com ruas) menos o miolo, de cada lado (2,5 √pop; a regra do traçado vale se for maior).</param>
public sealed record BuildingSizeRules(
    double TimberSpanMeters = 6.0,
    double StoneSpanMeters = 7.5,
    double HouseBaseLengthMeters = 7.5,
    double LengthPerOccupantMeters = 1.2,
    double HouseMaxLengthMeters = 12.0,
    double BayMeters = 3.0,
    double WorkshopSpanMeters = 7.5,
    double WorkshopLengthMeters = 9.0,
    double BarnSpanMeters = 9.0,
    double BarnLengthMeters = 12.0,
    double BarnMaxLengthMeters = 18.0,
    int WorkersPerBay = 20,
    int CityRingCells = 8,
    double ChainCellsPerSqrtPerson = 2.5)
{
    public static BuildingSizeRules Default { get; } = new();

    /// <summary>#251 (AD-368): quantas famílias (domicílios) a casa abriga, com todos os andares dela. 0 = a regra de antes (um domicílio por
    /// andar: a casa de dois andares é de duas famílias); 1 = a casa é de uma família só, e a família que sobra abre lote novo (obra, casa
    /// vazia) em vez de morar no andar de cima de outra. Vale para a casa semeada e a receita só de moradia sem vagas declaradas; a receita
    /// com <c>HousingCapacityProvided</c> (cortiço, estalagem) segue a dela. Com a regra, a semeadura reserva o lote de cada família pelo
    /// alcance da população que está nascendo (antes o alcance era o de uma cidade vazia e só a primeira casa achava lote na rua).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int HouseholdsPerHouse { get; init; }
}

/// <summary>#214 (AD-343): o tamanho da planta de um prédio pelo que ele é. Função pura de (uso, quem usa, material, andares, sorteio):
/// largura (frente, onde fica a porta) e fundo em células de <see cref="WorldScale.CellMeters"/>. O sorteio vem do mundo (semente e id do
/// prédio), então mesma semente, mesma vila; o prédio grava o resultado (<see cref="Building.Shape"/>) e não muda depois.</summary>
public static class BuildingSizing
{
    public static BuildingShape ShapeFor(BuildingNeed need, BuildingMaterial wall, int floors, ulong roll, BuildingSizeRules rules)
    {
        double jitter = (roll % 1000) / 1000.0; // 0..1
        double span, length;
        switch (need.Use)
        {
            case BuildingUse.Workshop:
                {
                    int bays = Math.Min(2, need.Occupants / Math.Max(1, rules.WorkersPerBay));
                    span = rules.WorkshopSpanMeters + (jitter < 0.5 ? 0 : WorldScale.CellMeters);
                    length = Math.Min(rules.HouseMaxLengthMeters, rules.WorkshopLengthMeters + bays * WorldScale.CellMeters);
                    break;
                }
            case BuildingUse.Barn:
                {
                    int bays = Math.Min(4, need.Occupants / Math.Max(1, rules.WorkersPerBay));
                    span = rules.BarnSpanMeters + (jitter < 0.5 ? 0 : WorldScale.CellMeters);
                    length = Math.Min(rules.BarnMaxLengthMeters, rules.BarnLengthMeters + bays * WorldScale.CellMeters);
                    break;
                }
            case BuildingUse.Hall:
                span = rules.BarnSpanMeters;
                length = rules.BarnLengthMeters + (jitter < 0.5 ? 0 : rules.BayMeters);
                break;
            default:
                {
                    // vão pelo material: a madeira até o comprimento da viga; a pedra segura um telhado mais largo
                    span = wall == BuildingMaterial.StoneWall && jitter >= 0.5 ? rules.StoneSpanMeters : rules.TimberSpanMeters;
                    length = rules.HouseBaseLengthMeters + Math.Max(0, need.Occupants - 2) * rules.LengthPerOccupantMeters;
                    if (need.Poor) length -= rules.BayMeters;
                    if (need.Rich) length += rules.BayMeters;
                    length += ((roll >> 10) % 3 - 1) * WorldScale.CellMeters; // uma célula a mais ou a menos: nenhuma casa igual à outra
                    length = Math.Clamp(length, rules.HouseBaseLengthMeters, rules.HouseMaxLengthMeters);
                    break;
                }
        }
        int width = Cells(span), depth = Math.Max(width, Cells(length));
        return new BuildingShape(
            Math.Clamp(width, 3, BuildingShape.MaxSide), Math.Clamp(depth, 3, BuildingShape.MaxSide), Math.Clamp(floors, 1, BuildingShape.MaxFloors));
    }

    /// <summary>O prédio menor que o uso aceita quando o que se quer não cabe no chão seco perto da rua, com os mesmos andares: a casa no
    /// vão de madeira em quadrado (6 × 6 m); a oficina e o celeiro (e o salão) no vão e no comprimento mínimos, sem vão a mais pela turma.
    /// Nulo se o prédio já é desse tamanho ou menor (nada a encolher).</summary>
    public static BuildingShape? Compact(BuildingShape shape, BuildingSizeRules rules, BuildingUse use = BuildingUse.Dwelling)
    {
        var (span, length) = use switch
        {
            BuildingUse.Workshop => (rules.WorkshopSpanMeters, rules.WorkshopLengthMeters),
            BuildingUse.Barn or BuildingUse.Hall => (rules.BarnSpanMeters, rules.BarnLengthMeters),
            _ => (rules.TimberSpanMeters, rules.TimberSpanMeters),
        };
        if (shape.Plan is not null) return null; // #46: a planta desenhada não encolhe
        int width = Math.Clamp(Cells(span), 3, BuildingShape.MaxSide);
        int depth = Math.Clamp(Math.Max(width, Cells(length)), 3, BuildingShape.MaxSide);
        return shape.Width <= width && shape.Depth <= depth ? null : new BuildingShape(width, depth, shape.Floors);
    }

    /// <summary>Metros em células inteiras, arredondando para a mais perto (meia célula sobe).</summary>
    public static int Cells(double meters) => (int)Math.Floor(meters / WorldScale.CellMeters + 0.5);
}
