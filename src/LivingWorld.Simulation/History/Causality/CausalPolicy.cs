using System.Collections.Frozen;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.History.Causality;

/// <summary>Papel causal de um <see cref="WorldEventKind"/> (AD-121, issue #113).</summary>
public enum CausalRole
{
    /// <summary>Pode abrir uma cadeia: nascimento natural, comando de autoria, acidente, contabilidade.</summary>
    Root,

    /// <summary>Transforma o mundo: precisa de <see cref="WorldEvent.CauseEventId"/> (o evento registrado
    /// mais próximo que tornou a transição possível) e de <c>SourceSystem</c> real.</summary>
    Transformation,
}

/// <summary>Tabela única, no código, de qual kind é transformação e qual é raiz. Todo kind novo
/// do enum entra numa das duas listas — o teste reprova se faltar. Esta classe só classifica:
/// não muda estado do mundo nem emite evento.</summary>
public static class CausalPolicy
{
    private static readonly WorldEventKind[] Transformations =
    [
        // Mortes e perdas de vida
        WorldEventKind.Death, WorldEventKind.Starvation, WorldEventKind.Dehydration,
        WorldEventKind.Exhaustion, WorldEventKind.Disease, WorldEventKind.MaternalDeath,
        WorldEventKind.Accident, WorldEventKind.OldAge, WorldEventKind.PresumedDead, // AD-196: a declaração vem do sumiço
        // Trabalho, renda e moradia
        WorldEventKind.Hired, WorldEventKind.Fired, WorldEventKind.WageUnpaid, WorldEventKind.WageChanged,
        WorldEventKind.RentUnpaid, WorldEventKind.Evicted, WorldEventKind.EstateSettled, WorldEventKind.Emigrated,
        WorldEventKind.AidGiven, WorldEventKind.TheftDiscovered,
        WorldEventKind.OrganizationLeaderChanged, WorldEventKind.OrganizationDissolved, // #116: a saída de alguém
        // Crédito (AD-155): a quitação, o calote e a falência vêm de um empréstimo ou de uma folha que não fechou
        WorldEventKind.LoanRepaid, WorldEventKind.LoanDefaulted, WorldEventKind.WorkplaceBankrupt,
        // Crime e justiça (AD-150)
        WorldEventKind.TheftCommitted, WorldEventKind.Assault, WorldEventKind.Homicide, WorldEventKind.CrimeReported,
        WorldEventKind.Verdict, WorldEventKind.Executed, WorldEventKind.Banished, WorldEventKind.InheritanceDisputed,
        WorldEventKind.DomesticViolence, WorldEventKind.Kidnapped, WorldEventKind.KidnappingEnded, WorldEventKind.SexualAssault,
        WorldEventKind.Arrested, WorldEventKind.Released, WorldEventKind.Pardoned, WorldEventKind.OutlawReturned, WorldEventKind.AsylumTaken, WorldEventKind.PrisonVisited, // #165, #1022
        WorldEventKind.FledHome, WorldEventKind.UnwantedPregnancy, WorldEventKind.UnwantedChild, // #164
        WorldEventKind.PregnancyEnded, WorldEventKind.NewbornRefused, // #1436
        // Família
        WorldEventKind.CourtshipSucceeded, WorldEventKind.Marriage, WorldEventKind.OrphanTakenIn, WorldEventKind.ChildFound, // #201
        WorldEventKind.ElderTakenIn, WorldEventKind.RetiredFromWork, // #151: vêm da queda da capacidade
        WorldEventKind.PowerInherited, WorldEventKind.MilestoneRegressed,
        WorldEventKind.UnionEnded, WorldEventKind.AffairDiscovered, WorldEventKind.SupportPaid,
        WorldEventKind.ServiceEnded, WorldEventKind.DowryPaid, // #192: o fim vem do contrato; o dote, do casamento combinado
        // Cidade, saúde e tecnologia
        WorldEventKind.SettlementFounded, WorldEventKind.CityMerged, WorldEventKind.OutbreakStarted,
        WorldEventKind.OutbreakEnded,
        WorldEventKind.DiseaseBecameEndemic, WorldEventKind.DiseaseExtinct, WorldEventKind.HouseholdQuarantined, // #166
        WorldEventKind.TechnologyDiscovered, WorldEventKind.TechnologyAdopted,
        WorldEventKind.StreetWorkDone, // AD-176: causa = a obra aberta
        WorldEventKind.BuildWorkDone, WorldEventKind.WorkStalled, WorldEventKind.WorkResumed, WorldEventKind.WorkAbandoned, // AD-184: causa = a obra aberta
        WorldEventKind.WorkMaterialArrived, WorldEventKind.WorkWeatherLost, WorldEventKind.WorkMaterialShort, // AD-194: idem
        WorldEventKind.WellDried, WorldEventKind.WellRefilled, WorldEventKind.WellAbandoned, // #194: causa = a obra que o ergueu
        WorldEventKind.HouseOpened, WorldEventKind.HouseClosed, WorldEventKind.BedTaken, WorldEventKind.BedLeft, // #186: a obra que abriu a casa; daí em diante, a abertura
        WorldEventKind.BuildingImproved, // #218: a obra que a fez
        WorldEventKind.DesignPrototyped, WorldEventKind.PrototypeFailed, WorldEventKind.DesignLearned, WorldEventKind.FlightFell,
        WorldEventKind.PrototypeStalled, WorldEventKind.PrototypeResumed, WorldEventKind.PrototypeEnded, // #196: causa = o protótipo aberto
        WorldEventKind.HelpHeard, // #187: causa = o pedido que saiu
        // AD-168: o espólio no chão vem da morte de quem o levava
        WorldEventKind.LeavingsLeft,
        // Extraordinário e combate (cadeia pela invocação)
        WorldEventKind.ExtraordinaryCostPaid, WorldEventKind.ExtraordinaryEffectApplied,
        WorldEventKind.ExtraordinaryUseFailed, WorldEventKind.ExtraordinaryFailureApplied,
        WorldEventKind.ExtraordinaryManifested, WorldEventKind.ExtraordinaryDormant,
        WorldEventKind.ExtraordinaryCulturalReaction, WorldEventKind.ExtraordinaryConstructCreated,
        WorldEventKind.ExtraordinaryConstructDamaged, WorldEventKind.ExtraordinaryConstructRemoved,
        WorldEventKind.CombatRound, WorldEventKind.CombatResolved, WorldEventKind.NpcInstantiated,
        WorldEventKind.IdentityChanged, WorldEventKind.PossessionResisted, WorldEventKind.PowerInvoked,
        WorldEventKind.PowerFormChanged, WorldEventKind.PowerFormLearned, // ADR-0073: troca, perda e aprendizado de forma
        WorldEventKind.StructureDamaged, // ADR-0073: o prédio atingido abre a obra de reparo
        // Jogador e histórico (derivados de um evento anterior)
        WorldEventKind.DisappearedFound, WorldEventKind.SearchGaveUp, WorldEventKind.FactRecorded,
        // #217: vêm do poder invocado, da morte de quem assombra ou de quem renasceu
        WorldEventKind.DeadReturned, WorldEventKind.EstateReclaimed, WorldEventKind.GhostNoticed, WorldEventKind.HouseAbandoned,
        WorldEventKind.GhostDeparted, WorldEventKind.PastLifeRecalled,
        WorldEventKind.DeathNewsHeard, // #144: vem da morte (ver, ouvir ou procurar)
        WorldEventKind.FireSpread, WorldEventKind.FireOut, WorldEventKind.BuildingBurned, // #210: vêm do foco
        WorldEventKind.BuildingClosed, // #754: vem do dano
        WorldEventKind.LearnedAlive, // #63 (AD-366): vem da volta (ver ou ouvir de quem viu)
        WorldEventKind.ReportConverted, WorldEventKind.CompensatingCorrection,
        WorldEventKind.BookRediscovered,
        WorldEventKind.HouseDestroyed, WorldEventKind.BuildingWrecked, // #688, #739: vem do impacto
        WorldEventKind.AspirationEnded, // #148: vem de quando ela passou a querer
        WorldEventKind.CustomCalled, // #149: vem do casamento, da morte ou do nascimento
        WorldEventKind.StrangerFound, WorldEventKind.StrangerRaised, WorldEventKind.StrangerLost, WorldEventKind.RelicFound, // #697: cada elo vem do anterior
        WorldEventKind.IdeologyFounded, WorldEventKind.IdeologyAdopted, WorldEventKind.IdeologyFaded, // #61: do que marcou a cidade; da fundação
        WorldEventKind.CultureEmerged, // #115: vem do que mais marcou a cidade desde que ela tem aquele povo
        WorldEventKind.VisitorLeft, // #204: causa = a chegada
    ];

    private static readonly WorldEventKind[] Roots =
    [
        WorldEventKind.FireStarted, // #210: acidente, raio ou mão de alguém (outra causa o motor liga por causeEventId)
        WorldEventKind.SkySign, WorldEventKind.AsteroidImpact, WorldEventKind.GridFailure, WorldEventKind.WorldEnded, WorldEventKind.DistantWorldEnded, // #688: vem do céu
        WorldEventKind.StrangerFell, // #697: vem do fim de um mundo, que quem partiu no primeiro aviso ainda não viu
        WorldEventKind.WindStorm, WorldEventKind.GaleBegan, WorldEventKind.GaleInjury, WorldEventKind.GaleWarning, WorldEventKind.GalePassed, // #317: vem do tempo
        WorldEventKind.StreakSeen, WorldEventKind.RunnerSeen, WorldEventKind.SonicBoom, WorldEventKind.SnareSet, WorldEventKind.SpellBackfired, WorldEventKind.PowerLessonHeld, WorldEventKind.PowerSecretBroken, WorldEventKind.PowerSecretErased, WorldEventKind.PotionBrewed, WorldEventKind.PotionDrunk,
        WorldEventKind.PowerSchoolEntered, WorldEventKind.PowerExamHeld, WorldEventKind.PowerTrialHeld, WorldEventKind.PowerCircleJoined, WorldEventKind.PowerCupWon, WorldEventKind.PowerMatchPlayed, WorldEventKind.PowerSchoolFounded, WorldEventKind.PowerSchoolFell, WorldEventKind.PowerCurseCaught, // #1371 e #1163: correr não é ato que se registre
        WorldEventKind.Buried, // #1461: vem da morte, que já tem o próprio evento
        WorldEventKind.BodyTaken, // #1188: vem da morte, que já tem o próprio evento
        WorldEventKind.BodyThrown, // #1191: o vento derruba sem ninguém ter feito nada; o golpe já tem o próprio evento
        WorldEventKind.Birth, WorldEventKind.StillBirth, WorldEventKind.PlantMatured,
        WorldEventKind.VisitorArrived, // #204: a pessoa decidiu ir
        WorldEventKind.CourtshipStarted, WorldEventKind.CourtshipRejected,
        WorldEventKind.DiseaseEmerged, WorldEventKind.DiseaseIntroduced, // #166: a mudança sorteada e a mão de quem solta
        WorldEventKind.AffairStarted, WorldEventKind.VocationChosen, WorldEventKind.UnwedPregnancy,
        WorldEventKind.EngagementStrained, // #1186: a paciência de quem espera
        WorldEventKind.ChildStranded, // #201: da morte de quem a levava, ou de se separarem
        WorldEventKind.ServiceBegan, // #192: a decisão do jovem de servir em outra casa
        WorldEventKind.AnimalHunted, WorldEventKind.HuntingAccident, WorldEventKind.VehicleCrashed, WorldEventKind.VehicleMended, WorldEventKind.NewsPublished, WorldEventKind.SecretBlackmailed, WorldEventKind.SecretSold, WorldEventKind.GranarySale, // #167: vêm do estado da casa e da mata
        WorldEventKind.ResourceLost, WorldEventKind.Minted, WorldEventKind.Destroyed,
        WorldEventKind.Trade, WorldEventKind.BookLost, WorldEventKind.DesignSold, WorldEventKind.ProfitDrawn, WorldEventKind.VentureFounded,
        WorldEventKind.HouseWentCold, WorldEventKind.WinterGarmentMade, // #189: vêm do estado da casa, não de um evento
        WorldEventKind.DraftAnimalBorn, WorldEventKind.DraftAnimalDied, WorldEventKind.DraftAnimalSold, // #179: o rebanho é da natureza e da venda
        WorldEventKind.HomeWaresBought, WorldEventKind.CommonsShared, WorldEventKind.CityTaxChanged, // #168: compra da casa e partilha do cofre (rotina de moeda)
        WorldEventKind.LeavingsCollected, // AD-168: recolher o espólio é contabilidade, como a venda
        WorldEventKind.LoanGranted,
        WorldEventKind.OfficeTaken, // #165: a escolha de quem julga e o contrato da guarda não vêm de um evento anterior
        WorldEventKind.OrganizationFounded, WorldEventKind.OrganizationJoined, WorldEventKind.OrganizationLeft, // #116: a vontade de quem funda, entra e muda de vida
        WorldEventKind.PropertyTransferred, WorldEventKind.HouseOccupied, WorldEventKind.LandRentPaid, WorldEventKind.DebtJudged, // #171

        WorldEventKind.TradeEmerged, WorldEventKind.TradeForgotten, WorldEventKind.ThingNamed, WorldEventKind.LineageSplit, // #96, #61: vem de anos de prática (estado), não de um evento
        WorldEventKind.StreetWorkStarted, // AD-176: decisão de calçar (quem paga decide pelo uso do trecho)
        WorldEventKind.DayJobTaken, WorldEventKind.DayJobEnded, WorldEventKind.MovedForWork, // #172
        WorldEventKind.SiteWorkJoined, WorldEventKind.SiteWorkLeft, // AD-179: a decisão do diarista (entrar ou sair da obra)
        WorldEventKind.PieceInvented, WorldEventKind.PieceTrialFailed, WorldEventKind.PieceCopied, // #304: a falta que a pessoa sente
        WorldEventKind.HelpAsked, // #187: a necessidade da casa
        WorldEventKind.BuildWorkStarted, // AD-184: a decisão de quem encomenda (casa, oficina, a cidade)
        WorldEventKind.PrototypeStarted, // #196: a decisão de quem inventa
        WorldEventKind.ExtraordinaryUseAttempted, WorldEventKind.ExtraordinaryAcquired,
        WorldEventKind.ExtraordinaryAcquisitionFailed, WorldEventKind.ExtraordinaryRevoked,
        WorldEventKind.RelicFell, WorldEventKind.RelicMade, WorldEventKind.PowerAwakened, WorldEventKind.PowerWeakened, WorldEventKind.PowerMastered, WorldEventKind.PowerTaught, // #697: a pedra vem do céu; o esforço, o que já emanava aqui e o objeto que começou no mundo não têm evento de antes
        WorldEventKind.CombatEncounterStarted,
        // Autoria e jogador: comando externo ao mundo
        WorldEventKind.AuthoringCommandApplied, WorldEventKind.AuthoringCommandRejected,
        WorldEventKind.AuthoredImmigration, WorldEventKind.AuthoredWorkplaceFounded,
        WorldEventKind.PlayerIncarnated, WorldEventKind.PlayerDisappeared,
        WorldEventKind.CharacterArrived, WorldEventKind.CharacterJoinedFamily, // AD-197t: o criador de personagem é comando externo
        WorldEventKind.Returned, // AD-196: a volta é decisão de quem conduz (o jogador ou o motor que o reassume)
        WorldEventKind.TravelerDeparted, WorldEventKind.TravelerArrived, WorldEventKind.CrossingWentWrong, WorldEventKind.GuardianActed, WorldEventKind.PassageStage, WorldEventKind.PassageBroken, WorldEventKind.PassageWitnessed, // #1166; #690: a causa está em outro universo (ou em quem conduz)
        WorldEventKind.IncursionStage, WorldEventKind.IncursionEnded, WorldEventKind.RefugeesArrived, // #691: a causa está no registro do multiverso
        WorldEventKind.PossessionExpelled, WorldEventKind.PossessionSuspected, WorldEventKind.PossessionConcluded, // AD-197f: a conduta e a vontade
        WorldEventKind.PossessionConfronted,
        WorldEventKind.LifeProposalMade, WorldEventKind.LifeProposalAnswered, // #955: a pergunta a quem conduz e a resposta dele
        WorldEventKind.FavorAsked, WorldEventKind.FavorAnswered, WorldEventKind.FavorEnded, // #1444: a causa é a necessidade, que está no estado de quem pede
        WorldEventKind.RiteSought, WorldEventKind.RiteHeld, // #208: decisão de quem crê
        WorldEventKind.AspirationFormed, // #148: o que ela quer sai do estado dela
        WorldEventKind.HouseSold, WorldEventKind.ChildAbandoned, // AD-197d: ordem de quem conduz o corpo
    ];

    private static readonly FrozenDictionary<WorldEventKind, CausalRole> Roles = Build();

    public static IReadOnlyCollection<WorldEventKind> TransformationKinds => Transformations;

    public static IReadOnlyCollection<WorldEventKind> RootKinds => Roots;

    /// <summary>Papel do kind, ou <c>null</c> se ninguém o classificou (o teste de cobertura reprova).</summary>
    public static CausalRole? RoleOf(WorldEventKind kind) =>
        Roles.TryGetValue(kind, out var role) ? role : null;

    public static bool IsTransformation(WorldEventKind kind) =>
        Roles.TryGetValue(kind, out var role) && role == CausalRole.Transformation;

    private static FrozenDictionary<WorldEventKind, CausalRole> Build()
    {
        var map = new Dictionary<WorldEventKind, CausalRole>();
        foreach (var kind in Transformations) map.Add(kind, CausalRole.Transformation);
        foreach (var kind in Roots) map.Add(kind, CausalRole.Root); // duplicata aqui lança: um kind, um papel
        return map.ToFrozenDictionary();
    }
}
