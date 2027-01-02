using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Population;

/// <summary>#241: a tarefa que ocupa o corpo conduzido pelo jogador por um tempo (cortar madeira, trabalhar...): o que é (<see cref="Action"/>),
/// quando começou e quando acaba (ms de mundo) e, na coleta, o que estava na carga cheia (<see cref="ResourceId"/>, <see cref="Units"/>),
/// para que interromper deixe só a parte proporcional. Omitida do JSON (e do hash) enquanto nula.</summary>
public sealed record BodyTask(string Action, long StartedAtMs, long UntilMs)
{
    /// <summary>#279: o uso que a própria pessoa começou por vontade (o passatempo da tarde livre): o comando do jogador o interrompe em vez de recusar com "corpo ocupado".</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Auto { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ResourceId { get; init; }

    /// <summary>Na coleta: quantas unidades a sessão planejou tirar (a carga cheia de antes) e, #243, quantas já saíram (<see cref="Done"/>),
    /// o ritmo (<see cref="PerUnitMs"/>: a unidade <c>k</c> sai em <c>StartedAtMs + k × PerUnitMs</c>) e a árvore (<see cref="CellX"/>,
    /// <see cref="CellY"/>) de onde sai.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Units { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Done { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long PerUnitMs { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int CellX { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int CellY { get; init; }

    /// <summary>#205: a casa de quem é a ferramenta na mão de quem corta; nula = corta sem ferramenta. A peça conta como em uso até a tarefa acabar.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? ToolHome { get; init; }

    /// <summary>#1397: a velocidade (cm/s) do último trecho de quem faz esta ida correndo por poder; nula para quem anda.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Cmps { get; init; }

    /// <summary>#1361: o fato do estrondo desta ida, enquanto ela segue acima do som.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Boom { get; init; }

    /// <summary>#255: o uso de objeto em curso. <see cref="Use"/> é o id do uso no catálogo, <see cref="Building"/> e <see cref="Piece"/> dizem qual peça
    /// de qual prédio; <see cref="Doing"/> é falso enquanto o corpo anda até o lugar de uso e verdadeiro quando a ação começou;
    /// <see cref="LastMs"/> é até quando os efeitos já foram aplicados (o resto entra a cada fatia, ao interromper e ao fim).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Use { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Building { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Piece { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Doing { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long LastMs { get; init; }

    /// <summary>#604: o uso de um NPC aceito no meio de um passo curto: ele chega à peça assim que o passo acaba (no primeiro tick depois), sem andada fina.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Waits { get; init; }

    /// <summary>#259: a interação social em curso (<see cref="Use"/> é o id dela no catálogo): <see cref="Partner"/> é a outra pessoa (id do NPC);
    /// <see cref="Doing"/> falso enquanto quem começou anda até ela; <see cref="Initiator"/> diz qual dos dois corpos começou.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Partner { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Initiator { get; init; }

    /// <summary>#269: o "ir até" que termina entrando por uma porta: o id do prédio + 1 (0 = só vai). Chegando à soleira, o corpo dá o passo para dentro (a própria casa, a porta a poucos passos).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long ThenEnter { get; init; }

    /// <summary>#295: quanto o uso vai durar ao começar (ms), quando quem o pede já sabe (o trecho da sessão do passatempo); 0 = o tempo do catálogo ou até encher.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long PlannedMs { get; init; }

    /// <summary>#407: o uso é o resto de um já servido (o prato que ficou na mesa): ao chegar não serve de novo (nada sai da despensa, nada é inspecionado nem dosado) e dura <see cref="PlannedMs"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Leftover { get; init; }
}
