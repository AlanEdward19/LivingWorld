using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#1426: uma peça da forma de um veículo, no mesmo formato das partes de objeto (<see cref="ObjectPart"/>) com o que falta para ele rodar, quebrar e abrir no editor (docs/domain/vehicle-shapes.md).
/// <c>Shape</c>: box [comprimento, altura, largura] · cylinder [raio, altura] · sphere [raio] · capsule [raio, altura] · wheel [raio, largura] · cabin [comprimento, altura, largura]; metros, frente em +x, origem no chão.
/// <c>Material</c> diz a matéria (<see cref="VehicleMatter"/>); <c>paint</c> leva a cor do veículo. <c>Taper</c> recolhe o topo [frente, trás, lados]. <c>Breaks</c> e <c>StrengthJ</c>: como e com que energia (J) a peça cede.</summary>
public sealed record VehiclePart(string Shape, IReadOnlyList<double> Size, IReadOnlyList<double> Offset, string Color,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Material = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Symmetry = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<double>? Rotation = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<double>? Taper = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Accent = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Spokes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Posts = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VehicleMotion? Motion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Breaks = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? StrengthJ = null);

/// <summary>O que a peça faz com o veículo andando, em volta de <c>Pivot</c> [x, y]: <c>spin</c> gira (<c>RadPerM</c> por metro rodado); <c>swing</c> balança <c>Deg</c> graus para cada lado (a perna do cavalo).</summary>
public sealed record VehicleMotion(string Kind, IReadOnlyList<double> Pivot, double RadPerM, double Deg = 0, double PhaseDeg = 0);

/// <summary>As matérias, formas e jeitos de ceder que o formato conhece, com a densidade aparente (kg/m³) de cada matéria.</summary>
public static class VehicleMatter
{
    public static readonly IReadOnlyDictionary<string, double> Density = new Dictionary<string, double>
    { ["paint"] = 320, ["metal"] = 1200, ["plastic"] = 300, ["rubber"] = 350, ["glass"] = 900, ["wood"] = 600, ["fabric"] = 120, ["light"] = 400 };

    public static readonly IReadOnlyDictionary<string, int> Shapes = new Dictionary<string, int>
    { ["box"] = 3, ["cylinder"] = 2, ["sphere"] = 1, ["capsule"] = 2, ["wheel"] = 2, ["cabin"] = 3 };

    public static readonly IReadOnlyList<string> Symmetries = ["none", "x", "z", "xz"];
    public static readonly IReadOnlyList<string> Breaks = ["dent", "loose", "shatter"];
    public static readonly IReadOnlyList<string> Poses = ["steer", "sit", "straddle", "pedal"];
}

/// <summary>#1426: como a casa escolhe o veículo (<c>Home.haul.pick</c>): cabe no bolso o que custa até as economias mais <c>IncomeMonths</c> meses de salário; dos que cabem vence a maior nota: <c>Taste</c> × o gosto da
/// casa por aquele modelo + o peso dele, <c>Trade</c> se serve ao ofício de alguém, <c>Price</c> × a parte do bolso que ele vale, menos <c>Seat</c> por pessoa sem lugar e <c>Spare</c> por lugar sobrando.
/// <c>UsedYears</c>: até quantos anos de uso ele já tinha. Sem o bloco, todas as casas têm o primeiro de <c>fleet</c>.</summary>
public sealed record HomeVehiclePick(double IncomeMonths = 6, double Seat = 3, double Spare = 0.25, double Trade = 2.5, double Price = 1.5, double Taste = 2.5, double UsedYears = 12);

/// <summary>#1426: o veículo que a casa tem: o modelo do catálogo, a cor e desde quando existe (ms do mundo; antes do começo, já veio usado). #1433: <c>DamagePm</c>, o estrago da batida em milésimos; <c>MendMs</c>, quando o conserto em curso
/// acaba, e <c>MendTo</c>, o estrago que sobra dele; <c>Shy</c> não quer dirigir até <c>ShyMs</c>.</summary>
public sealed record OwnedVehicle(string Model, string Color, long MadeMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? DamagePm = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? MendMs = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MendTo = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Shy = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ShyMs = null);
