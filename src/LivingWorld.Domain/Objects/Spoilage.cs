using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#322: um alimento da despensa que estraga, em dado (<c>Spoilage.items</c>). <c>Share</c>: a parte de cada compra que é fresca e estraga (a compra do
/// mercado traz também mantimentos secos, que duram); 1 para a refeição pronta. <c>LifeHours</c>: a validade em horas por lugar de guarda (<c>room</c> sempre; <c>fridge</c>,
/// <c>freezer</c> e o que o dado declarar em <c>storage</c>). <c>SeedPerMember</c>: quanto da despensa de partida é fresco (o resto são mantimentos secos). <c>Ready</c> (#295): o peso, na escolha do que comer,
/// do uso que gasta este alimento enquanto há dele bom em casa (a refeição pronta vai antes da comida crua: quem cozinhou come o que fez); 0 = sem preferência.</summary>
public sealed record SpoilItem(int Resource, string Name, double Share, IReadOnlyDictionary<string, double> LifeHours,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int SeedPerMember = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Ready = 0)
{
    /// <summary>A validade (h) no lugar de guarda <paramref name="storage"/>; sem o lugar no dado, a do ambiente.</summary>
    public double LifeIn(string storage) => LifeHours.TryGetValue(storage, out var h) ? h : LifeHours[SpoilageRules.Room];
}

/// <summary>#322: um lugar de guarda que alonga a validade: a peça da casa (<c>Object</c>, id do catálogo), o tipo (<c>Kind</c>, chave de <c>lifeHours</c>) e o serviço de que ela
/// depende (<c>Power</c>: o uso ou <c>toggle</c> que a conta cortada bloqueia, a luz). Sem a peça no lugar ou com a luz cortada, a comida fica no ambiente.</summary>
public sealed record SpoilStorage(string Object, string Kind, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Power = null);

/// <summary>#322 (AD-270): o bloco <c>Spoilage</c> do catálogo. O desgaste de um lote é a fração da validade já vivida (0 = fresco); <c>PassingAt</c> marca o "passando",
/// <c>SpoiledAt</c> o estragado e <c>ObviousAt</c> o claramente estragado (cheiro e aparência: todo mundo percebe). Entre o estragado e o claro, a pessoa percebe com a chance
/// <c>NoticeBase</c> que sobe em linha até 1 no claro, mais o peso de cada traço (<c>NoticeTraits</c>, por (traço − 50)/50: o cuidadoso cheira antes). Comer o passando
/// adoece com <c>SickPassing</c>, o estragado com a chance que sobe em linha de <c>SickPassing</c> (na validade) a <c>SickSpoiled</c> (no claro): começa o episódio <c>SickCause</c> do bloco <c>Symptoms</c> depois de <c>OnsetMin</c> a <c>OnsetMaxMin</c>
/// minutos. Quem percebe joga fora, a não ser que não haja outra comida em casa e a fome esteja abaixo de <c>DesperateHungerBelow</c> (ou de <c>PoorHungerBelow</c> sem dinheiro
/// para comprar). Quem cozinha com o estragado sem perceber faz a refeição já com o desgaste <c>TaintWear</c>. <c>EatFirst</c>: o peso, na escolha do que comer, do uso que gasta o que
/// já está passando (a sobra de três dias vai antes que estrague).</summary>
public sealed record SpoilageRules(
    IReadOnlyList<SpoilItem> Items, IReadOnlyList<SpoilStorage> Storage,
    double PassingAt, double SpoiledAt, double ObviousAt,
    double NoticeBase, IReadOnlyDictionary<string, double> NoticeTraits,
    double SickPassing, double SickSpoiled,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SickCause,
    int OnsetMin, int OnsetMaxMin,
    double DesperateHungerBelow, double PoorHungerBelow, double TaintWear,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts = null,
    double EatFirst = 1)
{
    /// <summary>O lugar de guarda de sempre (sem geladeira, ou com ela sem luz).</summary>
    public const string Room = "room";

    public SpoilItem? Item(int resource)
    {
        for (int i = 0; i < Items.Count; i++)
            if (Items[i].Resource == resource) return Items[i];
        return null;
    }
}
