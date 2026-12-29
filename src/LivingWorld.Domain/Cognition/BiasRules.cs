using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Cognition;

/// <summary>#163: como a pessoa escolhe a banca quando há mais de uma. <see cref="Nearest"/>: a mais perto, sem olhar preço (o de antes).
/// <see cref="Belief"/>: a que ela acredita render mais, pelos preços que viu ou ouviu. <see cref="Truth"/>: a que rende mais de verdade
/// (ninguém no mundo real sabe isso): só o braço de controle dos testes usa.</summary>
public enum PriceSource : byte
{
    Nearest,
    Belief,
    Truth,
}

/// <summary>#163: um preço de comida que a pessoa viu (<see cref="From"/> = <see cref="Knowledge.Nobody"/>) ou que lhe contaram, e quando
/// foi visto. Nunca é atualizado pela verdade: só por outra ida ou outra conversa.</summary>
public readonly record struct KnownPrice(long Market, long Price, long SeenTick, long From);

/// <summary>#163: os vieses da decisão. Todos os fatores valem 1 (ou 0, os termos) na pessoa mediana: o viés espalha as pessoas em volta do
/// comportamento de antes, não desloca a média. Nulo em <see cref="PsycheRules"/> = <see cref="Disabled"/>. Fontes, a conferir na consulta
/// de cada número: desconto por idade (Steinberg et al. 2009), por pobreza (Haushofer &amp; Fehr 2014), por impulsividade e disciplina
/// (Daly et al. 2009); aversão à perda (Tversky &amp; Kahneman 1992, mediana 2,25); hábito (Lally et al. 2010, mediana de 66 dias até o
/// platô); gasto no dia do pagamento (Stephens 2003). Pesos sem número publicado são escolha do modelo.</summary>
public sealed record BiasRules
{
    // --- desconto do futuro ---

    /// <summary>Quanto o desconto de cada um afasta a paciência de 1; 0 desliga o viés.</summary>
    public double FutureDiscount { get; init; } = 1;

    /// <summary>Soma ao desconto de todos (−1..1): o braço "desconta mais" dos pares de controle.</summary>
    public double FutureDiscountShift { get; init; }

    /// <summary>Peso da impulsividade menos a disciplina, do pior ao melhor temperamento (±isto).</summary>
    public double DiscountByTemperament { get; init; } = 0.3;

    /// <summary>A mais em quem ainda não chegou a <see cref="DiscountMatureAge"/>, por ano que falta.</summary>
    public double DiscountPerYoungYear { get; init; } = 0.03;

    public int DiscountMatureAge { get; init; } = 21;

    /// <summary>A mais em quem não tem na carteira nem <see cref="PovertyMeals"/> refeições (cheio com a carteira vazia).</summary>
    public double DiscountByPoverty { get; init; } = 0.15;

    public int PovertyMeals { get; init; } = 10;

    /// <summary>Faixa da paciência: multiplica a meta da despensa, a chance de investir, de treinar e de guardar o salário.</summary>
    public double MinPatience { get; init; } = 0.6;

    public double MaxPatience { get; init; } = 1.3;

    /// <summary>Fração do salário que o mais impaciente gasta no próprio dia do pagamento (paga a rodada: a moeda vai a uma banca da cidade).</summary>
    public double PaydaySplurge { get; init; } = 0.25;

    /// <summary>Fração, por mês, do que o mais impaciente já tem guardado e gasta do mesmo jeito. Só conta o que passa de <see cref="SavingsKeepWages"/> salários.
    /// Quem ganha na loteria gasta em média 35% no primeiro ano (Fagereng et al. 2021, conferido no resumo): 3% ao mês dá 31% no ano, só no caso extremo.</summary>
    public double SavingsSplurge { get; init; } = 0.03;

    public int SavingsKeepWages { get; init; } = 3;

    /// <summary>O convívio que a rodada devolve.</summary>
    public int PaydaySocial { get; init; } = 15;

    // --- aversão à perda ---

    /// <summary>Quantas vezes perder pesa mais que ganhar o mesmo, na pessoa mediana. 0 desliga o viés.</summary>
    public double LossAversion { get; init; } = ReferenceLossAversion;

    /// <summary>A mediana medida (Tversky &amp; Kahneman 1992): as chances do motor foram calibradas com gente assim.</summary>
    public const double ReferenceLossAversion = 2.25;

    /// <summary>Quanto o medo do risco de cada um afasta o fator da mediana (±isto).</summary>
    public double LossAversionSpread { get; init; } = 0.3;

    /// <summary>Pontos que a dor de pagar tira de comprar quando a compra leva a carteira toda, por unidade de fator acima da mediana.</summary>
    public double PainOfPayingPoints { get; init; } = 20;

    // --- hábito ---

    /// <summary>Pontos que o hábito pleno soma à ação de sempre daquela parte do dia. 0 desliga o viés.</summary>
    public double HabitPoints { get; init; } = 8;

    /// <summary>Parte do que falta para o hábito pleno ganha a cada repetição: 0,035 chega a 90% em cerca de 66 vezes.</summary>
    public double HabitGain { get; init; } = 0.035;

    /// <summary>Meia-vida (dias) do hábito que não se repete.</summary>
    public double HabitHalfLifeDays { get; init; } = 30;

    // --- imitação ---

    /// <summary>Peso da fração dos vínculos próximos que já fez (peça, contraceptivo, partida, ofício). 0 desliga o viés.</summary>
    public double PeerWeight { get; init; } = 0.6;

    /// <summary>Vínculo próximo: afeto a partir daqui; olha até <see cref="PeerLimit"/> deles.</summary>
    public int PeerAffection { get; init; } = 40;

    public int PeerLimit { get; init; } = 8;

    /// <summary>Pontos que ver a casa toda fazendo a mesma coisa soma à ação.</summary>
    public double PeerPoints { get; init; } = 6;

    // --- crença ---

    public PriceSource Prices { get; init; } = PriceSource.Belief;

    /// <summary>Preços que a pessoa guarda (o mais velho dá lugar) e por quantos dias ainda confia neles.</summary>
    public int PriceCapacity { get; init; } = 4;

    public int PriceMemoryDays { get; init; } = 60;

    /// <summary>Erro (±fração) do preço que chega de boca em boca.</summary>
    public double HeardPriceError { get; init; } = 0.1;

    /// <summary>Quem procura emprego só sabe da vaga perto de casa ou onde trabalha alguém que conhece; o resto ele descobre perguntando.</summary>
    public bool JobsByBelief { get; init; } = true;

    /// <summary>Vaga a até tantas células de casa está à vista.</summary>
    public int JobSightCells { get; init; } = 24;

    /// <summary>Chance por dia de achar perguntando uma vaga que ninguém lhe contou.</summary>
    public double JobAskChance { get; init; } = 0.15;

    /// <summary>Pontos que o perigo que a pessoa atribui ao lugar da banca tira de comprar.</summary>
    public double BelievedDangerPoints { get; init; } = 25;

    public static BiasRules Default { get; } = new();

    public static BiasRules Disabled { get; } = new()
    {
        FutureDiscount = 0,
        LossAversion = 0,
        HabitPoints = 0,
        PeerWeight = 0,
        PeerPoints = 0,
        Prices = PriceSource.Nearest,
        JobsByBelief = false,
        BelievedDangerPoints = 0,
    };

    /// <summary>Paciência (1 = a pessoa mediana, adulta e com a carteira folgada): menos é descontar mais o futuro. <paramref name="impulseOnly"/>
    /// (#150) é a do impulso do momento, em que o cuidado com o amanhã não entra.</summary>
    public double PatienceOf(Personality p, int ageYears, double poverty, bool impulseOnly = false)
    {
        if (FutureDiscount == 0) return 1;
        double discount = FutureDiscountShift
            + DiscountByTemperament * (p.Impulsivity - (impulseOnly ? 50 : p.Conscientiousness)) / 100.0
            + DiscountPerYoungYear * Math.Max(0, DiscountMatureAge - ageYears)
            + DiscountByPoverty * Math.Clamp(poverty, 0, 1);
        return Math.Clamp(1 - FutureDiscount * discount, MinPatience, MaxPatience);
    }

    /// <summary>Quanto a perda pesa para esta pessoa em relação à mediana (1 = a mediana de <see cref="ReferenceLossAversion"/>).</summary>
    public double LossRatioOf(Personality p) => LossAversion == 0 ? 1
        : LossAversion / ReferenceLossAversion * (1 + LossAversionSpread * (p.RiskAversion - 50) / 50.0);

    public string? Validate()
    {
        if (FutureDiscount < 0 || FutureDiscountShift is < -1 or > 1) return "Psyche.Biases: desconto do futuro fora da faixa";
        if (MinPatience is <= 0 or > 1 || MaxPatience < 1) return "Psyche.Biases: a faixa da paciência deve conter 1";
        if (SavingsSplurge is < 0 or > 1 || SavingsKeepWages < 0) return "Psyche.Biases: gasto do guardado fora da faixa";
        if (PaydaySplurge is < 0 or > 1) return "Psyche.Biases.PaydaySplurge: deve estar em [0,1]";
        if (LossAversion < 0 || LossAversionSpread is < 0 or >= 1) return "Psyche.Biases: aversão à perda fora da faixa";
        if (HabitGain is < 0 or > 1 || HabitHalfLifeDays <= 0) return "Psyche.Biases: hábito fora da faixa";
        if (PeerWeight is not (>= 0 and < 2) || PeerLimit < 1) return "Psyche.Biases: imitação fora da faixa";
        if (PriceCapacity < 1 || PriceMemoryDays < 1 || HeardPriceError is < 0 or >= 1) return "Psyche.Biases: preço conhecido fora da faixa";
        if (JobSightCells < 0 || JobAskChance is <= 0 or > 1) return "Psyche.Biases: a vaga desconhecida precisa poder ser achada";
        return null;
    }
}

/// <summary>#163: o hábito, num inteiro só (0 = nenhum, fora do snapshot): para cada uma das quatro partes do dia, a ação de sempre (4 bits)
/// e a força (8 bits); nos 16 bits de cima, o dia da última mudança. Decai na leitura, sem passo por tick.</summary>
public static class Habit
{
    public const int Periods = 4;
    private const int Full = 255;
    private const double Ln2 = 0.6931471805599453;

    public static int PeriodOf(long hour, int hoursPerDay) => (int)(hour % hoursPerDay * Periods / hoursPerDay);

    /// <summary>A ação de sempre desta parte do dia e a força dela agora (0–1).</summary>
    public static (int Action, double Strength) At(ulong habits, int period, long day, double halfLifeDays)
    {
        int slot = Slot(habits, period);
        int strength = slot >> 4;
        return strength == 0 ? (0, 0) : (slot & 15, strength / (double)Full * Keep(habits, day, halfLifeDays));
    }

    /// <summary>A pessoa começou <paramref name="action"/>: repetir fortalece, fazer outra coisa enfraquece até trocar o hábito.</summary>
    public static ulong Did(ulong habits, int action, int period, long day, double gain, double halfLifeDays)
    {
        double keep = Keep(habits, day, halfLifeDays);
        ulong next = 0;
        for (int p = 0; p < Periods; p++)
        {
            int slot = Slot(habits, p);
            int known = slot & 15;
            double strength = (slot >> 4) * keep;
            if (p == period)
            {
                if (strength < 1 || known == action) (known, strength) = (action, strength + (Full - strength) * gain);
                else strength *= 1 - gain;
            }
            int rounded = (int)strength; // para baixo: o hábito fraco acaba
            if (rounded > 0) next |= (ulong)(known | rounded << 4) << (12 * p);
        }
        return next == 0 ? 0 : next | (ulong)(day & 0xFFFF) << 48;
    }

    private static int Slot(ulong habits, int period) => (int)(habits >> (12 * period) & 0xFFF);

    private static double Keep(ulong habits, long day, double halfLifeDays)
    {
        long idle = (day - (long)(habits >> 48) & 0xFFFF) - 1; // o dia seguinte ainda é o hábito em uso: só a falta decai
        return idle <= 0 ? 1 : DeterministicMath.Exp(-Ln2 * idle / halfLifeDays);
    }
}
