using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Health;

/// <summary>Doença que muda (#166): a filha que surge num caso novo, a que salta do bicho, o que cada linhagem deixa no meio, quem a
/// reconhece, a que fica e a que some. Chamado só pelo <see cref="OutbreakSystem"/>, e só com <see cref="DiseaseRules.Evolution"/>
/// (ou com uma doença solta à mão). Custo por caso e por linhagem viva, nunca por NPC.</summary>
internal static class DiseaseEvolution
{
    /// <summary>Chave de sorteio por base (pessoa, dia) e doença: igual à de sempre para ids do cenário (&lt; 64); acima disso, sem
    /// cair na chave da pessoa vizinha.</summary>
    public static long Key(long basis, int disease) =>
        unchecked(basis * 64 + disease + (disease >> 6) * 0x1E37_79B9_7F4A_7C15L);

    /// <summary>A linhagem do caso novo: quase sempre a de quem passou; às vezes uma filha que acabou de mudar.</summary>
    public static DiseaseProfile MaybeMutate(WorldState world, DiseaseRules rules, DiseaseProfile parent, CityId city, long now, WorldRng rng)
    {
        if (rules.Evolution is not { } evolution || rng.NextDouble() >= evolution.MutationPerCase) return parent;
        if (world.Diseases is { } book && book.Living.Count >= evolution.MaxLivingStrains) return parent;
        int id = world.NextDiseaseId;
        var (root, antigen) = world.DiseaseFamily(parent.Id);
        double step = rng.NextDouble() * evolution.AntigenicStep * (rng.NextDouble() < 0.5 ? -1 : 1);
        var profile = DiseaseForge.Mutate(parent, world.FindDisease(root) ?? parent, id, evolution, rng);
        world.AddStrain(new DiseaseStrain(id, profile, DiseaseOrigin.Mutation, parent.Id, root, now, city)
        { Antigen = Math.Round(antigen + step, 7), LastCaseTick = now });
        return profile;
    }

    /// <summary>De qual linhagem da família é o caso que vem do meio ou de fora: a do cenário pesa 1, cada filha, o que deixou.
    /// Sem filha viva não sorteia nada.</summary>
    public static DiseaseProfile PickFromFamily(WorldState world, DiseaseProfile root, WorldRng rng)
    {
        if (world.Diseases is not { } book) return root;
        double total = 1;
        foreach (var strain in book.Living)
            if (strain.RootId == root.Id && strain.Id != root.Id) total += strain.Reservoir;
        if (total <= 1) return root;
        double at = rng.NextDouble() * total - 1;
        if (at < 0) return root;
        foreach (var strain in book.Living)
        {
            if (strain.RootId != root.Id || strain.Id == root.Id) continue;
            at -= strain.Reservoir;
            if (at < 0) return strain.Profile;
        }

        return root;
    }

    /// <summary>A imunidade a uma parente protege em parte; e ninguém tem duas da mesma família ao mesmo tempo.</summary>
    public static bool ProtectedByFamily(WorldState world, DiseaseProfile profile, Npc npc, long now)
    {
        if (world.Diseases is null) return false;
        var (root, antigen) = world.DiseaseFamily(profile.Id);
        var infections = world.Infections;
        for (int i = world.FirstInfectionIndex(npc.Id); i >= 0 && i < infections.Count && infections[i].Npc == npc.Id; i++)
            if (world.DiseaseFamily(infections[i].Disease).Root == root) return true;

        double protection = 0;
        var immunities = world.Immunities;
        for (int i = world.FirstImmunityIndex(npc.Id); i >= 0 && i < immunities.Count && immunities[i].Npc == npc.Id; i++)
        {
            if (immunities[i].Disease == profile.Id || immunities[i].UntilTick <= now) continue;
            var (family, other) = world.DiseaseFamily(immunities[i].Disease);
            if (family == root) protection = Math.Max(protection, DiseaseForge.CrossProtection(antigen, other));
        }

        // quem já existia no começo do mundo teve a doença-mãe na infância
        if (root != profile.Id && world.DiseaseRules.Find(root) is { FounderImmunityByAge: not null } mother
            && OutbreakSystem.HadAsFounder(world, mother, npc, now))
            protection = Math.Max(protection, DiseaseForge.CrossProtection(antigen, 0));
        return protection > 0 && world.Rng.DrawFor("disease-cross", Key(npc.Id.Value, profile.Id)) < protection;
    }

    /// <summary>Medo da doença numa cidade: o do perfil do cenário ou, na que nasceu no mundo, a parte dos doentes à vista que morreram
    /// <b>ali</b>. Quem ainda incuba e quem morreu noutra cidade não assustam ninguém: ninguém daqui os viu.</summary>
    public static double Fear(WorldState world, DiseaseProfile profile, CityId city)
    {
        if (world.FindStrain(profile.Id) is not { Recognized: true } strain || SeenIn(strain, city) is not { Sick: > 0 } seen) return profile.Avoidance;
        var evolution = world.DiseaseRules.Evolution ?? DiseaseEvolutionRules.Default;
        return Math.Max(profile.Avoidance, Math.Min(evolution.MaxFear, evolution.FearPerFatality * Math.Min(1.0, seen.Deaths / (double)seen.Sick)));
    }

    /// <summary>O medo de uma pessoa: o que se conta na cidade e, se um dos seus morreu desta doença, o que ela ainda lembra dele.</summary>
    internal static double FearOf(WorldState world, DiseaseProfile profile, Npc person, long now)
    {
        double fear = Fear(world, profile, person.City);
        var psyche = world.NeedsRules.Psyche;
        if (!psyche.Enabled || person.Psyche is not { } mind || world.FindStrain(profile.Id) is not { } strain
            || SeenIn(strain, person.City) is not { Dead.Count: > 0 } seen) return fear;
        double lived = 0;
        foreach (var memory in mind.Memories)
            if (memory.Kind is LifeEventKind.SpouseDied or LifeEventKind.ChildDied or LifeEventKind.ParentDied or LifeEventKind.SiblingDied or LifeEventKind.FriendDied
                && seen.Dead.Contains(memory.Other))
                lived = Math.Max(lived, Cognition.PsycheMechanic.StrengthOf(psyche, memory, now, world.Calendar.HoursPerDay) / 100);
        var evolution = world.DiseaseRules.Evolution ?? DiseaseEvolutionRules.Default;
        return fear + Math.Max(0, evolution.MaxFear - fear) * evolution.WitnessFear * Math.Min(1, lived);
    }

    private static DiseaseSightings? SeenIn(DiseaseStrain strain, CityId city)
    {
        if (strain.Seen is { } all)
            foreach (var seen in all)
                if (seen.City == city) return seen;
        return null;
    }

    private static DiseaseStrain Saw(DiseaseStrain strain, CityId city, int sick, long? dead)
    {
        var had = SeenIn(strain, city) ?? new DiseaseSightings(city, 0, 0, []);
        var mourned = dead is { } id ? had.Dead.Append(id).TakeLast(DiseaseSightings.KeptDead).ToArray() : had.Dead;
        var now = had with { Sick = had.Sick + sick, Deaths = had.Deaths + (dead is null ? 0 : 1), Dead = mourned };
        return strain with { Seen = [.. (strain.Seen ?? []).Where(s => s.City != city).Append(now).OrderBy(s => s.City.Value)] };
    }

    /// <summary>O maior medo de doença na cidade agora (surto conhecido: dois doentes com sintoma). 0 sem regra de evolução.</summary>
    public static double CityFear(WorldState world, CityId city)
    {
        if (world.DiseaseRules.Evolution is null || world.Infections.Count == 0) return 0;
        double fear = 0;
        SortedDictionary<int, int>? sick = null;
        foreach (var infection in world.Infections)
            if (infection.Symptomatic && world.FindNpc(infection.Npc)?.City == city)
            {
                sick ??= [];
                int cases = sick[infection.Disease] = sick.GetValueOrDefault(infection.Disease) + 1;
                if (cases == 2 && world.FindDisease(infection.Disease) is { } profile) fear = Math.Max(fear, Fear(world, profile, city));
            }
        return fear;
    }

    /// <summary>Um contágio novo de uma linhagem do mundo: conta e abre onda se ela andava sumida.</summary>
    public static void CountCase(WorldState world, Infection infection, long now)
    {
        if (world.FindStrain(infection.Disease) is not { } strain) return;
        var evolution = world.DiseaseRules.Evolution ?? DiseaseEvolutionRules.Default;
        bool wave = strain.Cases > 0 && now - strain.LastCaseTick >= (long)evolution.WaveGapDays * world.Calendar.HoursPerDay;
        world.ReplaceStrain(strain with { Cases = strain.Cases + 1, LastCaseTick = now, Waves = strain.Waves + (wave ? 1 : 0) });
    }

    /// <summary>Alguém caiu doente à vista de todos: a cidade conta e, no terceiro doente que ela vê, o povo reconhece a doença.</summary>
    public static void CountSick(WorldState world, TickContext ctx, int disease, CityId city)
    {
        if (world.FindStrain(disease) is not { } strain) return;
        var evolution = world.DiseaseRules.Evolution ?? DiseaseEvolutionRules.Default;
        strain = Saw(strain, city, 1, null);
        if (!strain.Recognized && SeenIn(strain, city)!.Sick >= evolution.RecognizedAtCases)
        {
            strain = strain with { Recognized = true, Profile = strain.Profile with { Name = DiseaseNaming.For(world, strain, city, evolution) } };
            ctx.LogEvent(WorldEventKind.DiseaseEmerged, string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{strain.Id}|{strain.Profile.Name}|{strain.Origin}|{strain.ParentId}|{strain.Species}|{city.Value}"),
                sourceSystem: OutbreakSystem.SystemName);
        }

        world.ReplaceStrain(strain);
    }

    public static void CountDeath(WorldState world, int disease, Npc dead)
    {
        if (world.FindStrain(disease) is { } strain)
            world.ReplaceStrain(Saw(strain, dead.City, 0, dead.Id.Value) with { Deaths = strain.Deaths + 1 });
    }

    /// <summary>Salto do bicho: um sorteio por dia pela quantidade de fauna; só no caso raro procura um animal e quem vive perto dele.</summary>
    public static void Spillover(WorldState world, TickContext ctx, DiseaseRules rules, long now, long day)
    {
        if (rules.Evolution is not { SpilloverPerAnimalYear: > 0 } evolution || world.Fauna.Count == 0) return;
        double daysPerYear = world.Calendar.DaysPerMonth * (double)world.Calendar.MonthsPerYear;
        double chance = world.Fauna.Count * evolution.SpilloverPerAnimalYear / daysPerYear;
        if (ctx.DrawFor("disease-spillover", day) >= chance) return;

        var rng = ctx.StreamFor("disease-spillover-case", day);
        var animal = world.Fauna[Math.Min(world.Fauna.Count - 1, (int)(rng.NextDouble() * world.Fauna.Count))];
        if (!animal.IsAlive) return;
        var near = new List<Npc>();
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (Within(npc.CurrentLocation, animal.Position, evolution.SpilloverRadiusCells)) near.Add(npc);
        if (near.Count == 0) return;
        var person = near[Math.Min(near.Count - 1, (int)(rng.NextDouble() * near.Count))];

        var strain = CarriedBy(world, animal, rng);
        if (strain is null)
        {
            if (world.Diseases is { } book && book.Living.Count >= evolution.MaxLivingStrains) return;
            int id = world.NextDiseaseId;
            strain = new DiseaseStrain(id, DiseaseForge.FromAnimal(id, evolution.Spillover, rng), DiseaseOrigin.Animal, null, id, now, person.City)
            { Species = animal.Species, LastCaseTick = now, Reservoir = 1 };
            world.AddStrain(strain);
        }

        if (animal.VectorDisease is null) world.ReplaceAnimal(animal with { VectorDisease = Label(strain.Id) });
        if (!OutbreakSystem.IsSusceptible(world, strain.Profile, person.Id, now)) return;
        var infection = OutbreakSystem.NewInfection(world, rules, strain.Profile, person.Id, now, rng, now, person.City);
        world.AddInfection(infection);
        CountCase(world, infection, now);
        ctx.LogEvent(WorldEventKind.OutbreakStarted, $"{strain.Id}|{person.Id.Value}|{person.City.Value}", sourceSystem: OutbreakSystem.SystemName);
    }

    /// <summary>A doença que este animal já leva, ou a que circula na espécie na proporção do que resta dela; nulo = uma nova.</summary>
    private static DiseaseStrain? CarriedBy(WorldState world, LivingWorld.Domain.Fauna.Animal animal, WorldRng rng)
    {
        if (world.Diseases is not { } book) return null;
        double total = 1;
        foreach (var strain in book.Living)
        {
            if (strain.Origin != DiseaseOrigin.Animal || strain.Species != animal.Species) continue;
            if (animal.VectorDisease == Label(strain.Id)) return strain;
            total += strain.Reservoir;
        }

        if (total <= 1) return null;
        double at = rng.NextDouble() * total - 1;
        if (at < 0) return null;
        foreach (var strain in book.Living)
        {
            if (strain.Origin != DiseaseOrigin.Animal || strain.Species != animal.Species) continue;
            at -= strain.Reservoir;
            if (at < 0) return strain;
        }

        return null;
    }

    private static string Label(int disease) => $"disease-{disease.ToString(System.Globalization.CultureInfo.InvariantCulture)}";

    internal static bool Within(CellCoord a, CellCoord b, int radius) =>
        Math.Abs(a.X - b.X) <= radius && Math.Abs(a.Y - b.Y) <= radius;

    /// <summary>O dia das linhagens: o que os contagiosos deixaram entra no meio, o que havia se desfaz, e cada uma fica (endêmica)
    /// ou some. <paramref name="infectious"/> traz (linhagem, doentes contagiosos do dia).</summary>
    public static void EndOfDay(WorldState world, TickContext ctx, List<(int Disease, int Sick)> infectious, long now)
    {
        long hoursPerDay = world.Calendar.HoursPerDay;
        if (world.Diseases is { Extinct.Count: > 0 } && now / hoursPerDay % ForgetEveryDays == 0) Forget(world);
        if (world.Diseases is not { Living.Count: > 0 } book) return;
        var evolution = world.DiseaseRules.Evolution ?? DiseaseEvolutionRules.Default;
        int people = Math.Max(1, world.AliveNpcIndex.Alive.Count);
        var living = new List<DiseaseStrain>(book.Living.Count);
        List<ExtinctDisease>? extinct = null;
        foreach (var before in book.Living)
        {
            var strain = before;
            var root = strain.RootId == strain.Id ? null : world.FindDisease(strain.RootId);
            if (root is not null && !HasOwnSource(root)) root = null; // família sem lugar no meio nem fora: só de gente para gente
            int sick = 0;
            foreach (var (disease, count) in infectious)
                if (disease == strain.Id) sick = count;
            // o do meio (água, casa) se desfaz em meses; a que corre fora da vila ou no bicho dura anos
            double halfLife = root?.EnvironmentalIncidenceByAge is not null ? evolution.ReservoirHalfLifeDays : evolution.AbroadHalfLifeDays;
            double shed = sick * evolution.ReservoirPerInfectiousDay / people * Vigour(strain, root);
            double level = Math.Min(evolution.ReservoirMax, strain.Reservoir * DeterministicMath.Exp(-DeterministicMath.Log(2) / halfLife) + shed);
            bool hasPlace = root is not null || strain.Origin == DiseaseOrigin.Animal;
            bool active = HasOwnSource(strain.Profile) || (hasPlace && level >= evolution.ExtinctBelow) || HasCase(world, strain.Id);
            if (!active)
            {
                extinct ??= [.. book.Extinct];
                extinct.Add(new ExtinctDisease(strain.Id, strain.Profile.Name, strain.Origin, strain.ParentId, strain.RootId, strain.Antigen,
                    strain.BornTick, now, strain.Cases, strain.Deaths, strain.Waves, strain.Recognized, strain.Endemic));
                if (strain.Recognized)
                    ctx.LogEvent(WorldEventKind.DiseaseExtinct,
                        $"{strain.Id}|{strain.Profile.Name}|{strain.Cases}|{strain.Deaths}|{(now - strain.BornTick) / hoursPerDay}", sourceSystem: OutbreakSystem.SystemName);
                continue;
            }

            strain = strain with { Reservoir = Math.Round(level, 9) };
            if (!strain.Endemic && strain.Recognized && strain.LastCaseTick - strain.BornTick >= evolution.EndemicAfterDays * hoursPerDay)
            {
                strain = strain with { Endemic = true };
                ctx.LogEvent(WorldEventKind.DiseaseBecameEndemic, $"{strain.Id}|{strain.Profile.Name}|{strain.Cases}|{strain.Deaths}", sourceSystem: OutbreakSystem.SystemName);
            }

            living.Add(strain);
        }

        world.RestoreDiseases(book with { Living = living, Extinct = extinct ?? book.Extinct });
    }

    internal const int ForgetEveryDays = 30;

    /// <summary>Tira do livro a extinta que não muda mais nada: ninguém vivo é imune a ela, ou não sobrou parente contra quem essa
    /// imunidade valha (ninguém volta a nascer de família que acabou). Sem isto o livro crescia para sempre com a idade do mundo.</summary>
    internal static void Forget(WorldState world)
    {
        var book = world.Diseases!;
        var kept = new List<ExtinctDisease>(book.Extinct.Count);
        var forgotten = book.Forgotten;
        foreach (var gone in book.Extinct)
            if (FamilyRuns(world, book, gone.RootId) && SomeoneImmune(world, gone.Id)) kept.Add(gone);
            else forgotten = (forgotten ?? new ForgottenDiseases(0, 0, 0, 0, 0, 0, 0)).With(gone);
        if (kept.Count < book.Extinct.Count) world.RestoreDiseases(book with { Extinct = kept, Forgotten = forgotten });
    }

    private static bool FamilyRuns(WorldState world, DiseaseLedger book, int root)
    {
        if (world.DiseaseRules.Find(root) is not null) return true;
        foreach (var strain in book.Living)
            if (strain.RootId == root) return true;
        return false;
    }

    private static bool SomeoneImmune(WorldState world, int disease)
    {
        foreach (var immunity in world.Immunities)
            if (immunity.Disease == disease) return true;
        return false;
    }

    /// <summary>Quanto ela se espalha em relação à doença-mãe do cenário: quem contagia mais deixa mais no meio.</summary>
    private static double Vigour(DiseaseStrain strain, DiseaseProfile? root) =>
        root is { ContagionPerContactDay: > 0 } ? strain.Profile.ContagionPerContactDay / root.ContagionPerContactDay : 1;

    internal static bool HasOwnSource(DiseaseProfile profile) => profile.EnvironmentalIncidenceByAge is not null || profile.ImportAnnualChance > 0;

    private static bool HasCase(WorldState world, int disease)
    {
        foreach (var infection in world.Infections)
            if (infection.Disease == disease) return true;
        return false;
    }

    /// <summary>Quem caiu de cama fecha a casa? Se ela já está fechada pela mesma doença, ele entra na mesma quarentena, no mesmo prazo: a
    /// porta não abre com ele doente só porque o primeiro sarou. Senão quem manda na casa decide, e os outros de cama da mesma doença entram
    /// junto. Devolve o prazo e quem decidiu (nulo = já estava fechada).</summary>
    public static (long Until, NpcId? Decider)? CloseHouse(WorldState world, TickContext ctx, DiseaseRules rules, DiseaseProfile profile, Infection infection, Npc sick, long now)
    {
        if (rules.Evolution is not { } evolution || sick.Household is not { } homeId || world.FindHousehold(homeId) is not { } home) return null;
        int root = world.DiseaseFamily(profile.Id).Root;
        if (world.IsHouseClosed(homeId))
            foreach (var other in world.Infections)
                if (other.ClosedHouse == homeId.Value && other.ClosedUntilTick is { } until && world.DiseaseFamily(other.Disease).Root == root) return (until, null);
        if (DecidesQuarantine(world, ctx, evolution, profile, infection, sick, home, now) is not { } decider) return null;

        long deadline = now + (long)evolution.QuarantineMaxDays * world.Calendar.HoursPerDay;
        foreach (var other in world.Infections.Where(i => i is { Symptomatic: true, Bedridden: true } && i.Npc != sick.Id
            && world.DiseaseFamily(i.Disease).Root == root && home.Members.Contains(i.Npc)).ToList())
            world.ReplaceInfection(other with { ClosedHouse = homeId.Value, ClosedUntilTick = deadline });
        return (deadline, decider);
    }

    /// <summary>Quarentena decidida por quem tem medo: o chefe da casa (ou o adulto mais velho de pé) fecha a porta quando há doente
    /// de cama de uma doença temida e conhecida na cidade. Chance = (medo − fome da casa) × (0,5 + aversão a risco). Na casa de quem um
    /// jogador criou ou conduz, o motor não decide por ele.</summary>
    private static NpcId? DecidesQuarantine(WorldState world, TickContext ctx, DiseaseEvolutionRules evolution, DiseaseProfile profile, Infection infection, Npc sick, Household home, long now)
    {
        if (home.Members.Count < 2 || IsPlayersHome(world, home) || !OutbreakSystem.KnownInCity(world, infection, sick)) return null;
        Npc? decider = null;
        foreach (var id in home.Members)
        {
            if (world.FindNpc(id) is not { IsAlive: true } member || SickBehavior.IsBedridden(world, id)) continue;
            if (world.LifeStageRules.LifeStageOf(member.AgeYears(world.CurrentDate)) == LifeStage.Child) continue;
            if (id == home.Head) { decider = member; break; }
            if (decider is null || member.BirthDate.TotalHours < decider.BirthDate.TotalHours) decider = member;
        }

        if (decider is null) return null;
        double fear = FearOf(world, profile, decider, now);
        if (fear < evolution.QuarantineFear) return null;
        double chance = (fear - HungerOf(world, evolution, home)) * (0.5 + decider.Personality.RiskAversion / 100.0);
        return ctx.DrawFor("disease-quarantine", Key(unchecked(sick.Id.Value * 1_000_003L + now), profile.Id)) < chance ? decider.Id : null;
    }

    /// <summary>As casas que abrem a porta hoje: venceu o prazo, a fome da casa alcançou o medo, ou um jogador passou a morar nela.</summary>
    public static void OpenHouses(WorldState world, DiseaseRules rules, long now)
    {
        if (rules.Evolution is not { } evolution) return;
        List<Infection>? opening = null;
        foreach (var infection in world.Infections)
        {
            if (infection.ClosedHouse is not { } closed) continue;
            if (infection.ClosedUntilTick is { } until && now < until
                && world.FindHousehold(new HouseholdId(closed)) is { } home && !IsPlayersHome(world, home)
                && world.FindDisease(infection.Disease) is { } profile && HungerOf(world, evolution, home) < FearInside(world, profile, home, now)) continue;
            (opening ??= []).Add(infection);
        }

        if (opening is null) return;
        foreach (var infection in opening) world.ReplaceInfection(infection with { ClosedHouse = null, ClosedUntilTick = null });
    }

    /// <summary>O maior medo entre os da casa; nunca abaixo do ponto em que ela se fecharia (o medo só cede à fome, ao prazo ou à cura).</summary>
    private static double FearInside(WorldState world, DiseaseProfile profile, Household home, long now)
    {
        double fear = world.DiseaseRules.Evolution!.QuarantineFear;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true } member) fear = Math.Max(fear, FearOf(world, profile, member, now));
        return fear;
    }

    private static double HungerOf(WorldState world, DiseaseEvolutionRules evolution, Household home)
    {
        double worst = 0;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true } member) worst = Math.Max(worst, member.Undernutrition);
        return worst * evolution.QuarantineHungerWeight;
    }

    private static bool IsPlayersHome(WorldState world, Household home)
    {
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { } member && (member.PlayerCharacterOf is not null || member.ControllerId is not null)) return true;
        return false;
    }
}
