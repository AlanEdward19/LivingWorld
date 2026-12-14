namespace LivingWorld.Domain.Population.Body;

/// <summary>#214 (AD-343): medidas do corpo que saem da altura do motor (<see cref="Npc.Height"/>), para pôr pessoa, porta, casa e árvore na
/// mesma régua. Largura de ombros = largura bideltoide (de um deltoide ao outro, a largura do corpo de pé), como fração da estatura: média
/// do levantamento antropométrico do exército dos EUA de 2012 (ANSUR II: homens 49,0 cm para 175,6 cm, 0,279; mulheres 42,3 cm para
/// 162,8 cm, 0,260). Pura: sem estado, sem sorteio.</summary>
public static class BodyMeasures
{
    public const double MaleShoulderFraction = 0.279;
    public const double FemaleShoulderFraction = 0.260;

    /// <summary>Largura de ombros em metros para a altura (m) e o sexo.</summary>
    public static double ShoulderWidthMeters(double heightMeters, Sex sex) =>
        Math.Max(0, heightMeters) * (sex == Sex.Female ? FemaleShoulderFraction : MaleShoulderFraction);
}
