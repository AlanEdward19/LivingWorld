using LivingWorld.Domain.Cognition.Aspirations;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cognition.Aspirations;

/// <summary>#148: o que cada um quer da vida. A pessoa pesa a própria vida de <see cref="AspirationCatalog.ReviewDays"/> em <see cref="AspirationCatalog.ReviewDays"/> dias,
/// num despertar que já teria (fora disso, uma comparação de número): vê se chegou lá, se ainda dá, se outra coisa a chama mais. Quem quer algo organiza o dia por isso
/// (<see cref="AspirationState.ExtraHours"/> no posto) e pesa mais a decisão que já existe (<see cref="Push"/>): abrir a oficina, casar, partir, inventar. O corpo
/// interrompe o trecho a mais como interrompe o turno.</summary>
internal static partial class Aspirations
{
    public const string SystemName = "cognition-aspiration";

    public static void OnWake(WorldState world, TickContext ctx, Npc npc, LifeStage stage, SkillsRules? skills, long now)
    {
        if (world.NeedsRules.Aspirations is not { Types.Count: > 0 } catalog) return;
        if (npc.Aspiration is not { } state)
        {
            // a primeira vez cai espalhada pelo período: a vila não se decide toda no mesmo dia
            if (stage == LifeStage.Adult)
                npc.SetAspiration(new AspirationState(now + 1 + (long)(world.Rng.DrawFor("aspiration-first", npc.Id.Value) * Period(world, catalog))));
            return;
        }
        if (now < state.NextReviewTick) return;
        if (npc.ControllerId is not null) npc.SetAspiration(state with { NextReviewTick = now + Period(world, catalog) }); // o que ela quer é de quem conduz; solta, vale de novo
        else Review(world, ctx, catalog, npc, state, stage, skills is null ? null : world.TradesOf(skills), now); // #96: o ofício que nasceu no mundo também se domina
    }

    private static long Period(WorldState world, AspirationCatalog catalog) => (long)catalog.ReviewDays * world.Calendar.HoursPerDay;

    private static void Review(
        WorldState world, TickContext ctx, AspirationCatalog catalog, Npc npc, AspirationState state, LifeStage stage, SkillsRules? skills, long now)
    {
        if (state.Id is null)
        {
            if (stage == LifeStage.Adult && Best(world, catalog, npc, state, skills, now) is { } chosen) Form(world, ctx, catalog, npc, state, chosen, now);
            else npc.SetAspiration(state with { NextReviewTick = now + Period(world, catalog) });
            return;
        }

        var type = Find(catalog, state.Id);
        if (type is null) { End(world, ctx, catalog, npc, state, "abandoned", "unknown", now); return; }
        if (Reached(world, type, npc, state, skills)) { End(world, ctx, catalog, npc, state, "achieved", type.Goal.ToString(), now); return; }
        if (Lost(world, type, npc, state, now) is { } why) { End(world, ctx, catalog, npc, state, "abandoned", why, now); return; }
        if (stage == LifeStage.Adult && Best(world, catalog, npc, state, skills, now) is { } other && other.Type.Id != type.Id
            && other.Pull > PullOf(world, catalog, type, npc, skills, now).Pull + catalog.ChangeMargin)
        {
            End(world, ctx, catalog, npc, state, "changed", other.Cause, now);
            Form(world, ctx, catalog, npc, npc.Aspiration!, other, now);
            return;
        }
        npc.SetAspiration(state with { NextReviewTick = now + Period(world, catalog) });
    }

    private static void Form(WorldState world, TickContext ctx, AspirationCatalog catalog, Npc npc, AspirationState state, Choice chosen, long now)
    {
        var type = chosen.Type;
        long evt = ctx.LogEvent(WorldEventKind.AspirationFormed, $"{npc.Id.Value}|{type.Id}|{type.Goal}|{chosen.Cause}|{chosen.From}", sourceSystem: SystemName);
        npc.SetAspiration(new AspirationState(now + Period(world, catalog))
        {
            Id = type.Id,
            SinceTick = now,
            Craft = type.Goal == AspirationGoal.Mastery ? npc.Profession.Id : 0,
            City = npc.City.Value,
            ExtraHours = type.ExtraHours,
            EventId = evt,
            Dropped = state.Dropped,
            Stay = state.Stay,
        });
    }

    /// <summary>O desfecho: vai para a história com a causa (o dia em que ela quis), vira lembrança com orgulho ou frustração (<c>LifeEventIntake</c>) e move de leve a
    /// ambição. Depois, um tempo sem querer nada (a troca não espera).</summary>
    private static void End(WorldState world, TickContext ctx, AspirationCatalog catalog, Npc npc, AspirationState state, string outcome, string cause, long now)
    {
        ctx.LogEvent(WorldEventKind.AspirationEnded,
            $"{npc.Id.Value}|{state.Id}|{outcome}|{cause}|{(now - state.SinceTick) / world.Calendar.HoursPerDay}", sourceSystem: SystemName, causeEventId: state.EventId);
        if (catalog.PersonalityShift > 0 && outcome != "changed")
            PersonalityMechanic.Live(npc, world.NeedsRules.Psyche.PersonalityOrDefault, // #150: marca da vida, no mesmo teto: não vira de nascença nem passa aos filhos
                new LivingWorld.Domain.Population.TraitShift(Ambition: outcome == "achieved" ? catalog.PersonalityShift : -catalog.PersonalityShift), 1);
        long rest = (long)catalog.RestMonths * world.Calendar.HoursPerMonth;
        npc.SetAspiration(new AspirationState(now + Math.Max(rest, Period(world, catalog)))
        {
            Dropped = outcome == "abandoned" ? state.Id : state.Dropped,
            Stay = state.Stay, // o que ela já fez a mais entra na próxima folha
        });
    }

    /// <summary>Quem partiu para fora do mundo simulado querendo partir chegou aonde queria: o desfecho entra antes de ela sair.</summary>
    public static void OnLeavingWorld(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.NeedsRules.Aspirations is { } catalog && npc.Aspiration is { Id: not null } state && Wants(world, npc, AspirationGoal.Move))
            End(world, ctx, catalog, npc, state, "achieved", "left", ctx.CurrentTick);
    }

    public static AspirationType? Find(AspirationCatalog catalog, string id)
    {
        for (int i = 0; i < catalog.Types.Count; i++)
            if (string.Equals(catalog.Types[i].Id, id, StringComparison.Ordinal)) return catalog.Types[i];
        return null;
    }

    /// <summary>O corpo conduzido não decide nada pela vontade: casar, partir e abrir negócio são de quem conduz.</summary>
    private static AspirationType? TypeOf(WorldState world, Npc npc) =>
        npc.ControllerId is null && npc.Aspiration?.Id is { } id && world.NeedsRules.Aspirations is { } catalog ? Find(catalog, id) : null;

    /// <summary>É isto que ela persegue agora?</summary>
    public static bool Wants(WorldState world, Npc npc, AspirationGoal goal) => TypeOf(world, npc) is { } type && type.Goal == goal;

    /// <summary>Quanto a decisão que serve à meta pesa para ela: 1 para quem não a persegue.</summary>
    public static double Push(WorldState world, Npc npc, AspirationGoal goal) => TypeOf(world, npc) is { } type && type.Goal == goal ? 1 + type.Push : 1;

    /// <summary>Este ano ela deixa o casamento para depois, por querer outra coisa antes? Sorteio com chave: a mesma resposta o ano todo.</summary>
    public static bool PutsOffMarriage(WorldState world, Npc npc)
    {
        if (TypeOf(world, npc) is not { MarryLater: > 0 } type) return false;
        double chance = MarryLaterOver(type.MarryLater, MarriageMeans.CustomOf(world, npc) is { } custom ? MarriageMeans.Early(world, npc, custom) : 1);
        return chance > 0
            && world.Rng.DrawFor("aspiration-marry-later", unchecked(npc.Id.Value * 100_003L + world.CurrentDate.TotalHours / world.Calendar.HoursPerYear)) < chance;
    }

    /// <summary>#192: onde o costume já faz esperar a idade, os dois atrasos não se somam: vale o maior. O costume deixa <paramref name="early"/> da vontade de casar, a aspiração
    /// deixaria 1 − <paramref name="later"/>; ela só tira o que falta para o menor dos dois.</summary>
    internal static double MarryLaterOver(double later, double early) => early <= 0 ? 0 : Math.Max(0, 1 - (1 - later) / early);
}
