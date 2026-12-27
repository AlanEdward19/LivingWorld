namespace LivingWorld.Domain.Population.Body;

/// <summary>#161: tristeza pós-parto no cuidado do bebê, ciclo que falha antes da menopausa e gêmeos do mesmo óvulo. Fica em
/// <see cref="ReproductionRules.Transitions"/>, só em mundo novo; nulo = o corpo de antes, e o mundo gravado sem o bloco reabre igual.</summary>
public sealed record ReproductiveTransitionRules
{
    /// <summary>Parte do cuidado do próprio lactente (leite e atenção) que a tristeza pós-parto plena (1,0) tira da mãe; vale na
    /// proporção da tristeza que resta. Com 0,8 e a tristeza inicial de 0,5, o bebê sem outro cuidador tem ~2x o risco nos primeiros
    /// meses (Weobong et al. 2015, Gana rural: razão de taxas 2,86 [1,58–5,19] até 6 meses e 1,88 [1,09–3,24] até 12). 0 desliga.</summary>
    public double PostpartumCareWithdrawal { get; init; } = 0.8;

    /// <summary>Parte do cuidado que falta que outro adulto da casa repõe (leva o bebê ao peito, dá a papa). Outra lactante repõe
    /// tudo. Calibrado, sem fonte direta: fecha a maior parte da distância e não toda.</summary>
    public double PostpartumCareCover { get; init; } = 0.7;

    /// <summary>Anos antes da última ovulação em que o ciclo falha cada vez mais (transição de 6 a 10 anos depois de o ciclo ficar
    /// irregular, dados TREMIN; STRAW+10: no fim, dois ciclos pulados ou 60 dias sem menstruar). 0 desliga: ciclo regular até parar.</summary>
    public double LateCycleYears { get; init; } = 6;

    /// <summary>Chance de um ciclo passar sem ovular no fim da transição (sobe em linha de 0). Sem ovulação não vem a menstruação
    /// seguinte: o intervalo entre duas dobra ou triplica. Calibrado pela queda da fecundidade natural entre 35–39 e 40–44 (40 a 50%).</summary>
    public double LateCycleAnovulation { get; init; } = 0.9;

    /// <summary>Com a transição ligada, a fecundabilidade por ovulação para de cair nesta idade: dali em diante quem derruba as
    /// concepções é a ovulação que falta (e a perda de gestação, que já sobe com a idade).</summary>
    public double LateCycleFecundabilityAge { get; init; } = 38;

    /// <summary>Os gêmeos do mesmo óvulo (<see cref="ReproductionRules.MonozygoticTwinShare"/> dos gêmeos) têm o mesmo genótipo.
    /// Desligado, só o mesmo sexo.</summary>
    public bool IdenticalTwinsShareGenome { get; init; } = true;

    public static ReproductiveTransitionRules PreIndustrial { get; } = new();

    public string? Validate()
    {
        if (!(PostpartumCareWithdrawal is >= 0 and <= 1 && PostpartumCareCover is >= 0 and <= 1 && LateCycleAnovulation is >= 0 and <= 1))
            return "Transitions: PostpartumCareWithdrawal/PostpartumCareCover/LateCycleAnovulation fora de [0,1]";
        return LateCycleYears >= 0 && LateCycleFecundabilityAge >= 0 ? null : "Transitions: LateCycleYears/LateCycleFecundabilityAge negativo";
    }
}
