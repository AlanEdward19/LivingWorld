using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.History;

/// <summary>De quem um evento fala (#969): em que campos do payload (formato em <see cref="WorldEventKind"/>) há número de pessoa. Casa, oficina, obra,
/// doença, cidade, quantia e evento do céu numeram cada um na sua conta: lidos como pessoa, davam o fato a quem tivesse o mesmo
/// número. Todo tipo é declarado aqui; tipo novo sem linha reprova em <c>EventPeopleTests</c>.</summary>
public static class EventPeople
{
    private static readonly int[] None = [], First = [0], Second = [1], FirstTwo = [0, 1];

    /// <summary>Os campos com gente, na ordem em que entram no fato; nulo quando o tipo não foi declarado.</summary>
    internal static int[]? FieldsOf(WorldEventKind kind) => kind switch
    {
        WorldEventKind.Birth => [2, 0, 1],
        WorldEventKind.Marriage or WorldEventKind.CourtshipStarted or WorldEventKind.CourtshipSucceeded or WorldEventKind.StillBirth
            or WorldEventKind.Buried // #1461: o morto e quem o enterrou
            or WorldEventKind.BodyTaken // #1188: o morto e quem o levou
            or WorldEventKind.BodyThrown // #1191: quem foi derrubado e quem empurrou
            or WorldEventKind.StreakSeen // #1163: quem viu e quem corria
            or WorldEventKind.RunnerSeen // #1361: quem corria (-1 = ninguém soube) e quem viu
            or WorldEventKind.PassageWitnessed // #1166: quem reagiu e quem atravessa
            or WorldEventKind.GuardianActed // #1174: quem se procura e o agente
            or WorldEventKind.DeathNewsHeard // #144: quem soube e quem morreu
            or WorldEventKind.Pardoned // #165: o perdoado e quem julga
            or WorldEventKind.PrisonVisited // #1022: quem visita e quem está preso
            or WorldEventKind.UnwantedPregnancy or WorldEventKind.UnwantedChild // #164: a mãe e o autor; a criança e a mãe
            or WorldEventKind.PregnancyEnded or WorldEventKind.NewbornRefused // #1436: a mãe e o pai; a criança e a mãe
            or WorldEventKind.EngagementStrained // #1186: quem espera e quem não responde
            or WorldEventKind.ChildStranded or WorldEventKind.ChildFound // #201: a pequena e quem a levava, ou quem a achou
            or WorldEventKind.WinterGarmentMade // #189: quem fez e para quem
            or WorldEventKind.PowerTaught // #1444: quem aprendeu e quem ensinou
            or WorldEventKind.ServiceBegan or WorldEventKind.PowerSecretErased => FirstTwo, // #192: quem foi servir e o chefe da casa
        WorldEventKind.DowryPaid => [0, 1, 2], // #192: quem deu, o filho e com quem ele casou
        WorldEventKind.FledHome => [0, 1, 5], // #164: quem fugiu, de quem e quem o recebeu
        WorldEventKind.CourtshipRejected or WorldEventKind.CombatEncounterStarted
            or WorldEventKind.OrganizationLeaderChanged // #116: o novo líder e o antigo
            or WorldEventKind.IdeologyAdopted => [1, 2], // #61: quem aderiu e de quem a ouviu

        // o primeiro número é de outra coisa, e a pessoa vem depois
        WorldEventKind.OutbreakStarted // doença|paciente zero
            or WorldEventKind.ProfitDrawn or WorldEventKind.VentureFounded or WorldEventKind.WorkplaceBankrupt // oficina|dono
            or WorldEventKind.LoanRepaid or WorldEventKind.LoanDefaulted // empréstimo|tomador
            or WorldEventKind.LeavingsLeft or WorldEventKind.LeavingsCollected // espólio|morto ou quem recolheu
            or WorldEventKind.AnimalHunted // animal|caçador (#167)
            or WorldEventKind.OrganizationFounded or WorldEventKind.OrganizationJoined or WorldEventKind.OrganizationLeft // #116: organização|quem fundou, entrou ou saiu
            or WorldEventKind.IdeologyFounded => Second, // #61: ideologia|quem a fundou
        WorldEventKind.PropertyTransferred => [2, 3], // #171: bem|id|de quem|para quem (-1 = a comuna, que não é ninguém)
        WorldEventKind.HouseOccupied => [2], // prédio|família|dono
        WorldEventKind.LandRentPaid or WorldEventKind.DebtJudged => Second, // parcela|dono; empréstimo|tomador
        WorldEventKind.SettlementFounded => [2], // cidade|mãe|fundador
        WorldEventKind.HouseOpened => [2], // prédio|casa|quem atende
        WorldEventKind.LoanGranted or WorldEventKind.StructureDamaged or WorldEventKind.TradeEmerged => [3], // tomador; autor do dano; #96: quem primeiro viveu do ofício
        WorldEventKind.RiteSought or WorldEventKind.RiteHeld => [0, 1, 2], // #208: quem procura ou trata, o corpo, e quem trata ou chamou (-1 = ninguém)
        WorldEventKind.WorkMaterialArrived => [7], // quem trouxe a carga
        WorldEventKind.AuthoredImmigration => [2], // a lista de quem chegou
        WorldEventKind.DiseaseIntroduced => [3], // #166: doença|nome|cidade|quem adoeceu primeiro
        WorldEventKind.HouseholdQuarantined => [1, 2], // #166: casa|quem decidiu|doente

        // só a casa vem no evento: a gente é quem mora nela (ver OfHouse)
        WorldEventKind.RentUnpaid or WorldEventKind.Evicted or WorldEventKind.HouseAbandoned or WorldEventKind.HouseWentCold or WorldEventKind.BuildingBurned or WorldEventKind.BuildingClosed or WorldEventKind.VehicleMended => None,

        // ninguém: o número é de casa, oficina, obra, planta, livro, fato, relato, doença, cidade, encontro, quantia, vento ou evento do céu
        WorldEventKind.ResourceLost or WorldEventKind.Minted or WorldEventKind.Destroyed or WorldEventKind.FactRecorded
            or WorldEventKind.ReportConverted or WorldEventKind.BookLost or WorldEventKind.BookRediscovered
            or WorldEventKind.CompensatingCorrection or WorldEventKind.CityMerged or WorldEventKind.CombatRound
            or WorldEventKind.PlantMatured or WorldEventKind.TechnologyDiscovered or WorldEventKind.TechnologyAdopted
            or WorldEventKind.AuthoredWorkplaceFounded or WorldEventKind.OutbreakEnded or WorldEventKind.StreetWorkStarted
            or WorldEventKind.StreetWorkDone or WorldEventKind.BuildWorkStarted or WorldEventKind.BuildWorkDone or WorldEventKind.WorkStalled
            or WorldEventKind.WorkResumed or WorldEventKind.WorkAbandoned or WorldEventKind.WorkWeatherLost or WorldEventKind.WorkMaterialShort
            or WorldEventKind.SkySign or WorldEventKind.AsteroidImpact or WorldEventKind.HouseDestroyed or WorldEventKind.BuildingWrecked or WorldEventKind.GridFailure
            or WorldEventKind.WorldEnded or WorldEventKind.DistantWorldEnded or WorldEventKind.StrangerFell or WorldEventKind.StrangerLost
            or WorldEventKind.GranarySale // fazenda (#167)
            or WorldEventKind.FireStarted or WorldEventKind.FireSpread or WorldEventKind.FireOut // foco (#210)
            or WorldEventKind.RelicFell or WorldEventKind.WindStorm or WorldEventKind.GaleBegan or WorldEventKind.GaleWarning or WorldEventKind.GalePassed
            or WorldEventKind.DraftAnimalBorn or WorldEventKind.DraftAnimalDied or WorldEventKind.DraftAnimalSold // animal e casa (#179)
            or WorldEventKind.CultureEmerged // #115: povos e cidade
            or WorldEventKind.TradeForgotten // #96: o ofício que ninguém mais sabe
            or WorldEventKind.LineageSplit or WorldEventKind.IdeologyFaded // #61: a linhagem ou a ideologia, e a cidade
            or WorldEventKind.OrganizationDissolved // #116: a organização e a cidade
            or WorldEventKind.WellDried or WorldEventKind.WellRefilled or WorldEventKind.WellAbandoned // poço (#194)
            or WorldEventKind.HouseClosed or WorldEventKind.BedLeft or WorldEventKind.BuildingImproved // prédio e casa (#186, #218)
            or WorldEventKind.AuthoringCommandApplied or WorldEventKind.AuthoringCommandRejected
            or WorldEventKind.HomeWaresBought or WorldEventKind.CommonsShared or WorldEventKind.CityTaxChanged // #168, #1426
            or WorldEventKind.SonicBoom // #1361: o lugar; de quem foi, só sabe quem viu
            or WorldEventKind.PowerCupWon or WorldEventKind.PowerMatchPlayed or WorldEventKind.PowerSchoolFell // #1371: a escola e as casas
            or WorldEventKind.WageChanged => None, // #170
        WorldEventKind.DiseaseEmerged or WorldEventKind.DiseaseBecameEndemic or WorldEventKind.DiseaseExtinct => None, // #166: o número é da doença

        // o primeiro número é a pessoa de quem o evento fala
        WorldEventKind.Death or WorldEventKind.Starvation or WorldEventKind.Dehydration or WorldEventKind.Exhaustion or WorldEventKind.Disease
            or WorldEventKind.Accident or WorldEventKind.OldAge or WorldEventKind.MaternalDeath or WorldEventKind.Homicide
            or WorldEventKind.Executed or WorldEventKind.PresumedDead or WorldEventKind.Hired or WorldEventKind.Fired or WorldEventKind.WageUnpaid
            or WorldEventKind.ExtraordinaryUseAttempted or WorldEventKind.ExtraordinaryCostPaid or WorldEventKind.ExtraordinaryEffectApplied
            or WorldEventKind.ExtraordinaryUseFailed or WorldEventKind.ExtraordinaryAcquired or WorldEventKind.ExtraordinaryAcquisitionFailed
            or WorldEventKind.ExtraordinaryManifested or WorldEventKind.ExtraordinaryDormant or WorldEventKind.ExtraordinaryCulturalReaction
            or WorldEventKind.ExtraordinaryConstructCreated or WorldEventKind.ExtraordinaryConstructDamaged
            or WorldEventKind.ExtraordinaryConstructRemoved or WorldEventKind.ExtraordinaryRevoked or WorldEventKind.ExtraordinaryFailureApplied
            or WorldEventKind.CombatResolved or WorldEventKind.NpcInstantiated or WorldEventKind.IdentityChanged or WorldEventKind.PowerInherited
            or WorldEventKind.SnareSet // #1361: quem armou
            or WorldEventKind.SpellBackfired or WorldEventKind.PowerLessonHeld or WorldEventKind.PowerSecretBroken or WorldEventKind.PotionBrewed or WorldEventKind.PotionDrunk // #1371
            or WorldEventKind.PowerSchoolEntered or WorldEventKind.PowerExamHeld or WorldEventKind.PowerTrialHeld or WorldEventKind.PowerCircleJoined or WorldEventKind.PowerSchoolFounded
            or WorldEventKind.PowerInvoked or WorldEventKind.PossessionResisted or WorldEventKind.PossessionExpelled
            or WorldEventKind.PossessionSuspected or WorldEventKind.PossessionConcluded or WorldEventKind.PossessionConfronted
            or WorldEventKind.PowerFormChanged or WorldEventKind.PowerFormLearned or WorldEventKind.PowerMastered or WorldEventKind.AidGiven or WorldEventKind.Trade
            or WorldEventKind.EstateSettled or WorldEventKind.TheftDiscovered or WorldEventKind.TheftCommitted
            or WorldEventKind.CrimeReported or WorldEventKind.Verdict or WorldEventKind.Banished or WorldEventKind.InheritanceDisputed
            or WorldEventKind.PlayerIncarnated or WorldEventKind.PlayerDisappeared or WorldEventKind.SearchGaveUp
            or WorldEventKind.Returned or WorldEventKind.LearnedAlive or WorldEventKind.MilestoneRegressed or WorldEventKind.OrphanTakenIn
            or WorldEventKind.UnionEnded or WorldEventKind.AffairStarted or WorldEventKind.AffairDiscovered or WorldEventKind.UnwedPregnancy
            or WorldEventKind.VocationChosen or WorldEventKind.DesignPrototyped or WorldEventKind.PrototypeFailed or WorldEventKind.DesignLearned
            or WorldEventKind.DesignSold or WorldEventKind.PrototypeStarted or WorldEventKind.PrototypeStalled or WorldEventKind.PrototypeResumed
            or WorldEventKind.PieceInvented or WorldEventKind.PieceTrialFailed or WorldEventKind.PieceCopied
            or WorldEventKind.HelpAsked or WorldEventKind.HelpHeard
            or WorldEventKind.PrototypeEnded or WorldEventKind.Emigrated or WorldEventKind.SupportPaid or WorldEventKind.SiteWorkJoined
            or WorldEventKind.SiteWorkLeft or WorldEventKind.HouseSold or WorldEventKind.CharacterArrived
            or WorldEventKind.CharacterJoinedFamily or WorldEventKind.TravelerDeparted or WorldEventKind.TravelerArrived
            or WorldEventKind.CrossingWentWrong or WorldEventKind.PassageStage or WorldEventKind.PassageBroken or WorldEventKind.DeadReturned or WorldEventKind.EstateReclaimed or WorldEventKind.GhostNoticed
            or WorldEventKind.GhostDeparted or WorldEventKind.PastLifeRecalled
            or WorldEventKind.StrangerFound or WorldEventKind.StrangerRaised or WorldEventKind.RelicFound or WorldEventKind.RelicMade
            or WorldEventKind.PowerAwakened or WorldEventKind.PowerWeakened or WorldEventKind.GaleInjury or WorldEventKind.HuntingAccident or WorldEventKind.ServiceEnded
            or WorldEventKind.BedTaken // #186
            or WorldEventKind.VisitorArrived or WorldEventKind.VisitorLeft // #204
            or WorldEventKind.OfficeTaken or WorldEventKind.Arrested or WorldEventKind.Released or WorldEventKind.OutlawReturned or WorldEventKind.AsylumTaken // #165
            or WorldEventKind.IncursionStage or WorldEventKind.IncursionEnded or WorldEventKind.RefugeesArrived // #691: a testemunha que conta ("x" = ninguém viu), ou quem vem à frente
            or WorldEventKind.AspirationFormed or WorldEventKind.AspirationEnded // #148
            or WorldEventKind.CustomCalled // #149
            or WorldEventKind.RetiredFromWork or WorldEventKind.FlightFell // #178
            or WorldEventKind.DayJobTaken or WorldEventKind.DayJobEnded or WorldEventKind.MovedForWork // #172
            or WorldEventKind.LifeProposalMade or WorldEventKind.LifeProposalAnswered // #955
            or WorldEventKind.ThingNamed => First, // #61: quem deu o nome (-1 = ninguém em particular)
        WorldEventKind.FavorAsked or WorldEventKind.FavorAnswered or WorldEventKind.FavorEnded => FirstTwo, // #1444
        WorldEventKind.PowerCurseCaught => [0, 2], // #1371: quem pegou o mal e de quem
        WorldEventKind.NewsPublished => [3, 4], // #1566: só quem a matéria diz
        WorldEventKind.SecretBlackmailed or WorldEventKind.SecretSold => FirstTwo,
        WorldEventKind.VehicleCrashed => FirstTwo, // #1433: quem bateu e quem levou o prejuízo
        WorldEventKind.ElderTakenIn => FirstTwo, // #151: o velho e quem o acolheu
        WorldEventKind.Assault or WorldEventKind.DomesticViolence or WorldEventKind.Kidnapped or WorldEventKind.SexualAssault // #991: quem fez e quem sofreu
            or WorldEventKind.KidnappingEnded or WorldEventKind.ChildAbandoned or WorldEventKind.DisappearedFound => FirstTwo, // a vítima e quem a levou; quem deixou e a criança; quem sumiu e quem achou
        _ => null,
    };

    /// <summary>O evento fala de quem mora numa casa, e o payload só traz o número dela.</summary>
    internal static bool OfHouse(WorldEventKind kind) => HouseFieldOf(kind) >= 0;

    /// <summary>O campo com o número da casa; -1 = o evento não fala de quem mora numa.</summary>
    private static int HouseFieldOf(WorldEventKind kind) => kind switch
    {
        WorldEventKind.Evicted or WorldEventKind.RentUnpaid or WorldEventKind.HouseAbandoned or WorldEventKind.HouseWentCold or WorldEventKind.VehicleMended => 0,
        WorldEventKind.BuildingClosed => 4, // #754: prédio|cidade|x|y|casa
        WorldEventKind.BuildingBurned => 4, // #210: prédio|x|y|foco|casa
        _ => -1,
    };

    /// <summary>O campo com a cidade onde aconteceu, nos eventos que não começam por uma pessoa (#970); -1 = o payload não diz.</summary>
    private static int CityFieldOf(WorldEventKind kind) => kind switch
    {
        WorldEventKind.SettlementFounded or WorldEventKind.TechnologyDiscovered or WorldEventKind.TechnologyAdopted
            or WorldEventKind.CommonsShared or WorldEventKind.CityTaxChanged => 0,
        WorldEventKind.OutbreakEnded or WorldEventKind.StructureDamaged or WorldEventKind.BuildingClosed or WorldEventKind.AuthoredImmigration
            or WorldEventKind.AuthoredWorkplaceFounded or WorldEventKind.StreetWorkStarted or WorldEventKind.StreetWorkDone
            or WorldEventKind.BuildWorkStarted or WorldEventKind.BuildWorkDone or WorldEventKind.WorkStalled or WorldEventKind.WorkResumed
            or WorldEventKind.WorkAbandoned or WorldEventKind.WorkMaterialArrived or WorldEventKind.WorkWeatherLost
            or WorldEventKind.WorkMaterialShort or WorldEventKind.CultureEmerged or WorldEventKind.IdeologyFaded
            or WorldEventKind.WellDried or WorldEventKind.WellRefilled or WorldEventKind.WellAbandoned => 1,
        WorldEventKind.OutbreakStarted or WorldEventKind.HouseDestroyed or WorldEventKind.DiseaseIntroduced or WorldEventKind.OrganizationDissolved
            or WorldEventKind.TradeEmerged or WorldEventKind.TradeForgotten or WorldEventKind.LineageSplit or WorldEventKind.IdeologyFounded => 2,
        WorldEventKind.DiseaseEmerged => 5,
        WorldEventKind.DraftAnimalBorn or WorldEventKind.DraftAnimalDied or WorldEventKind.OrganizationFounded => 3,
        WorldEventKind.PropertyTransferred => 6, // #171
        _ => -1,
    };

    /// <summary>A cidade que o próprio evento diz; nulo quando ele não diz (vale então a de quem o viveu).</summary>
    public static CityId? CityOf(WorldEvent evt)
    {
        int field = CityFieldOf(evt.Kind);
        if (field < 0 || SignificanceCalculator.IsOfNature(evt.SourceSystem)) return null;
        var parts = evt.Payload.Split('|');
        return field < parts.Length && Guid.TryParse(parts[field], out var city) ? new CityId(city) : null;
    }

    /// <summary>O evento é do mundo inteiro (veio do céu) ou de um povo inteiro (#115): pesa por si, sem ninguém em particular.</summary>
    internal static bool OfEveryone(WorldEventKind kind) => kind is WorldEventKind.SkySign or WorldEventKind.AsteroidImpact
        or WorldEventKind.GridFailure or WorldEventKind.WorldEnded or WorldEventKind.DistantWorldEnded or WorldEventKind.CultureEmerged;

    /// <summary>As pessoas de quem o evento fala; vazio para o que é de bicho, planta (#898) ou coisa.</summary>
    public static IReadOnlyList<NpcId> Of(WorldEvent evt, WorldState world)
    {
        if (SignificanceCalculator.IsOfNature(evt.SourceSystem) || string.IsNullOrWhiteSpace(evt.Payload)) return [];
        if (OfHouse(evt.Kind))
            return NumberAt(evt.Payload, HouseFieldOf(evt.Kind)) is { } house && world.FindHousehold(new HouseholdId(house)) is { } household ? [.. household.Members] : [];
        if (FieldsOf(evt.Kind) is not { Length: > 0 } fields) return [];

        var parts = evt.Payload.Split('|');
        var people = new List<NpcId>(fields.Length);
        int firstPerson = evt.Kind == WorldEventKind.StructureDamaged ? 1 : 0; // -1 = ninguém; no dano a prédio, 0 também (o vento). Nos outros, 0 é a primeira pessoa do mundo
        foreach (int field in fields)
        {
            if (field >= parts.Length) continue;
            foreach (string part in parts[field].Split(','))
                if (long.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out long id) && id >= firstPerson) people.Add(new NpcId(id));
        }
        if (evt.Kind == WorldEventKind.SexualAssault) people.RemoveAll(id => id != people[0] && !(world.FindNpc(id)?.AgeYears(world.CurrentDate) >= 18)); // nunca se registra uma vítima menor de idade
        return people;
    }

    private static long? NumberAt(string payload, int field) =>
        payload.Split('|') is var parts && field < parts.Length && long.TryParse(parts[field], NumberStyles.Integer, CultureInfo.InvariantCulture, out long id) ? id : null;
}
