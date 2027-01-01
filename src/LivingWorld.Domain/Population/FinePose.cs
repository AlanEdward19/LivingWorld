namespace LivingWorld.Domain.Population;

/// <summary>AD-197k: posição contínua do corpo conduzido, em milésimos de célula (absolutos na grade do mundo), o rumo em que anda
/// (milésimos, −1000..1000 por eixo; 0, 0 = parado) e o instante (ms de mundo) desta posição. AD-197u: <paramref name="Run"/> diz que
/// o corpo corre nesse rumo (só com fôlego e saúde; omitido enquanto falso). #248: <paramref name="Seq"/> é o número do último comando de
/// andar que o motor aplicou (o cliente reaplica o que passa disso), <paramref name="CmdMs"/> o instante dele (o corpo para se o cliente
/// some) e <paramref name="PumpMs"/> o instante do próximo passo agendado do motor (um só por corpo; omitidos enquanto zero).
/// #1361: de quem corre por poder, <paramref name="Cmps"/> é a velocidade (cm/s) que o corpo fez de verdade no último trecho e
/// <paramref name="Lean"/> a curva (décimos de grau) que o chão ainda não segurou;
/// <paramref name="Boom"/> é o fato do estrondo desta corrida, nulo enquanto ela não passou do som.
/// #1456: <paramref name="Hold"/> é o ritmo da supervelocidade que a pessoa segura, andando ou parada; nulo = não a segura.</summary>
public sealed record FinePose(long X, long Y, int HeadingX, int HeadingY, long AtMs,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Run = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int Seq = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] long CmdMs = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] long PumpMs = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? Cmps = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int Lean = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? Pace = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? Boom = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? Hold = null)
{
    public const long PerCell = 1000;

    public int CellX => (int)Math.Floor(X / (double)PerCell);

    public int CellY => (int)Math.Floor(Y / (double)PerCell);
}
