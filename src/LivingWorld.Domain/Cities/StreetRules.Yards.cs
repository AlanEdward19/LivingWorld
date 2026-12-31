namespace LivingWorld.Domain.Cities;

public sealed partial record StreetRules
{
    /// <summary>#674 (AD-428): o quintal cercado é chão de todos, como era antes: a rota corta por dentro dele, o pisoteio faz trilha ali, o
    /// passeio para nele e a lavoura põe canteiro nele. Desligada (o padrão), a cerca vale: ninguém atravessa o quintal, quem é da casa usa o
    /// seu. Só para o controle dos testes e o pareado; fora do snapshot quando desligada.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool OpenYards { get; init; }

    /// <summary>#674: o que custa pular a cerca, em passos de chão livre, a quem corre por risco de vida (fogo ou vendaval perto): uns três segundos
    /// numa cerca de um metro e pouco. Nulo = 4. Os outros vão pelo portão.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? FenceHopCells { get; init; }
}
