using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Ecology;
using LivingWorld.Simulation.Extraordinary.Realtime;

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
            [WorldEventKind.CultureEmerged] = 0.95, // #115: um povo novo
            [WorldEventKind.TradeEmerged] = 0.7, // #96: um ofício que não existia
            [WorldEventKind.TradeForgotten] = 0.5,
            [WorldEventKind.ThingNamed] = 0.2, // #61
            [WorldEventKind.LineageSplit] = 0.95,
            [WorldEventKind.IdeologyFounded] = 0.7,
            [WorldEventKind.IdeologyAdopted] = 0.15,
            [WorldEventKind.IdeologyFaded] = 0.5,
            [WorldEventKind.OrganizationFounded] = 0.55, // #116
            [WorldEventKind.OrganizationJoined] = 0.15,
            [WorldEventKind.OrganizationLeft] = 0.15,
            [WorldEventKind.OrganizationLeaderChanged] = 0.45,
            [WorldEventKind.OrganizationDissolved] = 0.5,
            [WorldEventKind.LearnedAlive] = 0.6, // #63
            [WorldEventKind.HouseWentCold] = 0.2, // #189
            [WorldEventKind.WinterGarmentMade] = 0.05,
            [WorldEventKind.AnimalHunted] = 0.05, // #167
            [WorldEventKind.HuntingAccident] = 0.3,
            [WorldEventKind.VehicleCrashed] = 0.45, // #1433
            [WorldEventKind.NewsPublished] = 0.6, // #1566: só o que é de guardar vira evento
            [WorldEventKind.SecretBlackmailed] = 0.05, // #1566: ninguém de fora sabe
            [WorldEventKind.SecretSold] = 0.05,
            [WorldEventKind.VehicleMended] = 0.05,
            [WorldEventKind.GranarySale] = 0.2,
            [WorldEventKind.TravelerDeparted] = 0.85, // #690: como um sumiço
            [WorldEventKind.TravelerArrived] = 0.75,
            [WorldEventKind.CrossingWentWrong] = 0.6,
            [WorldEventKind.PassageStage] = 0.1, // #1166: o que marca é a partida, a chegada ou a interrupção
            [WorldEventKind.PassageBroken] = 0.5,
            [WorldEventKind.PassageWitnessed] = 0.2,
            [WorldEventKind.IncursionStage] = 0.95, // #691: ninguém esquece
            [WorldEventKind.IncursionEnded] = 1.0,
            [WorldEventKind.RefugeesArrived] = 0.85,
            [WorldEventKind.FireStarted] = 0.55, // #210
            [WorldEventKind.FireSpread] = 0.5,
            [WorldEventKind.FireOut] = 0.4,
            [WorldEventKind.BuildingBurned] = 0.8,
            [WorldEventKind.BuildingClosed] = 0.5, // #754
            [WorldEventKind.SkySign] = 0.6, // #688: a crônica guarda o eclipse e o cometa
            [WorldEventKind.AsteroidImpact] = 1.0,
            [WorldEventKind.HouseDestroyed] = 0.6,
            [WorldEventKind.BuildingWrecked] = 0.8,
            [WorldEventKind.GuardianActed] = 0.5, // #1174
            [WorldEventKind.WindStorm] = 0.6,
            [WorldEventKind.GaleBegan] = 0.5,
            [WorldEventKind.BodyThrown] = 0.2,
            [WorldEventKind.Buried] = 0.1, // #1461: idem
            [WorldEventKind.BodyTaken] = 0.1, // #1188: o fato é a morte
            [WorldEventKind.StreakSeen] = 0.2,
            [WorldEventKind.SonicBoom] = 0.6, // #1361: a cidade inteira ouviu, e ninguém precisa saber de onde veio
            [WorldEventKind.PowerSecretBroken] = 0.5, // #1371
            [WorldEventKind.PowerSecretErased] = 0.3,
            [WorldEventKind.SpellBackfired] = 0.2,
            [WorldEventKind.PowerLessonHeld] = 0.1,
            [WorldEventKind.PotionBrewed] = 0.05,
            [WorldEventKind.PotionDrunk] = 0.05,
            [WorldEventKind.PowerSchoolEntered] = 0.2,
            [WorldEventKind.PowerExamHeld] = 0.1,
            [WorldEventKind.PowerTrialHeld] = 0.7,
            [WorldEventKind.PowerCircleJoined] = 0.3,
            [WorldEventKind.PowerCupWon] = 0.4,
            [WorldEventKind.PowerMatchPlayed] = 0.2,
            [WorldEventKind.PowerSchoolFounded] = 0.7,
            [WorldEventKind.PowerSchoolFell] = 0.9,
            [WorldEventKind.PowerCurseCaught] = 0.7,
            [WorldEventKind.SnareSet] = 0.8, // #1361: quem viu conta, e pode chegar a quem corre; com uma pessoa só, menos que isto não vira fato
            [WorldEventKind.RunnerSeen] = 0.8, // #1361: a primeira vez que alguém vê é assunto da cidade; uma pessoa ou duas, abaixo disto não passa do limiar
            [WorldEventKind.GaleInjury] = 0.5,
            [WorldEventKind.GaleWarning] = 0.4,
            [WorldEventKind.GalePassed] = 0.4,
            [WorldEventKind.GridFailure] = 0.8,
            [WorldEventKind.WorldEnded] = 1.0,
            [WorldEventKind.AspirationFormed] = 0.1, // #148: querer é da vida de todo dia; o desfecho é da biografia
            [WorldEventKind.AspirationEnded] = 0.7, // uma pessoa só: abaixo disto o fato não passa do limiar do cenário
            [WorldEventKind.CustomCalled] = 0.1, // #149: o fato que fica é o que convocou
            [WorldEventKind.DeadReturned] = 0.95, // #217: um morto de volta marca a cidade mais que uma morte
            [WorldEventKind.EstateReclaimed] = 0.45,
            [WorldEventKind.GhostNoticed] = 0.5,
            [WorldEventKind.HouseAbandoned] = 0.6,
            [WorldEventKind.GhostDeparted] = 0.5,
            [WorldEventKind.PastLifeRecalled] = 0.6,
            [WorldEventKind.RetiredFromWork] = 0.35, // #151
            [WorldEventKind.ElderTakenIn] = 0.5,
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
            [WorldEventKind.PowerMastered] = 0.5, // #1444
            [WorldEventKind.PowerTaught] = 0.4,
            [WorldEventKind.PowerWeakened] = 1.0, // #1155: só sai quando alguém ainda não sabia
            [WorldEventKind.DeathNewsHeard] = 0.2, // #144: a morte já é o fato
            [WorldEventKind.PossessionExpelled] = 0.8, // AD-197f
            [WorldEventKind.PossessionSuspected] = 0.3,
            [WorldEventKind.PossessionConcluded] = 0.7,
            [WorldEventKind.PossessionConfronted] = 0.6,
            [WorldEventKind.RiteSought] = 0.4, // #208
            [WorldEventKind.RiteHeld] = 0.6,
            [WorldEventKind.HouseSold] = 0.6, // AD-197d
            [WorldEventKind.HouseOpened] = 0.4, // #186
            [WorldEventKind.HouseClosed] = 0.35,
            [WorldEventKind.BedTaken] = 0.3,
            [WorldEventKind.BedLeft] = 0.2,
            [WorldEventKind.BuildingImproved] = 0.3, // #218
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
            [WorldEventKind.OfficeTaken] = 0.3, // #165: a corte
            [WorldEventKind.Arrested] = 0.45,
            [WorldEventKind.Released] = 0.3,
            [WorldEventKind.Pardoned] = 0.5,
            [WorldEventKind.OutlawReturned] = 0.6,
            [WorldEventKind.AsylumTaken] = 0.5,
            [WorldEventKind.PrisonVisited] = 0.2, // #1022
            [WorldEventKind.FledHome] = 0.6,
            [WorldEventKind.UnwantedPregnancy] = 0.5,
            [WorldEventKind.UnwantedChild] = 0.6,
            [WorldEventKind.PregnancyEnded] = 0.4,
            [WorldEventKind.NewbornRefused] = 0.6,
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
            [WorldEventKind.WageChanged] = 0.20, // #170
            [WorldEventKind.Emigrated] = 0.55,
            [WorldEventKind.WageUnpaid] = 0.45,
            [WorldEventKind.LifeProposalMade] = 0.05, // #955: o que aconteceu depois tem o fato próprio (o casamento, a mudança)
            [WorldEventKind.LifeProposalAnswered] = 0.05,
            [WorldEventKind.FavorAsked] = 0.05, // #1444: o que muda a vida (a ajuda dada, a briga) tem o fato próprio
            [WorldEventKind.FavorAnswered] = 0.05,
            [WorldEventKind.FavorEnded] = 0.10,
            [WorldEventKind.DayJobTaken] = 0.15, // #172
            [WorldEventKind.DayJobEnded] = 0.10,
            [WorldEventKind.MovedForWork] = 0.45,
            [WorldEventKind.PropertyTransferred] = 0.35, // #171
            [WorldEventKind.HouseOccupied] = 0.20,
            [WorldEventKind.LandRentPaid] = 0.10,
            [WorldEventKind.DebtJudged] = 0.45,
            [WorldEventKind.ProfitDrawn] = 0.10, // retirada mensal de rotina (AD-144)
            [WorldEventKind.HomeWaresBought] = 0.05, // #168: compra de casa
            [WorldEventKind.CommonsShared] = 0.15,
            [WorldEventKind.CityTaxChanged] = 0.3, // #1426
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
            [WorldEventKind.ChildStranded] = 0.7, // #201
            [WorldEventKind.ChildFound] = 0.6,
            [WorldEventKind.EngagementStrained] = 0.65, // #1186: só há com jogador; fica no registro e no diário dele
            [WorldEventKind.FactRecorded] = 1.0,
            [WorldEventKind.ReportConverted] = 0.5,
            [WorldEventKind.CompensatingCorrection] = 1.0,
        };

    /// <summary>O mais que cada tipo pode pesar: todos os campos com gente preenchidos, e gente viva.</summary>
    private static readonly double[] MaximumSignificanceByKind = Enum.GetValues<WorldEventKind>().Select(kind => EventPeople.OfHouse(kind)
        ? BaseWeightByKind.GetValueOrDefault(kind, 0.5) // a casa pode ter quanta gente for
        : Weigh(kind, kind == WorldEventKind.AuthoredImmigration ? int.MaxValue : EventPeople.FieldsOf(kind)?.Length ?? 0, anyoneAlive: true)).ToArray();

    // Reject frequent low-weight events before splitting payloads or allocating event objects.
    internal static bool CanMeetThreshold(WorldEventKind kind, HistoryRules rules) =>
        MaximumSignificanceByKind[(int)kind] >= rules.SkeletonSignificanceThreshold;

    /// <summary>Significância determinística a partir do kind, participantes e escopo.</summary>
    public static double Compute(WorldEvent evt, WorldState world, HistoryRules rules)
    {
        if (!rules.Enabled)
            return 0;

        var people = EventPeople.Of(evt, world);
        double weight = Weigh(evt.Kind, people.Count, people.Any(id => world.FindNpc(id) is { IsAlive: true }));
        return evt.Kind == WorldEventKind.Death && PowerToll.CauseIn(evt.Payload) is not null ? Math.Clamp(weight * OwnPowerDeath, 0, 1) : weight;
    }

    /// <summary>#166: o que acontece ao povo inteiro e não a alguém: pesa por si, sem contar gente.</summary>
    private static bool IsCollective(WorldEventKind kind) => kind is WorldEventKind.DiseaseEmerged or WorldEventKind.DiseaseBecameEndemic
        or WorldEventKind.DiseaseExtinct or WorldEventKind.DiseaseIntroduced or WorldEventKind.TradeForgotten // #96: a cidade perdeu um ofício
        or WorldEventKind.LineageSplit or WorldEventKind.IdeologyFaded // #61
        or WorldEventKind.NewsPublished; // #1566: fala à cidade inteira

    private static double Weigh(WorldEventKind kind, int people, bool anyoneAlive)
    {
        if (IsCollective(kind)) return BaseWeightByKind[kind];
        // o que vem do céu é de todos: pesa como o que toca uma pessoa viva, sem citar nenhuma (#969)
        if (EventPeople.OfEveryone(kind)) (people, anyoneAlive) = (1, true);
        double participantFactor = Math.Min(1.0, 0.5 + people * 0.15);
        double scopeFactor = people == 0 ? 0.8 : anyoneAlive ? 1.0 : DeadScope;
        return Math.Clamp(BaseWeightByKind.GetValueOrDefault(kind, 0.5) * participantFactor * scopeFactor, 0, 1);
    }

    /// <summary>O fato foi escrito com alguém dele ainda vivo? Sai da própria significância (quem já morreu pesa menos), então vale mesmo depois
    /// de a pessoa ir para o arquivo frio (#212).</summary>
    internal static bool WrittenWhileAlive(Fact fact)
    {
        double alive = BaseWeightByKind.GetValueOrDefault(fact.Kind, 0.5) * Math.Min(1.0, 0.5 + fact.Participants.Count * 0.15);
        return fact.Significance > alive * (1 + DeadScope) / 2;
    }

    private const double DeadScope = 0.85;

    /// <summary>#1158: morrer do próprio poder é raro e fica no registro, onde a morte comum cai logo abaixo do limiar.</summary>
    private const double OwnPowerDeath = 1.05;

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

        var participants = EventPeople.Of(evt, world);
        var location = EventPeople.CityOf(evt) ?? ResolveLocation(participants, world);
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
