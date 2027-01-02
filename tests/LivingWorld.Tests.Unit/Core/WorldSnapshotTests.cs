using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Fauna;
using LivingWorld.Domain.Flora;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.History;
using LivingWorld.Domain.History.Distortion;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Population;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Core;

public class WorldSnapshotTests
{
    // Fase 5 (T12): EconomyRules/EconomyCatalog/Workplaces não podem ficar vazios na fixture —
    // mesmo motivo do RngStream/PendingEvent forçados abaixo, e do resto do arquivo: uma coleção
    // vazia não tem folha primitiva pro mutador genérico de teste perturbar.
    // Enabled falso de propósito: ligar a economia nesta fixture genérica (sem estoque de
    // Household, sem ProductionSystem cablado ainda) faz Eat nunca restaurar e mata a população
    // inteira em ~50h (HungerDecayPerHour=2.0) — Households acaba vazio, quebra este e outros
    // testes deste arquivo. As demais fases da economia (T14-T22) usam suas próprias fixtures
    // pequenas, isoladas; esta aqui só precisa dos campos [Canonical] não-vazios.
    private static readonly EconomyRules SampleEconomyRules = EconomyRules.Create(
        enabled: false, foodResourceId: 1, waterResourceId: 2,
        capacityByResourceLocation: new Dictionary<(int, int), long> { [(1, 1)] = 100 },
        spoilagePerDayByResource: new Dictionary<int, double> { [1] = 0.1 },
        wageByProfession: new Dictionary<int, long> { [1] = 10 },
        priceFloor: new Dictionary<int, long> { [1] = 1 },
        priceCeiling: new Dictionary<int, long> { [1] = 100 },
        priceSensitivity: 0.5,
        demandBaselinePerNpc: new Dictionary<int, double> { [1] = 1.0 }).Value!;

    private static readonly EconomyCatalog SampleEconomyCatalog = new(
        new Dictionary<int, ProductionRecipe>
        {
            [1] = ProductionRecipe.Create(new Dictionary<int, long>(), new Dictionary<int, long> { [1] = 1 }, null, 1).Value!,
        },
        [1],
        new Dictionary<int, int> { [1] = 1 });

    // Fase 8 (T9): world.CityCatalog precisa de ao menos 1 receita não-vazia — mesmo motivo de
    // SampleEconomyCatalog acima (CityCatalog.Empty não tem folha primitiva pro mutador genérico
    // perturbar, o que faria o teste de mutação de campo canônico falhar silenciosamente).
    private static readonly CityCatalog SampleCityCatalog = new(
        new Dictionary<int, BuildingRecipe>
        {
            [1] = BuildingRecipe.Create(new Dictionary<ResourceType, long> { [new ResourceType(1)] = 10 }, ticksToBuild: 5, housingCapacityProvided: 4).Value!,
        });

    private static readonly ExtraordinaryScenarioData SampleExtraordinary = new(true,
    [
        new PowerDescriptor(
            "sample-power", "sample-source", ["movement:trail"], "Conditional", [], "Guaranteed",
            [], [], [], [], new ExtraordinaryAppearanceDescriptor(1.2, "pallor", "mist"),
            new NeedSubstitutionDescriptor("hunger", new ResourceType(1), 1), 0, "world:is-night"),
    ]);

    private static readonly IReadOnlyList<ExtraordinaryCarrierState> SampleExtraordinaryCarriers =
    [
        new(
            new NpcId(1), ["sample-power"], true, "night-active",
            new ExtraordinaryAppearanceState(1.2, "pallor", "mist"),
            new NeedSubstitutionDescriptor("hunger", new ResourceType(1), 1), 0),
    ];

    private static readonly IReadOnlyList<ExtraordinaryConstruct> SampleExtraordinaryConstructs =
    [
        new(
            0, new NpcId(1), "sample-power", 1, ScenarioRunner.DefaultVillageLocation,
            [ScenarioRunner.DefaultVillageLocation], 10, 10, 0, 10_000, "sample-aura"),
    ];

    private static WorldState BuiltWorld()
    {
        var world = new WorldState(
            ScenarioRunner.DefaultCalendar, 42, ScenarioRunner.InitialMap(42, ScenarioRunner.DefaultInitialPopulation), ScenarioRunner.DefaultPopulationCatalog,
            ScenarioRunner.DefaultPopulationRules, ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog,
            ScenarioRunner.DefaultLifeStageRules, economyRules: SampleEconomyRules, economyCatalog: SampleEconomyCatalog,
            cityCatalog: SampleCityCatalog, appearanceRules: new LivingWorld.Domain.Population.AppearanceRules(0.6),
            objectCatalog: LivingWorld.Tests.Unit.Objects.ObjectCatalogTests.SampleCatalog(),
            resourceCatalog: new ResourceCatalog(new Dictionary<int, ResourceSpec>
            {
                [1] = ResourceSpec.Create(1, PreparationState.Raw, edible: false).Value!,
            }),
            processRecipes:
            [
                ProcessRecipe.Create(ProcessKind.Cook, new Dictionary<int, long> { [1] = 1 }, 3, 1, 1, 2).Value!,
            ],
            extraordinary: SampleExtraordinary,
            extraordinaryCarriers: SampleExtraordinaryCarriers,
            extraordinaryConstructs: SampleExtraordinaryConstructs,
            nextExtraordinaryConstructId: 1,
            animalSpeciesRules: ScenarioRunner.DefaultAnimalSpeciesRules,
            plantSpeciesRules: ScenarioRunner.DefaultPlantSpeciesRules,
            biomeSeasonTemperatureRules: ScenarioRunner.DefaultBiomeSeasonTemperatureRules,
            climateRules: LivingWorld.Domain.Climate.ClimateRules.Default); // AD-180: o tempo do dia entra no snapshot
        PopulationSeeder.SeedInitial(world, ScenarioRunner.DefaultInitialPopulation, ScenarioRunner.DefaultCulture, ScenarioRunner.DefaultVillageLocation);
        world.AddWorkplace(new Workplace(
            world.NextWorkplaceIdAndAdvance(), new LocationType(1), ScenarioRunner.DefaultVillageLocation, maxVacancies: 1,
            employees: [], stock: new Dictionary<ResourceType, long> { [new ResourceType(1)] = 5 }, treasury: new Money(10),
            prices: new Dictionary<ResourceType, long> { [new ResourceType(1)] = 2 }));
        // trade-ledger: livro vazio não tem folha primitiva pro mutador genérico perturbar.
        world.RecordTrade(world.Workplaces[0].Id, new ResourceType(1), day: 3, quantity: 2, value: 4);
        // Fase 8 (T5): força ao menos uma City/Building não-vazia — mesmo motivo do Workplace
        // acima (coleção vazia não tem folha primitiva pro mutador genérico perturbar).
        var city = world.ActiveCities().Single();
        world.AddBuilding(new Building(world.NextBuildingIdAndAdvance(), city.Id, buildingTypeId: 1, completedAtTick: 0));
        // AD-141: invenção ligada com um design e quem o sabe, para o mutador ter folha em Invention e InventionRules.
        var invention = new LivingWorld.Simulation.Invention.InventionLedger();
        var piece = LivingWorld.Simulation.Invention.DesignSearch.NaturalPiece(LivingWorld.Domain.Invention.InventionRules.Default.Materials[0]);
        var design = LivingWorld.Domain.Invention.Design.Create([piece], world.Npcs[0].Id.Value, 1, 0, 0, LivingWorld.Domain.Invention.DesignOrigin.Invented);
        invention.Designs.Add(design);
        invention.Known.Add(new LivingWorld.Domain.Invention.KnownDesign(world.Npcs[0].Id.Value, design.Id, 1000, LivingWorld.Domain.Invention.DesignOrigin.Invented, 1));
        // AD-147: o que alguém leva, o problema de carregar e um design de carregar, para o mutador ter folha nas listas novas.
        invention.Carried.Add(new LivingWorld.Domain.Invention.CarriedLoad(world.Npcs[0].Id.Value, 2, 1));
        invention.CarryMinds.Add(new LivingWorld.Simulation.Invention.InventionMind(world.Npcs[0].Id.Value, 100, 0, 0, 0,
            LivingWorld.Domain.Invention.FailureMode.None, null, 0, NeedMl: 2000));
        invention.CarryDesigns.Add(design.Id);
        world.UseInvention(LivingWorld.Domain.Invention.InventionRules.Default, invention);
        // AD-142: cérebro ligado (experimento), para o mutador ter folha em BrainRules.
        world.UseBrain(LivingWorld.Domain.Cognition.BrainRules.Default);
        world.UsePlayers(LivingWorld.Domain.Population.PlayerRules.Default with { Abandonment = LivingWorld.Domain.Population.AbandonmentPolicy.DeclareDead }); // AD-196: regra padrão some do snapshot
        world.RestoreTrades(new([new(9, 21, new([0, 1], 0.5))], [new(21, false, 1.5, [0, 7])]), new() { MinMonths = 7 }, // #96: sem ofício próprio some do snapshot
            new() { Practices = [new() { Npc = 1, Key = "k", Months = 2, Hours = 3 }], Trades = [new() { ProfessionId = 9, SkillId = 21, Key = "k", LocationTypeId = 2, Activity = "SiteWork", FromProfessionId = 1, Skills = [0, 7], Founder = 1, City = world.Cities[0].Id, Culture = 1, FoundedTick = 5, IdleMonths = 1 }] },
            new() { Items = [new("trade:9", 1, 77, 5, 1)] }, new() { ["1|trade:9"] = new("Oleiro", "t") });
        world.UseEmergentNames(new() { NoWordLossPm = 250 }, new() { MinParts = 3 }); // #61: sem os blocos some do snapshot
        world.UseLineages(new() { MinMembers = 9 }, new() { LastCountTick = 7, Lineages = [new(1_000_001, 0, world.Cities[0].Id, 5, 9, 310, [1, 2], [3, 4])], Settlements = [new() { City = world.Cities[0].Id, IsolatedYears = 2, Residents = [1, 2] }] });
        world.UsePresence(LivingWorld.Domain.Population.Presence.PresenceRules.Default, new LivingWorld.Simulation.Population.Presence.EncounterLedger { NextId = 4, Items = [new() { Id = 3, Actor = 1, House = 2, Units = 5, DueTick = 90 }] }); // #68: sem a regra ou sem ida marcada some do snapshot
        var dearth = new LivingWorld.Simulation.Economy.Relief.DearthLedger(); // #191: sem o bloco, ou em ano normal, some do snapshot
        dearth.Set(3, 10, 5);
        dearth.PutOnRoll(1, 3);
        dearth.Ate(2, 6);
        dearth.Take(1);
        dearth.LearnOver(2, 3);
        dearth.Remember(2, 7);
        world.UseDearth(LivingWorld.Domain.Economy.DearthRules.Default, dearth);
        world.UsePoolLife(LivingWorld.Domain.Cities.PoolLifeRules.Default); // #212: sem o bloco some do snapshot
        world.SetGroundMarks([new(1, LivingWorld.Simulation.Extraordinary.Realtime.ElementMark.Ice, 2000, 3000, 90, 9_000)]); // #1369: chão sem marca some do snapshot
        world.SetTownYear([new(world.Npcs[0].City, "famine", WorldEventKind.Starvation, 2, 5, 9)]); // #827: ano sem série some do snapshot
        world.SetCityYears([new(world.Npcs[0].City, 1, 8760, new Dictionary<string, double> { ["population"] = 3 })]); // #1195
        world.UsePeriodRules([new(LivingWorld.Simulation.Periods.PeriodTransformationKind.Disappear, [1], [], 9_000)]); // #910: sem regra declarada some do snapshot
        world.UseCosmos(new LivingWorld.Domain.Cosmos.CosmosRules { UniverseId = "u" }); // #688: sem o bloco some do snapshot
        world.RestoreSky(new LivingWorld.Simulation.Cosmos.SkyLedger { ScannedToMs = 9, Agenda = [new(7, "a")], BlackoutUntilMs = 5, Dust = [new() { Id = "d", StartMs = 3, PeakCenti = 200 }] }); // #688: só existe com o bloco Cosmos
        world.RestorePossession(new LivingWorld.Simulation.Players.PossessionLedger { Suspicions = [new() { Observer = 1, Body = 2, Value = 10, Tick = 3, Seen = new(1, 2, 0, 0, 5), Untold = [4] }] }); // AD-197f: livro vazio some do snapshot
        world.UseMultiverse(new LivingWorld.Domain.Multiverse.MultiverseRules()); // #690: sem o bloco Multiverse some do snapshot
        world.RestoreAfterlife(new LivingWorld.Simulation.Extraordinary.Afterlife.AfterlifeLedger // #217: livro vazio some do snapshot
        {
            Fallen = [new() { Npc = 1, Tick = 2, RetryTick = 3, Shares = [new(2, 5)], Shops = [new(1, 2)] }],
            Hauntings = [new() { Ghost = 1, Building = 1, X = 1, Y = 1, EveryHours = 6, Strength = 50, AppearedAtTick = 3, DepartsAtTick = 90, RetryTick = 4, Witnesses = [2], Dread = [new() { Household = 1, Value = 10 }] }],
            PastLives = [new() { Child = 2, Donor = 1, X = 1, Y = 1, Kept = new([new(3, 10, 10, 10)], [new(LivingWorld.Domain.Extraordinary.PastLifeTrace.Mother, 40, 3)], [new(LivingWorld.Domain.Cognition.LifeEventKind.PastLifeMet, 1, 2, 3, 4)]) }],
        });
        world.RestoreLifeOffers(new LivingWorld.Simulation.Players.LifeOfferLedger { NextId = 2 }); // #955: sem proposta some do snapshot
        world.RestoreReturnNews(new LivingWorld.Simulation.Players.ReturnNewsLedger { Entries = [new() { Npc = 1, BackTick = 2, Days = 3, Unaware = [new() { Id = 2, Strength = 50 }], Knowers = [3] }] }); // #63: sem notícia correndo o livro some do snapshot
        world.RestoreDeathNews(new LivingWorld.Simulation.Cognition.DeathNewsLedger { Entries = [new() { Dead = 1, Tick = 2, Home = 3, Waiting = [new() { Id = 2, Scale = 1 }], Knowers = [3] }] }); // #144: sem morte por saber o livro some do snapshot
        world.RestoreTrees(new LivingWorld.Simulation.Players.TreeLedger { Cuts = [new() { X = 3, Y = 4, Left = 2, AtMs = 5000 }] }); // #243: livro de árvores vazio some do snapshot
        world.RestoreMines(new LivingWorld.Simulation.Economy.Mining.MineLedger { Mines = [new() { Workplace = 1, Cuts = [new() { X = 1, Y = 2, DepthCm = 300, Ore = 6, Left = 5 }] }] }); // #308: sem mina aberta o livro some do snapshot
        world.RestoreLights(new LivingWorld.Simulation.Objects.LightLedger { On = [new() { Building = 1, Piece = 2 }] }); // #258: sem luz ligada some do snapshot
        world.RestoreDoors(new LivingWorld.Simulation.Objects.DoorLedger { Marks = [new() { Building = 1, Ax = 1, Ay = 1, Bx = 2, By = 1, State = 1, Who = 1, Why = "privacy", SinceMs = 1, Knocks = [2] }] }); // #325: sem porta mexida o livro some do snapshot
        world.RestoreFood(new LivingWorld.Simulation.Objects.FoodLedger // #322: sem casa no livro da comida some do snapshot
        {
            NextSeq = 2,
            Houses = [new() { Household = 1, Storage = "fridge", SinceMs = 1, Lots = [new() { Seq = 1, Resource = 1, Units = 3, Wear = 0.5, AtMs = 2, UnitCostMilli = 400 }], Bought = 1, BoughtCoins = 2, Eaten = 3, EatenMilli = 4, Wasted = 5, WastedMilli = 6, Sick = 1, PendingBy = 1, PendingWear = 0.2, PendingCostMilli = 7 }],
        });
        world.RestoreFaith(new LivingWorld.Simulation.Objects.FaithLedger { Shifts = [new() { Npc = 1, Points = 2.5, AtMs = 7 }], Tally = new(StringComparer.Ordinal) { ["pray"] = 1 } }); // #305: sem prática o livro some do snapshot
        world.RestoreIllness(new LivingWorld.Simulation.Objects.IllnessLedger // #321: sem doença no livro some do snapshot
        {
            Cases = [new() { Npc = 1, Profile = "cold", InfectedMs = 1, OnsetMs = 2, EndMs = 3, Via = "visit", Source = 2, Carer = 2, Told = true, Doses = 1, LastDoseMs = 2, DoctorMs = 2, NoteUntilMs = 4, EasedMs = 3, SoughtMs = 2 }],
            Immune = [new() { Npc = 2, Profile = "flu", UntilMs = 9 }],
            Errands = [new() { Npc = 2, For = 1, Kind = "remedy", Place = 1, AtMs = 5, BackMs = 6, Done = true }],
            Tally = new(StringComparer.Ordinal) { ["cold|visit"] = 1 },
        });
        world.RestoreMakings(new LivingWorld.Simulation.Objects.MakingLedger { Kinds = [new() { Id = "made-1", Inventor = 1 }] }); // #304: sem peça inventada some do snapshot
        world.RestoreCareers(new LivingWorld.Simulation.Careers.CareerLedger // #263: livro de carreiras vazio some do snapshot
        {
            Jobs = [new() { Npc = 1, Career = "escritorio", Level = 1, Employer = 1, Good = 1, Bad = 1, Absences = 1, Score = 50, Shifts = 2, Earned = 3, ShiftDay = 1, DepartMs = 1, ArriveMs = 2, WorkEndMs = 3, ReturnMs = 0, PendingScore = 5 }],
            Bills = [new() { Household = 1, Bill = "agua", Usage = 1.5, Open = 10, Fee = 1, DueMs = 100, NextIssueDay = 3, Warned = true, Cut = true, Paid = 7 }],
            Notices = [new() { Id = 1, Ms = 5, Npc = 1, Household = 1, Kind = "paid", Text = "+1", Amount = 1, Verb = "pay" }],
            Searches = [new() { Npc = 1, AtMs = 9 }],
            NextNotice = 2,
        });
        world.UseCultures(new LivingWorld.Domain.Cultures.CultureRules(), new LivingWorld.Simulation.Cultures.CultureLedger { Cultures = [new() { Id = 1, Reference = new int[11] }] }); // #115: sem o bloco some do snapshot
        world.UseOrganizations(new LivingWorld.Domain.Organizations.OrganizationRules()); // #116: sem o bloco some do snapshot
        // #167: a mata ligada com um lote de carne, para o mutador ter folha em Wildlife e WildlifeRules.
        world.UseWildlife(LivingWorld.Domain.Ecology.WildlifeRules.Default, new LivingWorld.Simulation.Wildlife.WildLedger
        {
            Meat = [new LivingWorld.Simulation.Wildlife.MeatLot { Household = 1, Units = 2, WearMilli = 300 }],
            Hunts = 3,
        });
        // AD-150: crime ligado com uma mágoa, para o mutador ter folha em Crime e CrimeRules.
        var crime = new LivingWorld.Simulation.Crime.CrimeLedger();
        crime.InsertGrudge(new LivingWorld.Simulation.Crime.Grudge { Holder = 1, Target = 2, Motive = "ofensa", Intensity = 40, Tick = 3 });
        world.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default, crime);
        // #189: uma casa com lenha, uma peça de roupa e uma mata, para o mutador ter folha em Hearth e HearthRules.
        world.UseHearth(LivingWorld.Domain.Hearth.HearthRules.Default, new LivingWorld.Simulation.Hearth.HearthLedger
        {
            Houses = [new LivingWorld.Simulation.Hearth.HouseHearth { Household = 1, EmberMilli = 300, ChillCenti = 150 }],
            Garments = [new LivingWorld.Simulation.Hearth.WinterGarment { Npc = 1, Material = 7 }],
            Cities = [new LivingWorld.Simulation.Hearth.CityWoods { City = Guid.Empty, Hectares = 3, StandingMilli = 4000 }],
        });
        world.UseFire(new LivingWorld.Domain.Fire.FireRules(), new LivingWorld.Simulation.Fire.FireLedger { Active = [new() { Id = 1, Kind = LivingWorld.Simulation.Fire.FireTarget.Building, Cause = "cozinha", HeatPm = 200 }] }); // #210: um foco aceso, para o mutador ter folha em Fire e FireRules
        // AD-155: um empréstimo no livro do crédito, para o mutador ter folha em Credit.
        var credit = new LivingWorld.Simulation.Economy.Credit.CreditLedger();
        credit.Add(new LivingWorld.Simulation.Economy.Credit.Loan { Lender = 1, Borrower = 2, Principal = 10, Balance = 11, Installment = 1 });
        world.RestoreCredit(credit);
        // #172: um trato por dia, para o mutador ter folha em DayLabour.
        world.RestoreDayLabour(new LivingWorld.Simulation.Economy.Labor.Daily.DayLabourLedger { Jobs = [new() { Npc = 1, Payer = 2, UntilTick = 3 }] });
        // #171: uma casa com dono, para o mutador ter folha em Titles.
        var titles = new LivingWorld.Simulation.Economy.Tenure.TitleLedger();
        titles.Add(new LivingWorld.Simulation.Economy.Tenure.HomeTitle { Building = 1, City = new Guid("00000000-0000-0000-0000-000000000001"), Owner = 1 });
        world.RestoreTitles(titles);
        world.AssignPacks([new LivingWorld.Simulation.Packs.AppliedPack("exemplo", 1, "Exemplo")]); // #106: sem pacote some do snapshot
        world.DeclareNames(new LivingWorld.Domain.Naming.WorldNames(Professions: new Dictionary<int, string> { [91] = "Faroleiro" })); // #732: sem nome próprio some do snapshot
        world.UsePresentation(new LivingWorld.Simulation.Packs.Presentation.WorldPresentation([], [new("forma", "Forma", 1, null, null, null, null, null, [], null)])); // #106: sem o bloco some do snapshot
        // AD-183: um feito no livro da honra, para o mutador ter folha em Honor.
        world.RestoreHonor(new LivingWorld.Simulation.Population.Naming.HonorLedger
        {
            Records = [new() { Npc = 1, Family = "Galmor", City = city.Id.Value, Honor = 5, Tick = 3 }],
        });
        // ADR-0073: um objeto que dá poder e uma dose, para o mutador ter folha em PowerOrigins (sem origem declarada some do snapshot).
        world.SetPowerOrigins(new LivingWorld.Domain.Extraordinary.PowerOriginState([new(7, "aro", 1, 3, ["brasa"])], [new(1, "brasa", 500, 3)]) { Placed = true });
        world.SetBurials([new(1, "Ana", city.Id.Value, 2, 3, 4, BurialStage.Carried)]); // #1461: sem ninguém a enterrar some do snapshot
        world.SetGraves([new(2, "Rui", city.Id.Value, 2, 3, 4, BurialStage.Grave)]); // #1461: sem nenhum túmulo some do snapshot
        world.SetLyingDead([new(1, 2, 3, 4, 5)]); // #1188: sem corpo no chão some do snapshot
        world.RestoreHouseholdCare(new LivingWorld.Simulation.Population.Family.CareLedger { Elders = [new() { Npc = 1, SinceTick = 3, Dependent = true, Caregiver = 2 }] }); // #151: sem ninguém para cuidar o livro some do snapshot
        // taxes-treasury: livro do tesouro vazio não tem folha primitiva pro mutador genérico perturbar.
        world.RecordTreasury(city.Id, tick: 5, revenue: 3, spending: 1);
        // disease-epidemics: infecções e imunidades vazias não têm folha primitiva pro mutador genérico.
        world.AddInfection(world.Npcs[0].Id, disease: 1, endTick: 100);
        world.SetImmunity(world.Npcs[1].Id, disease: 1, untilTick: 200);
        // weather-drought: ano de safra vazio não tem folha primitiva pro mutador genérico.
        world.SetClimateYear(world.Map.Regions[0].Id, year: 2, factorMilli: 800);
        // Fase 15.1 T12: RestPlaces vazio não tem folha primitiva pro mutador genérico.
        var restHousehold = world.Households[0];
        world.AddRestPlace(new RestPlace(
            world.NextRestPlaceIdAndAdvance(), RestPlaceKind.Bed, restHousehold.Location, restHousehold.Id));
        world.AddResourceProcess(new ResourceProcess(
            world.NextResourceProcessIdAndAdvance(), ProcessKind.Cook, world.Npcs[0].Id, restHousehold.Id,
            new Dictionary<ResourceType, long> { [new ResourceType(1)] = 1 }, new ResourceType(3), 1,
            startedAtTick: 0, completesAtTick: 2, ProcessStatus.Completed));
        world.AddCropBatch(new CropBatch(
            world.NextCropBatchIdAndAdvance(), cropResourceId: 1, restHousehold.Location,
            plantedAtTick: 0, matureAtTick: 24, waterRequired: 1, waterDelivered: 1, CropStatus.Mature));

        var clock = new WorldClock(ScenarioRunner.DefaultSystems());
        clock.Run(world, ticks: 400); // atravessa fronteira de dia/mês, gera streams e eventos
        world.RestoreStranded(new LivingWorld.Simulation.Population.Family.StrandedLedger { Children = [new() { Child = 1, Carrier = 2, SinceTick = 3 }] }); // #201: depois da corrida, que a fecharia (não é pequena)
        world.UseNeighborhoods(new LivingWorld.Domain.Cities.NeighborhoodRules { Areas = [new("Vila", 0, 0, 4, 4) { Patrol = 0.5 }] }); // #1367: sem bairros some do snapshot
        world.UseTransit(new LivingWorld.Domain.Transit.TransitRules(), new LivingWorld.Simulation.Transit.TransitLedger { Made = 3 }); // #1367: sem linha de ônibus some do snapshot
        world.UseEmergencies(new LivingWorld.Domain.Emergencies.EmergencyRules(), new LivingWorld.Simulation.Emergencies.EmergencyLedger { NextId = 3 }); // #1369: sem o bloco some do snapshot
        world.UsePress(new LivingWorld.Domain.Press.PressRules { Outlets = [new("gazeta", "Gazeta") { Voice = true }] }, new LivingWorld.Simulation.Press.PressLedger { NextId = 3 }); // #1566: sem o bloco some do snapshot
        world.UseRailways(new LivingWorld.Domain.Railways.RailRules { Lines = [new("linha", "Linha", [[0.0, 0.0], [50.0, 0.0]], [new("A", [1, 1]), new("B", [49, 1])])] }, new LivingWorld.Simulation.Railways.RailLedger().Put(new(1, "linha", 0, 1, "wait", 5))); // #1505: sem o bloco some do snapshot
        world.SetDoubleLife(new LivingWorld.Simulation.Players.HiddenLife(1, "a", "vigilant") { Knowers = [new(2, 40, 1)] }); // #1369: sem vida dupla some do snapshot
        world.SetSnares([new LivingWorld.Simulation.Players.Snare(1, 2, 3, 4, 5, 0.2)]); // #1361
        world.SetHotbar(new LivingWorld.Simulation.Players.Hotbar(world.Npcs[0].Id.Value, ["item:1", null, null, null, null, null, null, null, null])); // #1452
        world.SetLifts([new LivingWorld.Simulation.Players.LiftAsk(1, 2, 3)]); // #1361
        world.SetPowerStudy(new LivingWorld.Simulation.Extraordinary.Study.StudyLedger // #1371
        {
            People = new() { [1] = new() { Id = 1, Skill = new() { ["x"] = 5 } } },
            Rosters = [new() { Class = "a", City = "b", Teacher = 1, Students = [2] }],
            Secrets = [new() { Witness = 2, About = 1, SinceTick = 3 }],
        });
        world.OweOpeningPass(); // #290: o mundo que ainda não andou deve a passada da hora em que começa; depois do primeiro tick some do snapshot
        // força ao menos um evento pendente e um stream de RNG usado, para o snapshot não ficar vazio
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        ctx.Rng("probe-stream").NextDouble();
        ctx.ScheduleEvent(world.CurrentDate.TotalHours + 100, "nobody");
        // Fase 7 (T8): força ao menos uma Relationship não-vazia — dict vazio não tem folha
        // primitiva pro mutador genérico de teste perturbar (mesmo motivo do resto do arquivo).
        var relationship = world.GetOrCreateRelationship(new RelationshipKey(new NpcId(1), new NpcId(2)), now: 1);
        relationship.ApplyEvent(RelationshipEventType.Cohabitation, world.FamilyRules);
        world.AddFact(new Fact(
            world.NextFactIdAndAdvance(),
            world.CurrentDate.TotalHours,
            WorldEventKind.Birth,
            [world.Npcs[0].Id],
            world.Npcs[0].City,
            0.85,
            world.Npcs[0].Id.Value.ToString()));
        var report = new ReportState(
            world.NextReportIdAndAdvance(),
            world.Facts[0].Id,
            world.Npcs[0].City,
            TransmissionMediumType.OralTradition,
            HopCount: 0,
            Weight: 0.85,
            CreatedAtTick: world.CurrentDate.TotalHours,
            LastHopTick: world.CurrentDate.TotalHours);
        world.RegisterReport(report);
        world.AddTechnology(new LivingWorld.Domain.Emergence.Technology(
            world.Npcs[0].Culture, "paving", new LivingWorld.Domain.Emergence.TechnologyVector([2, 3, 4]), 5,
            world.Npcs[0].City, null, [world.Npcs[0].City]));
        world.AddBook(new Book(
            world.NextBookIdAndAdvance(),
            report.Id,
            CopyOfBookId: null,
            Lost: false,
            LostAtTick: null,
            RediscoveredAtTick: null));
        // Fase 11 (roadmap itens 1/2): força ao menos uma NpcMemory canônica e uma volátil — mesmo
        // motivo do resto do arquivo (coleção vazia não tem folha primitiva pro mutador genérico
        // perturbar sem quebrar a rehidratação tipada).
        world.AddNpcMemory(
            world.Npcs[0].Id, MemoryCategory.Episodic, "memoria canonica de teste", importance: 80, originTick: 0,
            participants: [world.Npcs[0].Id], location: world.Npcs[0].CurrentLocation, canonicalImportanceThreshold: 50);
        world.AddNpcMemory(
            world.Npcs[0].Id, MemoryCategory.Operational, "memoria volatil de teste", importance: 10, originTick: 0,
            participants: [world.Npcs[0].Id], location: world.Npcs[0].CurrentLocation, canonicalImportanceThreshold: 50);
        // Fase 15.1 (T21): força ao menos um SpatialPortal — mesmo motivo do resto do arquivo
        // (coleção vazia não tem folha primitiva pro mutador genérico perturbar).
        world.AddPortal(new SpatialPortal(
            "portal-test", "Portão de Teste",
            new PortalEndpoint(PortalSpaceKind.World, "", new CellCoord(1, 1)),
            new PortalEndpoint(PortalSpaceKind.City, city.Id.ToString(), new CellCoord(2, 2))));
        world.AddAnimal(new Animal(
            world.NextAnimalIdAndAdvance(), "probe-wolf", new CellCoord(0, 0), true, null,
            LazyNeed.Initial(100, 0, 0)));
        world.AddPlant(new Plant(
            world.NextPlantIdAndAdvance(), "probe-oak", new CellCoord(0, 0), 1));
        // Fase 16.4: força ao menos um CombatEncounter — coleção vazia não tem folha pro mutador.
        world.AddCombatEncounter(new CombatEncounter(
            world.NextCombatEncounterIdAndAdvance(),
            world.Npcs[0].Id, world.Npcs[1].Id, Magnitude: 10, RoundsElapsed: 0,
            CombatEncounterStatus.Active));
        world.AddEnvironmentTemperatureAdjustment(new EnvironmentTemperatureAdjustment(
            world.Map.Regions[0].Id, 1.5f, world.CurrentDate.TotalHours + 24));
        world.RestoreDiseases(new LivingWorld.Domain.Health.DiseaseLedger(1001, 1, [], [])); // #166: sem doença nascida o livro some do snapshot; depois da corrida, para ela não limpar os casos acima
        world.LegacyCityTechnology = "{}"; // #175: só um mundo da época da tecnologia por cidade tem
        FillFineStepMemory(world);
        return world;
    }

    /// <summary>#771: o que o mundo salvo no meio do passo fino lembra; sem nada a lembrar, cada campo some do snapshot.</summary>
    internal static void FillFineStepMemory(WorldState world)
    {
        world.NoteStep(fine: true);
        world.PendingTradeContacts.Add(new(new NpcId(1), new NpcId(2), new WorkplaceId(1), ResourceId: 1, Value: 3));
        LivingWorld.Simulation.Economy.Labor.LaborValueIndex.BuildForTick(world).In(world.Npcs[0].City);
        LivingWorld.Simulation.Economy.Supply.WaterFetch.RestorePots(world, [new(1, 20)]);
        world.Npcs[0].PendingPowerInvocation = new LivingWorld.Domain.Extraordinary.PendingPowerInvocation("sample-power", "foresight.preview:Work", world.Npcs[1].Id);
        LivingWorld.Simulation.Extraordinary.Mechanics.ForesightMechanic.Restore(world,
            [new(world.CurrentDate.TotalHours, world.Npcs[0].Id, ActionType.Work, LivingWorld.Domain.Shared.ResolutionResult.Success)]);
    }

    // --- Cobertura por reflexão (task 7 / critério "cobertura do snapshot por reflexão") ---

    [Fact]
    public void Every_public_property_of_WorldState_appears_in_the_serialized_snapshot()
    {
        var world = BuiltWorld();
        var json = JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();

        foreach (var prop in WorldSnapshot.ReflectedProperties)
        {
            if (prop.GetCustomAttributes(typeof(EphemeralAttribute), false).Length > 0)
                continue;

            Assert.True(json.ContainsKey(prop.Name), $"propriedade '{prop.Name}' ausente do snapshot serializado");
        }
    }

    // --- Classificação por reflexão (task 7 / critério "classificação de campos por reflexão") ---

    [Fact]
    public void Every_public_property_is_classified_as_exactly_one_of_canonical_or_volatile()
    {
        foreach (var prop in WorldSnapshot.ReflectedProperties)
        {
            bool isCanonical = prop.GetCustomAttributes(typeof(CanonicalAttribute), false).Length > 0;
            bool isVolatile = prop.GetCustomAttributes(typeof(VolatileAttribute), false).Length > 0;

            Assert.True(isCanonical || isVolatile, $"propriedade '{prop.Name}' não classificada em Canonical nem Volatile");
            Assert.False(isCanonical && isVolatile, $"propriedade '{prop.Name}' classificada nas duas listas");
        }
    }

    [Fact]
    public void At_least_one_canonical_and_one_volatile_property_exist()
    {
        // Sensor de mutação (R5): se uma das duas classes ficar vazia, os testes abaixo não medem nada.
        Assert.Contains(WorldSnapshot.ReflectedProperties, p => p.GetCustomAttributes(typeof(CanonicalAttribute), false).Length > 0);
        Assert.Contains(WorldSnapshot.ReflectedProperties, p => p.GetCustomAttributes(typeof(VolatileAttribute), false).Length > 0);
    }

    // --- Mutação genérica por reflexão sobre o próprio JSON do snapshot ---
    // Critério: mutar qualquer campo canônico muda o hash canônico; mutar campo volátil não muda.

    [Theory]
    [MemberData(nameof(ReflectedPropertyNames))]
    public void Mutating_a_canonical_field_changes_canonical_hash_mutating_a_volatile_field_does_not(string propertyName)
    {
        var world = BuiltWorld();
        string originalCanonical = WorldSnapshot.CanonicalHash(world);

        var json = JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
        json[propertyName] = Mutate(json[propertyName]!);
        var mutatedWorld = WorldSnapshot.Deserialize(json.ToJsonString());

        string mutatedCanonical = WorldSnapshot.CanonicalHash(mutatedWorld);

        bool isCanonical = WorldSnapshot.ReflectedProperties
            .Single(p => p.Name == propertyName)
            .GetCustomAttributes(typeof(CanonicalAttribute), false).Length > 0;

        if (isCanonical)
            Assert.NotEqual(originalCanonical, mutatedCanonical);
        else
            Assert.Equal(originalCanonical, mutatedCanonical);
    }

    public static IEnumerable<object[]> ReflectedPropertyNames() =>
        WorldSnapshot.ReflectedProperties
            .Where(p => p.GetCustomAttributes(typeof(EphemeralAttribute), false).Length == 0)
            .Where(p => p.Name is not "ProcessRecipes" and not "ResourceProcesses")
            .Select(p => new object[] { p.Name });

    // Recursivo: sempre que possível muta uma folha primitiva alcançável, em vez de só anexar
    // uma chave extra que um deserializador tipado (que ignora propriedade desconhecida)
    // descartaria sem efeito nenhum sobre o mundo reconstruído.
    private static JsonNode Mutate(JsonNode node) => node switch
    {
        JsonValue v when v.TryGetValue<bool>(out var b) => JsonValue.Create(!b),
        JsonValue v when v.TryGetValue<long>(out var l) => JsonValue.Create(l > 0 ? l - 1 : l + 1),
        JsonValue v when v.TryGetValue<ulong>(out var ul) => JsonValue.Create(ul > 0 ? ul - 1 : ul + 1),
        JsonValue v when v.TryGetValue<int>(out var i) => JsonValue.Create(i > 0 ? i - 1 : i + 1),
        JsonValue v when v.TryGetValue<double>(out var d) => JsonValue.Create(d + 1),
        JsonValue v when v.TryGetValue<string>(out var s) => JsonValue.Create(s + "_mut"),
        JsonArray { Count: > 0 } arr => MutateFirstElement(arr),
        JsonArray arr => AppendSentinel(arr),
        JsonObject { Count: > 0 } obj => MutateObjectLeaf(obj),
        _ => node,
    };

    private static JsonObject MutateObjectLeaf(JsonObject obj)
    {
        string? numericKey = obj.FirstOrDefault(kv =>
            !IsEnumLikeProperty(kv.Key, kv.Value) && kv.Value is JsonValue v && IsSafeToMutate(v)).Key;
        if (numericKey is not null)
            return ReplaceProperty(obj, numericKey);

        string? nestedKey = obj.FirstOrDefault(kv => kv.Value is JsonObject { Count: > 0 }).Key
            ?? obj.FirstOrDefault(kv => kv.Value is JsonArray { Count: > 0 }).Key;
        if (nestedKey is not null)
            return ReplaceProperty(obj, nestedKey);

        // Mapa de id para texto (#732): a chave nova teria de ser um número, então muda o primeiro texto.
        if (obj.All(kv => int.TryParse(kv.Key, out _) && kv.Value is JsonValue v && v.TryGetValue<string>(out _)))
            return ReplaceProperty(obj, obj.First().Key);

        return AppendSentinelProperty(obj);
    }

    private static JsonArray MutateFirstElement(JsonArray arr)
    {
        var clone = new JsonArray(arr.Select(n => n?.DeepClone()).ToArray());
        clone[0] = Mutate(clone[0]!);
        return clone;
    }

    // Mesma prioridade de sempre (primeiro JsonValue numérico/bool, na ordem declarada) — nunca
    // perturba strings/enums serializados como texto (JsonStringEnumConverter).
    private static JsonObject MutateFirstPrimitiveProperty(JsonObject obj) => MutateObjectLeaf(obj);

    private static JsonObject ReplaceProperty(JsonObject obj, string targetKey)
    {
        var clone = new JsonObject();
        foreach (var kv in obj)
            clone[kv.Key] = kv.Key == targetKey ? Mutate(kv.Value!.DeepClone()!) : kv.Value?.DeepClone();
        return clone;
    }

    private static JsonObject AppendSentinelProperty(JsonObject obj)
    {
        var clone = new JsonObject();
        foreach (var kv in obj)
            clone[kv.Key] = kv.Value?.DeepClone();
        clone["__mutation_sentinel__"] = true;
        return clone;
    }

    private static bool IsSafeToMutate(JsonValue v) =>
        v.TryGetValue<long>(out _)
        || v.TryGetValue<int>(out _)
        || v.TryGetValue<double>(out _)
        || v.TryGetValue<bool>(out _);

    // Enums serializados como int ou string quebram a rehidratação se o mutador perturbar o valor.
    private static bool IsEnumLikeProperty(string key, JsonNode? value)
    {
        if (key is "Kind" or "Status" or "Sex" or "Profession" or "ProcessStatus" or "CropStatus"
            or "CombatEncounterStatus" or "PreparationState" or "IntentStatus" or "Action"
            or "EventType" or "Category" or "Medium" or "SpaceKind")
            return true;

        return value is JsonValue v && (v.TryGetValue<int>(out _) || v.TryGetValue<string>(out _))
            && key is "CurrentAction" or "CurrentIntent";
    }

    private static JsonArray AppendSentinel(JsonArray arr)
    {
        var clone = new JsonArray(arr.Select(n => n?.DeepClone()).ToArray());
        clone.Add(JsonValue.Create("__mutation_sentinel__"));
        return clone;
    }

    // --- Reidratação sobrevive ao futuro ---

    [Fact]
    public void Rehydrating_at_tick_T_and_running_500_more_matches_the_continuous_run_to_T_plus_500()
    {
        const long splitTick = 300;
        const long extra = 500;

        var (continuousWorld, continuousClock) = ScenarioRunner.Create(seed: 99);
        continuousClock.Run(continuousWorld, splitTick + extra);

        var (worldAtSplit, splitClock) = ScenarioRunner.Create(seed: 99);
        splitClock.Run(worldAtSplit, splitTick);
        var rehydrated = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(worldAtSplit));
        var resumedClock = new WorldClock(ScenarioRunner.DefaultSystems());
        resumedClock.Run(rehydrated, extra);

        Assert.Equal(WorldSnapshot.CanonicalHash(continuousWorld), WorldSnapshot.CanonicalHash(rehydrated));
    }

    [Fact]
    public void Round_trip_alone_is_not_tautological_because_it_survives_further_ticks()
    {
        var (world, clock) = ScenarioRunner.Create(seed: 5);
        clock.Run(world, 50);
        var beforeHash = WorldSnapshot.CanonicalHash(world);

        var rehydrated = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(beforeHash, WorldSnapshot.CanonicalHash(rehydrated)); // round-trip simples ainda bate

        new WorldClock(ScenarioRunner.DefaultSystems()).Run(rehydrated, 50);
        Assert.NotEqual(beforeHash, WorldSnapshot.CanonicalHash(rehydrated)); // mas o mundo seguiu andando de verdade
    }

    // --- Fase 15.1, T21: SpatialPortal — round-trip preserva a coleção e o hash canônico ---

    [Fact]
    public void Round_tripping_a_world_with_portals_preserves_them_with_an_identical_canonical_hash()
    {
        var world = BuiltWorld();
        var hashBefore = WorldSnapshot.CanonicalHash(world);

        var rehydrated = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));

        Assert.Equal(world.Portals, rehydrated.Portals);
        Assert.Equal(hashBefore, WorldSnapshot.CanonicalHash(rehydrated));
    }

    // Isola a mudança de hash à coleção Portals, não a um efeito colateral (spec.md AC6): duas
    // cargas idênticas do mesmo cenário sem portal declarado hasheiam igual entre si; declarar
    // um portal extra na segunda é a única diferença que muda o hash.
    [Fact]
    public void Adding_a_portal_is_the_only_source_of_divergence_between_two_otherwise_identical_worlds()
    {
        var (worldWithoutPortal, _) = ScenarioRunner.Create(seed: 77);
        var (worldWithPortal, _) = ScenarioRunner.Create(seed: 77);

        Assert.Equal(WorldSnapshot.CanonicalHash(worldWithoutPortal), WorldSnapshot.CanonicalHash(worldWithPortal));

        worldWithPortal.AddPortal(new SpatialPortal(
            "portal-isolation", "Portão",
            new PortalEndpoint(PortalSpaceKind.World, "", new CellCoord(0, 0)),
            new PortalEndpoint(PortalSpaceKind.World, "", new CellCoord(1, 1))));

        Assert.NotEqual(WorldSnapshot.CanonicalHash(worldWithoutPortal), WorldSnapshot.CanonicalHash(worldWithPortal));
    }

    // --- Pausa não é estado do mundo ---

    [Fact]
    public void Pause_speed_and_resume_do_not_change_the_hash_versus_running_straight_through()
    {
        var (straightWorld, straightClock) = ScenarioRunner.Create(seed: 11);
        straightClock.Run(straightWorld, 100);

        var (pausedWorld, pausedClock) = ScenarioRunner.Create(seed: 11);
        var host = new SimulationHost(new WorldHost(pausedWorld, pausedClock));
        host.FastForward(37);
        host.Pause();
        host.SetSpeed(5.0);
        host.Resume();
        host.FastForward(63);

        Assert.Equal(WorldSnapshot.CanonicalHash(straightWorld), WorldSnapshot.CanonicalHash(pausedWorld));
    }

    [Fact]
    public void Pause_flag_and_speed_are_not_part_of_the_serialized_snapshot()
    {
        var world = BuiltWorld();
        var json = WorldSnapshot.Serialize(world);

        Assert.DoesNotContain("Pause", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Speed", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TicksPerSecond", json, StringComparison.OrdinalIgnoreCase);
    }
}
