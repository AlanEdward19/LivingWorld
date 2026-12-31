using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Population.Family;

/// <summary>Gravidez e velhice no dia a dia da casa (#151): quem descansa, quem cobre, quem larga o trabalho pesado pela capacidade do
/// corpo, quem cuida do velho e o que acontece com o velho que não tem ninguém.</summary>
public class HouseholdCareTests
{
    private static readonly WorldCalendar Calendar = new(24, 30, 12);
    private static readonly CellCoord Home = new(1, 1);
    private static readonly ResourceType Food = new(1);
    private static readonly HouseholdCareRules Rules = HouseholdCareRules.PreIndustrial;

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static WorldState World(HouseholdCareRules? care, ulong seed = 3)
    {
        var world = new WorldState(
            Calendar, seed, ScenarioRunner.DefaultMap(1), ScenarioRunner.DefaultPopulationCatalog,
            ScenarioRunner.DefaultPopulationRules, ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog,
            ScenarioRunner.DefaultLifeStageRules, economyRules: ScenarioRunner.DefaultEconomyRules, economyCatalog: ScenarioRunner.DefaultEconomyCatalog,
            familyRules: ScenarioRunner.DefaultFamilyRules with { Care = care });
        world.CurrentDate = WorldDate.Epoch(Calendar).AddYears(100);
        return world;
    }

    private static Npc Person(WorldState world, Sex sex, int age, int altruism = 100, NpcId? mother = null, NpcId? spouse = null)
    {
        var npc = new Npc(
            world.NextNpcIdAndAdvance(), "npc", sex, world.CurrentDate.AddYears(-age), new CultureId(1), Home,
            motherId: mother, fatherId: null, household: null, health: 100,
            personality: Personality.Create(50, 50, 50, 50, 50, 50, 50, altruism, 50, 50).Value!,
            profession: new ProfessionType(1), currentLocation: Home, wallet: new Money(100));
        npc.SetBody(1.65, 60, 20);
        if (spouse is { } s) npc.Marry(s);
        world.AddNpc(npc);
        return npc;
    }

    private static Household House(WorldState world, params Npc[] members)
    {
        var house = new Household(world.NextHouseholdIdAndAdvance(), Home, members[0].Id, members.Select(m => m.Id).ToList());
        world.AddHousehold(house);
        foreach (var m in members) m.JoinHousehold(house.Id);
        return house;
    }

    private static TickContext Ctx(WorldState world, Sink? sink = null) => new(world, world.Rng, world.Scheduler, sink ?? new Sink());

    /// <summary>O corpo na capacidade pedida (músculo de adulto, saúde no valor) e o acerto do mês.</summary>
    private static void Month(WorldState world, Npc npc, double capacity, Sink? sink = null)
    {
        npc.SetBody(1.65, 60, world.BodyRules.Growth.Enabled ? world.BodyRules.Growth.MuscleTarget(npc.Sex, 30, 60, 0.5) : 20);
        npc.SetHealth((int)Math.Round(capacity * 100));
        HouseholdCareSystem.OnMonthlyBody(world, Ctx(world, sink), Rules, npc, world.CurrentDate.TotalHours);
    }

    private static void Day(WorldState world, Sink? sink = null) => new HouseholdCareSystem().Tick(world, Ctx(world, sink));

    private static void Pregnant(WorldState world, Npc mother, int daysAgo)
    {
        long now = world.CurrentDate.TotalHours;
        mother.SetReproduction(new ReproductiveState(Pregnancy: new PregnancyState(now - daysAgo * 24, now + (268 - daysAgo) * 24, 1, "F", 268, false)));
        HouseholdCare.OnConceived(world, mother);
    }

    [Fact]
    public void The_last_third_and_the_lying_in_ask_for_rest_and_the_first_two_thirds_do_not()
    {
        var world = World(Rules);
        var mother = Person(world, Sex.Female, 25);
        House(world, mother, Person(world, Sex.Male, 27));
        long now = world.CurrentDate.TotalHours;

        Pregnant(world, mother, 60);
        Day(world);
        Assert.Equal(0, HouseholdCare.MotherRestShare(world, Rules, mother, now));
        Assert.Null(world.HouseholdCare!.MotherOf(mother.Id.Value)!.Helper);

        Pregnant(world, mother, 200);
        Day(world);
        Assert.Equal(Rules.LatePregnancyRestShare, HouseholdCare.MotherRestShare(world, Rules, mother, now));

        mother.SetReproduction(new ReproductiveState(LastBirthTick: now - 5 * 24));
        Day(world);
        Assert.Equal(1.0, HouseholdCare.MotherRestShare(world, Rules, mother, now));
        Assert.True(HouseholdCare.KeepsFromWork(world, mother, now));
        Assert.True(HouseholdCare.StaysHome(world, mother, now));
        mother.SetControlledAction(ActionType.Idle);
        Assert.False(HouseholdCare.StaysHome(world, mother, now)); // a ordem de fora manda, como no trabalho
        mother.SetControlledAction(null);

        mother.SetReproduction(new ReproductiveState(LastBirthTick: now - 30 * 24));
        Assert.Equal(Rules.ConfinementRestShare, HouseholdCare.MotherRestShare(world, Rules, mother, now));

        mother.SetReproduction(new ReproductiveState(LastBirthTick: now - 41 * 24));
        Assert.Equal(0, HouseholdCare.MotherRestShare(world, Rules, mother, now));
        Day(world);
        Assert.Null(world.HouseholdCare); // acabou o resguardo: sai do livro, e o livro vazio some do mundo
    }

    [Fact]
    public void Another_adult_of_the_house_covers_her_and_the_idle_grandmother_comes_before_the_working_husband()
    {
        var alone = World(Rules);
        var lone = Person(alone, Sex.Female, 25);
        House(alone, lone);
        Pregnant(alone, lone, 200);
        Day(alone);
        Assert.Equal(Rules.LatePregnancyRestShare * Rules.RestShareWithoutHelp,
            HouseholdCare.MotherRestShare(alone, Rules, lone, alone.CurrentDate.TotalHours), 9);

        var world = World(Rules);
        var husband = Person(world, Sex.Male, 27);
        husband.Hire(new WorkplaceId(1));
        var grandmother = Person(world, Sex.Female, 55);
        var mother = Person(world, Sex.Female, 25, spouse: husband.Id);
        House(world, husband, grandmother, mother);
        Pregnant(world, mother, 200);
        Day(world);
        Assert.Equal(grandmother.Id.Value, world.HouseholdCare!.MotherOf(mother.Id.Value)!.Helper);

        world.FindHousehold(mother.Household!.Value)!.RemoveMember(grandmother.Id); // ela se muda: o marido cobre
        grandmother.LeaveHousehold(world.CurrentDate);
        Day(world);
        Assert.Equal(husband.Id.Value, world.HouseholdCare!.MotherOf(mother.Id.Value)!.Helper);
        Assert.True(world.HouseholdCare.IsHelper(husband.Id.Value));
    }

    [Fact]
    public void Heavy_work_ends_by_the_capacity_of_the_body_not_by_age()
    {
        var world = World(Rules);
        var strong = Person(world, Sex.Male, 72);
        var weak = Person(world, Sex.Male, 58);
        var sink = new Sink();
        strong.Hire(new WorkplaceId(1));
        Month(world, strong, 0.75, sink);
        Month(world, weak, 0.55, sink);

        Assert.True(HouseholdCare.HasShift(world, strong, LifeStage.Elder)); // 72 anos e o corpo dá: segue no turno
        Assert.True(HouseholdCare.CanBeHired(world, strong, LifeStage.Elder));
        Assert.False(HouseholdCare.HasShift(world, weak, LifeStage.Adult)); // 58 e o corpo não dá
        Assert.False(HouseholdCare.CanBeHired(world, weak, LifeStage.Adult));
        Assert.True(HouseholdCare.KeepsFromWork(world, weak, world.CurrentDate.TotalHours));
        Assert.False(HouseholdCare.IsDependent(world, weak.Id));
        Assert.Equal($"{weak.Id.Value}|55", Assert.Single(sink.Events, e => e.Kind == WorldEventKind.RetiredFromWork).Payload);

        var before = World(null);
        var old = Person(before, Sex.Male, 72);
        old.Hire(new WorkplaceId(1));
        Assert.False(HouseholdCare.HasShift(before, old, LifeStage.Elder)); // sem a regra, a idade fixa de antes
    }

    [Fact]
    public void The_state_leaves_only_when_the_body_recovers_with_some_margin()
    {
        var world = World(Rules);
        var npc = Person(world, Sex.Female, 66);
        Month(world, npc, 0.40);
        Assert.True(HouseholdCare.IsDependent(world, npc.Id));
        Month(world, npc, 0.47); // dentro da folga: segue dependente
        Assert.True(HouseholdCare.IsDependent(world, npc.Id));
        Month(world, npc, 0.55);
        Assert.False(HouseholdCare.IsDependent(world, npc.Id));
        Assert.True(HouseholdCare.IsRetired(world, npc.Id));
        Month(world, npc, 0.70);
        Assert.False(HouseholdCare.IsRetired(world, npc.Id));
        Assert.Null(world.HouseholdCare);
    }

    [Fact]
    public void A_light_trade_goes_on_until_the_person_depends_on_others()
    {
        var light = Rules with { LightProfessionIds = [1] };
        var world = World(light);
        var teacher = Person(world, Sex.Female, 66);
        teacher.Hire(new WorkplaceId(1));
        teacher.SetHealth(55);
        teacher.SetBody(1.65, 60, world.BodyRules.Growth.MuscleTarget(Sex.Female, 30, 60, 0.5));
        HouseholdCareSystem.OnMonthlyBody(world, Ctx(world), light, teacher, world.CurrentDate.TotalHours);
        Assert.False(HouseholdCare.IsRetired(world, teacher.Id));
        teacher.SetHealth(30);
        HouseholdCareSystem.OnMonthlyBody(world, Ctx(world), light, teacher, world.CurrentDate.TotalHours);
        Assert.True(HouseholdCare.IsDependent(world, teacher.Id));
    }

    [Fact]
    public void The_daughter_cares_then_the_daughter_in_law_then_the_spouse_and_the_carer_loses_part_of_the_work_days()
    {
        var world = World(Rules);
        var elder = Person(world, Sex.Female, 75);
        var husband = Person(world, Sex.Male, 70, spouse: elder.Id);
        elder.Marry(husband.Id);
        var son = Person(world, Sex.Male, 40, mother: elder.Id);
        var wife = Person(world, Sex.Female, 38, spouse: son.Id);
        var daughter = Person(world, Sex.Female, 35, mother: elder.Id);
        var house = House(world, elder, husband, son, wife, daughter);
        Month(world, elder, 0.40);

        foreach (var expected in new[] { daughter, wife, husband, son })
        {
            Day(world);
            Assert.Equal(expected.Id.Value, world.HouseholdCare!.ElderOf(elder.Id.Value)!.Caregiver);
            Assert.True(world.HouseholdCare.IsCaregiver(expected.Id.Value));
            house.RemoveMember(expected.Id);
            expected.LeaveHousehold(world.CurrentDate);
        }

        house.AddMember(daughter.Id);
        daughter.JoinHousehold(house.Id);
        Day(world);
        int kept = 0;
        const int days = 4000;
        for (int d = 0; d < days; d++)
            if (HouseholdCare.KeepsFromWork(world, daughter, world.CurrentDate.TotalHours + d * 24L)) kept++;
        Assert.InRange(kept / (double)days, Rules.CaregiverWorkShare - 0.03, Rules.CaregiverWorkShare + 0.03);
        Assert.False(HouseholdCare.KeepsFromWork(world, son, world.CurrentDate.TotalHours)); // quem não cuida não perde nada
    }

    [Fact]
    public void An_elder_who_needs_care_and_lives_alone_moves_in_with_a_child_bringing_the_pantry()
    {
        var world = World(Rules);
        var elder = Person(world, Sex.Female, 75);
        var alone = House(world, elder);
        alone.Deposit(Food, 12);
        var son = Person(world, Sex.Male, 40, mother: elder.Id);
        var sons = House(world, son);
        var stranger = Person(world, Sex.Male, 40);
        House(world, stranger);
        Month(world, elder, 0.40);

        var sink = new Sink();
        for (int day = 0; day < 400 && elder.Household != sons.Id; day++)
        {
            Day(world, sink);
            world.CurrentDate = world.CurrentDate.AddHours(24);
        }
        Assert.Equal(sons.Id, elder.Household);
        Assert.Contains(elder.Id, sons.Members);
        Assert.Equal(12, sons.Stock[Food]);
        Assert.Null(world.FindHousehold(alone.Id));
        Assert.Equal(son.Id.Value, world.HouseholdCare!.ElderOf(elder.Id.Value)!.Caregiver);
        Assert.Equal($"{elder.Id.Value}|{son.Id.Value}|{sons.Id.Value}|filho", Assert.Single(sink.Events, e => e.Kind == WorldEventKind.ElderTakenIn).Payload);
    }

    public enum Player { Present, Away, Possessed }

    private static void MakePlayer(WorldState world, Npc npc, Player kind)
    {
        if (kind != Player.Possessed) npc.MarkPlayerCharacter("alan");
        npc.Incarnate("alan");
        if (kind == Player.Away) npc.LeaveWorld(world.CurrentDate.TotalHours * 3_600_000L, world.CurrentDate.TotalHours);
    }

    [Theory]
    [InlineData(Player.Present)]
    [InlineData(Player.Possessed)]
    public void The_engine_never_ends_the_job_nor_skips_the_work_of_a_player_character(Player kind)
    {
        var world = World(Rules);
        var workplace = new LivingWorld.Domain.Economy.Workplace(world.NextWorkplaceIdAndAdvance(), new LocationType(1), Home, maxVacancies: 5,
            employees: [], stock: new Dictionary<ResourceType, long>(), treasury: Money.Zero, prices: new Dictionary<ResourceType, long>());
        world.AddWorkplace(workplace);
        var player = Person(world, Sex.Male, 70);
        var other = Person(world, Sex.Male, 70);
        foreach (var npc in new[] { player, other }) { workplace.Hire(npc.Id); npc.Hire(workplace.Id); }
        House(world, player);
        House(world, other);
        MakePlayer(world, player, kind);
        var sink = new Sink();
        foreach (double capacity in new[] { 0.55, 0.40 })
        {
            Month(world, player, capacity, sink);
            Month(world, other, capacity, sink);
        }

        Assert.Null(other.Employer); // controle: a mesma pessoa sem jogador larga
        Assert.Equal(workplace.Id, player.Employer);
        Assert.True(HouseholdCare.HasShift(world, player, LifeStage.Elder));
        Assert.True(HouseholdCare.CanBeHired(world, player, LifeStage.Elder));
        Assert.False(HouseholdCare.KeepsFromWork(world, player, world.CurrentDate.TotalHours));
        Assert.False(HouseholdCare.StaysHome(world, player, world.CurrentDate.TotalHours));
        Assert.True(HouseholdCare.IsDependent(world, player.Id)); // o corpo dele é visto: alguém da casa pode cuidar
        Assert.DoesNotContain(sink.Events, e => e.Payload.StartsWith($"{player.Id.Value}|", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(Player.Present, "velho")]
    [InlineData(Player.Possessed, "velho")]
    [InlineData(Player.Present, "casa")]
    [InlineData(Player.Away, "casa")]
    [InlineData(Player.Present, "parente")]
    [InlineData(Player.Away, "parente")]
    [InlineData(Player.Possessed, "parente")]
    public void The_engine_never_moves_a_player_character_nor_fills_nor_empties_the_house_of_one(Player kind, string role)
    {
        var world = World(Rules);
        var elder = Person(world, Sex.Female, 75);
        var housemate = Person(world, Sex.Male, 10); // criança: não cuida, então a casa procura parente
        var son = Person(world, Sex.Male, 40, mother: elder.Id);
        var sonsWife = Person(world, Sex.Female, 38);
        var old = House(world, elder, housemate);
        var sons = House(world, son, sonsWife);
        old.Deposit(Food, 12);
        MakePlayer(world, role switch { "velho" => elder, "casa" => housemate, _ => son }, kind);
        Month(world, elder, 0.40);
        var sink = new Sink();
        for (int day = 0; day < 400; day++)
        {
            Day(world, sink);
            world.CurrentDate = world.CurrentDate.AddHours(24);
        }

        Assert.DoesNotContain(sink.Events, e => e.Kind == WorldEventKind.ElderTakenIn);
        Assert.Equal((old.Id, old.Id, sons.Id), (elder.Household!.Value, housemate.Household!.Value, son.Household!.Value));
        Assert.Equal((12, 2, 2), (old.Stock[Food], old.Members.Count, sons.Members.Count));
    }

    /// <summary>#192: o neto que serve noutra casa não leva a avó para a casa do dono; e, quando a casa dela se desfaz, o criado que
    /// ela tinha volta para a família dele em vez de se mudar com ela.</summary>
    [Fact]
    public void A_servant_has_no_home_to_offer_and_does_not_move_with_the_elder()
    {
        var world = World(Rules);
        world.FamilyRules = world.FamilyRules with { Marriage = MarriageCustomRules.Default };
        var elder = Person(world, Sex.Female, 75);
        var old = House(world, elder);
        var son = Person(world, Sex.Male, 40, altruism: 100, mother: elder.Id);
        var masters = House(world, Person(world, Sex.Male, 45), son);
        var maid = Person(world, Sex.Female, 12); // nova demais para cuidar da velha
        var origin = House(world, Person(world, Sex.Male, 41), maid);
        void Serve(Npc npc, Household from, Household to)
        {
            if (npc.Household == from.Id && from != to) { from.RemoveMember(npc.Id); npc.LeaveHousehold(world.CurrentDate); to.AddMember(npc.Id); npc.JoinHousehold(to.Id); }
            long now = world.CurrentDate.TotalHours;
            npc.SetService(new ServiceState(from.Id.Value, now, now + world.Calendar.HoursPerYear, now));
        }
        Serve(son, masters, masters);
        Serve(maid, origin, old);
        Month(world, elder, 0.40);
        var sink = new Sink();
        void Days(int count)
        {
            for (int day = 0; day < count && elder.Household == old.Id; day++)
            {
                Day(world, sink);
                world.CurrentDate = world.CurrentDate.AddHours(24);
            }
        }
        Days(400);
        Assert.Equal((old.Id, old.Id), (elder.Household!.Value, maid.Household!.Value));

        son.SetService(null); // controle: dono da vida dele, acolhe a mãe
        Days(400);
        Assert.Equal(masters.Id, elder.Household);
        Assert.Null(maid.Service);
        Assert.Equal(origin.Id, maid.Household);
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.ServiceEnded && e.Payload.StartsWith($"{maid.Id.Value}|", StringComparison.Ordinal));
    }

    /// <summary>#192: o contrato não deixa a mãe sozinha: quem serve volta quando ela depende e ninguém de lá cuida, e fica enquanto cuida.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_servant_goes_back_when_a_parent_at_home_has_nobody_to_care(bool someoneCares)
    {
        var world = World(Rules);
        world.FamilyRules = world.FamilyRules with { Marriage = MarriageCustomRules.Default };
        var mother = Person(world, Sex.Female, 75);
        var son = Person(world, Sex.Male, 20, mother: mother.Id);
        var home = House(world, mother, Person(world, Sex.Male, someoneCares ? 40 : 10));
        var masters = House(world, Person(world, Sex.Male, 45), son);
        long now = world.CurrentDate.TotalHours;
        son.SetService(new ServiceState(home.Id.Value, now, now + world.Calendar.HoursPerYear, now));
        Month(world, mother, 0.40);
        Day(world);
        world.CurrentDate = world.CurrentDate.AddDays(world.Calendar.DaysPerMonth);
        new ServiceSystem().Tick(world, Ctx(world));
        Assert.Equal(someoneCares ? masters.Id : home.Id, son.Household);
        Assert.Equal(someoneCares, son.Service is not null);
        Day(world);
        Assert.NotNull(world.HouseholdCare!.ElderOf(mother.Id.Value)!.Caregiver);
    }

    /// <summary>#192: a casa com velho ou criança pequena tomou o criado para isso: ele cuida e cobre a gestante, depois da família.</summary>
    [Fact]
    public void The_servant_cares_and_covers_after_the_family()
    {
        var world = World(Rules);
        var elder = Person(world, Sex.Female, 75);
        var maid = Person(world, Sex.Female, 20);
        long now = world.CurrentDate.TotalHours;
        maid.SetService(new ServiceState(0, now, now + world.Calendar.HoursPerYear, now));
        var man = Person(world, Sex.Male, 30);
        var home = House(world, elder, maid, man);
        Assert.Equal(man.Id, HouseholdCare.ChooseCaregiver(world, Rules, elder, home, now));
        Assert.Equal(man.Id, HouseholdCare.ChooseHelper(world, Rules, elder, home, now));
        home.RemoveMember(man.Id);
        Assert.Equal(maid.Id, HouseholdCare.ChooseCaregiver(world, Rules, elder, home, now));
        Assert.Equal(maid.Id, HouseholdCare.ChooseHelper(world, Rules, elder, home, now));
    }

    /// <summary>#173: o homem que criou o enteado é o pai dele: na velhice, é o enteado quem cuida e quem o acolhe.</summary>
    [Fact]
    public void The_stepson_looks_after_the_man_who_raised_him()
    {
        foreach (bool raised in new[] { true, false })
        {
            var world = World(Rules);
            var elder = Person(world, Sex.Male, 75);
            var lodger = Person(world, Sex.Male, 30);
            var stepson = Person(world, Sex.Male, 30);
            if (raised) stepson.SetSocialFather(new SocialFather(elder.Id.Value, 0, ByMarriage: true));
            var home = House(world, elder, lodger, stepson);
            Assert.Equal(raised ? stepson.Id : lodger.Id, HouseholdCare.ChooseCaregiver(world, Rules, elder, home, world.CurrentDate.TotalHours));

            home.RemoveMember(lodger.Id);
            home.RemoveMember(stepson.Id);
            House(world, stepson);
            elder.SetBody(1.65, 60, world.BodyRules.Growth.MuscleTarget(Sex.Male, 30, 60, 0.5));
            elder.SetHealth(40);
            HouseholdCareSystem.OnMonthlyBody(world, Ctx(world), Rules, elder, world.CurrentDate.TotalHours);
            var sink = new Sink();
            Day(world, sink);
            Assert.Equal(raised ? "filho" : null, sink.Events.SingleOrDefault(e => e.Kind == WorldEventKind.ElderTakenIn)?.Payload.Split('|')[3]);
        }
    }

    [Fact]
    public void The_weights_of_who_takes_the_elder_in_are_scenario_data()
    {
        // o irmão mora numa casa e a neta noutra: a ordem do laço, trocada no dado, troca quem é chamado
        string Host(HouseholdCareRules rules)
        {
            var world = World(rules);
            var mother = Person(world, Sex.Female, 99);
            var elder = Person(world, Sex.Female, 75, mother: mother.Id);
            var child = Person(world, Sex.Female, 50, mother: elder.Id);
            mother.Die(world.CurrentDate);
            House(world, elder);
            House(world, Person(world, Sex.Male, 70, mother: mother.Id));
            House(world, Person(world, Sex.Female, 25, mother: child.Id));
            child.Die(world.CurrentDate);
            elder.SetBody(1.65, 60, world.BodyRules.Growth.MuscleTarget(Sex.Female, 30, 60, 0.5));
            elder.SetHealth(40);
            HouseholdCareSystem.OnMonthlyBody(world, Ctx(world), rules, elder, world.CurrentDate.TotalHours);
            var sink = new Sink();
            Day(world, sink);
            return sink.Events.SingleOrDefault(e => e.Kind == WorldEventKind.ElderTakenIn)?.Payload.Split('|')[3] ?? "ninguém";
        }
        Assert.Equal("neto", Host(Rules));
        Assert.Equal("irmao", Host(Rules with { SiblingBond = 0.9 }));
        Assert.Equal("ninguém", Host(Rules with { SiblingBond = 0, GrandchildBond = 0 }));
    }

    /// <summary>O mundo gravado antes da #151 (sem <c>Care</c> nem o livro no JSON) reabre com o mesmo hash, sem ganhar a regra, e segue igual.</summary>
    [Fact]
    public void A_world_saved_before_the_care_reopens_with_the_same_hash_and_goes_on_the_same()
    {
        var (today, _) = ScenarioRunner.Create(seed: 7);
        var (before, clock) = ScenarioRunner.Create(seed: 7, familyRules: ScenarioRunner.DefaultFamilyRules with { Care = null });
        var stripped = System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(today))!.AsObject();
        Assert.True(stripped["FamilyRules"]!.AsObject().Remove("Care"));
        stripped.Remove("HouseholdCare");
        Assert.Equal(WorldSnapshot.CanonicalHash(before), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(stripped.ToJsonString())));

        clock.Run(before, 24 * 60);
        string saved = WorldSnapshot.Serialize(before);
        Assert.DoesNotContain("\"Care\"", saved);
        Assert.DoesNotContain("\"HouseholdCare\"", saved);
        var reopened = WorldSnapshot.Deserialize(saved);
        Assert.Equal(WorldSnapshot.CanonicalHash(before), WorldSnapshot.CanonicalHash(reopened));
        clock.Run(before, 24 * 20);
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(reopened, 24 * 20);
        Assert.Equal(WorldSnapshot.CanonicalHash(before), WorldSnapshot.CanonicalHash(reopened));
    }

    [Fact]
    public void Without_kin_the_elder_stays_alone_and_the_treasury_gives_alms()
    {
        var world = World(Rules);
        var city = new LivingWorld.Domain.Cities.City(world.NextCityId(), Home, 0, null, LivingWorld.Domain.Cities.AggregatePopulationPool.Empty);
        world.AddCity(city);
        city.CreditTreasury(new Money(10_000));
        var elder = Person(world, Sex.Male, 75);
        elder.TryDebitWallet(new Money(100));
        elder.JoinCity(city.Id);
        var house = House(world, elder);
        house.JoinCity(city.Id);
        var stranger = Person(world, Sex.Male, 40, altruism: 0);
        House(world, stranger);
        Month(world, elder, 0.40);
        Day(world);
        Assert.Equal(house.Id, elder.Household);
        Assert.Null(world.HouseholdCare!.ElderOf(elder.Id.Value)!.Caregiver);
        Assert.Equal(Rules.UncaredHazard, HouseholdCare.HazardMultiplier(world, elder));
        Assert.Equal(1.0, HouseholdCare.HazardMultiplier(world, stranger));

        new MutualAidSystem().Tick(world, Ctx(world));
        Assert.True(elder.Wallet.Amount > 0 || house.Stock.GetValueOrDefault(Food) > 0);
    }

    /// <summary>Par da mesma seed: os mesmos 200 idosos dependentes, com um parente na casa ou sós, dez anos de mortalidade.</summary>
    [Fact]
    public void Dependent_elders_with_kin_at_home_outlive_the_same_elders_alone_in_18_of_20_seeds()
    {
        int better = 0;
        for (ulong seed = 1; seed <= 20; seed++)
            if (LifeYears(seed, withKin: true) > LifeYears(seed, withKin: false)) better++;
        Assert.InRange(better, 18, 20);
    }

    private static void Jail(WorldState world, params Npc[] held)
    {
        if (world.Crime is null) world.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        var custody = (world.Crime!.Court ??= new LivingWorld.Simulation.Crime.CourtLedger()).Custody;
        custody.Clear();
        custody.AddRange(held.Select(n => new LivingWorld.Simulation.Crime.Custody { Npc = n.Id.Value }));
    }

    /// <summary>#165: a filha presa deixa de cuidar do pai e o marido preso deixa de cobrir a gestante; outro da casa assume no dia, e ninguém
    /// cuida em casa de quem está na prisão.</summary>
    [Fact]
    public void Someone_in_jail_neither_cares_nor_is_cared_for_at_home()
    {
        var world = World(Rules with { KinTakeIn = false });
        var elder = Person(world, Sex.Male, 75);
        var daughter = Person(world, Sex.Female, 30, mother: elder.Id);
        var husband = Person(world, Sex.Male, 33, spouse: daughter.Id);
        daughter.Marry(husband.Id);
        var sister = Person(world, Sex.Female, 40);
        House(world, elder, daughter, husband, sister);
        Month(world, elder, 0.40);
        Pregnant(world, daughter, 200);
        (long? Care, long? Help) Book() => (world.HouseholdCare!.ElderOf(elder.Id.Value)!.Caregiver, world.HouseholdCare.MotherOf(daughter.Id.Value)!.Helper);

        Day(world);
        Assert.Equal((daughter.Id.Value, husband.Id.Value), Book());

        Jail(world, daughter, husband);
        Day(world);
        Assert.Equal((sister.Id.Value, null), Book()); // a irmã assume o velho; a gestante presa não tem quem a cubra em casa

        Jail(world, husband);
        Day(world);
        Assert.Equal((sister.Id.Value, sister.Id.Value), Book()); // de volta em casa, quem a cobre é a irmã

        Jail(world, elder);
        Day(world);
        Assert.Null(Book().Care);
    }

    /// <summary>#165: preso o único que cuidava, o velho vai para a casa do outro filho; o velho preso fica onde está. A criança que ele tinha
    /// acolhido vai junto e segue anotada na casa nova, para poder voltar quando quem cuidava dela sair.</summary>
    [Fact]
    public void The_elder_whose_carer_is_jailed_is_taken_in_with_the_child_he_was_keeping_and_a_jailed_elder_is_not_moved()
    {
        (WorldState World, Npc Elder, Npc Carer, Npc Child, Household Old, Household Sons) Scene()
        {
            var world = World(Rules with { HostWillingFloor = 1 });
            var elder = Person(world, Sex.Male, 75);
            var carer = Person(world, Sex.Female, 40);
            var child = Person(world, Sex.Male, 6);
            var son = Person(world, Sex.Male, 45, mother: elder.Id);
            var old = House(world, elder, carer, child);
            var sons = House(world, son);
            Month(world, elder, 0.40);
            Day(world);
            Assert.Equal(carer.Id.Value, world.HouseholdCare!.ElderOf(elder.Id.Value)!.Caregiver);
            return (world, elder, carer, child, old, sons);
        }

        var moved = Scene();
        Jail(moved.World, moved.Carer);
        var parent = Person(moved.World, Sex.Female, 30);
        moved.World.Crime!.Court!.Wards = [new LivingWorld.Simulation.Crime.Ward { Child = moved.Child.Id.Value, Held = parent.Id.Value, Home = moved.Old.Id.Value }];
        Day(moved.World);
        Assert.Equal((moved.Sons.Id, moved.Sons.Id), (moved.Elder.Household!.Value, moved.Child.Household!.Value));
        Assert.Equal(moved.Sons.Id.Value, Assert.Single(moved.World.Crime.Court.Wards!).Home);

        var still = Scene();
        Jail(still.World, still.Elder, still.Carer);
        Day(still.World);
        Assert.Equal(still.Old.Id, still.Elder.Household!.Value);
    }

    private static double LifeYears(ulong seed, bool withKin)
    {
        var world = World(Rules with { KinTakeIn = false }, seed);
        var elders = new List<Npc>();
        for (int i = 0; i < 200; i++)
        {
            var elder = Person(world, i % 2 == 0 ? Sex.Female : Sex.Male, 72);
            var kin = Person(world, Sex.Female, 30, mother: elder.Id);
            if (withKin) House(world, elder, kin);
            else { House(world, elder); House(world, kin); }
            elder.SetHealth(40);
            HouseholdCareSystem.OnMonthlyBody(world, Ctx(world), Rules, elder, world.CurrentDate.TotalHours);
            elders.Add(elder);
        }
        Day(world);
        long lived = 0;
        for (int month = 0; month < 60; month++)
            foreach (var elder in elders)
            {
                if (!elder.IsAlive) continue;
                double risk = MortalitySystem.WindowRisk(world, elder, world.CurrentDate.TotalHours, Calendar.HoursPerMonth);
                if (world.Rng.DrawFor("care-pair", unchecked(elder.Id.Value * 1_000_003L + month)) < risk) elder.Die(world.CurrentDate);
                else lived++;
            }
        return lived / 12.0;
    }

    [Fact]
    public void A_grandparent_who_stays_home_teaches_the_child_of_the_house()
    {
        var world = World(Rules);
        var elder = Person(world, Sex.Male, 70);
        var child = Person(world, Sex.Female, 9);
        var house = House(world, elder, child);
        Assert.Equal(1.0, HouseholdCare.TeachingGain(world, house, child.Id));
        Month(world, elder, 0.55);
        Assert.Equal(Rules.RetiredTeachingGain, HouseholdCare.TeachingGain(world, house, child.Id));
    }

    [Fact]
    public void The_book_survives_the_snapshot_and_is_absent_while_nobody_needs_care()
    {
        var world = World(Rules);
        Assert.DoesNotContain("\"HouseholdCare\"", WorldSnapshot.Serialize(world));
        var elder = Person(world, Sex.Female, 75);
        var daughter = Person(world, Sex.Female, 40, mother: elder.Id);
        House(world, elder, daughter);
        Month(world, elder, 0.40);
        Day(world);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(daughter.Id.Value, back.HouseholdCare!.ElderOf(elder.Id.Value)!.Caregiver);
        Assert.True(back.HouseholdCare.IsCaregiver(daughter.Id.Value));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
    }

    /// <summary>Uma casa de homens jovens por 60 dias: ninguém grávida nem velho, então ligar a regra não muda nada além dela mesma.</summary>
    [Fact]
    public void With_nobody_pregnant_or_old_the_world_is_the_one_without_the_rule()
    {
        string Run(HouseholdCareRules? care)
        {
            var world = World(care);
            for (int i = 0; i < 3; i++) House(world, Person(world, Sex.Male, 22 + i), Person(world, Sex.Male, 25 + i));
            new WorldClock(ScenarioRunner.DefaultSystems()).Run(world, 60 * 24);
            Assert.Null(world.HouseholdCare);
            world.FamilyRules = world.FamilyRules with { Care = null };
            world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.FamilyRules));
            return WorldSnapshot.CanonicalHash(world);
        }
        Assert.Equal(Run(null), Run(Rules));
    }

    [Fact]
    public void The_scenario_block_changes_only_the_fields_it_gives_and_refuses_what_it_does_not_know()
    {
        var family = ScenarioRunner.DefaultFamilyRules;
        Assert.Same(family, HouseholdCareScenarioBlock.Apply("{}", family).Value);
        var short30 = HouseholdCareScenarioBlock.Apply("""{"HouseholdCare": {"ConfinementDays": 30, "LightProfessionIds": [4]}}""", family).Value!.Care!;
        Assert.Equal((30, Rules.LyingInDays), (short30.ConfinementDays, short30.LyingInDays));
        Assert.Equal([4], short30.LightProfessionIds);
        Assert.Null(HouseholdCareScenarioBlock.Apply("""{"HouseholdCare": {"Enabled": false}}""", family).Value!.Care);
        Assert.Contains("ConfinmentDays", HouseholdCareScenarioBlock.Apply("""{"HouseholdCare": {"ConfinmentDays": 30}}""", family).Error);
        Assert.Contains("CaregiverWorkShare", HouseholdCareScenarioBlock.Apply("""{"HouseholdCare": {"CaregiverWorkShare": 2}}""", family).Error);
    }

    [Fact]
    public void Rules_out_of_range_are_refused()
    {
        Assert.Null(Rules.Validate());
        Assert.NotNull((Rules with { CaregiverWorkShare = 1.2 }).Validate());
        Assert.NotNull((Rules with { DependentBelowCapacity = 0.9 }).Validate());
        Assert.NotNull((Rules with { ConfinementDays = 5 }).Validate());
        Assert.NotNull((Rules with { UncaredHazard = 0.5 }).Validate());
        Assert.NotNull((Rules with { NephewBond = 2 }).Validate());
        Assert.NotNull((Rules with { HostMeansHalfMonths = 0 }).Validate());
        Assert.NotNull((Rules with { LatePregnancyRestShare = double.NaN }).Validate());
    }
}
