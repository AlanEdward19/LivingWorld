using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Population.Body;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>Gravidez e velhice no dia a dia (#151): quanto do trabalho a gestante, a parida e quem cobre ou cuida deixam, quem já não
/// faz trabalho pesado e quem depende de alguém. Tudo sai do estado do corpo e do livro <see cref="CareLedger"/>; quem não está
/// nele custa uma busca binária. O mundo de carreiras (sandbox) tem a licença e a aposentadoria dele e não passa por aqui.</summary>
public static class HouseholdCare
{
    public static HouseholdCareRules? Rules(WorldState world) =>
        world.FamilyRules.Care is { } rules && world.ObjectCatalog?.Careers is null ? rules : null;

    /// <summary>Capacidade do corpo (0..1): músculo sobre o que a mesma pessoa teria adulta, vezes a saúde.</summary>
    public static double Capacity(WorldState world, Npc npc)
    {
        double health = Math.Clamp(npc.Health, 0, 100) / 100.0;
        if (!BodyGrowth.Enabled(world)) return health;
        double prime = world.BodyRules.Growth.MuscleTarget(npc.Sex, PrimeAgeYears, npc.Weight, BodyGrowth.FounderWorkShare);
        return prime <= 0 ? health : Math.Clamp(npc.MuscleMass / prime, 0, 1) * health;
    }

    private const double PrimeAgeYears = 30;

    /// <summary>Personagem de jogador: o que ele criou (presente ou fora do mundo) ou o corpo que alguém conduz agora. O motor vê o corpo
    /// dele, mas não larga o emprego, não falta ao trabalho e não muda de casa por ele.</summary>
    public static bool IsPlayers(Npc npc) => npc.PlayerCharacterOf is not null || npc.ControllerId is not null;

    /// <summary>Mora na casa um personagem de jogador, mesmo fora do mundo (que segue membro dela).</summary>
    internal static bool IsPlayersHome(WorldState world, Household home)
    {
        for (int i = 0; i < home.Members.Count; i++)
            if (world.FindNpc(home.Members[i]) is { } member && IsPlayers(member)) return true;
        return false;
    }

    public static bool IsRetired(WorldState world, NpcId npc) =>
        world.HouseholdCare?.ElderOf(npc.Value) is not null && world.FindNpc(npc) is { } who && !IsPlayers(who);

    public static bool IsDependent(WorldState world, NpcId npc) => world.HouseholdCare?.ElderOf(npc.Value) is { Dependent: true };

    /// <summary>A pessoa tem turno: o adulto que não largou o trabalho e, com as regras, o idoso empregado cujo corpo ainda dá (antes a
    /// idade fixa da fase tirava todo idoso do trabalho).</summary>
    public static bool HasShift(WorldState world, Npc npc, LifeStage stage)
    {
        if (Rules(world) is null) return stage == LifeStage.Adult;
        return stage == LifeStage.Adult ? !IsRetired(world, npc.Id)
            : stage == LifeStage.Elder && npc.Employer is not null && !IsRetired(world, npc.Id);
    }

    /// <summary>Pode ser contratado: o adulto e o idoso que não largaram o trabalho pesado.</summary>
    public static bool CanBeHired(WorldState world, Npc npc, LifeStage stage) =>
        Rules(world) is null ? stage == LifeStage.Adult : stage != LifeStage.Child && !IsRetired(world, npc.Id);

    /// <summary>Parte dos dias de trabalho que o corpo da gestante (último terço) ou da parida (resguardo) pede; 0 para quem não é.</summary>
    public static double MotherRestShare(WorldState world, HouseholdCareRules rules, Npc npc, long now)
    {
        if (npc.Reproduction is not { } history) return 0;
        long day = world.Calendar.HoursPerDay;
        double share = 0;
        if (history.Pregnancy is { } pregnancy && now - pregnancy.ConceivedTick >= rules.LatePregnancyFromDays * day)
            share = rules.LatePregnancyRestShare;
        else if (history.LastBirthTick is { } birth && now >= birth && now - birth < rules.ConfinementDays * day)
            share = now - birth < rules.LyingInDays * day ? 1.0 : rules.ConfinementRestShare;
        return share <= 0 || world.HouseholdCare?.MotherOf(npc.Id.Value) is { Helper: not null } ? share : share * rules.RestShareWithoutHelp;
    }

    /// <summary>Hoje a pessoa não vai trabalhar: largou o trabalho pesado, descansa da gestação ou do parto, ou o dia é de cuidar. Um
    /// sorteio por pessoa e dia (o dia é inteiro, como no cuidado do doente).</summary>
    public static bool KeepsFromWork(WorldState world, Npc npc, long now)
    {
        if (Rules(world) is not { } rules || IsPlayers(npc)) return false;
        double share = MotherRestShare(world, rules, npc, now);
        if (world.HouseholdCare is { } book)
        {
            long id = npc.Id.Value;
            // a peça na bancada (#196) não é trabalho pesado nem emprego: quem se aposentou a termina
            if (book.ElderOf(id) is { } elder) return elder.Dependent || Invention.PrototypeBench.DestinationOf(world, npc) is null;
            if (book.IsCaregiver(id)) share = Math.Max(share, rules.CaregiverWorkShare);
            if (book.IsHelper(id)) share = Math.Max(share, rules.HelperWorkShare);
        }
        return share > 0 && DayDraw(world, npc.Id, now) < share;
    }

    /// <summary>Fica em casa na folga: o idoso dependente, a parida no resguardo e quem cuida no dia de cuidar.</summary>
    public static bool StaysHome(WorldState world, Npc npc, long now)
    {
        if (Rules(world) is not { } rules || world.HouseholdCare is not { } book || IsPlayers(npc) || npc.ControlledAction is not null) return false; // a ordem de fora manda, como no trabalho
        if (book.ElderOf(npc.Id.Value) is { Dependent: true }) return true;
        if (IsLyingIn(world, rules, npc, now)) return true;
        return book.IsCaregiver(npc.Id.Value) && DayDraw(world, npc.Id, now) < rules.CaregiverWorkShare;
    }

    private static bool IsLyingIn(WorldState world, HouseholdCareRules rules, Npc npc, long now) =>
        npc.Reproduction?.LastBirthTick is { } birth && now >= birth && now - birth < rules.LyingInDays * world.Calendar.HoursPerDay;

    /// <summary>A parida que não sai de casa até o fim do descanso todo (<see cref="HouseholdCareRules.LyingInDays"/>): a obra e o frete não a
    /// esperam. Quem só tira um dia ou outro (a gestante, quem cobre, quem cuida) volta logo e segue com o que tinha.</summary>
    public static bool IsLyingIn(WorldState world, Npc npc) =>
        npc.Reproduction is not null && Rules(world) is { } rules && !IsPlayers(npc) && IsLyingIn(world, rules, npc, world.CurrentDate.TotalHours);

    /// <summary>Poupada do peso (a água da fonte) quando há quem vá no lugar: gestante no último terço, parida e idoso dependente.</summary>
    public static bool Spared(WorldState world, Npc npc, long now) =>
        Rules(world) is { } rules && (MotherRestShare(world, rules, npc, now) > 0 || IsDependent(world, npc.Id));

    /// <summary>Risco de morte do idoso dependente sem ninguém que cuide dele; 1 para os outros.</summary>
    public static double HazardMultiplier(WorldState world, Npc npc) =>
        world.HouseholdCare?.ElderOf(npc.Id.Value) is { Dependent: true, Caregiver: null } && Rules(world) is { } rules ? rules.UncaredHazard : 1.0;

    /// <summary>Quanto a criança da casa aprende mais depressa com um avô que ficou em casa (1 = nada).</summary>
    public static double TeachingGain(WorldState world, Household home, NpcId child)
    {
        if (world.HouseholdCare is not { Elders.Count: > 0 } || Rules(world) is not { } rules) return 1.0;
        for (int i = 0; i < home.Members.Count; i++)
            if (home.Members[i] != child && !world.IsHeld(home.Members[i]) && IsRetired(world, home.Members[i])) return rules.RetiredTeachingGain;
        return 1.0;
    }

    /// <summary>A concepção põe a mulher no livro.</summary>
    internal static void OnConceived(WorldState world, Npc mother)
    {
        if (Rules(world) is null) return;
        world.HouseholdCareBook.EnsureMother(mother.Id.Value);
        Changed(world);
    }

    internal static void Changed(WorldState world)
    {
        world.HouseholdCareBook.Touch();
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.HouseholdCare));
    }

    /// <summary>Quem da casa cuida do velho: filha, nora, cônjuge, outra mulher, quem tiver idade, o criado; ninguém que também dependa nem de cama.</summary>
    internal static NpcId? ChooseCaregiver(WorldState world, HouseholdCareRules rules, Npc elder, Household home, long now)
    {
        NpcId? best = null;
        int bestRank = int.MaxValue;
        for (int i = 0; i < home.Members.Count; i++)
        {
            var id = home.Members[i];
            if (id == elder.Id || world.FindNpc(id) is not { } member || !CanCare(world, rules, member, now) || SickBehavior.IsBedridden(world, id)) continue;
            bool child = member.MotherId == elder.Id || Fatherhood.Role(world, member) == elder.Id; // #173: o filho criado cuida como o de sangue
            bool woman = member.Sex == Sex.Female;
            int rank = child && woman ? 0
                : woman && member.Spouse is { } husband && world.FindNpc(husband) is { } h && (h.MotherId == elder.Id || Fatherhood.Role(world, h) == elder.Id) ? 1
                : elder.Spouse == id ? 2 : woman ? 3 : child ? 4 : 5;
            if (member.Service is not null) rank += 6; // #192: o criado, depois da família
            if (IsPlayers(member)) rank += 12; // o jogador só entra na conta quando não há outro
            if (rank < bestRank || (rank == bestRank && id.Value < best!.Value.Value)) (best, bestRank) = (id, rank);
        }
        return best;
    }

    /// <summary>Quem da casa cobre a gestante ou a parida: primeiro quem não tem emprego (a avó que ficou em casa), depois a mãe dela, o
    /// marido, outra mulher, quem tiver idade.</summary>
    internal static NpcId? ChooseHelper(WorldState world, HouseholdCareRules rules, Npc mother, Household home, long now)
    {
        NpcId? best = null;
        int bestRank = int.MaxValue;
        for (int i = 0; i < home.Members.Count; i++)
        {
            var id = home.Members[i];
            if (id == mother.Id || world.FindNpc(id) is not { } member || !CanCare(world, rules, member, now) || SickBehavior.IsBedridden(world, id)
                || MotherRestShare(world, rules, member, now) > 0) continue;
            int rank = (member.Employer is null ? 0 : 4)
                + (mother.MotherId == id ? 0 : mother.Spouse == id ? 1 : member.Sex == Sex.Female ? 2 : 3)
                + (member.Service is not null ? 8 : 0) + (IsPlayers(member) ? 16 : 0); // #192: o criado cobre depois da família
            if (rank < bestRank || (rank == bestRank && id.Value < best!.Value.Value)) (best, bestRank) = (id, rank);
        }
        return best;
    }

    /// <summary>Vivo, com idade para cuidar, sem depender de cuidado e sem ninguém que o prenda (#165: a cadeia, o asilo, o cativeiro).</summary>
    internal static bool CanCare(WorldState world, HouseholdCareRules rules, Npc npc, long now) =>
        npc.IsAlive && !world.IsHeld(npc.Id) && now - npc.BirthDate.TotalHours >= rules.CaregiverMinAgeYears * (long)world.Calendar.HoursPerYear
        && !IsDependent(world, npc.Id);

    private static double DayDraw(WorldState world, NpcId npc, long now)
    {
        long day = now / world.Calendar.HoursPerDay;
        ulong z = unchecked(((ulong)npc.Value * 0x9E3779B97F4A7C15UL) ^ ((ulong)day * 0x94D049BB133111EBUL) ^ world.Seed ^ 0x151UL);
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
        z ^= z >> 31;
        return (z >> 11) * (1.0 / (1UL << 53));
    }
}
