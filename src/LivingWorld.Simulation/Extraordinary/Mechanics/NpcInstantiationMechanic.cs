using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Afterlife;
using LivingWorld.Simulation.Extraordinary.Inheritance;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Mechanics;

/// <summary>
/// Instanciação de NPC via poder. Prefixos longos para não colidir com
/// <see cref="NpcStatMechanic"/> (<c>npc.</c>).
/// </summary>
public static class NpcInstantiationMechanic
{
    public static void OnCarrierDeath(WorldState world, TickContext ctx, Npc npc, NpcId? killer = null)
    {
        if (!npc.IsAlive)
            return;

        int split = DeclaredMagnitudeSum(world, npc, "npc.split-on-death:");
        // OnCarrierDeath roda antes de Die — o moribundo ainda está no AliveNpcIndex;
        // após a morte sobra (alive - 1) e o teto libera RemainingAliveSlots(alive - 1).
        int aliveIncludingDying = world.AliveNpcIndex.Alive.Count;
        int allowed = Math.Min(
            split, world.PopulationRules.RemainingAliveSlots(aliveIncludingDying - 1));
        if (allowed < split)
            RecordSplitCapCut(world, ctx, npc.Id, requested: split, allowed: allowed);

        // Cada filho herda fração proporcional 1/N do pedido original (não do allowed),
        // pra skill refletir a divisão declarada mesmo quando o teto corta nascimentos.
        double splitWeight = split > 0 ? 1.0 / split : 0.0;
        var splitIds = new List<NpcId>(allowed);
        for (int i = 0; i < allowed; i++)
            splitIds.Add(InstantiateCopy(world, ctx, npc, "split-on-death", skillWeight: splitWeight).Id);
        // Preserve — cada novo NPC mantém os vínculos originais (explícito, não omissão).
        NpcInstantiationHeredity.TransferBonds(world, npc, splitIds, BondTransferMode.Preserve);

        int reincarnate = DeclaredMagnitudeSum(world, npc, "npc.reincarnate:");
        if (reincarnate <= 0)
            return;

        var payload = new PendingReincarnationPayload(
            new Dictionary<int, double>(npc.Skills.Values),
            CopyPersonality(npc.Personality),
            reincarnate,
            ctx.CurrentTick,
            PastLives.Keep(world, npc, killer));
        var carrier = world.CarrierOf(npc.Id);
        if (carrier is null)
        {
            world.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(
                npc.Id, [], false, "dormant",
                new ExtraordinaryAppearanceState(1, "", ""),
                null, 1, PendingReincarnation: payload));
            return;
        }

        world.UpsertExtraordinaryCarrier(carrier with { PendingReincarnation = payload });
    }

    public static void ApplyPendingReincarnation(WorldState world, TickContext ctx, Npc baby)
    {
        var carrier = world.ExtraordinaryCarriers
            .Where(item => item.PendingReincarnation is not null)
            .OrderBy(item => item.PendingReincarnation!.QueuedTick)
            .ThenBy(item => item.CarrierId.Value)
            .FirstOrDefault();
        if (carrier?.PendingReincarnation is not { } pending)
            return;

        baby.RewritePersonality(BlendPersonality(pending.Personality, baby.Personality, pending.FractionPercent));
        // Peso w_gene-equivalente (fraction/100), mesma fórmula de InheritSkills.
        double weight = pending.FractionPercent / 100.0;
        var inherited = NpcInstantiationHeredity.InheritSkills(
            new SkillSet(pending.Skills), weight, ctx.StreamFor("inherit-skills", baby.Id.Value));
        foreach (var (skillId, value) in inherited.Values.OrderBy(pair => pair.Key))
            baby.GainSkill(new SkillType(skillId), value, 100);

        // None — vínculos do doador não sobrevivem (explícito, não omissão); o que o poder guarda desperta na criança (#217).
        if (world.FindNpc(carrier.CarrierId) is { } donor)
        {
            NpcInstantiationHeredity.TransferBonds(world, donor, [baby.Id], BondTransferMode.None);
            if (pending.Kept is { } kept) PastLives.Begin(world, ctx, baby, donor, kept);
        }
        Resurrection.Forget(world, carrier.CarrierId.Value); // já vive outra vida: ninguém mais o traz de volta

        world.UpsertExtraordinaryCarrier(carrier with { PendingReincarnation = null });
        ctx.LogEvent(
            WorldEventKind.NpcInstantiated,
            $"{carrier.CarrierId.Value}|{baby.Id.Value}|reincarnate", sourceSystem: "NpcInstantiationMechanic");
    }

    public static Npc InstantiateCopy(
        WorldState world, TickContext ctx, Npc source, string origin, double skillWeight = 1.0)
    {
        var id = AllocateNpcId(world);
        var personality = CopyPersonality(source.Personality);
        // weight=1 na cópia direta, weight=1/N no split: InheritSkills, não cópia crua.
        var skills = NpcInstantiationHeredity.InheritSkills(
            source.Skills, skillWeight, ctx.StreamFor("inherit-skills", id.Value));
        var clone = new Npc(
            // AD-178: a cópia leva o nome da pessoa (a origem fica no evento NpcInstantiated)
            id, source.Name, source.Sex, source.BirthDate, source.Culture,
            source.BirthLocation, motherId: null, fatherId: null, household: null, health: source.Health,
            personality, source.Profession, source.CurrentLocation,
            skills: skills, rateGene: source.RateGene, vitality: source.Vitality, upbringing: source.Upbringing,
            city: source.City);
        world.AddNpc(clone);
        clone.ConfigureNeedDecay(world.NeedsRules, world.CurrentDate.TotalHours);
        LivingWorld.Simulation.Objects.HomeLife.Seed(world, clone); // #255: necessidades do catálogo do cenário
        MortalitySystem.CoverUntilNextSweep(world, ctx, clone);
        NpcWakeScheduler.ScheduleWake(world, ctx, clone.Id.Value, world.CurrentDate.TotalHours + 1);

        var sourceState = world.CarrierOf(source.Id);
        if (sourceState is not null)
        {
            var appearance = new ExtraordinaryAppearanceState(
                sourceState.Appearance.ScaleMultiplier,
                sourceState.Appearance.SkinTint,
                sourceState.Appearance.MovementTrail);
            world.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(
                clone.Id, [], false, "dormant", appearance, null, 1));
        }

        ctx.LogEvent(WorldEventKind.NpcInstantiated, $"{source.Id.Value}|{clone.Id.Value}|{origin}", sourceSystem: "NpcInstantiationMechanic");

        // Clone path (weight default 1): Copy bonds. Split path calls TransferBonds(Preserve) once
        // for all children after the loop — skip here when origin is split-on-death.
        if (!string.Equals(origin, "split-on-death", StringComparison.Ordinal))
            NpcInstantiationHeredity.TransferBonds(world, source, [clone.Id], BondTransferMode.Copy);

        return clone;
    }

    public static Personality BlendPersonality(Personality donor, Personality baseline, int percent)
    {
        int Mix(int from, int to) => Math.Clamp(
            (int)Math.Round(to + (from - to) * (percent / 100d), MidpointRounding.AwayFromZero),
            0, 100);
        return Personality.Create(
            Mix(donor.Extroversion, baseline.Extroversion),
            Mix(donor.Agreeableness, baseline.Agreeableness),
            Mix(donor.Conscientiousness, baseline.Conscientiousness),
            Mix(donor.EmotionalStability, baseline.EmotionalStability),
            Mix(donor.Openness, baseline.Openness),
            Mix(donor.Ambition, baseline.Ambition),
            Mix(donor.Loyalty, baseline.Loyalty),
            Mix(donor.Altruism, baseline.Altruism),
            Mix(donor.Impulsivity, baseline.Impulsivity),
            Mix(donor.RiskAversion, baseline.RiskAversion)).Value!;
    }

    private static void RecordSplitCapCut(
        WorldState world, TickContext ctx, NpcId sourceId, int requested, int allowed)
    {
        string payload = $"{sourceId.Value}|{requested}|{allowed}|split-cap";
        ctx.LogEvent(WorldEventKind.NpcInstantiated, payload, sourceSystem: "NpcInstantiationMechanic");
        world.AddFact(new Fact(
            world.NextFactIdAndAdvance(),
            ctx.CurrentTick,
            WorldEventKind.NpcInstantiated,
            [sourceId],
            null,
            1.0,
            payload));
    }

    private static NpcId AllocateNpcId(WorldState world)
    {
        NpcId id;
        do
        {
            id = world.NextNpcIdAndAdvance();
        } while (world.FindNpc(id) is not null);
        return id;
    }

    private static int DeclaredMagnitudeSum(WorldState world, Npc npc, string tokenPrefix)
    {
        var carrier = world.CarrierOf(npc.Id);
        if (carrier is null)
            return 0;

        int total = 0;
        foreach (var effect in world.Extraordinary.Descriptors
                     .Where(descriptor => carrier.PowerIds.Contains(descriptor.Id, StringComparer.Ordinal))
                     .OrderBy(descriptor => descriptor.Id, StringComparer.Ordinal)
                     .SelectMany(descriptor => descriptor.Effects))
        {
            if (!effect.StartsWith(tokenPrefix, StringComparison.Ordinal))
                continue;
            var parsed = ExtraordinaryMechanicSupport.ParseAmount(effect, "Effects", allowSigned: false);
            if (parsed.IsSuccess)
                total += parsed.Value.Amount;
        }

        return total;
    }

    private static Personality CopyPersonality(Personality source) => Personality.Create(
        source.Extroversion, source.Agreeableness, source.Conscientiousness, source.EmotionalStability,
        source.Openness, source.Ambition, source.Loyalty, source.Altruism, source.Impulsivity,
        source.RiskAversion).Value!;
}
