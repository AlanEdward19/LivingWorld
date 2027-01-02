using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Api.Visual.Observable;

/// <summary>Lê os envolvidos de um evento do payload que o motor já grava (formato documentado em <see cref="WorldEventKind"/>).
/// Só leitura; evento sem leitura própria aqui traz a primeira pessoa que o motor vê nele (<c>EventPeople</c>), ou ninguém.</summary>
public static class EventInvolvementReader
{
    public static EventInvolved Read(WorldState world, WorldEvent evt)
    {
        if (LivingWorld.Simulation.History.SignificanceCalculator.IsOfNature(evt.SourceSystem)) return new(); // #898: o número é do bicho ou da planta, não de gente
        var f = evt.Payload.Split('|');
        long? L(int i) => i < f.Length && long.TryParse(f[i], out long v) && v >= 0 ? v : null;
        string? S(int i) => i < f.Length && f[i].Length > 0 ? f[i] : null;
        bool ChildVictim(int i) => L(i) is { } id && world.FindNpc(new NpcId(id)) is { } npc
            && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Child;

        return evt.Kind switch
        {
            WorldEventKind.Birth => new(SubjectId: L(0), RelatedIds: Ids(L(1), L(2)), HouseholdId: L(3)),
            WorldEventKind.Marriage or WorldEventKind.CourtshipStarted or WorldEventKind.AffairStarted
                => new(SubjectId: L(0), OtherId: L(1)),
            WorldEventKind.SupportPaid => new(SubjectId: L(0), OtherId: L(1), Amount: L(3), RelatedIds: Ids(L(2))),
            WorldEventKind.AidGiven => new(SubjectId: L(0), OtherId: L(1), Amount: S(3) == "work" ? null : L(2), Motive: S(4)), // #205: a ajuda na obra traz horas, não valor
            // AD-183: os motivos do nome que o motor grava no evento
            WorldEventKind.CourtshipRejected => new(SubjectId: L(1), OtherId: L(2), Outcome: S(0),
                Motive: S(0) == "MesmoNome" ? "mesmo-nome" : S(3)), // #1186: por que quem esperava desistiu
            WorldEventKind.ChildStranded or WorldEventKind.ChildFound => new(SubjectId: L(0), OtherId: L(1)),
            WorldEventKind.EngagementStrained => new(SubjectId: L(0), OtherId: L(1), Outcome: S(2), Motive: S(4)),
            WorldEventKind.EstateSettled => new(SubjectId: L(0), OtherId: L(5), Amount: L(6), Motive: L(5) is null ? null : "xara"),
            WorldEventKind.SettlementFounded => new(SubjectId: L(2), CityId: S(0), Outcome: S(3), Motive: L(2) is null ? null : "fundador"),
            WorldEventKind.TheftCommitted => new(AuthorId: L(0), VictimId: L(1), Amount: L(6), Outcome: S(7), CaseId: L(9),
                RecordOnly: ChildVictim(1)),
            WorldEventKind.TheftDiscovered => new(AuthorId: L(0), VictimId: L(1), Amount: L(2), Outcome: S(3)),
            WorldEventKind.Assault => new(AuthorId: L(0), VictimId: L(1), Amount: L(3), Outcome: S(4), CaseId: L(6),
                RecordOnly: ChildVictim(1)),
            WorldEventKind.DomesticViolence => new(AuthorId: L(0), VictimId: L(1), Amount: L(4), Outcome: S(5), CaseId: L(7),
                RecordOnly: true),
            WorldEventKind.StreakSeen => new(SubjectId: L(0), AuthorId: L(1) is >= 0 and var runner ? runner : null), // #1163
            WorldEventKind.RunnerSeen => new(SubjectId: L(1), AuthorId: L(0) is >= 0 and var fast ? fast : null), // #1361
            WorldEventKind.SnareSet => new(AuthorId: L(0)), // #1361
            WorldEventKind.PowerSecretErased => new(AuthorId: L(0), VictimId: L(1)), // #1371
            WorldEventKind.SpellBackfired or WorldEventKind.PowerLessonHeld or WorldEventKind.PowerSecretBroken or WorldEventKind.PotionBrewed or WorldEventKind.PotionDrunk
                or WorldEventKind.PowerSchoolEntered or WorldEventKind.PowerExamHeld or WorldEventKind.PowerCircleJoined or WorldEventKind.PowerSchoolFounded => new(AuthorId: L(0)),
            WorldEventKind.PowerTrialHeld => new(L(0)), // o réu: quem decide é o conselho
            WorldEventKind.PowerSchoolFell => new(BuildingId: L(1)),
            WorldEventKind.PowerCurseCaught => new(AuthorId: L(2), VictimId: L(0)),
            WorldEventKind.Buried => new(SubjectId: L(0), OtherId: L(1) is >= 0 and var digger ? digger : null), // #1461
            WorldEventKind.BodyTaken => new(SubjectId: L(0), OtherId: L(1), BuildingId: L(5) is >= 0 and var home ? home : null), // #1188
            WorldEventKind.BodyThrown => new(SubjectId: L(0), AuthorId: L(1) is >= 0 and var by ? by : null, Amount: L(5), Outcome: S(2), Motive: S(3), BuildingId: L(8) is > 0 and var hit ? hit : null), // #1191
            WorldEventKind.SexualAssault => new(AuthorId: L(0), VictimId: L(1), CaseId: L(4), RecordOnly: true),
            WorldEventKind.Kidnapped => new(AuthorId: L(0), VictimId: L(1), Amount: L(4), CaseId: L(6),
                RecordOnly: S(3) == "crianca" || ChildVictim(1)),
            WorldEventKind.KidnappingEnded => new(VictimId: L(0), AuthorId: L(1), Outcome: S(2), Amount: L(4), CaseId: L(5),
                RecordOnly: ChildVictim(0)),
            WorldEventKind.CrimeReported => new(SubjectId: L(0), AuthorId: L(1), CaseId: L(2), Outcome: S(3), Motive: S(5)),
            WorldEventKind.Verdict => new(AuthorId: L(0), VictimId: L(1), CaseId: L(2), Amount: L(6),
                Outcome: S(4) is { } verdict ? $"{verdict}:{S(5)}" : null),
            WorldEventKind.Banished => new(SubjectId: L(0), CaseId: L(1), Outcome: S(3)),
            WorldEventKind.OfficeTaken => new(SubjectId: L(0), Outcome: S(2)), // #165: a corte
            WorldEventKind.Arrested => new(SubjectId: L(0), CaseId: L(1), Outcome: S(3)),
            WorldEventKind.Released => new(SubjectId: L(0), CaseId: L(1), Outcome: S(2), Amount: L(3)),
            WorldEventKind.Pardoned => new(SubjectId: L(0), OtherId: L(1), CaseId: L(2), Outcome: S(4), Amount: L(5)),
            WorldEventKind.OutlawReturned => new(SubjectId: L(0), CaseId: L(1), HouseholdId: L(2)),
            WorldEventKind.AsylumTaken => new(SubjectId: L(0), CaseId: L(1), Outcome: S(2)),
            WorldEventKind.PrisonVisited => new(SubjectId: L(0), OtherId: L(1), Amount: L(2), CaseId: L(3)), // #1022
            // #164: a consequência da violência na casa: só o registro do fato
            WorldEventKind.FledHome => new(SubjectId: L(0), OtherId: L(1), HouseholdId: L(3), Outcome: S(4), RecordOnly: true),
            WorldEventKind.UnwantedPregnancy => new(SubjectId: L(0), Outcome: S(2), RecordOnly: true),
            WorldEventKind.UnwantedChild => new(SubjectId: L(0), OtherId: L(1), HouseholdId: L(3), Outcome: S(2), RecordOnly: true),
            WorldEventKind.PregnancyEnded => new(SubjectId: L(0), Outcome: S(3), RecordOnly: true), // #1436
            WorldEventKind.NewbornRefused => new(SubjectId: L(0), OtherId: L(1), RecordOnly: true),
            WorldEventKind.InheritanceDisputed => new(SubjectId: L(0), OtherId: L(1), RelatedIds: Ids(L(2)), Amount: L(3)),
            WorldEventKind.Homicide or WorldEventKind.Executed or WorldEventKind.Death or WorldEventKind.Starvation
                or WorldEventKind.Dehydration or WorldEventKind.Exhaustion or WorldEventKind.Accident or WorldEventKind.OldAge
                => new(SubjectId: L(0)),
            WorldEventKind.Disease => new(SubjectId: L(0), Outcome: S(1)),
            // #151: quem largou o trabalho pesado e com que capacidade (0–100); quem foi acolhido, por quem, em que casa e por que laço
            WorldEventKind.RetiredFromWork => new(SubjectId: L(0), Amount: L(1)),
            WorldEventKind.ElderTakenIn => new(SubjectId: L(0), OtherId: L(1), HouseholdId: L(2), Motive: S(3)),
            WorldEventKind.UnionEnded => new(SubjectId: L(0), OtherId: L(1), Outcome: S(2), HouseholdId: L(3)),
            WorldEventKind.ServiceBegan => new(SubjectId: L(0), OtherId: L(1), HouseholdId: L(2)),
            WorldEventKind.ServiceEnded => new(SubjectId: L(0), HouseholdId: L(1), Outcome: S(3)),
            WorldEventKind.DowryPaid => new(SubjectId: L(0), OtherId: L(1), Amount: L(3)),
            WorldEventKind.RentUnpaid => new(HouseholdId: L(0), BuildingId: L(1), Amount: L(2)),
            WorldEventKind.Evicted => new(HouseholdId: L(0), BuildingId: L(1)),
            WorldEventKind.Trade => new(SubjectId: L(0), OtherId: L(1), WorkplaceId: L(2), Amount: L(4)),
            WorldEventKind.DesignPrototyped => new(SubjectId: L(0), DesignId: (int?)L(1)),
            // #196: a bancada (a célula vai na posição do evento)
            WorldEventKind.PrototypeStarted => new(SubjectId: L(0), CityId: S(1), Outcome: S(2)),
            WorldEventKind.PrototypeStalled => new(SubjectId: L(0), CityId: S(1), Outcome: S(2), Motive: S(5)),
            WorldEventKind.PrototypeResumed => new(SubjectId: L(0), CityId: S(1), Outcome: S(2)),
            WorldEventKind.PrototypeEnded => new(SubjectId: L(0), CityId: S(1), Outcome: S(5), DesignId: (int?)L(6)),
            WorldEventKind.PieceInvented => new(SubjectId: L(0), Outcome: S(2), Motive: S(3)), // #304
            WorldEventKind.PieceTrialFailed => new(SubjectId: L(0), Outcome: S(1), Motive: S(3)),
            WorldEventKind.PieceCopied => new(SubjectId: L(0), OtherId: L(1), Outcome: S(3)),
            // #187: o recado (a célula da casa que pede vai na posição do evento)
            WorldEventKind.HelpAsked => new(SubjectId: L(0), OtherId: L(1), CityId: S(2), Outcome: S(3), DesignId: L(6) is > 0 ? (int?)L(6) : null),
            WorldEventKind.HelpHeard => new(SubjectId: L(0), OtherId: L(1), Outcome: S(2), DesignId: L(3) is > 0 ? (int?)L(3) : null),
            WorldEventKind.DesignLearned => new(SubjectId: L(0), OtherId: L(1), DesignId: (int?)L(2)),
            WorldEventKind.DesignSold => new(SubjectId: L(0), OtherId: L(1), DesignId: (int?)L(2), Amount: L(3)),
            WorldEventKind.LeavingsLeft => new(LeavingId: L(0), SubjectId: L(1), HouseholdId: L(2), Amount: L(6)),
            WorldEventKind.LeavingsCollected => new(LeavingId: L(0), SubjectId: L(1), OtherId: L(2), Amount: L(3), Outcome: S(5)),
            WorldEventKind.WageChanged => new(WorkplaceId: L(0)), // #170
            WorldEventKind.Hired or WorldEventKind.Fired => new(SubjectId: L(0), WorkplaceId: L(1)),
            WorldEventKind.OutbreakStarted => new(SubjectId: L(1), CityId: S(2)),
            WorldEventKind.OutbreakEnded => new(CityId: S(1)),
            // #166: a doença não é gente: o nome vai no desfecho e quem adoeceu ou decidiu, como pessoa
            WorldEventKind.DiseaseEmerged => new(Outcome: S(1), Motive: OriginOf(S(2)), CityId: S(5)),
            WorldEventKind.DiseaseBecameEndemic or WorldEventKind.DiseaseExtinct => new(Outcome: S(1), Amount: L(2)),
            WorldEventKind.DiseaseIntroduced => new(Outcome: S(1), CityId: S(2)),
            WorldEventKind.HouseholdQuarantined => new(HouseholdId: L(0), SubjectId: L(1), OtherId: L(2)),
            WorldEventKind.ProfitDrawn or WorldEventKind.WorkplaceBankrupt => new(WorkplaceId: L(0), SubjectId: L(1), Amount: L(2)),
            WorldEventKind.VentureFounded => new(WorkplaceId: L(0), SubjectId: L(1)),
            WorldEventKind.HomeWaresBought => new(HouseholdId: L(0), WorkplaceId: L(1), Amount: L(4)), // #168
            WorldEventKind.CommonsShared => new(CityId: S(0), Amount: L(1)),
            WorldEventKind.CityTaxChanged => new(CityId: S(0), Amount: L(2), Outcome: S(5)), // #1426
            // AD-184: eventos de obra com o id da obra, a cidade e o que ela levanta (a célula vai na posição do evento)
            WorldEventKind.BuildWorkStarted or WorldEventKind.WorkStalled or WorldEventKind.WorkAbandoned or WorldEventKind.WorkMaterialShort
                => new(WorkId: L(0), CityId: S(1), Outcome: S(2)),
            // AD-194: o motivo do dia perdido (chuva, neve, gelo) e o da volta (tempo, material; vazio = a turma voltou)
            WorldEventKind.WorkWeatherLost => new(WorkId: L(0), CityId: S(1), Outcome: S(2), Motive: S(5)),
            WorldEventKind.WorkResumed => new(WorkId: L(0), CityId: S(1), Outcome: S(2), Motive: S(6)),
            // AD-194: carga chegou: quem a trouxe é o sujeito
            WorldEventKind.WorkMaterialArrived => new(WorkId: L(0), CityId: S(1), Outcome: S(2), SubjectId: L(7), Amount: L(6)),
            WorldEventKind.BuildWorkDone => new(WorkId: L(0), CityId: S(1), Outcome: S(2), BuildingId: L(5)),
            WorldEventKind.WellDried or WorldEventKind.WellRefilled or WorldEventKind.WellAbandoned
                => new(WellId: L(0), CityId: S(1), Outcome: S(2), Motive: S(5)), // #194
            WorldEventKind.PropertyTransferred => new(SubjectId: L(3), BuildingId: S(0) == "casa" ? L(1) : null, Outcome: S(4), Amount: L(5), CityId: S(6)), // #171
            WorldEventKind.HouseOccupied => new(BuildingId: L(0), HouseholdId: L(1), Outcome: S(3), Amount: L(4)),
            WorldEventKind.LandRentPaid => new(SubjectId: L(1), WorkplaceId: L(2), Outcome: S(5), Amount: L(3)),
            WorldEventKind.DebtJudged => new(SubjectId: L(1), Outcome: S(5), Amount: L(3)),
            // #186: a casa que atende gente de fora
            WorldEventKind.HouseOpened => new(SubjectId: L(2), BuildingId: L(0), HouseholdId: L(1), Outcome: S(6), Motive: S(5)),
            WorldEventKind.HouseClosed => new(BuildingId: L(0), HouseholdId: L(1), Outcome: S(4), Motive: S(2)),
            WorldEventKind.BedTaken => new(SubjectId: L(0), BuildingId: L(1), HouseholdId: L(2), Amount: L(3), Motive: S(4)),
            WorldEventKind.BedLeft => new(HouseholdId: L(0), BuildingId: L(1), Motive: S(2)),
            WorldEventKind.BuildingImproved => new(BuildingId: L(0), HouseholdId: L(1), Outcome: S(2), Amount: L(3), Motive: S(5)), // #218
            WorldEventKind.StreetWorkStarted or WorldEventKind.StreetWorkDone => new(WorkId: L(0), CityId: S(1), Outcome: evt.Payload.EndsWith("|ponte", StringComparison.Ordinal) ? "ponte" : "calcamento"),
            WorldEventKind.DayJobTaken or WorldEventKind.DayJobEnded => new(SubjectId: L(0), Outcome: S(1)), // #172
            WorldEventKind.LifeProposalMade or WorldEventKind.LifeProposalAnswered => new(SubjectId: L(0), Outcome: S(3)), // #955
            WorldEventKind.MovedForWork => new(SubjectId: L(0), Outcome: S(1)),
            // #204: a visita a outra cidade: quem foi, a cidade visitada, o que gastou lá e por que saiu (a célula vai na posição do evento)
            WorldEventKind.VisitorArrived => new(SubjectId: L(0), CityId: S(2)),
            WorldEventKind.VisitorLeft => new(SubjectId: L(0), CityId: S(2), Amount: L(7) + L(8), Outcome: S(9)),
            WorldEventKind.SiteWorkJoined or WorldEventKind.SiteWorkLeft => new(SubjectId: L(0), WorkId: L(1), Outcome: S(2)),
            // #210: o foco não é pessoa; o prédio (quando é um) e a causa
            WorldEventKind.FireStarted or WorldEventKind.FireSpread => new(BuildingId: S(3) == "building" ? L(4) : null, Motive: S(5)),
            WorldEventKind.FireOut => new(BuildingId: S(3) == "building" ? L(4) : null, Motive: S(5), Outcome: S(10)),
            WorldEventKind.BuildingWrecked => new(BuildingId: L(1), Motive: S(0)), // #739
            WorldEventKind.BuildingClosed => new(BuildingId: L(0), HouseholdId: L(4) is >= 0 and var family ? family : null), // #754
            WorldEventKind.BuildingBurned => new(BuildingId: L(0), HouseholdId: L(4) is >= 0 and var home ? home : null, WorkId: L(5) is >= 0 and var site ? site : null, Motive: S(6)),
            WorldEventKind.VehicleCrashed => new(SubjectId: L(0), OtherId: L(1) is >= 0 and var hit ? hit : null, BuildingId: S(4) == "building" ? L(5) : null, Motive: S(6), Outcome: S(9)), // #1433
            WorldEventKind.VehicleMended => new(HouseholdId: L(0)),
            WorldEventKind.NewsPublished => new(SubjectId: L(3) is >= 0 and var named ? named : null, OtherId: L(4) is >= 0 and var whom ? whom : null, CityId: S(9)), // #1566
            WorldEventKind.SecretBlackmailed => new(SubjectId: L(1), AuthorId: L(0), Outcome: S(3)),
            WorldEventKind.SecretSold => new(SubjectId: L(0), OtherId: L(1)), // #1566: a venda é às escondidas: de quem é o segredo não se diz
            _ => new(SubjectId: LivingWorld.Simulation.History.EventPeople.Of(evt, world) is [var first, ..] ? first.Value : null), // #969: o primeiro número nem sempre é de gente
        };
    }

    /// <summary>#166: a origem da doença nova, em palavras de tela.</summary>
    private static string? OriginOf(string? origin) => origin switch
    {
        nameof(LivingWorld.Domain.Health.DiseaseOrigin.Mutation) => "mudou de outra doença",
        nameof(LivingWorld.Domain.Health.DiseaseOrigin.Animal) => "veio de um bicho",
        nameof(LivingWorld.Domain.Health.DiseaseOrigin.Authored) => "veio de fora do mundo",
        _ => origin,
    };

    /// <summary>#166: o primeiro campo do evento é o id da doença; quem procura uma pessoa por ele acha outra pessoa qualquer.</summary>
    public static bool StartsWithDisease(WorldEventKind kind) => kind is WorldEventKind.OutbreakStarted or WorldEventKind.OutbreakEnded
        or WorldEventKind.DiseaseEmerged or WorldEventKind.DiseaseBecameEndemic or WorldEventKind.DiseaseExtinct or WorldEventKind.DiseaseIntroduced;

    /// <summary>Célula de um espólio a partir do evento (deixado traz x e y no payload; recolhido aponta para o espólio).</summary>
    public static CellCoord? LeavingCell(WorldState world, WorldEvent evt)
    {
        var f = evt.Payload.Split('|');
        if (evt.Kind == WorldEventKind.LeavingsLeft && f.Length > 5
            && int.TryParse(f[4], out int x) && int.TryParse(f[5], out int y))
            return new CellCoord(x, y);
        return null;
    }

    /// <summary>AD-184: célula da obra a partir do evento de obra (o payload traz x e y).</summary>
    public static CellCoord? WorkCell(WorldEvent evt)
    {
        var f = evt.Payload.Split('|');
        (int ix, int iy) = evt.Kind switch
        {
            WorldEventKind.BuildWorkStarted or WorldEventKind.BuildWorkDone or WorldEventKind.WorkStalled or WorldEventKind.WorkResumed
                or WorldEventKind.WorkAbandoned or WorldEventKind.WorkMaterialArrived or WorldEventKind.WorkWeatherLost
                or WorldEventKind.WorkMaterialShort or WorldEventKind.PrototypeStarted or WorldEventKind.PrototypeStalled
                or WorldEventKind.PrototypeResumed or WorldEventKind.PrototypeEnded
                or WorldEventKind.WellDried or WorldEventKind.WellRefilled or WorldEventKind.WellAbandoned
                or WorldEventKind.VisitorArrived or WorldEventKind.VisitorLeft => (3, 4),
            WorldEventKind.HelpAsked => (4, 5), // #187: a casa que pede
            WorldEventKind.BuildingWrecked => (2, 3), // #739
            WorldEventKind.FireStarted or WorldEventKind.FireSpread or WorldEventKind.FireOut or WorldEventKind.BuildingBurned or WorldEventKind.VehicleMended => (1, 2), // #210
            WorldEventKind.VehicleCrashed => (2, 3), // #1433
            WorldEventKind.NewsPublished => (5, 6), // #1566
            WorldEventKind.BuildingClosed => (2, 3), // #754
            WorldEventKind.StreetWorkStarted => (7, 8),
            WorldEventKind.StreetWorkDone => (6, 7),
            WorldEventKind.StrangerFell => (5, 6), // #697: onde caiu
            WorldEventKind.RelicFell => (2, 3),
            _ => (-1, -1),
        };
        return ix >= 0 && f.Length > iy && int.TryParse(f[ix], out int x) && int.TryParse(f[iy], out int y) ? new CellCoord(x, y) : null;
    }

    /// <summary>Onde o evento aconteceu, pelos envolvidos (AD-170): célula do espólio; senão a pessoa principal (sujeito, autor, vítima,
    /// outro) viva; senão a casa; senão o prédio; senão a oficina. Nulo quando nada disso existe mais.</summary>
    public static CellCoord? LocationOf(WorldState world, WorldEvent evt, EventInvolved involved)
    {
        if (LeavingCell(world, evt) is { } cell) return cell;
        if (WorkCell(evt) is { } site) return site; // AD-184: a obra
        // a pessoa do primeiro campo (critério antigo) continua mandando quando ela é um dos envolvidos
        if (!StartsWithDisease(evt.Kind) && evt.Kind != WorldEventKind.HouseholdQuarantined && long.TryParse(evt.Payload.Split('|')[0], out long first) && People(involved).Contains(first)
            && world.FindNpc(new NpcId(first)) is { } firstNpc)
            return firstNpc.CurrentLocation;
        foreach (var id in new[] { involved.SubjectId, involved.AuthorId, involved.VictimId, involved.OtherId })
            if (id is { } npcId && world.FindNpc(new NpcId(npcId)) is { } npc) return npc.CurrentLocation;
        if (involved.HouseholdId is { } home && world.FindHousehold(new HouseholdId(home)) is { } household) return household.Location;
        if (involved.WorkplaceId is { } shop && world.FindWorkplace(new WorkplaceId(shop)) is { } workplace) return workplace.Location;
        if (involved.BuildingId is { } b && world.FindBuilding(new BuildingId(b)) is { Position: { } position }) return position;
        if (StartsWithDisease(evt.Kind)) // a doença é da cidade que o evento diz; sem cidade, não tem lugar
            return Guid.TryParse(involved.CityId, out var at) ? world.FindCity(new CityId(at))?.Location : null;
        if (evt.Kind == WorldEventKind.LeavingsCollected && involved.LeavingId is { } leaving
            && world.Invention?.Leavings?.FirstOrDefault(l => l.Id == leaving) is { Id: > 0 } found)
            return new CellCoord(found.X, found.Y);
        return null;
    }

    /// <summary>Ids de pessoa que o evento cita (sujeito, outro, autor, vítima e relacionados).</summary>
    public static IEnumerable<long> People(EventInvolved involved)
    {
        if (involved.SubjectId is { } s) yield return s;
        if (involved.OtherId is { } o) yield return o;
        if (involved.AuthorId is { } a) yield return a;
        if (involved.VictimId is { } v) yield return v;
        if (involved.RelatedIds is { } related)
            foreach (var id in related) yield return id;
    }

    private static IReadOnlyList<long>? Ids(params long?[] ids)
    {
        var present = ids.Where(id => id is not null).Select(id => id!.Value).ToArray();
        return present.Length == 0 ? null : new ValueList<long>(present);
    }
}
