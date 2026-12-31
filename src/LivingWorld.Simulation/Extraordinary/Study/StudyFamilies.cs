using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: de que família cada um do povo vem, e o desprezo de parte da família antiga por quem não vem de uma.</summary>
internal static class StudyFamilies
{
    internal const int Old = 1, Mixed = 2, First = 3;
    private const int SchoolYears = 11;
    private const int NearCells = 12, ProudBelow = 45;

    /// <summary>Anota a família de quem ainda não tem: pelos pais; de quem o mundo não diz os pais, o sorteio do dado (a criança, então, é a primeira da família).</summary>
    internal static void Settle(WorldState world, TickContext ctx, PowerStudyRules rules, StudySociety society, Npc npc)
    {
        if (society.Kin is not { } kin || StudyPeople.Of(world, npc.Id) is { Kin: > 0 }) return;
        int gone = world.PowerStudy?.Heirs?.GetValueOrDefault(npc.Id.Value) ?? 0;
        int folk = Parent(npc.MotherId, 1) + Parent(npc.FatherId, 2);
        int found = folk == 2 ? Old : folk == 1 ? Mixed : First;
        if (npc.MotherId is null && npc.FatherId is null && npc.AgeYears(world.CurrentDate) >= 18)
        {
            double draw = ctx.OneShot($"study-kin-{npc.Id.Value}").NextDouble() * 1000;
            found = draw < kin.OldPm ? Old : draw < kin.OldPm + kin.MixedPm ? Mixed : First;
        }
        StudyPeople.Edit(world, npc.Id).Kin = found;

        int Parent(NpcId? id, int bit) => (gone & bit) != 0 || id is { } parent && (StudyPeople.Has(world, parent, rules.Folk.Power) || StudyPeople.Of(world, parent) is { Kin: > 0 }) ? 1 : 0;
    }

    internal static string NameOf(StudyKin kin, int family) => family switch { Old => kin.Old, Mixed => kin.Mixed, First => kin.First, _ => kin.Outside };

    /// <summary>Despreza quem não vem de família antiga: é de uma, e pouco se importa com os outros e com o novo.</summary>
    internal static bool Proud(WorldState world, Npc npc) => StudyPeople.Of(world, npc.Id)?.Kin == Old && (npc.Personality.Agreeableness + npc.Personality.Altruism + npc.Personality.Openness) / 3 < ProudBelow;

    /// <summary>Uma vez por dia, o orgulhoso perto de quem não é de família antiga pode humilhá-lo: dói, fica a mágoa, e a amizade cai.</summary>
    internal static void Scorn(WorldState world, TickContext ctx, PowerStudyRules rules, StudySociety society, List<Npc> folk)
    {
        if (society.Kin is not { ScornPm: > 0 } kin) return;
        foreach (var npc in folk)
        {
            if (npc.ControllerId is not null || npc.CurrentAction == ActionType.Sleep || npc.AgeYears(world.CurrentDate) < SchoolYears || !Proud(world, npc)
                || ctx.OneShot($"study-scorn-{npc.Id.Value}-{ctx.CurrentTick}").NextDouble() * 1000 >= kin.ScornPm) continue;
            var at = PlayerGround.PoseOf(world, npc);
            if (folk.Find(n => n.Id != npc.Id && n.City == npc.City && n.Household != npc.Household && n.CurrentAction != ActionType.Sleep && StudyPeople.Of(world, n.Id) is { Kin: Mixed or First }
                && StudySecrets.Near(PlayerGround.PoseOf(world, n), at, NearCells)) is { } target) Humble(world, ctx, kin, npc, target);
        }
    }

    internal static void Humble(WorldState world, TickContext ctx, StudyKin kin, Npc npc, Npc target)
    {
        PsycheMechanic.Experience(world, target, LifeEventKind.Betrayed, npc.Id.Value, ctx.CurrentTick, 1, new LifeEventImpact(35, Anger: 0.25, Shame: 0.35));
        var bond = world.GetOrCreateRelationship(new RelationshipKey(target.Id, npc.Id), ctx.CurrentTick);
        bond.ApplyEvent(RelationshipEventType.Betrayal, world.FamilyRules);
        bond.MarkContact(ctx.CurrentTick);
        Violence.AddGrudge(world, target.Id.Value, npc.Id.Value, "humilhacao", 15, ctx.CurrentTick);
        StudySocietyLife.Notify(world, target, $"{npc.Name} zombou de você na frente dos outros por ser {NameOf(kin, StudyPeople.Of(world, target.Id)!.Kin)}.");
    }
}
