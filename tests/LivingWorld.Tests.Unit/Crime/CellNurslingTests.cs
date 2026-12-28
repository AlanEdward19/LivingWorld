using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Ontogeny;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using static LivingWorld.Tests.Unit.Crime.CourtTests;
using static LivingWorld.Tests.Unit.Crime.CrimeTestWorld;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>#1258: o lactente de quem é presa. Pelo costume vai com a mãe para a cela; se o cenário manda ficar, outra lactante o amamenta ou
/// ele come papa. Ninguém dá o peito de longe.</summary>
public class CellNurslingTests
{
    private static readonly int Hpd = Calendar.HoursPerDay;
    private static readonly CellCoord HomeAt = new(3, 3), JailAt = Here;

    private sealed record Family(WorldState World, City City, Npc Mother, Npc Baby, Npc Father, Household Home, Npc? Nurse)
    {
        public long Now => World.CurrentDate.TotalHours;
        public Npc? Feeder => Lactation.FindCaregiver(World, Baby, Now);
        public double Rate(Npc who) => who.HungerNeed.DecayRatePerHour;
    }

    private static Family New(bool stays, bool nurse = false, int babyDays = 60, bool father = true)
    {
        var (world, city) = Town(new CourtRules { NurslingStaysHome = stays }, ontogeny: OntogenyDefaults.Human);
        world.CurrentDate = world.CurrentDate.AddYears(10);
        long now = world.CurrentDate.TotalHours, birth = now - babyDays * Hpd;
        Npc Woman(string name)
        {
            var woman = Resident(world, city, age: 15, sex: Sex.Female, name: name); // 25 anos na data do teste
            woman.SetReproduction(new ReproductiveState(Parity: 1, LastBirthTick: birth, InfecundUntilTick: now + 200 * Hpd));
            woman.MarkLactation(now);
            return woman;
        }
        var mother = Woman("Ana");
        var dad = Resident(world, city, age: 18);
        var baby = new Npc(world.NextNpcIdAndAdvance(), "Lia", Sex.Female, world.CurrentDate.AddHours(-babyDays * Hpd), new CultureId(1), HomeAt, mother.Id, dad.Id,
            household: null, health: 100, personality: Average, profession: new ProfessionType(1), currentLocation: HomeAt, city: city.Id);
        baby.SetGestationAtBirth(268);
        world.AddNpc(baby);
        baby.MarkNursed(now);
        var other = nurse ? Woman("Rosa") : null;
        var home = CrimeTestWorld.Home(world, HomeAt, new[] { mother, baby }.Concat(father ? [dad] : []).Concat(other is null ? [] : [other]).ToArray());
        home.JoinCity(city.Id);
        home.Deposit(new ResourceType(world.EconomyRules.FoodResourceId), 100);
        home.Deposit(new ResourceType(world.EconomyRules.WaterResourceId), 100);
        Lactation.RefreshHousehold(world, mother, now);
        return new Family(world, city, mother, baby, dad, home, other);
    }

    private static void Jail(Family f) =>
        CourtCustody.Put(f.World, f.Mother, CustodyKind.Sentence, 1, JailAt, f.Now + 400 * Hpd, f.Now);

    private static void Free(Family f) =>
        CourtCustody.Release(f.World, Ctx(f.World), f.World.Crime!.Court!.CustodyOf(f.Mother.Id.Value)!, "cumpriu");

    private static void Pass(Family f, int days) => f.World.CurrentDate = f.World.CurrentDate.AddHours(days * Hpd);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_jailed_or_kidnapped_mother_gives_no_milk_to_the_baby_at_home_and_another_nurse_takes_over(bool kidnapped)
    {
        foreach (bool nurse in new[] { false, true })
        {
            var f = New(stays: !kidnapped, nurse); // no sequestro a mãe é levada sozinha, qualquer que seja o costume da cadeia
            double nursing = f.Rate(f.Mother);
            Assert.Same(f.Mother, f.Feeder);
            if (kidnapped)
            {
                var offender = Resident(f.World, f.City);
                CrimeTestWorld.Home(f.World, new CellCoord(8, 8), offender).JoinCity(f.City.Id);
                Kidnapping.Abduct(f.World, Ctx(f.World), offender, f.Mother, "posse", 0, f.World.Rng.OneShot("t"));
                Assert.True(f.World.IsHeld(f.Mother.Id));
            }
            else Jail(f);
            Pass(f, 1);
            long before = f.Mother.LastLactationTick!.Value;

            Assert.Equal(nurse, Lactation.TryNurse(f.World, f.Baby, f.Now));

            Assert.Equal(before, f.Mother.LastLactationTick);
            Assert.True(f.Rate(f.Mother) < nursing); // sem dar leite, a fome extra some na hora
            Assert.Equal(HomeAt, f.Baby.CurrentLocation);
            if (f.Nurse is null) continue;
            Assert.Equal(f.Now, f.Nurse.LastLactationTick);
            Assert.Equal(nursing, f.Rate(f.Nurse), 9); // e passa para quem amamenta
        }
    }

    [Fact]
    public void By_custom_the_baby_goes_to_the_cell_nurses_there_and_comes_back_with_her()
    {
        var f = New(stays: false, nurse: true, father: false);
        double nursing = f.Rate(f.Mother);
        Jail(f);
        Assert.Equal((JailAt, JailAt), (f.Mother.CurrentLocation, f.Baby.CurrentLocation));

        Pass(f, 1);
        f.Baby.SetHunger(5, f.Now);
        Assert.True(CourtCustody.Hold(f.World, f.Baby, f.Now));

        Assert.Equal((100, f.Now, f.Now), (f.Baby.HungerAt(f.Now), f.Baby.LastNursedTick!.Value, f.Mother.LastLactationTick!.Value)); // a mãe, não a lactante que ficou
        Assert.Equal(nursing, f.Rate(f.Mother), 9);
        Free(f);
        Assert.Equal((HomeAt, f.Home.Id), (f.Baby.CurrentLocation, f.Baby.Household!.Value));
        Assert.Same(f.Mother, f.Feeder);
        Assert.False(CourtCustody.Hold(f.World, f.Baby, f.Now));
    }

    /// <summary>A mãe sozinha: ninguém acolhe o bebê que está com ela, e acolhem o irmão mais velho que ficou.</summary>
    [Fact]
    public void Nobody_takes_in_the_baby_who_is_in_the_cell_only_the_sibling_left_behind()
    {
        foreach (bool stays in new[] { false, true })
        {
            var f = New(stays, father: false);
            var brother = Resident(f.World, f.City, age: -5, name: "Zé"); // nasceu há 5 anos
            f.Home.AddMember(brother.Id);
            brother.JoinHousehold(f.Home.Id);
            var kin = CrimeTestWorld.Home(f.World, new CellCoord(6, 6), f.Father);
            kin.JoinCity(f.City.Id);
            Jail(f);
            new OrphanCareSystem().Tick(f.World, Ctx(f.World));
            Assert.Equal((stays ? kin.Id : f.Home.Id, kin.Id), (f.Baby.Household!.Value, brother.Household!.Value));
        }
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(1, false)]
    public void Freed_before_her_milk_dries_she_nurses_again_and_not_after(int daysFromLapse, bool again)
    {
        var f = New(stays: true);
        Jail(f);
        Pass(f, Lactation.Rules(f.World).LapseDays + daysFromLapse);
        Assert.Null(f.Feeder);
        double dry = f.Rate(f.Mother);

        Free(f);

        Assert.Equal(again, Lactation.TryNurse(f.World, f.Baby, f.Now));
        Assert.Equal(again, f.Rate(f.Mother) > dry);
    }

    [Fact]
    public void A_mother_who_cannot_give_milk_in_the_cell_leaves_the_baby_to_the_food_that_sustains_her()
    {
        var f = New(stays: false);
        Jail(f);
        Pass(f, 1);
        f.Mother.MarkHungerZeroSince(f.Now); // passa fome: agora não pode dar
        var food = new ResourceType(f.World.EconomyRules.FoodResourceId);
        long pantry = f.Home.Stock.GetValueOrDefault(food), nursed = f.Baby.LastNursedTick!.Value;
        f.Baby.SetHunger(5, f.Now);

        Assert.True(CourtCustody.Hold(f.World, f.Baby, f.Now));

        Assert.True(f.Baby.HungerAt(f.Now) > 5);
        Assert.Equal((pantry - 1, nursed), (f.Home.Stock.GetValueOrDefault(food), f.Baby.LastNursedTick!.Value));
    }

    [Fact]
    public void The_baby_leaves_the_cell_when_weaned_or_when_the_mother_dies_or_is_banished()
    {
        int weaning = LivingWorld.Domain.Health.LactationRules.Default.WeaningEndDays;
        var grown = New(stays: false, babyDays: weaning - 1);
        Jail(grown);
        CourtSession.Daily(grown.World, Ctx(grown.World), 1, courtDay: false);
        Assert.Equal(JailAt, grown.Baby.CurrentLocation);
        Pass(grown, 1);
        CourtSession.Daily(grown.World, Ctx(grown.World), 2, courtDay: false);
        Assert.Equal(HomeAt, grown.Baby.CurrentLocation);

        var dead = New(stays: false);
        Jail(dead);
        NpcDeath.Apply(dead.World, Ctx(dead.World), dead.Mother, WorldEventKind.Death);
        Assert.Equal(HomeAt, dead.Baby.CurrentLocation);

        var gone = New(stays: false);
        Jail(gone);
        Justice.Banish(gone.World, Ctx(gone.World), gone.Mother, new CrimeCase { Id = 1, Kind = CrimeKind.Theft }, "sentenca");
        Assert.Equal((HomeAt, gone.Home.Id), (gone.Baby.CurrentLocation, gone.Baby.Household!.Value));
    }

    /// <summary>No mundo inteiro, com a rotina de sempre: o bebê fica na cela por dez dias, mama todo dia, volta e vive em casa.</summary>
    [Fact]
    public void In_the_running_village_the_baby_lives_in_the_cell_and_returns()
    {
        var (world, clock) = LivingWorld.Simulation.Scenarios.ScenarioRunner.Create(1, hearthRules: LivingWorld.Domain.Hearth.HearthRules.Disabled); // #189: sem a lenha; com ela o primeiro bebê desta vila morre no berço dentro dos dez dias
        Npc? baby = null;
        for (int month = 0; month < 60 && baby is null; month++)
        {
            clock.Run(world, 30 * Hpd);
            long at = world.CurrentDate.TotalHours;
            baby = world.AliveNpcIndex.Alive.FirstOrDefault(n => Lactation.IsNursling(world, n, at) && Lactation.AgeDays(world, n, at) < 300
                && Lactation.FindCaregiver(world, n, at) is { ControllerId: null } m && m.Id == n.MotherId && !world.IsHeld(m.Id));
        }
        var mother = world.FindNpc(baby!.MotherId!.Value)!;
        var home = world.FindHousehold(mother.Household!.Value)!;
        var jail = world.FindActiveCity(mother.City)!.Location;
        long now = world.CurrentDate.TotalHours;
        CourtCustody.Put(world, mother, CustodyKind.Sentence, 1, jail, now + 10 * Hpd, now);

        for (int day = 0; day < 9; day++)
        {
            clock.Run(world, Hpd);
            Assert.Equal((jail, mother.Household, true), (baby.CurrentLocation, baby.Household, baby.IsAlive));
            Assert.True(world.CurrentDate.TotalHours - baby.LastNursedTick <= 2 * Hpd, $"dia {day}");
        }
        clock.Run(world, 3 * Hpd);
        Assert.False(world.IsHeld(mother.Id));
        Assert.Equal((home.Id, home.Location), (baby.Household!.Value, baby.CurrentLocation));
    }

    /// <summary>A gestante presa dá à luz na cela: o bebê (ou os gêmeos) está com ela na hora do parto, mama nela todo dia e volta com ela.</summary>
    [Theory]
    [InlineData("F")]
    [InlineData("MF")]
    public void Born_in_jail_the_baby_or_the_twins_stay_with_the_mother_and_go_home_with_her(string sexes)
    {
        var (world, clock) = LivingWorld.Simulation.Scenarios.ScenarioRunner.Create(1, familyRules:
            LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultFamilyRules with { MaternalDeathRisk = 0, InfantDeathRisk = 0 });
        Npc? mother = null;
        for (int week = 0; week < 200 && mother is null; week++)
        {
            clock.Run(world, 7 * Hpd);
            mother = world.AliveNpcIndex.Alive.FirstOrDefault(n => n.Reproduction?.Pregnancy is { } p
                && world.CurrentDate.TotalHours - p.ConceivedTick > 230L * Hpd && !world.IsHeld(n.Id));
        }
        var expecting = mother!.Reproduction!;
        mother.SetReproduction(expecting with { Pregnancy = expecting.Pregnancy! with { Sexes = sexes } });
        var home = world.FindHousehold(mother.Household!.Value)!;
        var jail = world.FindActiveCity(mother.City)!.Location;
        long start = world.CurrentDate.TotalHours;
        CourtCustody.Put(world, mother, CustodyKind.Sentence, 1, jail, start + 100L * Hpd, start);

        List<Npc> Born() => [.. world.AliveNpcIndex.Alive.Where(n => n.MotherId == mother.Id && n.BirthDate.TotalHours > start)];
        for (int hour = 0; hour < 80 * Hpd && Born().Count == 0; hour++) clock.Run(world, 1);
        var babies = Born();
        Assert.Equal(sexes.Length, babies.Count);
        Assert.All(babies, b => Assert.Equal(jail, b.CurrentLocation));

        for (int day = 0; day < 10; day++)
        {
            clock.Run(world, Hpd);
            Assert.All(babies, b => Assert.Equal((true, jail, home.Id), (b.IsAlive, b.CurrentLocation, b.Household!.Value)));
            Assert.All(babies, b => Assert.True(world.CurrentDate.TotalHours - b.LastNursedTick <= 2 * Hpd, $"dia {day}"));
        }
        CourtCustody.Release(world, Ctx(world), world.Crime!.Court!.CustodyOf(mother.Id.Value)!, "cumpriu");
        Assert.All(babies, b => Assert.Equal((home.Id, mother.CurrentLocation, mother.Id.Value), (b.Household!.Value, b.CurrentLocation, b.CarriedBy!.Value))); // #201: nos braços dela
        Assert.All(babies, b => Assert.Same(mother, Lactation.FindCaregiver(world, b, world.CurrentDate.TotalHours)));
        for (int hour = 0; hour < 2 * Hpd && mother.Arms is not null; hour++) clock.Run(world, 1);
        Assert.All(babies, b => Assert.Equal((home.Location, (long?)null), (b.CurrentLocation, b.CarriedBy)));
    }

    /// <summary>A cela é lugar fechado: a noite de geada que mata quem dorme na rua não alcança o preso sem casa nem o filho no colo dele.</summary>
    [Fact]
    public void A_frosty_night_reaches_the_homeless_on_the_street_and_not_the_ones_in_the_cell()
    {
        var (world, clock) = LivingWorld.Simulation.Scenarios.ScenarioRunner.Create(1);
        clock.Run(world, Hpd);
        foreach (var row in world.Weather!.Regions) row.MinCenti = -2000;
        long now = world.CurrentDate.TotalHours;
        var mother = world.AliveNpcIndex.Alive.First(n => n.Sex == Sex.Female && n.AgeYears(world.CurrentDate) is > 18 and < 35);
        mother.SetReproduction(new ReproductiveState(Parity: 1, LastBirthTick: now - Hpd));
        var baby = new Npc(world.NextNpcIdAndAdvance(), "Lia", Sex.Female, world.CurrentDate.AddHours(-Hpd), mother.Culture, mother.CurrentLocation, mother.Id, null,
            household: null, health: 100, personality: Average, profession: ProfessionType.None, currentLocation: mother.CurrentLocation, city: mother.City);
        baby.SetGestationAtBirth(268);
        world.AddNpc(baby);
        world.FindHousehold(mother.Household!.Value)!.RemoveMember(mother.Id);
        mother.LeaveHousehold(world.CurrentDate);
        var street = new Household(world.NextHouseholdIdAndAdvance(), mother.CurrentLocation, mother.Id, [mother.Id, baby.Id], evictedAtTick: now);
        street.JoinCity(mother.City);
        world.AddHousehold(street);
        mother.JoinHousehold(street.Id);
        baby.JoinHousehold(street.Id);
        double? Night(Npc npc) => LivingWorld.Simulation.Climate.WeatherSystem.RoughNightC(world, npc);
        Assert.True(Night(mother) < 0 && Night(baby) < 0);

        CourtCustody.Put(world, mother, CustodyKind.Sentence, 1, world.FindActiveCity(mother.City)!.Location, now + 40 * Hpd, now);

        Assert.Equal((null, null), (Night(mother), Night(baby)));
    }

    /// <summary>O campo só entra no mundo salvo quando o cenário o liga, e o mundo salvo com mãe e filho na cela reabre com os dois lá.</summary>
    [Fact]
    public void The_custom_is_scenario_data_and_an_older_save_reopens_with_the_same_hash()
    {
        var rules = CourtFrom("""{"Crime":{"Court":{"NurslingStaysHome":true}}}""");
        Assert.True(rules.NurslingStaysHome);
        foreach (bool stays in new[] { false, true })
        {
            var f = New(stays);
            Jail(f);
            string saved = WorldSnapshot.Serialize(f.World);
            Assert.Equal(stays, saved.Contains("NurslingStaysHome"));
            var back = WorldSnapshot.Deserialize(saved);
            Assert.Equal(WorldSnapshot.CanonicalHash(f.World), WorldSnapshot.CanonicalHash(back));
            Assert.Equal(!stays, CellNursling.CellOf(back, back.FindNpc(f.Baby.Id)!, f.Now) is not null);
        }
    }

    private static CourtRules CourtFrom(string json) =>
        LivingWorld.Simulation.Scenarios.WorldRulesScenarioLoader.LoadCrime(json).Value!.Court!;
}
