using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Population;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Players.CharacterInLawTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#220 (AD-369): o irmão do fundador sem pais no registro ganha pais já falecidos e coerentes (decisão do dono), e o bebê
/// entra numa família com quem cuide e, no colo, com quem amamente, sob as regras de qualquer criança.</summary>
public class CharacterAncestryTests
{
    [Fact]
    public void A_sibling_of_a_founder_gets_dead_coherent_parents_shared_with_the_founder_who_remembers_them()
    {
        var arm = Village();
        var grandfather = arm.Clan[0]; // fundador: sem pais no registro
        var role = Role(CharacterRole.Sibling, grandfather);
        var window = CharacterBuilder.AgeWindow(arm.World, arm.City, role);
        Assert.True(window.IsSuccess, window.Error);
        var now = arm.World.CurrentDate;
        var rules = arm.World.PopulationRules;

        var made = new PlayerService(arm.Sink).Character(arm.World, "irma", Spec(arm, role, 66, sex: Sex.Female));

        Assert.True(made.IsSuccess, made.Error);
        var sister = made.Value!;
        Assert.NotNull(grandfather.MotherId);
        Assert.Equal((grandfather.MotherId, grandfather.FatherId), (sister.MotherId, sister.FatherId));
        var mother = arm.World.FindNpc(sister.MotherId!.Value)!;
        var father = arm.World.FindNpc(sister.FatherId!.Value)!;
        Assert.False(mother.IsAlive);
        Assert.False(father.IsAlive);
        Assert.Equal(father.Id, mother.Spouse);
        var (elder, younger) = (grandfather.BirthDate, sister.BirthDate);
        Assert.InRange(CharacterRoles.YearsSince(mother.BirthDate, elder), rules.FertilityMinAge, rules.FertilityMaxAge);
        Assert.InRange(CharacterRoles.YearsSince(mother.BirthDate, younger), rules.FertilityMinAge, rules.FertilityMaxAge);
        foreach (var parent in new[] { mother, father })
            Assert.InRange(parent.DeathDate!.Value.TotalHours, younger.TotalHours + 1, now.TotalHours - 1); // morreu depois do caçula, antes de agora
        Assert.EndsWith("Reis", sister.Name); // o nome de família da linhagem, o de nascença do irmão
        Assert.True(CourtshipSystem.IsFirstDegreeRelative(sister, grandfather));
        Assert.True(Kinship.Relatedness(arm.World, sister, arm.Clan[2], 3) > 0); // tia de Ana pelo sangue
        long[] parents = [mother.Id.Value, father.Id.Value];
        Assert.Contains(grandfather.Psyche!.Memories, m => m.Kind == LifeEventKind.ParentDied && parents.Contains(m.Other)); // a lembrança da perda
        Assert.Contains(sister.Psyche!.Memories, m => m.Kind == LifeEventKind.ParentDied && parents.Contains(m.Other));
        Assert.Contains(sister, LivingWorld.Simulation.Population.Lifecycle.EstateSystem.HeirsOf(arm.World, BachelorBrotherOf(arm, sister)));
    }

    // um irmão inteiro solteiro, sem filhos: com os pais mortos, herdam dele os irmãos (o registro dos pais é o que liga a herança)
    private static Npc BachelorBrotherOf(Arm arm, Npc sister)
    {
        var brother = new PlayerService(arm.Sink).Character(arm.World, "irmao", Spec(arm, Role(CharacterRole.Sibling, sister), 68, seed: 9, sex: Sex.Male));
        Assert.True(brother.IsSuccess, brother.Error);
        return brother.Value!;
    }

    [Fact]
    public void An_uncle_through_a_founder_and_a_sibling_in_law_through_a_founder_spouse_get_the_same_registered_ancestors()
    {
        var arm = Village();
        var (ana, davi, kai) = (arm.Clan[2], arm.Clan[3], arm.Clan[5]);
        var service = new PlayerService(arm.Sink);
        var uncle = Role(CharacterRole.Uncle, kai, davi); // tio de Kai pelo pai, Davi, que não tem pais registrados

        var asUncle = service.Character(arm.World, "tio", Spec(arm, uncle, 40, sex: Sex.Male));
        Assert.True(asUncle.IsSuccess, asUncle.Error);
        Assert.True(service.Logout(arm.World, "tio").IsSuccess);
        var inLaw = Role(CharacterRole.SiblingInLaw, ana, davi); // cunhada de Ana: irmã de Davi, agora pelos pais registrados
        var asInLaw = service.Character(arm.World, "cunhada", Spec(arm, inLaw, 41, seed: 2, sex: Sex.Female));

        Assert.True(asInLaw.IsSuccess, asInLaw.Error);
        Assert.NotNull(davi.FatherId);
        Assert.Equal((davi.MotherId, davi.FatherId), (asUncle.Value!.MotherId, asUncle.Value.FatherId));
        Assert.Equal((davi.MotherId, davi.FatherId), (asInLaw.Value!.MotherId, asInLaw.Value.FatherId)); // os mesmos: não se sorteiam de novo
    }

    [Fact]
    public void A_founder_sibling_too_far_apart_in_age_is_refused_with_the_reason_and_the_preview_changes_nothing()
    {
        var arm = Village();
        var grandfather = arm.Clan[0];
        var service = new PlayerService(arm.Sink);
        string before = WorldSnapshot.CanonicalHash(arm.World);

        var refused = service.Character(arm.World, "irma", Spec(arm, Role(CharacterRole.Sibling, grandfather), 20));
        var preview = CharacterBuilder.Resolve(arm.World, "irma", Spec(arm, Role(CharacterRole.Sibling, grandfather), 66));

        Assert.StartsWith(PlayerCommands.Conflict, refused.Error);
        Assert.Contains("idade", refused.Error);
        Assert.True(preview.IsSuccess, preview.Error);
        Assert.NotNull(preview.Value!.Ancestors); // a prévia mostra os pais que o motor registraria
        Assert.Empty(service.Log.Records);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(arm.World));
    }

    [Fact]
    public void A_baby_in_arms_enters_as_a_nursling_of_the_mother_with_the_birth_recorded()
    {
        var arm = Village();
        var ana = arm.Clan[2];
        long now = arm.World.CurrentDate.TotalHours;

        var made = new PlayerService(arm.Sink).Character(arm.World, "bebe", Spec(arm, Role(CharacterRole.Child, ana), 0));

        Assert.True(made.IsSuccess, made.Error);
        var baby = made.Value!;
        Assert.Equal(ana.Id, baby.MotherId);
        Assert.Equal(ana.Household, baby.Household);
        Assert.True(Lactation.IsNursling(arm.World, baby, now));
        Assert.Equal(baby.BirthDate.TotalHours, ana.Reproduction?.LastBirthTick);
        Assert.True(Lactation.CanNurse(arm.World, ana, now));
        arm.Clock.Run(arm.World, 24 * 3);
        Assert.True(baby.IsAlive); // mama, é cuidado pela casa como qualquer lactente
    }

    [Fact]
    public void A_baby_in_arms_without_anyone_to_nurse_is_refused_and_an_older_small_child_is_not()
    {
        var arm = Village();
        var bruno = arm.Clan[4]; // solteiro: o filho dele não tem mãe no registro e ninguém da casa amamenta
        var service = new PlayerService(arm.Sink);
        var role = Role(CharacterRole.Child, bruno);

        var baby = service.Character(arm.World, "bebe", Spec(arm, role, 0));
        var toddler = service.Character(arm.World, "crianca", Spec(arm, role, 3, seed: 2));

        Assert.StartsWith(PlayerCommands.Conflict, baby.Error);
        Assert.True(toddler.IsSuccess, toddler.Error); // aos 3, já não mama: basta quem cuide
        Assert.Equal(bruno.Id, toddler.Value!.FatherId);
    }

    [Fact]
    public void The_small_child_body_does_only_what_its_development_allows_and_cries_to_call_the_caretaker()
    {
        var arm = Village();
        var service = new PlayerService(arm.Sink);
        var made = service.Character(arm.World, "bebe", Spec(arm, Role(CharacterRole.Child, arm.Clan[2]), 0));
        Assert.True(made.IsSuccess, made.Error);
        int records = service.Log.Records.Count;

        var walk = service.Walk(arm.World, "bebe", 1000, 0);
        var talk = service.Interact(arm.World, "bebe", "person", arm.Clan[2].Id.Value, "talk");
        var cry = service.Act(arm.World, "bebe", ActionType.Cry);

        Assert.StartsWith(PlayerCommands.Conflict, walk.Error);
        Assert.Contains("não anda", walk.Error);
        Assert.StartsWith(PlayerCommands.Conflict, talk.Error);
        Assert.True(cry.IsSuccess, cry.Error);
        Assert.Equal(records + 1, service.Log.Records.Count); // só o choro entra no registro
        Assert.False(PlayerBody.GrowthOf(arm.World, made.Value!, true, false)!.Walks);
    }

    [Fact]
    public void The_small_child_grows_with_the_time_skip_until_the_birthday_and_the_choice_replays_to_the_same_hash()
    {
        var arm = Village();
        string snapshot = WorldSnapshot.Serialize(arm.World);
        var service = new PlayerService(arm.Sink);
        var made = service.Character(arm.World, "bebe", Spec(arm, Role(CharacterRole.Child, arm.Clan[2]), 1));
        Assert.True(made.IsSuccess, made.Error);
        var child = made.Value!;
        long birthday = PlayerBody.TargetMs(arm.World, child, PlayerBody.GrowToBirthday)!.Value;

        var tooFar = service.Grow(arm.World, "bebe", PlayerBody.PlayableAtMs(child) + 1);
        var grow = service.Grow(arm.World, "bebe", birthday);

        Assert.False(tooFar.IsSuccess);
        Assert.True(grow.IsSuccess, grow.Error);
        Assert.True(service.Skip is { Grow: true });
        Assert.Null(child.ControlledAction); // a vontade da própria criança leva o corpo enquanto ela cresce
        arm.Clock.Run(arm.World, 24 * 2);
        Assert.NotEqual("chamado", service.SkipEnding(arm.World));
        Assert.True(service.EndSkip(arm.World, "jogador").IsSuccess);

        var replayed = PlayerReplay.Run(snapshot, service.Log.Records, new WorldClock(ScenarioRunner.DefaultSystems(), sink: new BufferingWorldEventSink()),
            new BufferingWorldEventSink(), arm.World.CurrentDate.TotalMilliseconds);
        Assert.Equal(WorldSnapshot.CanonicalHash(arm.World), WorldSnapshot.CanonicalHash(replayed));
    }

    [Fact]
    public void A_child_at_playable_age_cannot_grow_with_the_skip()
    {
        var arm = Village();
        var service = new PlayerService(arm.Sink);
        var made = service.Character(arm.World, "menino", Spec(arm, Role(CharacterRole.Child, arm.Clan[2]), 7));
        Assert.True(made.IsSuccess, made.Error);

        var grow = service.Grow(arm.World, "menino", arm.World.CurrentDate.TotalMilliseconds + 3_600_000);

        Assert.StartsWith(PlayerCommands.Conflict, grow.Error);
        Assert.Null(PlayerBody.GrowthOf(arm.World, made.Value!, true, false));
    }
}
