using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.History.Distortion;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Lifecycle;

/// <summary>Mata um NPC e limpa a referência de household — único ponto que faz as duas coisas
/// juntas, reusado por todo sistema que pode matar um NPC (<see cref="MortalitySystem"/>,
/// <see cref="NeedsDecaySystem"/>). Antes só a mortalidade por idade matava NPC;
/// morte por fome sustentada chamava <c>Npc.Die</c> direto e pulava a limpeza de household —
/// achado pelo mesmo tipo de invariante que o sweep referencial já cobria
/// para dissolução. Corrigido na raiz (função compartilhada) em vez de duplicar a limpeza em
/// cada sistema que mata NPC.</summary>
public static class NpcDeath
{
    /// <param name="cause">Nome da causa no payload (<c>npcId|nome</c>) quando o kind não a diz (AD-164: a sobra da tábua e o
    /// combate saem como <c>Death</c>); vazio, o payload é só o id.</param>
    /// <param name="killer">#217: quem o matou, para que a criança que renasce dele não o ame.</param>
    /// <param name="unseen">#1436: não fica corpo à vista para alguém encontrar; o resto da morte é igual.</param>
    public static void Apply(WorldState world, TickContext ctx, Npc npc, WorldEventKind kind, string cause = "", NpcId? killer = null, bool unseen = false)
    {
        NpcInstantiationMechanic.OnCarrierDeath(world, ctx, npc, killer);
        ServiceSystem.Close(world, ctx, npc, "morte"); // #192: a casa acerta a soldada (que vai aos herdeiros) e quem voltar da morte não serve mais
        LivingWorld.Simulation.Crime.CellNursling.GoHome(world, npc, ctx.CurrentTick); // #1258: morta na cela, o filho volta para casa
        var by = killer is { } hand ? world.FindNpc(hand) : null;
        var body = unseen ? null : LivingWorld.Simulation.Players.LyingBodies.Fall(world, npc, by); // #1188
        bool leavesChild = StrandedChildren.Fall(world, ctx, npc); // #201: quem ia no colo fica onde ele caiu, até alguém achar
        if (world.Stranded is not null) StrandedChildren.Forget(world, npc);
        if (world.Crime?.Court?.CustodyOf(npc.Id.Value) is { } cell) LivingWorld.Simulation.Crime.PrisonVisits.GiveBackFood(world, cell); // #1022: antes das mãos e do espólio, para os herdeiros
        var pocket = PocketReturn.Empty(world, npc); // #853: antes do espólio, para a casa e os herdeiros receberem
        npc.Die(world.CurrentDate);
        if (body is not null) LivingWorld.Simulation.Players.LyingBodies.Lay(world, ctx, body, npc, by);
        if (body is not null && by is not null) LivingWorld.Simulation.Players.Aftershock.Killed(world, ctx, npc, by); // #1461
        EstateSystem.Settle(world, ctx, npc);
        SoulMechanic.OnCarrierDeath(world, ctx, npc);
        world.AliveNpcIndex.OnDied(npc);
        string id = npc.Id.Value.ToString();
        long deathEvent = ctx.LogEvent(kind, cause.Length == 0 ? id : id + "|" + cause, sourceSystem: "NpcDeath");
        PocketReturn.Log(ctx, npc, pocket, deathEvent);
        if (leavesChild) StrandedChildren.CausedBy(world, npc, deathEvent);
        LivingWorld.Simulation.Organizations.OrganizationMechanic.OnDeath(world, ctx, npc, deathEvent); // #116: sai das filiações; se liderava, outro assume
        LivingWorld.Simulation.Behavior.Needs.Customs.CallOff(world, npc); // #149: antes do velório, para quem ia à festa dele poder ir a ele
        LivingWorld.Simulation.Behavior.Needs.Customs.Call(world, ctx, LivingWorld.Domain.Behavior.CustomKind.Funeral, npc, null, npc.Household is { } wake ? world.FindHousehold(wake) : null, deathEvent); // #149
        FactToReportConversionScheduler.OnWitnessDied(npc.Id, world, ctx);
        LivingWorld.Simulation.Health.Lactation.OnDeath(world, npc, ctx.CurrentTick);
        world.ForgetHealthOf(npc.Id); // infecção e imunidade do morto saem dos livros (AD-137)
        world.ForgetFaithOf(npc.Id); // #305

        if (npc.Household is not { } householdId) return;

        var household = world.FindHousehold(householdId);
        if (household is null) return;

        HouseholdHead.Leave(world, household, npc);
        ServiceSystem.Dismiss(world, ctx, household, "casa-acabou"); // #192: sem dono, os criados voltam para as casas deles
        if (world.FindHousehold(householdId) is null) return;

        if (!household.IsEmpty
            && !HouseholdRedistribution.HasLivingAdultOrElder(
                world, household, world.LifeStageRules, world.CurrentDate))
        {
            HouseholdRedistribution.HandleOrphaned(
                world, ctx, household, world.LifeStageRules, world.CurrentDate);
            return;
        }

        HouseholdCleanup.DissolveIfEmpty(world, ctx, household);
    }
}
