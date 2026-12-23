namespace LivingWorld.Domain.Population.Family;

/// <summary>Criação e parentesco (#173): criança que vai servir e aprender em outra casa, pai social, depressão endogâmica, para onde
/// vai quem abandona a família e quem funda uma cidade-filha. Norma da época, dada pelo cenário (bloco opcional <c>Kin</c>);
/// <see cref="FamilyRules.Kin"/> nulo = desligado. Fontes e o que é escolha do modelo: <c>docs/domain/kin-and-rearing.md</c>.</summary>
public sealed record KinRules
{
    /// <summary>Idade em que a criança pode ir servir ou aprender fora, quando o costume (<see cref="MarriageCustom.Service"/>) tem serviço;
    /// vale a menor entre esta e a do costume.</summary>
    public int ServeFromAge { get; init; } = 12;

    /// <summary>Quem serve aprende o ofício de quem manda na casa (o mestre passa a ser ele).</summary>
    public bool ServiceTeaches { get; init; } = true;

    /// <summary>Filho nascido de mulher casada é do marido, para a herança e para a casa, seja quem for o pai de sangue.</summary>
    public bool HusbandIsFather { get; init; } = true;

    /// <summary>Anos criando a criança para o padrasto (ou quem a acolheu) contar como pai na vocação, na lembrança e no dote.</summary>
    public int RearingYearsToBeFather { get; init; } = 3;

    /// <summary>O enteado criado por ele herda como filho. Falso (a norma medieval) = só o filho do sangue ou do casamento.</summary>
    public bool StepchildrenInherit { get; init; }

    /// <summary>Quanto o ofício do pai (de sangue ou social) que não mora com o jovem ainda empurra a escolha dele, contra 1 dos adultos da
    /// casa onde ele vive.</summary>
    public double AbsentFatherPressure { get; init; } = 0.6;

    /// <summary>Pontos de vitalidade perdidos por unidade do coeficiente de endogamia (F) do filho. Filho de primos-irmãos: F = 1/16.</summary>
    public double InbreedingVitalityLoss { get; init; } = 240;

    /// <summary>Chance por ano de um casado de temperamento médio, com oportunidade, começar um caso; vale no lugar de
    /// <see cref="UnionRules.AffairPerYear"/>, que não tinha fonte e dava o dobro das pesquisas.</summary>
    public double AffairPerYear { get; init; } = 0.025;

    /// <summary>Quem abandona a família sem outra cidade para onde ir procura parente ou amigo na vila, em vez de ficar na rua.</summary>
    public bool AbandonmentFindsShelter { get; init; } = true;

    /// <summary>Famílias (casa com casal, ou com adulto e criança) e pessoas que uma cidade-filha precisa para nascer.</summary>
    public int FoundingFamilies { get; init; } = 3;
    public int FoundingPeople { get; init; } = 12;

    public static KinRules Default { get; } = new();

    /// <summary>Erro que cita o campo, ou nulo.</summary>
    public string? Validate()
    {
        if (ServeFromAge is < 7 or > 60) return "Kin.ServeFromAge: fora de [7,60]";
        if (RearingYearsToBeFather is < 0 or > 30) return "Kin.RearingYearsToBeFather: fora de [0,30]";
        if (!(AbsentFatherPressure >= 0 && AbsentFatherPressure <= 1)) return "Kin.AbsentFatherPressure: fora de [0,1]";
        if (!(InbreedingVitalityLoss >= 0 && InbreedingVitalityLoss <= 400)) return "Kin.InbreedingVitalityLoss: fora de [0,400]";
        if (!(AffairPerYear >= 0 && AffairPerYear <= 1)) return "Kin.AffairPerYear: fora de [0,1]";
        if (FoundingFamilies is < 0 or > 1000) return "Kin.FoundingFamilies: fora de [0,1000]";
        if (FoundingPeople is < 1 or > 10000) return "Kin.FoundingPeople: fora de [1,10000]";
        return null;
    }
}

/// <summary>Pai social (#173): quem cria sem ser o pai de sangue, desde quando, e se é o pai pelo casamento da mãe
/// (<see cref="KinRules.HusbandIsFather"/>). O pai de sangue segue em <see cref="Npc.FatherId"/>.</summary>
public sealed record SocialFather(long Father, long SinceTick, bool ByMarriage);
