using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Extraordinary;

/// <summary>#217: o que uma criança pode lembrar de outra vida. É lista fechada de propósito: só entra aqui o que uma criança pode ouvir.
/// Violência, traição, casamento, namoro e gravidez não têm nome nesta lista, então nenhum cenário consegue pedi-los.</summary>
public enum PastLifeTrace
{
    /// <summary>A cidade onde viveu.</summary>
    Place,

    /// <summary>O ofício: as mãos sabem o trabalho, e o dia em que foi contratado ou em que um invento deu certo.</summary>
    Trade,

    /// <summary>O rosto da mãe.</summary>
    Mother,

    /// <summary>O rosto do irmão ou da irmã de quem mais gostava.</summary>
    Sibling,

    /// <summary>O que viu no céu ou caiu dele: o espanto e o medo do fogo.</summary>
    Sky,
}

/// <summary>#217 (ADR-0079): como o mundo reage a quem volta da morte, a quem fica como fantasma e a quem lembra de outra vida. Bloco
/// opcional <c>Extraordinary.Afterlife</c> do cenário; nulo = <see cref="Default"/>. O que cada poder faz (quem volta, com que saúde,
/// em que prazo, a que custo) está nos tokens do poder; aqui só a reação das pessoas, a mesma para qualquer poder.</summary>
public sealed record AfterlifeRules
{
    public static AfterlifeRules Default { get; } = new();

    /// <summary>Vínculo (0–100) a partir do qual alguém quer o morto de volta, o recebe com alegria e o vê como fantasma sem poder nenhum.</summary>
    public double KeepBond { get; init; } = 60;

    /// <summary>O que a volta de um morto deixa em quem o ama (na escala do vínculo) e em quem não.</summary>
    public LifeEventImpact Welcomed { get; init; } = new(75, Joy: 0.8);
    public LifeEventImpact Dreaded { get; init; } = new(55, Fear: 0.6);

    /// <summary>Confiança (0–100) que perde de quem o teme quem voltou, ou quem lembra de outra vida.</summary>
    public double TrustLost { get; init; } = 20;

    /// <summary>Parte do que herdou (0–1) que o herdeiro que se importa devolve, e a mágoa (0–100) contra o que fica com tudo.</summary>
    public double EstateReturned { get; init; } = 1;
    public int EstateGrudge { get; init; } = 45;

    /// <summary>O que uma aparição deixa em quem amava o morto e em quem não, na força da assombração.</summary>
    public LifeEventImpact GhostMissed { get; init; } = new(40, Grief: 0.3, Joy: 0.3);
    public LifeEventImpact GhostFeared { get; init; } = new(45, Fear: 0.6);

    /// <summary>Quanto pesa ouvir sem ver (0–1), e o sono (0–100) que uma aparição tira de quem dorme.</summary>
    public double HeardScale { get; init; } = 0.5;
    public int SleepLost { get; init; } = 20;

    /// <summary>Pavor (0–100) que uma aparição de força 100 põe na casa de quem não ama o morto, e aquele a partir do qual ela vai embora.</summary>
    public double DreadPerSighting { get; init; } = 25;
    public double LeaveAtDread { get; init; } = 100;

    /// <summary>Idades (anos) entre as quais a criança reconhece lugares e pessoas da vida passada.</summary>
    public int RecallFromAge { get; init; } = 3;
    public int RecallToAge { get; init; } = 10;

    /// <summary>O que o reconhecimento deixa em quem é reconhecido: quem acolhe (vínculo e abertura) e quem estranha.</summary>
    public LifeEventImpact RecallWelcomed { get; init; } = new(60, Joy: 0.6, Grief: 0.2);
    public LifeEventImpact RecallFeared { get; init; } = new(50, Fear: 0.5);

    /// <summary>Lembranças, no máximo, que passam de uma vida a outra.</summary>
    public int MemoriesKept { get; init; } = 6;

    /// <summary>O que pode passar, em ordem de importância; o que não está aqui não passa.</summary>
    public IReadOnlyList<PastLifeTrace> RecallTraces { get; init; } =
        [PastLifeTrace.Mother, PastLifeTrace.Place, PastLifeTrace.Trade, PastLifeTrace.Sibling, PastLifeTrace.Sky];

    public Result<Unit> Validate()
    {
        if (RecallTraces is null || RecallTraces.Any(t => !Enum.IsDefined(t)) || RecallTraces.Distinct().Count() != RecallTraces.Count)
            return Fail(nameof(RecallTraces), $"use, sem repetir, {string.Join(", ", Enum.GetNames<PastLifeTrace>())}");
        foreach (var (name, value, max) in new (string, double, double)[]
        {
            (nameof(KeepBond), KeepBond, 100), (nameof(TrustLost), TrustLost, 100), (nameof(EstateReturned), EstateReturned, 1),
            (nameof(EstateGrudge), EstateGrudge, 100), (nameof(HeardScale), HeardScale, 1), (nameof(SleepLost), SleepLost, 100),
            (nameof(DreadPerSighting), DreadPerSighting, 100), (nameof(MemoriesKept), MemoriesKept, 100),
            (nameof(RecallFromAge), RecallFromAge, 100), (nameof(RecallToAge), RecallToAge, 100),
        })
            if (!(value >= 0 && value <= max)) return Fail(name, $"use de 0 a {max}");
        if (!(LeaveAtDread is > 0 and <= 1_000_000)) return Fail(nameof(LeaveAtDread), "deve ser positivo");
        if (RecallToAge < RecallFromAge) return Fail(nameof(RecallToAge), $"não pode ser menor que {nameof(RecallFromAge)}");
        foreach (var (name, impact) in new[]
        {
            (nameof(Welcomed), Welcomed), (nameof(Dreaded), Dreaded), (nameof(GhostMissed), GhostMissed), (nameof(GhostFeared), GhostFeared),
            (nameof(RecallWelcomed), RecallWelcomed), (nameof(RecallFeared), RecallFeared),
        })
            if (impact.Salience is < 0 or > 100
                || new[] { impact.Grief, impact.Fear, impact.Anger, impact.Joy, impact.Shame }.Any(v => !(v is >= 0 and <= 1)))
                return Fail(name, "Salience de 0 a 100 e emoções de 0 a 1");
        return Result<Unit>.Ok(Unit.Value);
    }

    private static Result<Unit> Fail(string field, string why) => Result<Unit>.Fail($"Extraordinary.Afterlife.{field}: {why}");
}
