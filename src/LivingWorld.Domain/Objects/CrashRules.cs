namespace LivingWorld.Domain.Objects;

/// <summary>#1433: a batida do veículo da casa (<c>Home.haul.crash</c>). <c>PerMillion</c>: batidas por milhão de saídas de quem está descansado, de dia e no seco; cada causa real multiplica: <c>Night</c>, <c>Rain</c>,
/// <c>Tired</c> (sono abaixo de <c>SleepBelow</c>), <c>Hasty</c> (impulsividade a partir de <c>HastyFrom</c>) e <c>Novice</c> (menos de <c>NoviceYears</c> além da idade de dirigir). A energia do choque amassa o veículo
/// contra a resistência das peças dele (<see cref="VehiclePart.StrengthJ"/>; sem forma, <c>BodyJPerKg</c> por quilo) e quebra a parede, um ponto a cada <c>WallJ</c>, e a árvore, uma unidade de madeira a cada <c>TreeJ</c>. Quem dirige perde <c>HarmPerMps</c> de saúde por
/// m/s acima de <c>SafeMps</c>, <c>OpenFactor</c> vezes isso no veículo aberto. Com <c>BrokenPm</c> milésimos de estrago ele não anda; antes disso perde até <c>SlowShare</c> da velocidade. O conserto custa
/// <c>CostShare</c> do preço pelo estrago e leva <c>FullHours</c> por perda total; quem não pode pagar remenda em <c>PatchHours</c> só o bastante para andar. Quem se feriu evita o volante por <c>ShyDays</c>.
/// <c>WaitS</c>: quantos segundos quem dirige espera, no máximo, por outro carro na frente antes de dar a volta (docs/domain/car-traffic.md).
/// Sem o bloco, nada bate nem espera (o mundo de antes).</summary>
public sealed record HomeCrash(double PerMillion = 300, double Night = 1.8, double Rain = 1.7, double Tired = 2.5, double SleepBelow = 30, double Hasty = 1.6, int HastyFrom = 70, double Novice = 2, int NoviceYears = 3,
    double BodyJPerKg = 30, double WallJ = 400, double SafeMps = 3, double HarmPerMps = 2.5, double OpenFactor = 2, int BrokenPm = 600, double SlowShare = 0.5, double CostShare = 0.6, double FullHours = 48,
    double PatchHours = 72, double ShyDays = 20, double WaitS = 20, double TreeJ = 3000);
