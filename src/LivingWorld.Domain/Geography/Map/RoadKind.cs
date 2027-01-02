namespace LivingWorld.Domain.Geography;

/// <summary>#214: a medida de cada tipo de rua, em células de 1,5 m: a rua tem uma faixa por sentido e calçada de 1,5 m; a avenida do centro, entre prédios altos, tem
/// vaga e faixa por sentido e calçada de 3 m. É a régua de toda cidade desenhada: o cenário diz o tipo (<c>"Kind"</c>), e a largura que ele não der é a daqui.</summary>
public sealed record RoadKind(string Name, int Lanes, int Walk)
{
    public static RoadKind Street { get; } = new("Street", 4, 1);
    public static RoadKind Avenue { get; } = new("Avenue", 8, 2);

    public static RoadKind? Of(string name) => name == Street.Name ? Street : name == Avenue.Name ? Avenue : null;
}
