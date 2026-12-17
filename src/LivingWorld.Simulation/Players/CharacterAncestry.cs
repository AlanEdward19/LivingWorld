using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Naming;

namespace LivingWorld.Simulation.Players;

/// <summary>Os pais já falecidos de quem não tem pais no registro, como o motor os registra (mãe e pai, casados entre si).</summary>
public sealed record Ancestors(Npc Mother, Npc Father);

/// <summary>#220 (AD-369, decisão do dono em 2026-12-17): para entrar como irmão, tio ou cunhado de alguém sem pais no registro (o
/// fundador), o motor registra pais já falecidos e coerentes, em vez de recusar. A mãe teve os dois filhos dentro da janela fértil do
/// mundo e o pai era adulto fértil; os dois morreram depois do caçula nascer e antes de agora, na idade que a tábua de vida do mundo
/// dá a quem chegou até ali; o nome de família da linhagem é o de nascença do filho que já existe (não o do cônjuge que ele adotou ao
/// casar). Entram no mundo como mortos (genealogia, parentesco, herança entre irmãos, tabu de união) e os filhos vivos guardam a
/// lembrança da morte deles. Tudo sai da chave do criador (jogador, semente): a prévia, a criação e o replay dão os mesmos pais.</summary>
internal static class CharacterAncestry
{
    /// <summary>A maior diferença de idade entre dois filhos da mesma mãe que o mundo admite (a janela fértil dela, com folga de um
    /// ano para o aniversário que ainda não chegou).</summary>
    public static int MaxGap(WorldState world) =>
        world.PopulationRules.FertilityMaxAge - world.PopulationRules.FertilityMinAge - 1;

    /// <summary>Alguém com <paramref name="age"/> anos pode ser irmão inteiro de <paramref name="of"/> por pais que o motor registra?</summary>
    public static bool Fits(WorldState world, Npc of, int age) =>
        Math.Abs(CharacterRoles.YearsSince(of.BirthDate, world.CurrentDate) - age) <= MaxGap(world);

    /// <summary>Monta os pais de <paramref name="of"/> e de quem nasce em <paramref name="personBirth"/>, com os ids dados (ainda fora
    /// do mundo). Só lê; recusa com o motivo quando não há data de morte possível (o caçula acabou de nascer).</summary>
    public static Result<Ancestors> Draw(WorldState world, MaterializationPrior prior, string salt, Npc of, WorldDate personBirth,
        NpcId motherId, NpcId fatherId)
    {
        var rules = world.PopulationRules;
        var rng = world.Rng.OneShot($"{salt}-ancestry");
        var (elder, younger) = of.BirthDate <= personBirth ? (of.BirthDate, personBirth) : (personBirth, of.BirthDate);
        int gap = CharacterRoles.YearsSince(elder, younger);
        int top = rules.FertilityMaxAge - gap;
        if (top < rules.FertilityMinAge)
            return Fail($"uma mãe só tem filhos dos {rules.FertilityMinAge} aos {rules.FertilityMaxAge} anos: a diferença para {of.Name} não cabe");
        int motherAge = Math.Min(top, rules.FertilityMinAge + (int)(rng.NextDouble() * (top - rules.FertilityMinAge + 1)));
        int fatherAge = Math.Max(rules.FertilityMinAge, motherAge + (int)(rng.NextDouble() * 7) - 1); // o pai, em geral, alguns anos mais velho
        var motherBirth = elder.AddYears(-motherAge);
        var fatherBirth = elder.AddYears(-fatherAge);
        if (DeathAfter(world, rng, motherBirth, younger) is not { } motherDied || DeathAfter(world, rng, fatherBirth, younger) is not { } fatherDied)
            return Fail("quem acabou de nascer não pode ter perdido os dois pais antes de agora: escolha outra idade");

        var naming = CultureNaming.Of(world, of.Culture);
        var lineage = naming.Lineage == Lineage.Patrilineal ? Sex.Male : Sex.Female;
        string holderFamily = BirthFamily(naming, of, lineage) ?? naming.NewFamilyName(rng);
        string otherFamily = naming.SpouseTakesName ? holderFamily : naming.NewFamilyName(rng);
        var mother = Parent(world, prior, salt, rng, naming, of, Sex.Female, motherId, motherBirth, motherDied, fatherId,
            lineage == Sex.Female ? holderFamily : otherFamily);
        var father = Parent(world, prior, salt, rng, naming, of, Sex.Male, fatherId, fatherBirth, fatherDied, motherId,
            lineage == Sex.Male ? holderFamily : otherFamily);
        return Result<Ancestors>.Ok(new Ancestors(mother, father));
    }

    private static Result<Ancestors> Fail(string reason) => Result<Ancestors>.Fail($"{PlayerCommands.Conflict} {reason}");

    /// <summary>O nome de família de nascença: o de agora, salvo quem casou e adotou o do cônjuge pelo costume (aí não se sabe: nulo).</summary>
    private static string? BirthFamily(CultureNaming naming, Npc of, Sex lineage) =>
        naming.SpouseTakesName && of.Spouse is not null && of.Sex != lineage ? null : of.FamilyName;

    private static Npc Parent(WorldState world, MaterializationPrior prior, string salt, LivingWorld.Domain.Shared.WorldRng rng,
        CultureNaming naming, Npc of, Sex sex, NpcId id, WorldDate birth, WorldDate died, NpcId spouse, string family)
    {
        var drawn = prior.Profile(id, $"{salt}-ancestor-{(sex == Sex.Female ? "mother" : "father")}");
        var look = of.Appearance is { } known && world.AppearanceRules is { } heredity
            ? Appearance.Inherit(known, Appearance.RollFrom(rng), rng, heredity.Heritability) // os pais se parecem com o filho que existe
            : Appearance.RollFrom(rng);
        var growth = world.BodyRules.Growth;
        double adult = growth.Enabled ? Math.Max(0.5, growth.AdultHeightFrom(sex, of.StatureGene, 0)) : 1.70;
        var parent = new Npc(id, PersonNaming.Full(naming.NewGivenName(sex, rng), family), sex, birth, of.Culture, of.BirthLocation,
            null, null, null, drawn.Health, drawn.Personality, drawn.Profession, of.BirthLocation, deathDate: died, spouse: spouse,
            city: of.City, height: adult, appearance: look with { BodyFrame = null, EyeTone = null, FaceShape = null, Outfit = null });
        parent.SetStature(of.StatureGene, adult);
        return parent;
    }

    /// <summary>A morte de quem nasceu em <paramref name="birth"/>, depois de <paramref name="notBefore"/> e antes de agora (com um
    /// dia de folga), na idade sorteada pela tábua de vida condicionada a ter chegado até ali e morrido até agora. Nula se não cabe.</summary>
    private static WorldDate? DeathAfter(WorldState world, LivingWorld.Domain.Shared.WorldRng rng, WorldDate birth, WorldDate notBefore)
    {
        var now = world.CurrentDate;
        long hoursPerYear = now.Calendar.HoursPerYear, day = now.Calendar.HoursPerDay;
        var table = world.PopulationRules.LifeTable;
        long low = notBefore.TotalHours + day;
        long high = Math.Min(now.TotalHours - day, birth.TotalHours + (table.MaxLongevityYears - 1) * hoursPerYear);
        if (high <= low) return null;
        int ageLow = (int)((low - birth.TotalHours) / hoursPerYear), ageHigh = (int)((high - birth.TotalHours) / hoursPerYear);
        var weights = new double[ageHigh - ageLow + 1];
        double survive = 1, total = 0;
        for (int i = 0; i < weights.Length; i++)
        {
            double q = Math.Clamp(table.BaseAnnualMortality(ageLow + i), 0, 1);
            weights[i] = survive * q;
            total += weights[i];
            survive *= 1 - q;
        }
        int pick;
        double u = rng.NextDouble();
        if (total > 0)
        {
            double left = u * total;
            for (pick = 0; pick < weights.Length - 1 && left >= weights[pick]; pick++) left -= weights[pick];
        }
        else pick = Math.Min(weights.Length - 1, (int)(u * weights.Length));
        long from = Math.Max(low, birth.TotalHours + (ageLow + pick) * hoursPerYear);
        long to = Math.Min(high, birth.TotalHours + (ageLow + pick + 1) * hoursPerYear);
        long at = Math.Min(high, from + (long)(rng.NextDouble() * Math.Max(1, to - from)));
        return now.AddHours(at - now.TotalHours);
    }

    /// <summary>Põe os pais no mundo (mortos), registra-os como pais de <paramref name="of"/> e dá a lembrança da morte deles aos filhos
    /// vivos (<paramref name="of"/> e a pessoa nova), no dia em que morreram: a lembrança desbota com o tempo como qualquer outra.</summary>
    public static void Record(WorldState world, Ancestors ancestors, Npc of, Npc person)
    {
        world.AddNpc(ancestors.Mother);
        world.AddNpc(ancestors.Father);
        of.RecordParents(ancestors.Mother.Id, ancestors.Father.Id);
        var psyche = world.NeedsRules.Psyche;
        if (!psyche.Enabled) return;
        int salience = psyche.ImpactOf(LifeEventKind.ParentDied).Salience;
        foreach (var parent in new[] { ancestors.Mother, ancestors.Father }.OrderBy(p => p.DeathDate!.Value.TotalHours))
            foreach (var child in new[] { of, person })
                if (child.IsAlive)
                    PsycheMechanic.Remember(world, child, LifeEventKind.ParentDied, parent.Id.Value, parent.DeathDate!.Value.TotalHours, salience);
    }
}
