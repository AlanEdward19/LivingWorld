namespace LivingWorld.Simulation.Players;

/// <summary>#1452: a barra de atalhos de cada personagem que já arrumou a sua. É só apresentação: nenhum sistema da simulação a lê.</summary>
public sealed class HotbarLedger
{
    public List<Hotbar> Bars { get; set; } = [];
}

/// <summary>Os espaços na ordem das teclas 1 a 9: <c>power:id</c>, <c>form:id</c>, <c>item:recurso</c> ou nulo, vazio.</summary>
public sealed record Hotbar(long NpcId, IReadOnlyList<string?> Slots)
{
    public const int Size = 9;
    public const string Power = "power:", Form = "form:", Item = "item:";
}
