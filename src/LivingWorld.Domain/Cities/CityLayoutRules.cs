namespace LivingWorld.Domain.Cities;

/// <summary>Traçado da cidade (AD-173): a vila cresce ao longo de ruas que saem do ponto de fundação, e cada prédio nasce
/// num lote voltado para a rua. O tamanho do lote (quintal da frente, recuo, quintal de trás) é escolha de quem constrói,
/// pela terra (centro caro × borda), pelos meios (relativos à cidade), pelo ofício e pelo tamanho da família; quando falta
/// terra, desce pelos degraus de <c>PlacementPolicy</c>. Medidas em células de 1,5 m (ADR-0052; #214: largo de
/// 16,5 m (#659), rua e travessa de 4,5 m, viela de 3 m (#659), quintal de 3 a 4,5 m): ver <c>docs/domain/city-layout.md</c> e <c>building-size.md</c>.</summary>
/// <param name="Enabled">Desligado: a colocação de antes (folga de uma célula, varredura dos bounds e anéis), sem ruas.</param>
/// <param name="SquareRadiusCells">Raio (Chebyshev) do largo no ponto de fundação; não recebe prédio.</param>
/// <param name="MaxStreetCells">Comprimento máximo de cada rua (principal para cada lado e travessas), em células.</param>
/// <param name="LaneSpacingCells">Distância, ao longo da rua principal, entre duas travessas: duas fileiras de lotes de costas.</param>
/// <param name="CentralDepthCells">Até esta distância do largo (passos de rua) a terra é cara: só quem tem meios faz quintal.</param>
/// <param name="FrontYardCells">Quintal da frente da casa de lavrador (porta → rua). Oficina e casa de artesão abrem direto na rua.</param>
/// <param name="SideSetbackCells">Recuo entre o prédio e o vizinho, quando quem constrói não escolhe parede-meia.</param>
/// <param name="FarmerCroftCells">Fundo do quintal (croft) da casa de lavrador: horta, bichos, monte de lenha.</param>
/// <param name="ArtisanCroftCells">Fundo do quintal da casa de artesão fora do centro.</param>
/// <param name="LargeFamilyMembers">A partir de quantos moradores a casa de lavrador pede uma faixa a mais de quintal.</param>
/// <param name="PoorMeansFraction">Pobre: dinheiro por pessoa abaixo desta fração da mediana da cidade (casebre, sem quintal, parede-meia).</param>
/// <param name="RichMeansFactor">Remediado: acima deste múltiplo da mediana; paga quintal e recuo mesmo no centro.</param>
/// <param name="CroftValuePerCell">Quanto cada célula de quintal soma ao fator de local do valor do imóvel (aluguel, diária).</param>
/// <param name="TrodResidents">Moradores servidos a partir dos quais a trilha vira caminho de terra batida.</param>
/// <param name="CroftDetourCells">Quantos passos de rua a mais a família anda para ter quintal; além disso, fica com o lote sem
/// quintal mais perto do largo (perto do trabalho e do mercado vale mais que a horta).</param>
/// <param name="ChainedBoundsReachCells">O limite crescido absorve em cadeia (a até <c>AbsorptionRingCells</c> do limite já
/// crescido) o prédio a até esta distância da caixa por população: a vila ao longo da rua continua uma cidade só. Mais longe,
/// a casa que nasceu sem lote perto forma aglomerado à parte, que pode fundar cidade-filha e depois se fundir à mãe. 0 = sem
/// cadeia (só o anel em volta da caixa por população, como antes).</param>
/// <param name="PathCells">Caminho a pé mais longo da soleira até a rua para uma casa fora da frente de rua (beco, trilha).</param>
public sealed record CityLayoutRules(
    bool Enabled = true,
    int SquareRadiusCells = 5,
    int MaxStreetCells = 60,
    int LaneSpacingCells = 22,
    int CentralDepthCells = 5,
    int FrontYardCells = 1,
    int SideSetbackCells = 1,
    int FarmerCroftCells = 3,
    int ArtisanCroftCells = 2,
    int LargeFamilyMembers = 5,
    double PoorMeansFraction = 0.5,
    double RichMeansFactor = 2.0,
    double CroftValuePerCell = 0.02,
    int TrodResidents = 12,
    int CroftDetourCells = 4,
    int PathCells = 8,
    int ChainedBoundsReachCells = 6)
{
    /// <summary>#258: células de calçada entre a porta da casa e a rua (a frente do lote nunca é menor que isto, mesmo para quem não tem quintal). 0 = como antes
    /// (a porta pode dar direto na rua).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int SidewalkCells { get; init; }

    /// <summary>#214 (AD-343): o tamanho da planta pelo que o prédio é (casa, oficina, celeiro), em metros reais. Nulo = a planta de antes
    /// (3 a 4 células por lado, pelo tipo); gravado também nulo, para o mundo salvo voltar com a mesma escolha.</summary>
    public Buildings.BuildingSizeRules? Sizes { get; init; } = Buildings.BuildingSizeRules.Default;

    /// <summary>#214 (AD-343): largura do largo, da rua principal e das travessas (4 a 6 m: 3 células de 1,5 m) e das vielas de segunda
    /// ordem (ver <see cref="LaneWidthCells"/>), em células. 1 = a rua de uma célula de antes.</summary>
    public int StreetWidthCells { get; init; } = 3;

    /// <summary>#659 (AD-421): largura das vielas de segunda ordem, em células. 2 (3 m) é a rua de carroça ou de duas pessoas lado a lado
    /// entre as fileiras de casas; 1 = o beco de 1,5 m de antes. Nulo (como nos dois campos abaixo) = o mundo salvo antes do campo: vale a regra de antes e nada se escreve,
    /// para a reabertura reconstruir o hash gravado.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? LaneWidthCells { get; init; } = 2;

    /// <summary>#659 (AD-421): vão livre mínimo, em células, na frente e no fundo de todo prédio (a faixa da largura dele): nenhum outro prédio
    /// cai ali. A frente é a calçada e a rua; o fundo é o quintal ou a horta. Os vizinhos de lado na mesma fileira seguem com o recuo
    /// (<see cref="SideSetbackCells"/>, ou parede-meia). 0 = como antes (o fundo de uma fileira podia encostar a 1 célula da frente da outra).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? RowGapCells { get; init; } = 2;

    /// <summary>#659 (AD-421): a maior parte do lado do mapa que o largo ocupa. Num mapa apertado o largo encolhe abaixo de <see cref="SquareRadiusCells"/>
    /// antes de tirar a terra das casas: um quarto do lado deixa o largo padrão inteiro nos mundos do menu. 0 = sem limite, como antes.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? SquareMapShare { get; init; } = 0.25;

    /// <summary>#468: a casa achada pelo caminho a pé também guarda o quintal da frente (e a calçada) entre a porta e a rua. Desligado, essa busca aceitava a porta
    /// colada na rua, em cima da calçada, quando o lugar ficava mais perto do largo.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool PathLotsKeepFrontYard { get; init; }

    /// <summary>AD-176: rua de verdade (pisoteio, superfície, rota, calçamento). O traçado acima vira só a reserva de espaço.</summary>
    public StreetRules Streets { get; init; } = StreetRules.Default;

    public static CityLayoutRules Default { get; } = new();

    /// <summary>#860: a planta de um mundo salvo sem ela. Todo mundo novo grava a sua (<c>WorldState</c>), então o nulo só vem de antes da #659, e
    /// nasceu com esta. Congelada: quem mudar o padrão de um campo escreve aqui o valor de antes. <c>Streets</c> sem nada: as regras que só
    /// <see cref="StreetRules.Default"/> liga vieram depois desses mundos.</summary>
    public static CityLayoutRules Unsaved { get; } = new(SquareRadiusCells: 3) { LaneWidthCells = null, RowGapCells = null, SquareMapShare = null, Streets = new() };

    /// <summary>A regra de antes do AD-173, para medir pareado.</summary>
    public static CityLayoutRules Off { get; } = new(Enabled: false);

    /// <summary>O raio do largo neste mapa: o pedido, até <see cref="SquareMapShare"/> do menor lado.</summary>
    public int SquareRadiusOn(int mapWidth, int mapHeight) =>
        SquareMapShare is { } share && share > 0
            ? Math.Clamp((int)(Math.Min(mapWidth, mapHeight) * share / 2), 0, Math.Max(0, SquareRadiusCells))
            : Math.Max(0, SquareRadiusCells);

    /// <summary>A largura das vielas em vigor (nulo = 1, a de antes).</summary>
    public int EffectiveLaneWidth() => LaneWidthCells ?? 1;

    /// <summary>O vão entre fileiras em vigor (nulo = 0, como antes).</summary>
    public int EffectiveRowGap() => RowGapCells ?? 0;

    /// <summary>Maior quintal da frente possível (alcance da porta até a rua).</summary>
    public int MaxFrontYardCells() => Math.Max(0, FrontYardCells);
}
