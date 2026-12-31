using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Extraordinary;

/// <summary>#1156: como o céu muda o que a fonte <c>sun:</c> rende. Cada campo é opcional e, ausente, não muda nada: sem nenhum deles a fonte
/// rende o de sempre, das 6 às 18 h ao ar livre.</summary>
/// <param name="Stars">O que o poder ganha ou perde sob cada cor de estrela, da mais fria à mais quente; fora de todas, o de costume.</param>
/// <param name="Height">Quanto a altura do sol pesa (0 a 100%): em 100, rende o seno da altura (inteiro com ele a pino, nada no horizonte).</param>
/// <param name="Eclipse">A fração que a lua cobre, vista do lugar do mundo, deixa de render.</param>
/// <param name="PerKm">Quanto rende a mais por km acima do mar (%), do chão ou do voo.</param>
public sealed record PowerSunDescriptor(
    IReadOnlyList<PowerStarBand> Stars,
    double Height = 0,
    bool Eclipse = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerSkyCover? Weather = null,
    double PerKm = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerSunStore? Store = null);

/// <summary>#1156: o que muda sob uma estrela cuja superfície está entre <see cref="FromK"/> (inclusive) e <see cref="ToK"/> kelvins: a cor dela.</summary>
/// <param name="Percent">O que o sol rende (100 = o de costume; negativo = a luz tira energia).</param>
/// <param name="Power">Quanto fica dos efeitos do poder (0 a 100%).</param>
/// <param name="Effects">Efeitos contínuos que o corpo só tem sob essa estrela.</param>
/// <param name="Sickens">A fraqueza (<c>Origins.Weaknesses[].Type</c>) que a luz dela causa em quem é vulnerável ao tipo.</param>
/// <param name="Name">O nome da cor, que a ficha mostra.</param>
public sealed record PowerStarBand(
    double FromK, double ToK, double Percent, double Power, IReadOnlyList<string> Effects,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Sickens = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null);

/// <summary>#1156: quanto da luz passa (%) num dia de chuva, de neve e de tempestade.</summary>
/// <param name="Cloud">#1250: quanto passa num dia sem chuva com o céu todo coberto; com parte dele coberta, em proporção. 100 = a nuvem não conta.</param>
public sealed record PowerSkyCover(double Rain = 100, double Snow = 100, double Storm = 100,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Cloud = null);

/// <summary>#1156: o sol que o corpo guarda além da reserva: até <see cref="Max"/> de energia. Ao sol, junta <see cref="Keep"/>% do que ele rende, sem
/// tirar da reserva; sem ele, devolve até <see cref="PerHour"/> à reserva. <see cref="Start"/> é a fração com que o portador começa.</summary>
public sealed record PowerSunStore(double Max, double Keep, double PerHour, double Start = 0);
