using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#1534: uma peça de roupa do catálogo (<c>Clothes.fashion.pieces</c>). <c>Slot</c>: onde vai (<c>top</c>, <c>bottom</c>, <c>full</c> no lugar dos dois, <c>feet</c>, <c>head</c>, <c>over</c> por cima).
/// <c>Kinds</c>: em que tipos de roupa entra (casa, sair...); vazio, só uniforme. <c>Shape</c>: o desenho que o cliente usa. <c>HotC</c>/<c>ColdC</c>: acima e abaixo desta sensação quase ninguém a escolhe.
/// <c>Formal</c>: de 0 (praia) a 1 (terno). <c>Ages</c>: idades [mínima, máxima]. <c>Sex</c> e <c>Traits</c>: quanto o sexo e o jeito da pessoa puxam para ela (gosto, nunca proibição).</summary>
public sealed record FashionPiece(
    string Id, string Name, string Slot, IReadOnlyList<string> Kinds, long Price, IReadOnlyList<string> Colors, string Shape,
    IReadOnlyList<string>? Prints = null, double WarmthC = 0, double? HotC = null, double? ColdC = null, double Formal = 0.4, IReadOnlyList<int>? Ages = null,
    IReadOnlyDictionary<string, double>? Sex = null, IReadOnlyDictionary<string, double>? Traits = null, double Weight = 1, string? Tag = null);

/// <summary>#1534: uma loja de roupa pelo tipo de lugar. <c>PriceFactor</c>: o preço dela sobre o do catálogo. <c>Tags</c>: só vende peças com estas marcas (calçados, esporte). <c>Used</c>: o brechó, com a
/// conservação da peça [mínima, máxima]. As araras mostram as peças dela, até o estoque, e a cor e a estampa de cada uma trocam a cada <c>FashionRules.RackDays</c> dias.</summary>
public sealed record FashionStore(int LocationType, double PriceFactor = 1, IReadOnlyList<string>? Tags = null, IReadOnlyList<double>? Used = null);

/// <summary>#1534: uma peça do uniforme de um ofício, na cor dele.</summary>
public sealed record UniformPart(string Piece, string Color);

/// <summary>#1534: o uniforme de um ou mais ofícios (os ids de <c>Careers</c>).</summary>
public sealed record TradeUniform(IReadOnlyList<string> Careers, IReadOnlyList<UniformPart> Pieces);

/// <summary>#1534: o que a roupa escolhida faz. <c>FormalInterview</c>: quanto a roupa arrumada soma à chance da entrevista (e a de praia tira). <c>NiceBond</c>: a boa impressão numa conversa de quem está limpo e
/// bem-vestido (formalidade acima de <c>NiceFrom</c>, conservação acima de 60).
/// <c>NiceUntil</c>: só na primeira impressão, enquanto quem ouve gosta menos do que isso de quem fala. <c>HotAboveC</c>: a sensação, com o calor das peças somado, acima da qual a roupa incomoda; nula, o calor não conta.</summary>
public sealed record FashionEffects(double FormalInterview = 0, double NiceBond = 0, double NiceFrom = 0.6, double NiceUntil = 25, double? HotAboveC = null);

/// <summary>#1534: a moda de um mundo (<c>Clothes.fashion</c>): as peças, as lojas, o uniforme por ofício e os tamanhos por idade (<c>Sizes</c>: nome e idade até onde vai; no adulto, o corpo escolhe entre <c>AdultSizes</c>).
/// <c>WeeklyMeans</c>: a renda por semana e por pessoa da casa em que a loja de preço 1 é a dela. <c>ReturnDays</c>: o prazo de devolver a peça sem uso. <c>NewShoes</c>: a chance (0 a 1) de levar também um par novo quando já há calçado que serve. Ausente, a roupa é só um tipo e uma cor, como antes.</summary>
public sealed record FashionRules(
    IReadOnlyList<FashionPiece> Pieces, [property: JsonPropertyName("stores")] IReadOnlyList<FashionStore> Stores, IReadOnlyList<string> AdultSizes,
    IReadOnlyList<ChildSize>? ChildSizes = null, IReadOnlyList<TradeUniform>? Uniforms = null, FashionEffects? Effects = null,
    double WeeklyMeans = 300, int RackDays = 7, int ReturnDays = 7, double NewShoes = 0)
{
    public FashionPiece? Find(string id)
    {
        for (int i = 0; i < Pieces.Count; i++)
            if (Pieces[i].Id == id) return Pieces[i];
        return null;
    }

    public FashionStore? StoreOf(int locationType)
    {
        for (int i = 0; i < Stores.Count; i++)
            if (Stores[i].LocationType == locationType) return Stores[i];
        return null;
    }

    public TradeUniform? UniformOf(string career)
    {
        for (int i = 0; i < (Uniforms?.Count ?? 0); i++)
            if (Uniforms![i].Careers.Contains(career)) return Uniforms[i];
        return null;
    }
}

/// <summary>#1534: o tamanho de criança, até a idade <c>UpTo</c> (inclusive).</summary>
public sealed record ChildSize(string Name, int UpTo);

/// <summary>#1534: uma peça que faz parte de uma roupa (ou solta no guarda-roupa): a do catálogo, a cor, a estampa, o tamanho e quanto custou (0: de partida, do trabalho ou que a pessoa já tinha).</summary>
public sealed record GarmentPart(string Piece, string Color, string Size,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Print = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long Paid = 0);

/// <summary>#1534: uma peça solta no guarda-roupa, para montar a roupa: a conservação, a loja e quando foi comprada (para devolver).</summary>
public sealed record SparePart(int Id, GarmentPart Part, double Condition,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long Store = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long BoughtMs = 0);
