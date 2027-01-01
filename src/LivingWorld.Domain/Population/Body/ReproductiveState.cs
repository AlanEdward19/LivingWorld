namespace LivingWorld.Domain.Population.Body;

/// <summary>Gravidez em curso (AD-130): concebida em <see cref="ConceivedTick"/>, termina em <see cref="EndTick"/> (parto ou
/// perda). O sexo de cada feto (<c>F</c>/<c>M</c>, um caractere por bebê; dois = gêmeos) é decidido na concepção, pelo
/// cromossomo do pai. <see cref="EndsInLoss"/> = aborto espontâneo no <see cref="EndTick"/>. #323: <see cref="PrenatalWeek"/> = a semana da gestação da última consulta de pré-natal
/// feita (0 = nenhuma; a próxima do dado vem depois dela); <see cref="OnLeave"/> = já avisou o trabalho da licença perto do parto. #420: <see cref="CravingDay"/> = o dia (+1) do último
/// desejo de comida avisado; <see cref="CravedDay"/> = o dia (+1) em que ela comeu o desejado (o desejo do dia foi atendido).</summary>
public sealed record PregnancyState(
    long ConceivedTick, long EndTick, long FatherId, string Sexes, int GestationDays, bool EndsInLoss,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int PrenatalWeek = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool OnLeave = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Identical = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] long CravingDay = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] long CravedDay = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int PoisonHarm = 0);

/// <summary>Histórico reprodutivo da mulher: partos vivos ou não (<see cref="Parity"/>), última concepção e último parto, fim do
/// período infecundo (pós-parto ou pós-perda) e a gravidez em curso. Nulo no NPC que nunca concebeu. Ganchos para a fatia de
/// ciclo e puberdade: datas da última concepção e do último parto.</summary>
public sealed record ReproductiveState(
    int Parity = 0, long? LastConceptionTick = null, long? LastBirthTick = null, long InfecundUntilTick = 0,
    PregnancyState? Pregnancy = null);
