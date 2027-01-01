using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#264: comprar, posicionar e construir como dado do cenário (<c>scenarios/catalog/home-build.json</c>, bloco <c>Home</c>): quais objetos do catálogo se vendem, a que preço,
/// com que beleza, em que recurso a loja os guarda e o que custa a obra. O código só conhece o mecanismo (comprar do estoque da loja ou encomendar, pagar de carteira para caixa,
/// validar o lugar, somar a beleza do cômodo); nome, preço e número são dado. Nulo = cenário sem modo comprar (omitido do snapshot e do hash).</summary>
public sealed record HomeCatalog(
    HomeRules Rules,
    IReadOnlyList<HomeCategory> Categories,
    IReadOnlyList<HomeItem> Items,
    IReadOnlyList<HomePaint> Paints,
    HomeBuild Build,
    HomeHaul? Haul = null)
{
    public HomeItem? Item(string objectId) => IndexOf(this).ByObject.GetValueOrDefault(objectId);
    public HomeItem? ItemOfResource(int resourceId) => IndexOf(this).ByResource.GetValueOrDefault(resourceId);
    public HomePaint? Paint(string id) => IndexOf(this).Paints.GetValueOrDefault(id);

    /// <summary>A pintura de partida do tipo (<c>floor</c> ou <c>wall</c>): a marcada <c>default</c>, ou a primeira do tipo.</summary>
    public HomePaint? DefaultPaint(string kind) =>
        Paints.FirstOrDefault(p => p.Kind == kind && p.Default) ?? Paints.FirstOrDefault(p => p.Kind == kind);

    private sealed record Index(Dictionary<string, HomeItem> ByObject, Dictionary<int, HomeItem> ByResource, Dictionary<string, HomePaint> Paints);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<HomeCatalog, Index> Indexes = new();

    private static Index IndexOf(HomeCatalog c) => Indexes.GetValue(c, static h =>
    {
        var byObject = new Dictionary<string, HomeItem>();
        var byResource = new Dictionary<int, HomeItem>();
        foreach (var item in h.Items) { byObject.TryAdd(item.Object, item); byResource.TryAdd(item.Resource, item); }
        var paints = new Dictionary<string, HomePaint>();
        foreach (var paint in h.Paints) paints.TryAdd(paint.Id, paint);
        return new Index(byObject, byResource, paints);
    });
}

/// <summary><c>ResalePercent</c>: quanto do preço a loja devolve ao comprar o móvel usado; <c>DeliveryMin</c>: minutos de mundo da compra do estoque à entrega (0 = na hora);
/// <c>OrderMarkupPercent</c>: acréscimo da encomenda (a loja fabrica); <c>MaxPieces</c>: teto de móveis comprados por casa. #268 <c>ExpectedBeauty</c>: a beleza que se espera de cada tipo de cômodo (um banheiro não é feio só por ter vaso e chuveiro): o gatilho de ambiente mede a beleza menos a esperada.</summary>
public sealed record HomeRules(int ResalePercent = 60, int DeliveryMin = 0, int OrderMarkupPercent = 0, int MaxPieces = 60,
    IReadOnlyDictionary<string, double>? ExpectedBeauty = null);

public sealed record HomeCategory(string Id, string Name);

/// <summary>Fabricação sob encomenda: <c>Hours</c> de mundo e os <c>Materials</c> (id do recurso → quantidade) que saem do estoque da loja.</summary>
public sealed record HomeCraft(int Hours, IReadOnlyDictionary<string, long> Materials);

/// <summary>Um móvel à venda: o objeto do catálogo, a categoria, o preço (moeda do mundo), a beleza que dá ao cômodo (pode ser negativa), o recurso em que a loja o guarda, se
/// precisa ficar encostado na parede e em que cômodos pode ficar (nulo = em qualquer um).</summary>
public sealed record HomeItem(
    string Object, string Category, long Price, double Beauty, int Resource, bool Wall = false, IReadOnlyList<string>? Rooms = null, HomeCraft? Craft = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HomeRide? Ride = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Parts = null)
{
    /// <summary>#304: a peça é <paramref name="id"/> ou o leva embutido (<c>Parts</c>: as peças de que a inventada é feita).</summary>
    public bool Includes(string id)
    {
        if (Object == id) return true;
        if (Parts is { } parts)
            for (int i = 0; i < parts.Count; i++)
                if (parts[i] == id) return true;
        return false;
    }
}

/// <summary>Pintura de piso ou de parede: cor (hex), beleza (média no cômodo, vale pela fração pintada) e preço por célula de piso ou por trecho de parede.</summary>
public sealed record HomePaint(string Id, string Name, string Kind, string Color, double Beauty = 0, long Price = 0, bool Default = false);

/// <summary>A obra: <c>Contractor</c> é o tipo de local (<c>LocationType</c>) cujo caixa recebe o que se paga; <c>Wall</c>, <c>Door</c>, <c>Demolish</c> e <c>Cell</c> são o preço
/// de levantar um trecho de parede, abrir uma porta, derrubar e acrescentar uma célula de piso; <c>MaxExtraCells</c> limita a ampliação.
/// #1365: <c>Window</c>, a janela; <c>Storey</c>, o andar novo, por célula de piso, com até <c>MaxStoreys</c> andares na casa toda e cômodos do tipo <c>StoreyKind</c>; <c>Roofs</c>, os telhados;
/// <c>Rooms</c>, os cômodos prontos; <c>Essentials</c>, o que uma casa precisa ter para se morar nela; <c>UndoMin</c>, por quantos minutos de mundo dá para desfazer (0 = não dá).</summary>
public sealed record HomeBuild(int Contractor, long Wall = 0, long Door = 0, long Demolish = 0, long Cell = 0, int MaxExtraCells = 12,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] HomeWindow? Window = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long Storey = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int MaxStoreys = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StoreyKind = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<HomeRoof>? Roofs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<HomeRoomPlan>? Rooms = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<HomeEssential>? Essentials = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int UndoMin = 0)
{
    public HomeRoof? Roof(string? id) => id is null ? null : Roofs?.FirstOrDefault(r => r.Id == id);
}

/// <summary>#1365: abrir (<c>Price</c>) ou fechar (<c>Close</c>) uma janela, e a beleza da vista que ela dá ao cômodo.</summary>
public sealed record HomeWindow(long Price, long Close = 0, double Beauty = 0);

/// <summary>#1365: um telhado: a forma e a cor com que o cliente o desenha, o preço por célula de piso do térreo e a beleza que dá aos cômodos do último andar.</summary>
public sealed record HomeRoof(string Id, string Name, string Form, string Color, long Price, double Beauty = 0);

/// <summary>#1365: um cômodo pronto: o tipo (<c>Rooms.kinds</c>), o tamanho de partida em células e, se quiser, a tinta do piso e da parede (<c>Home.paints</c>).</summary>
public sealed record HomeRoomPlan(string Id, string Name, string Kind, int Width, int Depth, string? Floor = null, string? Wall = null);

/// <summary>#1365: algo sem o que não se mora bem: qualquer um destes objetos serve (<c>Objects</c>, também embutido em peça inventada). Com <c>Sleeps</c>, contam-se os lugares de dormir e é preciso um
/// por morador; senão basta um, ou um a cada <c>PerResidents</c> moradores. <c>Elsewhere</c> (#1234): os cômodos aonde a peça vai quando não coube no dela (a pia, na cozinha).</summary>
public sealed record HomeEssential(string Id, string Name, IReadOnlyList<string> Objects, int PerResidents = 0, bool Sleeps = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Elsewhere = null);

/// <summary>#265: como o móvel comprado chega em casa, tudo em dado (<c>Home.haul</c>). <c>Heft</c> diz o peso e o volume de cada móvel (por objeto); <c>Hands</c> o que o corpo leva andando e
/// quanto isso o atrasa; <c>ParkSearchCells</c> e <c>ParkMinOverlap</c> (#279): o carro só para onde a pegada dele (<c>sizeM</c>, paralelo à calçada) cabe em células livres da rua, procurando até tantas células da porta; uma célula só conta se o carro cobre ao menos essa fração dela; <c>Vehicles</c> e <c>Fleet</c> os veículos (capacidade do porta-malas, velocidade) e quais a casa própria tem estacionados; <c>Delivery</c> o preço e o prazo de quem entrega;
/// <c>ReachM</c> a distância (m) da porta da loja ou da casa em que se pega e se deixa a carga. Sem o bloco, comprar põe o móvel na casa de uma vez (o mundo de antes).</summary>
public sealed record HomeHaul(
    HomeHands Hands, HomeDelivery Delivery, IReadOnlyList<HomeVehicle> Vehicles, IReadOnlyList<string> Fleet, IReadOnlyDictionary<string, HomeHeft> Heft, double ReachM = 4.5, int ParkSearchCells = 4, double ParkMinOverlap = 0.25,
    HomeHaulChoice? Choice = null, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HomeDaily? Daily = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? CurbSearchCells = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HomeVehiclePick? Pick = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HomeCrash? Crash = null)
{
    /// <summary>#1418: até tantas células da porta o carro procura vaga no meio-fio (<c>CurbSearchCells</c>); sem o campo, 14; 0 = sem vaga na rua, em frente à porta como antes.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public int CurbReach => CurbSearchCells ?? 14;
    public HomeHeft? HeftOf(string objectId) => Heft.GetValueOrDefault(objectId);
    public HomeVehicle? Vehicle(string id)
    {
        for (int i = 0; i < Vehicles.Count; i++) if (Vehicles[i].Id == id) return Vehicles[i]; // perguntado a cada plano de ida: sem alocar
        return null;
    }
}

/// <summary>#422: como a casa que o motor conduz traz o pedido do plano, a mesma escolha do jogador (buscar nas mãos, de carro ou pedir a entrega) pesada por dado: a ida a pé só se a volta carregada
/// cabe em <c>WalkMaxMin</c> minutos; o tempo de quem vai vale o salário da hora dele (sem emprego, <c>IdleCoinsPerHour</c>) e a ida própria só vence se custa menos que a taxa da entrega;
/// <c>StayMin</c> no balcão (e, de carro, para pôr e tirar do porta-malas); sem dar para ir agora, o pedido espera até <c>WaitHours</c> antes de virar entrega (também o prazo do morador que trabalha na
/// loja e leva a peça pequena na volta do turno). Sem o bloco, o plano sempre pede a entrega (o mundo de antes).</summary>
public sealed record HomeHaulChoice(int WalkMaxMin = 20, double IdleCoinsPerHour = 4, int StayMin = 5, int WaitHours = 30);

/// <summary>#296: o carro da casa no dia a dia (<c>Home.haul.daily</c>): a pessoa vai de carro se a caminhada passa de <c>MinWalkMin</c> minutos; com a compra de <c>LoadUnits</c> ou mais, ou na chuva, basta passar de
/// <c>ShortWalkMin</c>. <c>ParkMin</c>: entrar, sair da vaga e estacionar; <c>StreetMps</c>: a velocidade na rua do bairro (fora dele, a do veículo); <c>CallWalkMin</c>: a que distância a pé ficam os chamados de fora
/// do bairro; <c>SlackMin</c>: com quanta folga o carro volta antes de quem depende dele para o turno; <c>MinAgeYears</c>: quem dirige. Sem o bloco, o carro só busca móvel (o mundo de antes).</summary>
public sealed record HomeDaily(double MinWalkMin = 12, double ShortWalkMin = 5, int LoadUnits = 10, double ParkMin = 2, double StreetMps = 4, int CallWalkMin = 25, int SlackMin = 10, int MinAgeYears = 18);

/// <summary>Peso (kg) e volume (litros) de um móvel.</summary>
public sealed record HomeHeft(double Kg, double Liters);

/// <summary>O que cabe nas mãos de um corpo (<c>MaxKg</c>, <c>MaxLiters</c>; com ajuda de outra pessoa, <c>HelperFactor</c> vezes) e quanto atrasa o passo com a carga cheia (<c>SlowPercent</c>, proporcional ao peso).
/// #503: <c>LiftKg</c>, o que uma pessoa ergue sozinha para pôr e tirar do porta-malas (<c>load</c>/<c>unload</c>); acima disso, só com um ajudante (duas pessoas erguem <c>HelperFactor</c> vezes); 0 = sem limite (o mundo de antes).</summary>
public sealed record HomeHands(double MaxKg, double MaxLiters, int SlowPercent, double HelperFactor = 2.0, double LiftKg = 0);

/// <summary>Veículo em dado: o porta-malas (<c>TrunkKg</c>, <c>TrunkLiters</c>), a velocidade (m/s) e a cor com que o cliente o desenha. #276: <c>SizeM</c> [comprimento, largura, altura] em metros e
/// <c>Style</c> (vidro, pneu, farol, lanterna, friso: cor por papel) as medidas valem para a vaga e a rota.
/// #1426: rodas, lugares (com quem dirige), massa, raio de curva, consumo (litros por 100 km), preço, vida em anos, <c>Open</c> (quem vai nele se molha), idade mínima, os ofícios a que serve (<c>TradeOnly</c>: só eles o têm), as
/// cores em que se vende, onde se senta e segura (<c>UsePoints</c>: <c>drive</c>, <c>hands</c>, <c>feet</c>, <c>ride</c>) e a forma (<see cref="VehiclePart"/>). Um modelo novo é só dado.</summary>
public sealed record HomeVehicle(string Id, string Name, double TrunkKg, double TrunkLiters, double Mps, string Color = "9aa5b1", IReadOnlyList<double>? SizeM = null, IReadOnlyDictionary<string, string>? Style = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? Wheels = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? Seats = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? MassKg = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? TurnRadiusM = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? LitersPer100 = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? Price = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? LifeYears = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? Open = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? MinAge = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? Weight = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? TradeOnly = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Trades = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Colors = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ObjectUsePoint>? UsePoints = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<VehiclePart>? Shape = null);

/// <summary>A entrega pela loja: <c>Fee</c> fixa mais <c>PerKg</c> por quilo; sai no horário da própria loja (#281: <c>Careers.places</c> do tipo de local dela, não mais um horário único), <c>PrepMin</c> depois do pedido; o entregador anda a <c>Mps</c> (m/s) carregando.</summary>
public sealed record HomeDelivery(long Fee, long PerKg, int PrepMin, double Mps);
