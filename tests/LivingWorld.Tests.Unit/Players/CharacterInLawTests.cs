using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Authoring;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#220 (AD-369): os laços por casamento e de criação (cunhado, sogro, genro e nora, enteado, padrasto e madrasta) com laço real
/// pelo casamento registrado; recusa com motivo quando não dá, sem mudar o mundo; e o replay dá o mesmo hash.</summary>
public class CharacterInLawTests
{
    // avós (0, 1); Ana (2) filha deles, casada com Davi (3, sem pais registrados); Bruno (4) solteiro, filho dos avós; Kai (5), Lia (6)
    private const string Clan =
        "{\"Members\":[" +
        "{\"Name\":\"Avo Reis\",\"Sex\":\"Male\",\"AgeYears\":70,\"ProfessionId\":1,\"Spouse\":1}," +
        "{\"Name\":\"Ava Reis\",\"Sex\":\"Female\",\"AgeYears\":66,\"ProfessionId\":2,\"Spouse\":0}," +
        "{\"Name\":\"Ana Reis\",\"Sex\":\"Female\",\"AgeYears\":42,\"ProfessionId\":2,\"Spouse\":3,\"Mother\":1,\"Father\":0}," +
        "{\"Name\":\"Davi Lima\",\"Sex\":\"Male\",\"AgeYears\":44,\"ProfessionId\":1,\"Spouse\":2}," +
        "{\"Name\":\"Bruno Reis\",\"Sex\":\"Male\",\"AgeYears\":38,\"ProfessionId\":1,\"Mother\":1,\"Father\":0}," +
        "{\"Name\":\"Kai Lima\",\"Sex\":\"Male\",\"AgeYears\":12,\"ProfessionId\":1,\"Mother\":2,\"Father\":3}," +
        "{\"Name\":\"Lia Lima\",\"Sex\":\"Female\",\"AgeYears\":9,\"ProfessionId\":1,\"Mother\":2,\"Father\":3}]}";

    internal sealed record Arm(WorldState World, WorldClock Clock, BufferingWorldEventSink Sink, LivingWorld.Domain.Cities.City City, IReadOnlyList<Npc> Clan);

    internal static Arm Village()
    {
        var (world, _) = ScenarioRunner.Create(seed: 21, initialPopulation: 30, hearthRules: LivingWorld.Domain.Hearth.HearthRules.Disabled); // #189: a vila em que a afinidade de Bruno foi escolhida
        var sink = new BufferingWorldEventSink();
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink);
        var made = WorldAuthoringCommands.CreateHousehold(world, new TickContext(world, world.Rng, world.Scheduler, sink), JsonNode.Parse(Clan)!.AsObject());
        Assert.True(made.IsSuccess, made.Error);
        var members = made.Value!.NpcIds.Select(id => world.FindNpc(new LivingWorld.Domain.Shared.NpcId(id))!).ToList();
        var city = world.FindActiveCity(members[0].City)!;
        sink.DrainAll();
        return new Arm(world, clock, sink, city, members);
    }

    internal static CharacterRole Role(string kind, Npc anchor, Npc? via = null) => new(kind, anchor.Id.Value, ViaId: via?.Id.Value);

    internal static CharacterSpec Spec(Arm arm, CharacterRole role, int? age = null, long seed = 1, Sex? sex = null) =>
        new(arm.City.Id.Value, Sex: sex, AgeYears: age, Seed: seed, Role: role);

    private static int Adult(Arm arm, CharacterRole role)
    {
        var window = CharacterBuilder.AgeWindow(arm.World, arm.City, role);
        Assert.True(window.IsSuccess, window.Error);
        return Math.Max(window.Value.Min, Math.Min(window.Value.Max, 30));
    }

    [Fact]
    public void A_sibling_in_law_through_the_spouse_is_a_full_sibling_of_the_spouse()
    {
        var arm = Village();
        var (grandfather, grandmother, ana, davi) = (arm.Clan[0], arm.Clan[1], arm.Clan[2], arm.Clan[3]);
        var role = Role(CharacterRole.SiblingInLaw, davi, ana); // cunhado de Davi: irmão de Ana, a mulher dele

        var made = new PlayerService(arm.Sink).Character(arm.World, "cunhado", Spec(arm, role, Adult(arm, role)));

        Assert.True(made.IsSuccess, made.Error);
        Assert.Equal((grandmother.Id, grandfather.Id), (made.Value!.MotherId, made.Value.FatherId));
        Assert.True(CourtshipSystem.IsFirstDegreeRelative(made.Value, ana));
        Assert.False(CourtshipSystem.IsFirstDegreeRelative(made.Value, davi)); // de Davi é parente por casamento, não de sangue
    }

    [Fact]
    public void A_sibling_in_law_through_a_sibling_marries_the_single_sibling()
    {
        var arm = Village();
        var (ana, bruno) = (arm.Clan[2], arm.Clan[4]);
        var role = Role(CharacterRole.SiblingInLaw, ana, bruno); // cunhada de Ana: casada com Bruno, o irmão dela

        var made = new PlayerService(arm.Sink).Character(arm.World, "cunhada", Spec(arm, role, Adult(arm, role), sex: Sex.Female));

        Assert.True(made.IsSuccess, made.Error);
        Assert.Equal(bruno.Id, made.Value!.Spouse);
        Assert.Equal(made.Value.Id, bruno.Spouse);
        Assert.Null(made.Value.MotherId);
    }

    [Fact]
    public void A_parent_in_law_fills_the_empty_parent_slot_of_the_spouse_and_is_never_younger_than_a_parent_could_be()
    {
        var arm = Village();
        var (ana, davi) = (arm.Clan[2], arm.Clan[3]);
        var role = Role(CharacterRole.ParentInLaw, ana); // sogra de Ana: a mãe de Davi, que não tem pais registrados
        var window = CharacterBuilder.AgeWindow(arm.World, arm.City, role);
        Assert.True(window.IsSuccess, window.Error);
        Assert.True(window.Value.Min >= 44 + arm.World.PopulationRules.FertilityMinAge - 1);

        var made = new PlayerService(arm.Sink).Character(arm.World, "sogra", Spec(arm, role, window.Value.Min, sex: Sex.Female));

        Assert.True(made.IsSuccess, made.Error);
        Assert.Equal(made.Value!.Id, davi.MotherId);
        Assert.Null(davi.FatherId); // o outro lugar segue vazio: o motor não inventa o sogro
        Assert.Equal(ana.Household, made.Value.Household);
        Assert.True(CourtshipSystem.IsFirstDegreeRelative(made.Value, davi));
    }

    [Fact]
    public void A_child_in_law_marries_a_single_child_of_the_relative()
    {
        var arm = Village();
        var (grandfather, bruno) = (arm.Clan[0], arm.Clan[4]);
        var role = Role(CharacterRole.ChildInLaw, grandfather, bruno); // nora do avô: casada com Bruno

        var made = new PlayerService(arm.Sink).Character(arm.World, "nora", Spec(arm, role, Adult(arm, role), sex: Sex.Female));

        Assert.True(made.IsSuccess, made.Error);
        Assert.Equal(bruno.Id, made.Value!.Spouse);
        Assert.Contains(arm.Sink.DrainAll(), e => e.Kind == LivingWorld.Domain.History.WorldEventKind.CharacterJoinedFamily);
    }

    [Fact]
    public void A_stepchild_is_a_child_of_the_spouse_only_and_lives_in_the_home_of_the_step_parent()
    {
        var arm = Village();
        var (ana, davi) = (arm.Clan[2], arm.Clan[3]);
        var role = Role(CharacterRole.StepChild, davi); // enteado de Davi: filho só de Ana

        var made = new PlayerService(arm.Sink).Character(arm.World, "enteado", Spec(arm, role, 10));

        Assert.True(made.IsSuccess, made.Error);
        Assert.Equal(ana.Id, made.Value!.MotherId);
        Assert.Null(made.Value.FatherId);
        Assert.Equal(davi.Household, made.Value.Household);
        Assert.False(CourtshipSystem.IsFirstDegreeRelative(made.Value, davi));
    }

    [Fact]
    public void A_step_parent_marries_the_single_parent_of_the_relative()
    {
        var arm = Village();
        var bruno = arm.Clan[4];
        var service = new PlayerService(arm.Sink);
        var child = service.Character(arm.World, "filho", Spec(arm, Role(CharacterRole.Child, bruno), 10)); // filho só de Bruno
        Assert.True(child.IsSuccess, child.Error); // segue vivendo na cidade (conduzido por outro jogador)
        var role = Role(CharacterRole.StepParent, child.Value!, bruno); // madrasta: casada com Bruno, o pai

        var made = service.Character(arm.World, "madrasta", Spec(arm, role, Adult(arm, role), seed: 3, sex: Sex.Female));

        Assert.True(made.IsSuccess, made.Error);
        Assert.Equal(bruno.Id, made.Value!.Spouse);
        Assert.NotEqual(made.Value.Id, child.Value!.MotherId);
    }

    [Fact]
    public void Impossible_in_law_ties_are_refused_with_a_reason_and_nothing_changes()
    {
        var arm = Village();
        var (grandfather, ana, davi, bruno, kai) = (arm.Clan[0], arm.Clan[2], arm.Clan[3], arm.Clan[4], arm.Clan[5]);
        var service = new PlayerService(arm.Sink);
        string before = WorldSnapshot.CanonicalHash(arm.World);

        var refusals = new[]
        {
            Spec(arm, Role(CharacterRole.SiblingInLaw, bruno, davi)), // Davi não é cônjuge nem irmão de Bruno
            Spec(arm, Role(CharacterRole.ParentInLaw, bruno)), // Bruno não é casado
            Spec(arm, Role(CharacterRole.ParentInLaw, davi)), // Ana já tem pai e mãe
            Spec(arm, Role(CharacterRole.ChildInLaw, grandfather, ana)), // Ana já é casada
            Spec(arm, Role(CharacterRole.StepChild, bruno)), // sem cônjuge
            Spec(arm, Role(CharacterRole.StepParent, kai, ana)), // Ana já é casada
            Spec(arm, Role(CharacterRole.SiblingInLaw, ana)), // sem ViaId
        };
        foreach (var spec in refusals)
        {
            var result = service.Character(arm.World, "x", spec);
            Assert.False(result.IsSuccess);
            Assert.StartsWith(PlayerCommands.Conflict, result.Error);
            Assert.True(result.Error!.Length > PlayerCommands.Conflict.Length + 10, result.Error); // o motivo vem escrito
        }
        Assert.Empty(service.Log.Records);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(arm.World));
    }

    // cada sequência cobre laços que não disputam a mesma pessoa livre (Bruno casa uma vez só); com logout entre eles
    [Theory]
    [InlineData("sibling-in-law:davi:ana,parent-in-law:ana::Male,step-child:davi,child-in-law:grandfather:bruno:Female")]
    [InlineData("sibling-in-law:ana:bruno:Female,sibling:grandfather::Female")]
    [InlineData("child:bruno,step-parent:new:bruno:Female,uncle:kai:davi:Male")]
    public void Each_tie_replays_to_the_same_hash(string steps)
    {
        var arm = Village();
        string snapshot = WorldSnapshot.Serialize(arm.World);
        var service = new PlayerService(arm.Sink);
        var named = new Dictionary<string, Npc>
        {
            ["grandfather"] = arm.Clan[0],
            ["ana"] = arm.Clan[2],
            ["davi"] = arm.Clan[3],
            ["bruno"] = arm.Clan[4],
            ["kai"] = arm.Clan[5],
        };
        arm.Clock.Run(arm.World, 3);
        long seed = 1;
        foreach (string step in steps.Split(','))
        {
            var parts = step.Split(':');
            var (kind, anchor) = (parts[0], named[parts[1]]);
            Npc? via = parts.Length > 2 && parts[2] != "" ? named[parts[2]] : null;
            Sex? sex = parts.Length > 3 ? Enum.Parse<Sex>(parts[3]) : null;
            var role = Role(kind, anchor, via);
            int age = kind is CharacterRole.StepChild or CharacterRole.Child ? 8 : kind == CharacterRole.Sibling ? 66 : Adult(arm, role);
            string player = $"p{seed}";
            var made = service.Character(arm.World, player, Spec(arm, role, age, seed++, sex));
            Assert.True(made.IsSuccess, $"{kind}: {made.Error}");
            named["new"] = made.Value!;
            arm.Clock.Run(arm.World, 12);
            if (kind != CharacterRole.Child) Assert.True(service.Logout(arm.World, player).IsSuccess); // a criança segue na cidade (o padrasto precisa dela)
        }
        arm.Clock.Run(arm.World, 24);

        var replayed = PlayerReplay.Run(snapshot, service.Log.Records, new WorldClock(ScenarioRunner.DefaultSystems(), sink: new BufferingWorldEventSink()),
            new BufferingWorldEventSink(), arm.World.CurrentDate.TotalMilliseconds);

        Assert.Equal(WorldSnapshot.CanonicalHash(arm.World), WorldSnapshot.CanonicalHash(replayed));
    }
}
