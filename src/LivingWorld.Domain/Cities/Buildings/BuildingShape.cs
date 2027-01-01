namespace LivingWorld.Domain.Cities.Buildings;

/// <summary>Tamanho da planta de um prédio: <paramref name="Width"/> e <paramref name="Depth"/> em células (1,5 m cada; a porta fica na borda
/// de baixo) e <paramref name="Floors"/> andares. Vem do cenário (<c>Rooms.shapes</c>, dado e não código) ou, desde a #214 (AD-343), do
/// dimensionamento do motor em metros (<see cref="BuildingSizing"/>), gravado em <see cref="Building.Shape"/> na obra. Sem ele vale a regra
/// de sempre por tipo (3×3 ou 3–4 por lado).</summary>
public readonly record struct BuildingShape(int Width, int Depth, int Floors)
{
    public const int MaxSide = 16;
    public const int MaxFloors = 3;

    /// <summary>#1369: até onde vai o prédio que o cenário declara (<c>Rooms.shapes</c>): a torre da cidade grande. O que cresce sozinho no mundo segue em <see cref="MaxFloors"/>.</summary>
    public const int MaxDeclaredFloors = 40;

    /// <summary>#46: a planta que o jogador desenhou para este prédio (o contorno, os cômodos e os móveis saem dela); nula = a gerada pelo tipo.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DrawnPlan? Plan { get; init; }

    /// <summary>#1371: o lado que o cenário pode declarar em <c>Rooms.shapes</c> (um castelo): maior que o de quem desenha a planta ou o do dimensionamento.</summary>
    public const int MaxDeclaredSide = 28;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsDeclarable => Width is >= 3 and <= MaxDeclaredSide && Depth is >= 3 and <= MaxDeclaredSide && Floors is >= 1 and <= MaxDeclaredFloors;

    public bool IsValid => Width is >= 3 and <= MaxSide && Depth is >= 3 and <= MaxSide && Floors is >= 1 and <= MaxDeclaredFloors;
}
