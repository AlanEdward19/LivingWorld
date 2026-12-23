namespace LivingWorld.Domain.Cities;

public sealed partial record StreetRules
{
    /// <summary>#674 (AD-428): o quintal cercado é chão de todos, como era antes: a rota corta por dentro dele, o pisoteio faz trilha ali, o
    /// passeio para nele e a lavoura põe canteiro nele. Desligada (o padrão), a cerca vale: ninguém atravessa o quintal, quem é da casa usa o
    /// seu. Só para o controle dos testes e o pareado; fora do snapshot quando desligada.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool OpenYards { get; init; }
}
