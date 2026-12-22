namespace LivingWorld.Domain.Geography;

/// <summary>#214 (AD-343): uma espécie de árvore da mata temperada: a altura adulta (da menor à maior comum), a idade em que fica adulta, a
/// fração do tronco sem galho (o resto é copa), se é conífera (copa em cone) e o peso no sorteio da célula.</summary>
public sealed record TreeSpecies(string Id, double AdultMinMeters, double AdultMaxMeters, int AdultYears, double TrunkFraction, bool Conifer, int Weight);

/// <summary>#214 (AD-343): a altura de cada árvore pela espécie e pela idade, em metros reais (ADR-0052: a árvore era do tamanho de uma
/// pessoa). A árvore nova (<see cref="YoungShare"/> das árvores) cresce até a altura adulta mínima da espécie em <c>AdultYears</c>; a
/// adulta segue crescendo devagar até a máxima em <see cref="OldYears"/>. Alturas de referência (ordem de grandeza, sem texto copiado):
/// carvalho-roble, faia e freixo de 20 a 30 m na mata, bétula, amieiro e pinheiro-silvestre de 12 a 25 m, bordo-campestre de 8 a 15 m
/// (manuais de silvicultura da Europa ocidental). O sorteio é função pura da célula (o mesmo das outras medidas da árvore); o cliente
/// recebe esta tabela em <c>GET /world/info</c> (<c>scale.trees</c>) e desenha pela mesma conta, travada por teste de paridade.</summary>
public sealed record TreeGrowthRules(IReadOnlyList<TreeSpecies> Species, double YoungShare = 0.2, int OldYears = 150)
{
    public static TreeGrowthRules Default { get; } = new(
    [
        new TreeSpecies("oak", 18, 25, 40, 0.45, false, 25),
        new TreeSpecies("beech", 20, 25, 45, 0.5, false, 15),
        new TreeSpecies("ash", 18, 24, 35, 0.5, false, 15),
        new TreeSpecies("birch", 12, 20, 25, 0.5, false, 15),
        new TreeSpecies("pine", 15, 25, 40, 0.6, true, 15),
        new TreeSpecies("alder", 10, 18, 30, 0.45, false, 10),
        new TreeSpecies("maple", 8, 15, 30, 0.4, false, 5),
    ]);

    /// <summary>A espécie pelo sorteio <paramref name="pick"/> em [0, 1), proporcional aos pesos (em ordem).</summary>
    public TreeSpecies SpeciesFor(double pick)
    {
        int total = 0;
        foreach (var s in Species) total += Math.Max(0, s.Weight);
        double at = pick * total;
        double sum = 0;
        foreach (var s in Species)
        {
            sum += Math.Max(0, s.Weight);
            if (at < sum) return s;
        }
        return Species[^1];
    }

    /// <summary>A idade em anos pelo sorteio de porte <paramref name="size"/> em [0, 1): a parte de baixo é árvore nova, o resto adulta.</summary>
    public double AgeYears(TreeSpecies species, double size) =>
        size < YoungShare
            ? species.AdultYears * size / YoungShare
            : species.AdultYears + (OldYears - species.AdultYears) * (size - YoungShare) / (1 - YoungShare);

    /// <summary>A altura em metros pela espécie e pelo sorteio de porte (a mesma ordem da idade: mais velha, mais alta). A muda tem ao
    /// menos 10% da altura adulta mínima.</summary>
    public double HeightMeters(TreeSpecies species, double size)
    {
        double age = AgeYears(species, size);
        if (age < species.AdultYears)
            return species.AdultMinMeters * Math.Max(0.1, age / species.AdultYears);
        double old = Math.Max(1, OldYears - species.AdultYears);
        return species.AdultMinMeters + (species.AdultMaxMeters - species.AdultMinMeters) * Math.Min(1, (age - species.AdultYears) / old);
    }

    /// <summary>Adulta (já passou da idade em que fica adulta).</summary>
    public bool IsAdult(TreeSpecies species, double size) => AgeYears(species, size) >= species.AdultYears;

    /// <summary>#639 (AD-411): o raio da copa da folhosa pela altura (copa larga, ~0,6 da altura de diâmetro: carvalho e faia isolados).</summary>
    public double BroadleafCrownSpread { get; init; } = 0.3;

    /// <summary>#639 (AD-411): o raio da copa da conífera pela altura (cone estreito do pinheiro).</summary>
    public double ConiferCrownSpread { get; init; } = 0.18;

    /// <summary>#639 (AD-411): o raio da copa em metros (a pegada da árvore no chão vista de cima): a altura pelo espalhamento da espécie. É o
    /// que o cliente desenha (<c>scenery.gd</c>) e o que o motor usa para não pôr árvore cuja copa entra num prédio.</summary>
    public double CrownRadiusMeters(TreeSpecies species, double size) =>
        HeightMeters(species, size) * (species.Conifer ? ConiferCrownSpread : BroadleafCrownSpread);

    /// <summary>#639: a maior copa possível da tabela (a espécie mais alta no fim da vida), em metros.</summary>
    public double MaxCrownRadiusMeters() =>
        Species.Count == 0 ? 0 : Species.Max(s => s.AdultMaxMeters * (s.Conifer ? ConiferCrownSpread : BroadleafCrownSpread));
}
