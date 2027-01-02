using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Api.Visual.Projection;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Queries;

namespace LivingWorld.Api.Visual.Scope;

public sealed record NpcVisual(
    NpcId Id,
    CellCoord Location,
    ActionType? CurrentAction,
    CityId? City = null,
    CellCoord? RelocationDestination = null,
    ExtraordinaryNpcVisual? Extraordinary = null,
    // #46 fatia 2: genes que o cliente usa para vestir o boneco; nulo em mundo sem AppearanceRules
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Appearance? Appearance = null)
{
    /// <summary>AD-170: sinais visíveis (ação com alvo, idade, ofício, corpo, doença, emoção, carga). No delta vem omitido quando não
    /// mudou desde o tick anterior (o cliente mantém o que já tinha).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NpcObservable? Observable { get; init; }

    /// <summary>#257: morador de fundo: o motor só faz a conta de onde ele está. Falar com ele (ou abrir a ficha) o torna pessoa inteira.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Background { get; init; }

    /// <summary>ADR-0073: o uso de poder visível (forma, energia, carga e disparos em curso); omitido em quem não porta poder.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PowerVisual? Power { get; init; }

    /// <summary>AD-170: tick em que a ação atual começou, o alvo dela e a intenção (o que foi fazer e onde). AD-172: a projeção
    /// sempre preenche; no delta de um NPC já conhecido vem omitido (com alvo e intenção) quando os quatro não mudaram.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? ActionStartedAtTick { get; init; } = 0;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NpcActionTargetDto? ActionTarget { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ActionType? Intent { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? IntentTarget { get; init; }

    /// <summary>AD-189: o texto interno do intento no motor (ex.: a célula pinada da visita), só para a projeção saber quando refazer o
    /// alvo; nunca vai ao fio.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? IntentKey { get; init; }

    /// <summary>AD-176: células da rota real de quem viaja (onde está, soleira, caminho, soleira do destino, chegada), em ordem;
    /// ausente = não está viajando. O cliente anda o boneco por elas até <see cref="RouteArrivalAtMs"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CellCoord>? Route { get; init; }

    /// <summary>AD-176: instante (ms de mundo) em que a viagem chega (o motor move o NPC para o destino nele). #597 (AD-406): o instante
    /// exato da perna do motor, não a hora cheia: no passo fino a ida de 1 min era desenhada numa hora inteira e, na chegada, o boneco
    /// cruzava o resto da rota correndo.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? RouteArrivalAtMs { get; init; }

    /// <summary>AD-185: instante (ms) em que a viagem saiu (a pessoa fica na origem até <see cref="RouteArrivalAtMs"/>), com a fase da
    /// hora (#597); vem junto com a rota, mesmo quando o grupo da ação é omitido no delta enxuto.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? RouteDepartedAtMs { get; init; }

    /// <summary>AD-185: índices (em <see cref="Route"/>) das células por onde a pessoa passa "por cima" — escada, laje ou telhado de
    /// prédio colado; ausente quando a rota toda é pelo chão.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<int>? RouteOver { get; init; }

    /// <summary>#653: os cantos do caminho da entrada do lugar de trabalho até o posto (<see cref="Location"/>), em ordem; ausente = está junto dela. O
    /// cliente anda por elas ao chegar e volta por elas ao sair: sem isto, ia em linha reta por dentro de prédio e de gente.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CellCoord>? PostRoute { get; init; }
}
public sealed record CityVisual(
    CityId Id, string Name, CellCoord Location, long Population, CellBounds Bounds,
    CityId? FoundedFromCityId = null)
{
    /// <summary>AD-170: densidade da cidade no escopo Mundo (quem está dentro, sem mandar cada morador).</summary>
    public CityDensityVisual? Density { get; init; }
}
public sealed record BuildingVisual(
    BuildingId Id, CityId CityId, int BuildingTypeId, CellCoord Location, int Orientation = 0)
{
    /// <summary>AD-170: planta completa do térreo e andares, para desenhar prédio novo vindo no delta sem recarregar.</summary>
    public int Floors { get; init; } = 1;
    public IReadOnlyList<FootprintCell> GroundFootprint { get; init; } = [];
    /// <summary>#226: as paredes de fora do térreo (nas arestas) e a abertura da porta; a parede não ocupa célula.</summary>
    public IReadOnlyList<LivingWorld.Domain.Cities.Buildings.WallSegment> GroundWalls { get; init; } = [];
    public IReadOnlyList<LivingWorld.Domain.Cities.Buildings.WallSegment> GroundDoors { get; init; } = [];
    /// <summary>AD-170: valor do imóvel e hospedagem, os mesmos do marcador de cidade (só com <c>Pricing</c>/<c>Lodging</c> no cenário).</summary>
    public long Value { get; init; }
    public LodgingMarker? Lodging { get; init; }
    /// <summary>AD-173: o lote de verdade (quintal de trás, passagem da porta à rua, rua da frente). O cliente desenha só isto.</summary>
    public LivingWorld.Simulation.Cities.LotView? Lot { get; init; }
    /// <summary>AD-184: obra em curso neste lote (canteiro): o prédio ainda não existe, ninguém mora nem trabalha nele. Nulo = pronto.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Simulation.Cities.Works.WorkView? Work { get; init; }
    /// <summary>#195: esta é a casa de quem fundou a cidade (id da pessoa). Ausente nas outras.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? HouseOfFounderId { get; init; }
    /// <summary>ADR-0073: quanto da estrutura está destruído, em milésimos (0 = inteiro, e o campo não vai).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int DamagePm { get; init; }
}
public sealed record ProcessVisual(
    long Id, string Kind, long TargetId, double Progress, string DescriptorKey,
    double? Quality = null, long? RemainingHours = null, CellCoord? Location = null,
    IReadOnlyList<CellCoord>? Footprint = null, string? AppearanceToken = null)
{
    /// <summary>AD-170: recurso do processo de material (saída, cultura ou carga) e o nome dele no período.</summary>
    public int? ResourceId { get; init; }
    public string? ResourceName { get; init; }
}
public sealed record IndicatorUpdate(string Key, double Value);
public sealed record NotableVisualEvent(long Tick, WorldEventKind Kind, string Label, CellCoord? Location = null)
{
    /// <summary>AD-170: envolvidos estruturados (ids de pessoa, casa, prédio, caso, espólio) lidos do payload.</summary>
    public EventInvolved? Involved { get; init; }

    /// <summary>AD-170: id do evento no log do motor (0 = evento sem id, como a fundação derivada da cidade).</summary>
    public long EventId { get; init; }

    /// <summary>#1465: a frase com quem, o quê e onde, o assunto e o peso. Opcional: quem não a lê segue com <see cref="Label"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Api.Visual.Events.EventTold? Told { get; init; }
}

public sealed record LivingScopeState(
    IReadOnlyList<NpcVisual> Npcs,
    IReadOnlyList<CityVisual> Cities,
    IReadOnlyList<BuildingVisual> Buildings,
    IReadOnlyList<ProcessVisual> Processes,
    IReadOnlyList<IndicatorUpdate> Indicators,
    IReadOnlyList<NotableVisualEvent> Events)
{
    public static LivingScopeState Empty { get; } = new([], [], [], [], [], []);

    // AD-170 (ADR-0047 etapa 2): o observável do escopo, por acréscimo. Prédio: função e ocupação; lavoura; fauna (indivíduos na
    // cidade, bandos no mundo); espólio no chão; objetos inventados; estação e clima.
    public IReadOnlyList<BuildingStateVisual> BuildingStates { get; init; } = [];
    public IReadOnlyList<CropVisual> Crops { get; init; } = [];
    public IReadOnlyList<AnimalVisual> Animals { get; init; } = [];
    public IReadOnlyList<FaunaGroupVisual> FaunaGroups { get; init; } = [];
    public IReadOnlyList<LeavingVisual> Leavings { get; init; } = [];
    public IReadOnlyList<ObjectVisual> Objects { get; init; } = [];

    /// <summary>#1188: os corpos de quem morreu, no chão do escopo, até alguém os levar.</summary>
    public IReadOnlyList<LivingWorld.Api.Visual.Observable.LyingVisual> Lying { get; init; } = [];
    public ScopeClimateVisual? Climate { get; init; }

    /// <summary>AD-176: as ruas de verdade do escopo (Cidade: as dela; Mundo: todas), as mesmas da camada <c>Roads</c>.</summary>
    public IReadOnlyList<LivingWorld.Simulation.Cities.StreetCellView> Roads { get; init; } = [];

    /// <summary>#1369: as ruas asfaltadas, em linhas; nulo sem elas. Só vai no retrato: o traçado não muda, e fica fora da igualdade.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AvenueRows>? Avenues { get; init; }

    /// <summary>AD-193: as obras em andamento da cidade em foco (casa, oficina, prédio da fila com lote): canteiro, fração, turma, quem
    /// está no lote agora, o que falta e por que parou. Mundo: vazio.</summary>
    public IReadOnlyList<LivingWorld.Api.Visual.Observable.WorkSiteVisual> Works { get; init; } = [];

    /// <summary>#194: os poços e chafarizes da cidade em foco: dono, quem pode tirar, nível e condição. Mundo: vazio.</summary>
    public IReadOnlyList<LivingWorld.Api.Visual.Observable.WellVisual> Wells { get; init; } = [];

    /// <summary>#788: as feiras de rua abertas agora na cidade em foco (barracas, horário, estoque). Fechada, sai da lista. Mundo: vazio.</summary>
    public IReadOnlyList<LivingWorld.Api.Visual.Observable.FairVisual> Fairs { get; init; } = [];

    /// <summary>#1369: as emergências de agora na cidade em foco, e os aviões.</summary>
    public IReadOnlyList<LivingWorld.Api.Visual.Observable.EmergencyVisual> Emergencies { get; init; } = [];

    /// <summary>#296: o carro de cada casa da cidade em foco: parado na vaga ou numa ida (rota e horários). Sem o carro do dia a dia no dado, e no mundo: vazio.</summary>
    public IReadOnlyList<LivingWorld.Api.Visual.Observable.CarVisual> Cars { get; init; } = [];

    /// <summary>#1426: os modelos de veículo do mundo (a forma, o tamanho, onde se senta), que <see cref="Cars"/> cita por id. Constante do dado: só vai no retrato, nunca no delta, e fica fora da igualdade.</summary>
    public IReadOnlyList<LivingWorld.Api.Visual.Observable.VehicleModelVisual> VehicleModels { get; init; } = [];

    /// <summary>#956: até quantas células da borda o corpo conduzido ainda é desenhado nesta cidade (ver <see cref="Scope.BodyReach"/>).
    /// Constante: só vai no retrato, nunca no delta, e fica fora da igualdade.</summary>
    public int BodyReach { get; init; }

    /// <summary>#210: os incêndios acesos no escopo (Cidade: os da área dela; Mundo: todos).</summary>
    public IReadOnlyList<LivingWorld.Api.Visual.Observable.FireVisual> Fires { get; init; } = [];

    /// <summary>AD-172: tick desta foto (fora do JSON e da igualdade). O delta e o redutor avançam os processos lineares pela
    /// diferença entre o tick do delta e este.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public long Tick { get; init; }

    public bool Equals(LivingScopeState? other) =>
        other is not null
        && Npcs.SequenceEqual(other.Npcs)
        && Cities.SequenceEqual(other.Cities)
        && Buildings.SequenceEqual(other.Buildings)
        && Processes.SequenceEqual(other.Processes)
        && Indicators.SequenceEqual(other.Indicators)
        && Events.SequenceEqual(other.Events)
        && BuildingStates.SequenceEqual(other.BuildingStates)
        && Crops.SequenceEqual(other.Crops)
        && Animals.SequenceEqual(other.Animals)
        && FaunaGroups.SequenceEqual(other.FaunaGroups)
        && Leavings.SequenceEqual(other.Leavings)
        && Objects.SequenceEqual(other.Objects)
        && Lying.SequenceEqual(other.Lying)
        && Roads.SequenceEqual(other.Roads)
        && Works.SequenceEqual(other.Works)
        && Wells.SequenceEqual(other.Wells)
        && Fairs.SequenceEqual(other.Fairs)
        && Emergencies.SequenceEqual(other.Emergencies)
        && Cars.SequenceEqual(other.Cars)
        && Fires.SequenceEqual(other.Fires)
        && Equals(Climate, other.Climate);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        AddRange(ref hash, Npcs);
        AddRange(ref hash, Cities);
        AddRange(ref hash, Buildings);
        AddRange(ref hash, Processes);
        AddRange(ref hash, Indicators);
        AddRange(ref hash, Events);
        AddRange(ref hash, BuildingStates);
        AddRange(ref hash, Crops);
        AddRange(ref hash, Animals);
        AddRange(ref hash, FaunaGroups);
        AddRange(ref hash, Leavings);
        AddRange(ref hash, Objects);
        AddRange(ref hash, Lying);
        AddRange(ref hash, Roads);
        AddRange(ref hash, Works);
        AddRange(ref hash, Wells);
        AddRange(ref hash, Fairs);
        AddRange(ref hash, Emergencies);
        AddRange(ref hash, Cars);
        AddRange(ref hash, Fires);
        hash.Add(Climate);
        return hash.ToHashCode();
    }

    private static void AddRange<T>(ref HashCode hash, IEnumerable<T> values)
    {
        foreach (var value in values)
            hash.Add(value);
    }
}
