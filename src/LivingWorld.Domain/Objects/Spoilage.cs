using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#322: um alimento da despensa que estraga, em dado (<c>Spoilage.items</c>). <c>Share</c>: a parte de cada compra que é fresca e estraga (a compra do
/// mercado traz também mantimentos secos, que duram); 1 para a refeição pronta. <c>LifeHours</c>: a validade em horas por lugar de guarda (<c>room</c> sempre; <c>fridge</c>,
/// <c>freezer</c> e o que o dado declarar em <c>storage</c>). <c>SeedPerMember</c>: quanto da despensa de partida é fresco (o resto são mantimentos secos). <c>Ready</c> (#295): o peso, na escolha do que comer,
/// do uso que gasta este alimento enquanto há dele bom em casa (a refeição pronta vai antes da comida crua: quem cozinhou come o que fez); 0 = sem preferência. <c>Serves</c> (#362): o recurso
/// que este alimento substitui no prato de quem faz uma refeição (uso com <c>untilFull</c>) que não cozinha, enquanto há dele em casa que a pessoa aceita (a panela serve os dois: quem fica com a
/// cadeira come a segunda porção, não a comida crua); 0 = nenhum. <c>PerEater</c> (#358): o uso que produz este alimento (o fogão) faz tantas porções por morador da casa, até o que rende, e gasta na
/// mesma proporção (quem mora só cozinha uma porção); 0 = o que o catálogo rende.</summary>
public sealed record SpoilItem(int Resource, string Name, double Share, IReadOnlyDictionary<string, double> LifeHours,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int SeedPerMember = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Ready = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Serves = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double PerEater = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<FoodKind>? Kinds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Diet = null)
{
    /// <summary>#505: algum tipo do alimento tem a validade própria (<see cref="FoodKind.Life"/>)? Sem nenhum, o desgaste nem procura o tipo do lote.</summary>
    [JsonIgnore] public bool KindLives { get; } = Kinds?.Any(k => k.Life is { } l && l != 1) == true;

    /// <summary>#505: a validade (h) do lote do tipo <paramref name="kind"/> no lugar <paramref name="storage"/>: a do alimento vezes o fator do tipo (o peixe dura menos que a carne na mesma
    /// geladeira); no freezer, a do alimento (o congelado guarda todos pelo tempo longo do dado).</summary>
    public double LifeIn(string storage, string? kind) =>
        KindLives && storage != SpoilStorage.Freezer && Kind(kind)?.Life is { } f ? LifeIn(storage) * f : LifeIn(storage);

    /// <summary>#420: o tipo de comida <paramref name="id"/> deste alimento, ou nulo.</summary>
    public FoodKind? Kind(string? id)
    {
        if (id is null || Kinds is null) return null;
        for (int i = 0; i < Kinds.Count; i++)
            if (Kinds[i].Id == id) return Kinds[i];
        return null;
    }

    /// <summary>#420: o fator médio do preço da compra comum (a média dos <see cref="FoodKind.Price"/> pesada pela <see cref="FoodKind.Share"/>); 1 sem tipos.</summary>
    public double MixPrice()
    {
        if (Kinds is null) return 1;
        double sum = 0, weight = 0;
        foreach (var k in Kinds) { sum += k.Share * k.Price; weight += k.Share; }
        return weight > 0 ? sum / weight : 1;
    }

    /// <summary>A validade (h) no lugar de guarda <paramref name="storage"/>; sem o lugar no dado, a do ambiente.</summary>
    public double LifeIn(string storage) => LifeHours.TryGetValue(storage, out var h) ? h : LifeHours[SpoilageRules.Room];
}

/// <summary>#420 (AD-361): um tipo de comida dentro do alimento fresco do dado (a carne, o frango, o peixe, a verdura, a fruta, o sorvete). <c>Share</c>: a parte da compra da casa (a compra da
/// semana e a ida rápida se dividem pelos tipos nessa proporção; 0 = só a compra avulsa, o desejo da gestante). <c>Price</c>: o fator sobre o preço do alimento no mercado (a média da compra comum é a do
/// mercado: a compra da semana custa o mesmo; a avulsa paga o fator do tipo). <c>Cook</c>: vai ao fogão (o parceiro faz a refeição dele; o que não vai, a fruta e o sorvete, o fogão não gasta e
/// come-se como está). <c>Shelf</c>: a fração do estoque do alimento no balcão que é deste tipo (o mercado sem comida não tem sorvete).
/// <para>#505 (AD-365), todos opcionais: <c>Life</c> o fator da validade (fora do freezer: o peixe estraga antes da carne, a fruta antes do pão; nulo = 1). <c>Sate</c> a saciedade de cada unidade
/// (abaixo de 1 o prato enche menos, o doce; acima, a proteína segura a fome por mais horas; nulo = 1). <c>Fun</c> a diversão de comer uma unidade (o doce). <c>Diet</c> o quanto o tipo vale na
/// dieta, de 0 a 1 (nulo: a base do bloco <c>diet</c>). <c>Taste</c> o quanto o gosto pelo tipo varia de pessoa para pessoa (0 = todo mundo igual): a lista de compras da casa pesa o gosto de
/// quem mora nela.</para></summary>
public sealed record FoodKind(string Id, string Name, double Share, double Price, bool Cook, double Shelf,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Life = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Sate = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Fun = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Diet = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Taste = 0);

/// <summary>#505 (AD-365): a dieta pesa no corpo, em dado (<c>Spoilage.diet</c>). Cada pessoa tem a qualidade da dieta (0 a 1), a média móvel diária do que comeu (<c>Days</c>: a constante, em
/// dias); o que não tem tipo (o mantimento seco, a refeição sem tipo) vale <c>Base</c>, e quem ainda não comeu nada começa em <c>Start</c>. Abaixo de <c>PoorBelow</c>, pela fração do que falta: o teto
/// da saúde cai até <c>Health</c> pontos (a saúde desce devagar até ele, como na desnutrição) e o sono cai até <c>Tired</c> por hora acordado (menos energia). A saciedade acima de 1 vai para a reserva
/// da pessoa (até <c>BankMax</c> pontos de fome) e volta à fome a cada hora, até <c>Release</c> da queda dela (a fome cai mais devagar depois da carne).</summary>
public sealed record DietRules(double Days, double Base, double Start, double PoorBelow, double Health, double Tired, double BankMax, double Release)
{
    /// <summary>A fração da dieta pobre: 0 na linha <c>PoorBelow</c> e acima, 1 na dieta 0.</summary>
    public double Poor(double quality) => PoorBelow <= 0 ? 0 : Math.Clamp((PoorBelow - quality) / PoorBelow, 0, 1);
}

/// <summary>#505 (AD-365): a lista de compras pelo tipo (<c>Spoilage.thrift</c>). Com o dinheiro para gastar acima de <c>Comfort</c> vezes o custo da lista, a casa compra pelo gosto; daí até 1 vez,
/// pesa cada vez mais o preço (o tipo barato entra mais na cesta); abaixo de 1 vez, só o preço.</summary>
public sealed record ThriftRules(double Comfort)
{
    /// <summary>O aperto: 0 com o dinheiro acima de <c>Comfort</c> vezes o custo, 1 até o custo.</summary>
    public double Tight(double ratio) => Comfort <= 1 ? (ratio < 1 ? 1 : 0) : Math.Clamp((Comfort - ratio) / (Comfort - 1), 0, 1);
}

/// <summary>#322: um lugar de guarda que alonga a validade: a peça da casa (<c>Object</c>, id do catálogo), o tipo (<c>Kind</c>, chave de <c>lifeHours</c>) e o serviço de que ela
/// depende (<c>Power</c>: o uso ou <c>toggle</c> que a conta cortada bloqueia, a luz). Sem a peça no lugar ou com a luz cortada, a comida fica no ambiente. #298: <c>Capacity</c> (unidades
/// frescas que cabem; 0 = sem limite) e <c>MeterPerHour</c> (horas medidas por hora ligada na conta que corta <c>Power</c>: a geladeira gasta luz). #428: a quebra e o conserto saíram daqui
/// (o sorteio diário fixo): a peça de guarda gasta pelas horas ligada como os móveis (<c>Wear</c>, <c>run: on</c>).</summary>
public sealed record SpoilStorage(string Object, string Kind, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Power = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long Capacity = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double MeterPerHour = 0)
{
    /// <summary>#298: o tipo de guarda que congela (a validade longa; o que vai para lá é o que a casa não come a tempo).</summary>
    public const string Freezer = "freezer";
}

/// <summary>#322 (AD-270): o bloco <c>Spoilage</c> do catálogo. O desgaste de um lote é a fração da validade já vivida (0 = fresco); <c>PassingAt</c> marca o "passando",
/// <c>SpoiledAt</c> o estragado e <c>ObviousAt</c> o claramente estragado (cheiro e aparência: todo mundo percebe). Entre o estragado e o claro, a pessoa percebe com a chance
/// <c>NoticeBase</c> que sobe em linha até 1 no claro, mais o peso de cada traço (<c>NoticeTraits</c>, por (traço − 50)/50: o cuidadoso cheira antes). Comer o passando
/// adoece com <c>SickPassing</c>, o estragado com a chance que sobe em linha de <c>SickPassing</c> (na validade) a <c>SickSpoiled</c> (no claro): começa o episódio <c>SickCause</c> do bloco <c>Symptoms</c> depois de <c>OnsetMin</c> a <c>OnsetMaxMin</c>
/// minutos. Quem percebe joga fora, a não ser que não haja outra comida em casa e a fome esteja abaixo de <c>DesperateHungerBelow</c> (ou de <c>PoorHungerBelow</c> sem dinheiro
/// para comprar). Quem cozinha com o estragado sem perceber faz a refeição já com o desgaste <c>TaintWear</c>. <c>EatFirst</c>: o peso, na escolha do que comer, do uso que gasta o que
/// já está passando (a sobra de três dias vai antes que estrague). <c>UseFirstAt</c> (#298, 0 = desligado): no prato misto das compras, o lote fresco com o desgaste daí para cima vai primeiro e
/// inteiro, acima da fração do dado (a carne que vence amanhã vai para o almoço de hoje). <c>NightServes</c> (#386): na madrugada (só o uso curto é aceito) e na ceia, na hora de deitar (#341), o lanche é servido da sobra pronta em casa, não da crua.</summary>
public sealed record SpoilageRules(
    IReadOnlyList<SpoilItem> Items, IReadOnlyList<SpoilStorage> Storage,
    double PassingAt, double SpoiledAt, double ObviousAt,
    double NoticeBase, IReadOnlyDictionary<string, double> NoticeTraits,
    double SickPassing, double SickSpoiled,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SickCause,
    int OnsetMin, int OnsetMaxMin,
    double DesperateHungerBelow, double PoorHungerBelow, double TaintWear,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts = null,
    double EatFirst = 1,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double UseFirstAt = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool NightServes = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DietRules? Diet = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ThriftRules? Thrift = null)
{
    /// <summary>#505: o que a pessoa come mexe com o corpo pelo tipo (a saciedade, a diversão ou a dieta)? Sem nada disso, o prato é o de antes.</summary>
    [JsonIgnore] public bool Nourishes { get; } = Diet is not null || Items.Any(i => i.Kinds?.Any(k => k.Sate is not null || k.Fun != 0) == true);

    /// <summary>O lugar de guarda de sempre (sem geladeira, ou com ela sem luz).</summary>
    public const string Room = "room";

    /// <summary>#362: algum alimento do dado substitui outro no prato (<see cref="SpoilItem.Serves"/>)? Sem nenhum, o prato é o do catálogo e a conferência nem começa.</summary>
    public bool Serving()
    {
        for (int i = 0; i < Items.Count; i++)
            if (Items[i].Serves != 0) return true;
        return false;
    }

    public SpoilItem? Item(int resource)
    {
        for (int i = 0; i < Items.Count; i++)
            if (Items[i].Resource == resource) return Items[i];
        return null;
    }
}
