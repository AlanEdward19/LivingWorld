using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Ecology;

namespace LivingWorld.Simulation.History;

/// <summary>Calcula significância (0–1) na escrita e decide o que vira <see cref="Fact"/>.</summary>
public static class SignificanceCalculator
{
    private static readonly IReadOnlyDictionary<WorldEventKind, double> BaseWeightByKind =
        new Dictionary<WorldEventKind, double>
        {
            [WorldEventKind.Birth] = 0.85,
            [WorldEventKind.PlayerIncarnated] = 0.3,
            [WorldEventKind.CharacterArrived] = 0.5, // AD-197t
            [WorldEventKind.CharacterJoinedFamily] = 0.5,
            [WorldEventKind.PlayerDisappeared] = 0.85,
            [WorldEventKind.DisappearedFound] = 0.7,
            [WorldEventKind.SearchGaveUp] = 0.6,
            [WorldEventKind.PresumedDead] = 0.85, // AD-196: pesa como uma morte
            [WorldEventKind.Returned] = 0.75,
            [WorldEventKind.LearnedAlive] = 0.6, // #63
            [WorldEventKind.TravelerDeparted] = 0.85, // #690: como um sumiço
            [WorldEventKind.TravelerArrived] = 0.75,
            [WorldEventKind.CrossingWentWrong] = 0.6,
            [WorldEventKind.SkySign] = 0.6, // #688: a crônica guarda o eclipse e o cometa
            [WorldEventKind.AsteroidImpact] = 1.0,
            [WorldEventKind.HouseDestroyed] = 0.6,
            [WorldEventKind.WindStorm] = 0.6,
            [WorldEventKind.GridFailure] = 0.8,
            [WorldEventKind.WorldEnded] = 1.0,
            [WorldEventKind.DeadReturned] = 0.95, // #217: um morto de volta marca a cidade mais que uma morte
            [WorldEventKind.EstateReclaimed] = 0.45,
            [WorldEventKind.GhostNoticed] = 0.5,
            [WorldEventKind.HouseAbandoned] = 0.6,
            [WorldEventKind.GhostDeparted] = 0.5,
            [WorldEventKind.PastLifeRecalled] = 0.6,
            // #697: cada elo da cadeia fica no registro de fatos
            [WorldEventKind.DistantWorldEnded] = 1.0,
            [WorldEventKind.StrangerFell] = 1.0,
            [WorldEventKind.StrangerFound] = 1.0,
            [WorldEventKind.StrangerRaised] = 1.0,
            [WorldEventKind.StrangerLost] = 1.0,
            [WorldEventKind.RelicFell] = 1.0,
            [WorldEventKind.RelicFound] = 1.0,
            [WorldEventKind.RelicMade] = 1.0,
            [WorldEventKind.PowerAwakened] = 1.0,
            [WorldEventKind.PossessionExpelled] = 0.8, // AD-197f
            [WorldEventKind.PossessionSuspected] = 0.3,
            [WorldEventKind.PossessionConcluded] = 0.7,
            [WorldEventKind.PossessionConfronted] = 0.6,
            [WorldEventKind.HouseSold] = 0.6, // AD-197d
            [WorldEventKind.ChildAbandoned] = 0.8,
            [WorldEventKind.Death] = 0.90,
            [WorldEventKind.Starvation] = 0.75,
            [WorldEventKind.Dehydration] = 0.75,
            [WorldEventKind.Exhaustion] = 0.75,
            [WorldEventKind.Trade] = 0.30,
            [WorldEventKind.EstateSettled] = 0.45,
            [WorldEventKind.Disease] = 0.8,
            [WorldEventKind.OutbreakStarted] = 0.7,
            [WorldEventKind.OutbreakEnded] = 0.6,
            [WorldEventKind.DiseaseEmerged] = 0.75, // #166
            [WorldEventKind.DiseaseBecameEndemic] = 0.6,
            [WorldEventKind.DiseaseExtinct] = 0.5,
            [WorldEventKind.DiseaseIntroduced] = 0.75,
            [WorldEventKind.HouseholdQuarantined] = 0.35,
            [WorldEventKind.Accident] = 0.8,
            [WorldEventKind.OldAge] = 0.85,
            [WorldEventKind.TheftDiscovered] = 0.4,
            // AD-150: crime e justiça; a morte pesa como as outras mortes
            [WorldEventKind.TheftCommitted] = 0.3,
            [WorldEventKind.Assault] = 0.5,
            [WorldEventKind.Homicide] = 0.9,
            [WorldEventKind.CrimeReported] = 0.35,
            [WorldEventKind.Verdict] = 0.55,
            [WorldEventKind.Executed] = 0.9,
            [WorldEventKind.Banished] = 0.65,
            [WorldEventKind.InheritanceDisputed] = 0.4,
            [WorldEventKind.DomesticViolence] = 0.5,
            [WorldEventKind.Kidnapped] = 0.8,
            [WorldEventKind.KidnappingEnded] = 0.7,
            [WorldEventKind.SexualAssault] = 0.85,
            [WorldEventKind.TechnologyDiscovered] = 0.6,
            [WorldEventKind.TechnologyAdopted] = 0.3,
            // AD-143: fazer funcionar uma coisa nova pesa como descobrir uma técnica; aprender e comprar, como adotar
            [WorldEventKind.DesignPrototyped] = 0.6,
            [WorldEventKind.DesignLearned] = 0.3,
            [WorldEventKind.DesignSold] = 0.3,
            [WorldEventKind.RentUnpaid] = 0.35,
            [WorldEventKind.Evicted] = 0.65,
            [WorldEventKind.Marriage] = 0.80,
            [WorldEventKind.MaternalDeath] = 0.85,
            [WorldEventKind.StillBirth] = 0.70,
            [WorldEventKind.CourtshipSucceeded] = 0.55,
            [WorldEventKind.AidGiven] = 0.40,
            [WorldEventKind.SupportPaid] = 0.20, // AD-165: sustento mensal de rotina
            [WorldEventKind.Hired] = 0.35,
            [WorldEventKind.Fired] = 0.40,
            [WorldEventKind.Emigrated] = 0.55,
            [WorldEventKind.WageUnpaid] = 0.45,
            [WorldEventKind.ProfitDrawn] = 0.10, // retirada mensal de rotina (AD-144)
            [WorldEventKind.VentureFounded] = 0.60, // alguém abriu o próprio negócio (AD-152)
            [WorldEventKind.LoanGranted] = 0.20, // AD-155: empréstimo (o de comida é rotina)
            [WorldEventKind.LoanRepaid] = 0.15,
            [WorldEventKind.LoanDefaulted] = 0.45,
            [WorldEventKind.WorkplaceBankrupt] = 0.60,
            [WorldEventKind.Minted] = 0.30,
            [WorldEventKind.Destroyed] = 0.30,
            [WorldEventKind.ResourceLost] = 0.25,
            [WorldEventKind.CourtshipStarted] = 0.20,
            [WorldEventKind.CourtshipRejected] = 0.15,
            [WorldEventKind.FactRecorded] = 1.0,
            [WorldEventKind.ReportConverted] = 0.5,
            [WorldEventKind.CompensatingCorrection] = 1.0,
        };

    private static readonly double[] MaximumSignificanceByKind = Enum.GetValues<WorldEventKind>().Select(kind =>
        BaseWeightByKind.GetValueOrDefault(kind, 0.5) * (kind switch
        {
            WorldEventKind.Birth => 0.95,
            WorldEventKind.Marriage or WorldEventKind.CourtshipStarted or WorldEventKind.CourtshipSucceeded
                or WorldEventKind.StillBirth or WorldEventKind.CourtshipRejected => 0.8,
            _ => 0.65,
        })).ToArray();

    // Reject frequent low-weight events before splitting payloads or allocating event objects.
    internal static bool CanMeetThreshold(WorldEventKind kind, HistoryRules rules) =>
        MaximumSignificanceByKind[(int)kind] >= rules.SkeletonSignificanceThreshold;

    /// <summary>Significância determinística a partir do kind, participantes e escopo.</summary>
    public static double Compute(WorldEvent evt, WorldState world, HistoryRules rules)
    {
        if (!rules.Enabled)
            return 0;

        double baseWeight = BaseWeightByKind.GetValueOrDefault(evt.Kind, 0.5);
        int participantCount = PeopleOf(evt).Count;
        bool collective = IsCollective(evt.Kind);
        double participantFactor = collective ? 1.0 : Math.Min(1.0, 0.5 + participantCount * 0.15);
        double scopeFactor = collective ? 1.0 : ResolveScopeFactor(evt, world);
        return Math.Clamp(baseWeight * participantFactor * scopeFactor, 0, 1);
    }

    /// <summary>O fato foi escrito com alguém dele ainda vivo? Sai da própria significância (quem já morreu pesa menos), então vale mesmo depois
    /// de a pessoa ir para o arquivo frio (#212).</summary>
    internal static bool WrittenWhileAlive(Fact fact)
    {
        double alive = BaseWeightByKind.GetValueOrDefault(fact.Kind, 0.5) * Math.Min(1.0, 0.5 + fact.Participants.Count * 0.15);
        return fact.Significance > alive * (1 + DeadScope) / 2;
    }

    private const double DeadScope = 0.85;

    public static bool MeetsThreshold(WorldEvent evt, WorldState world, HistoryRules rules) =>
        rules.Enabled && Compute(evt, world, rules) >= rules.SkeletonSignificanceThreshold;

    /// <summary>Grava um <see cref="Fact"/> íntegro se a significância ≥ limiar; colapsa
    /// (omissão) caso contrário — nunca deleta linha existente.</summary>
    public static Result<Fact> TryRecord(WorldEvent evt, WorldState world, HistoryRules rules)
    {
        if (!rules.Enabled)
            return Result<Fact>.Fail("history_disabled");

        var significance = Compute(evt, world, rules);
        if (significance < rules.SkeletonSignificanceThreshold)
            return Result<Fact>.Fail("collapsed");

        var participants = PeopleOf(evt);
        var location = ResolveLocation(participants, world) ?? CityOf(evt);
        var fact = new Fact(
            world.NextFactIdAndAdvance(),
            evt.Tick,
            evt.Kind,
            participants.ToList(),
            location,
            significance,
            evt.Payload,
            BeingsOf(evt));
        world.AddFact(fact);
        return Result<Fact>.Ok(fact);
    }

    /// <summary>#166: o que acontece ao povo inteiro e não a alguém: pesa por si, sem contar gente.</summary>
    private static bool IsCollective(WorldEventKind kind) => kind is WorldEventKind.DiseaseEmerged or WorldEventKind.DiseaseBecameEndemic
        or WorldEventKind.DiseaseExtinct or WorldEventKind.DiseaseIntroduced;

    /// <summary>#166: a cidade que o próprio evento de doença diz (não há pessoa de quem tirá-la).</summary>
    private static CityId? CityOf(WorldEvent evt) =>
        evt.Kind == WorldEventKind.DiseaseEmerged && evt.Payload.Split('|') is { Length: > 5 } f && Guid.TryParse(f[5], out var city) ? new CityId(city) : null;

    /// <summary>As pessoas do evento. O do bicho e o da planta não têm nenhuma (#898): o número deles é outra contagem, e lido como o de
    /// uma pessoa dava a ela a morte e os filhos deles.</summary>
    internal static IReadOnlyList<NpcId> PeopleOf(WorldEvent evt) =>
        IsOfNature(evt.SourceSystem) ? [] : ParseParticipants(evt.Kind, evt.Payload);

    /// <summary>O evento é da vida dos bichos ou das plantas, e os números do payload são deles.</summary>
    public static bool IsOfNature(string? sourceSystem) =>
        sourceSystem is FaunaLifecycleSystem.SystemName or FloraLifecycleSystem.SystemName;

    /// <summary>Os bichos ou as plantas do evento; nulo quando ele não é da vida deles (ou não cita nenhum, como a safra perdida).</summary>
    private static List<FactBeing>? BeingsOf(WorldEvent evt)
    {
        if (!IsOfNature(evt.SourceSystem) || evt.Kind == WorldEventKind.ResourceLost) return null;
        var kind = evt.SourceSystem == FaunaLifecycleSystem.SystemName ? BeingKind.Animal : BeingKind.Plant;
        var beings = new List<FactBeing>();
        foreach (string part in evt.Payload.Split('|'))
            if (long.TryParse(part, out long id)) beings.Add(new FactBeing(kind, id));
        return beings.Count == 0 ? null : beings;
    }

    private static IReadOnlyList<NpcId> ParseParticipants(WorldEventKind kind, string payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
            return [];

        var parts = payload.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return kind switch
        {
            WorldEventKind.Birth when parts.Length >= 3 =>
            [
                new NpcId(long.Parse(parts[2])),
                new NpcId(long.Parse(parts[0])),
                new NpcId(long.Parse(parts[1])),
            ],
            WorldEventKind.Marriage or WorldEventKind.CourtshipStarted or WorldEventKind.CourtshipSucceeded
                or WorldEventKind.StillBirth when parts.Length >= 2 =>
            [new NpcId(long.Parse(parts[0])), new NpcId(long.Parse(parts[1]))],
            WorldEventKind.CourtshipRejected when parts.Length >= 3 =>
            [new NpcId(long.Parse(parts[1])), new NpcId(long.Parse(parts[2]))],
            // #166: o primeiro campo é o id da doença ou da casa, nunca o de uma pessoa
            WorldEventKind.DiseaseEmerged or WorldEventKind.DiseaseBecameEndemic or WorldEventKind.DiseaseExtinct => [],
            WorldEventKind.DiseaseIntroduced => People(parts[^1].Split(',')),
            WorldEventKind.HouseholdQuarantined when parts.Length >= 3 => People(parts[1..3]),
            _ when long.TryParse(parts[0], out var single) => [new NpcId(single)],
            _ => [],
        };
    }

    private static List<NpcId> People(IEnumerable<string> ids)
    {
        var people = new List<NpcId>();
        foreach (var text in ids)
            if (long.TryParse(text, out long id)) people.Add(new NpcId(id));
        return people;
    }

    private static double ResolveScopeFactor(WorldEvent evt, WorldState world)
    {
        var participants = PeopleOf(evt);
        if (participants.Count == 0)
            return 0.8;

        int aliveCount = 0;
        foreach (var id in participants)
        {
            if (world.FindNpc(id) is { IsAlive: true })
                aliveCount++;
        }

        return aliveCount > 0 ? 1.0 : DeadScope;
    }

    private static CityId? ResolveLocation(IReadOnlyList<NpcId> participants, WorldState world)
    {
        foreach (var id in participants)
        {
            if (world.FindNpc(id) is { } npc && npc.City != default)
                return npc.City;
        }
        return null;
    }
}
