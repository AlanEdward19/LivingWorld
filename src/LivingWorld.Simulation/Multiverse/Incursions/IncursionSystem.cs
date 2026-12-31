using System.Globalization;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse.Incursions;

/// <summary>#691 (ADR-0069): o que uma incursão faz a quem vive num dos dois mundos, uma vez por dia (e, no fim da tarde, quem foi olhar). As causas daqui (quem rasga, artefato, máquina, viajante) viram
/// atos que o hospedeiro leva ao registro; as etapas viram medo, lembrança, gente que passa e casa que cai, pelos sistemas que já existem. Sem o bloco sai
/// na primeira linha; com ele e sem incursão, custa olhar as listas de causa.</summary>
[LivingCapability("INCURSION", Events = [WorldEventKind.IncursionStage, WorldEventKind.IncursionEnded, WorldEventKind.RefugeesArrived],
    Consumers = ["population.psyche", "population.mortality", "cities.construction", "behavior.leisure", "history.facts", "timeline.multiverse"])]
public sealed class IncursionSystem : ISimulationSystem
{
    public const string SystemName = "incursion";

    /// <summary>Quem já entende o que vê, e quem anda sozinho.</summary>
    private const int NoticesFromYears = 3, WandersFromYears = 12;

    /// <summary>A hora em que se conta quem foi ver de perto: à meia-noite, a da passada do dia, todos dormem em casa.</summary>
    private const int LookHour = 17;

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Hourly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.Multiverse is null) return;
        long hour = ctx.CurrentTick % world.Calendar.HoursPerDay;
        if (hour == LookHour && world.Multiverse.Incursions is not null) Onlookers(world, ctx);
        if (hour != 0)
        {
            if (IncursionActs.Ongoing(world) is { } now && Turned(world, now)) Tell(world, ctx, IncursionActs.RulesOf(world)!, now); // a etapa vira na hora dela: o povo reage quando o céu muda, não na meia-noite seguinte
            return;
        }
        if (IncursionActs.RulesOf(world) is not { } rules) return;
        Causes(world, ctx, rules);
        if (world.Multiverse!.Incursions is not { } incursions) return;
        foreach (var incursion in incursions.ToArray())
            if (incursion.Over) Scar(world, ctx, rules, incursion);
            else Live(world, ctx, rules, incursion);
    }

    /// <summary>O que gasta ou rasga a fronteira hoje, por tipo de causa declarada.</summary>
    private static void Causes(WorldState world, TickContext ctx, IncursionRules rules)
    {
        var state = world.Multiverse!;
        int hoursPerDay = world.Calendar.HoursPerDay;
        double year = world.Calendar.HoursPerYear / (double)hoursPerDay;
        bool open = IncursionActs.Ongoing(world) is not null;
        foreach (var cause in rules.Causes)
        {
            switch (cause.Kind)
            {
                case IncursionCauseKind.Wear when cause.ParadoxPerDay > 0 && state.Travelers.Count > 0:
                    int doubled = state.Travelers.Count(t => t.Counterpart is { } same && world.FindNpc(t.Body) is { IsAlive: true } && world.FindNpc(same) is { IsAlive: true });
                    if (doubled > 0) IncursionActs.Record(world, IncursionDeedKind.Wear, doubled * cause.ParadoxPerDay, cause.Id);
                    break;
                case IncursionCauseKind.Anchor when state.Travelers.Count > 0:
                    foreach (var link in state.Travelers)
                        if (link.HomeSeed != Guardians.HomeSeed && world.FindNpc(link.Body)?.DeathDate is { } died && died.TotalHours > ctx.CurrentTick - hoursPerDay && died.TotalHours <= ctx.CurrentTick)
                            IncursionActs.Record(world, cause.Force > 0 ? IncursionDeedKind.Tear : IncursionDeedKind.Wear, cause.Force > 0 ? cause.Force : cause.Wear, cause.Id, npc: link.Body, also: link.HomeSeed);
                    break;
                case IncursionCauseKind.Machine:
                    int standing = IncursionActs.Machines(world, cause);
                    if (standing == 0) break;
                    if (cause.WearPerDay > 0) IncursionActs.Record(world, IncursionDeedKind.Wear, standing * cause.WearPerDay, cause.Id);
                    if (!open && Uses(ctx, cause, year, 1, $"machine-{cause.Id}")) IncursionActs.Record(world, IncursionDeedKind.Tear, cause.Force, cause.Id);
                    break;
                case IncursionCauseKind.Artifact:
                    foreach (var npc in world.AliveNpcIndex.Alive)
                    {
                        if (Hands.Of(world, npc) is not { Quantity: > 0 } held || held.ResourceId != cause.ResourceId) continue;
                        if (cause.WearPerDay > 0) IncursionActs.Record(world, IncursionDeedKind.Wear, cause.WearPerDay, cause.Id, npc: npc.Id);
                        if (!open && npc.ControllerId is null && Uses(ctx, cause, year, Drive(npc), $"artifact-{npc.Id.Value}")) IncursionActs.Record(world, IncursionDeedKind.Tear, cause.Force, cause.Id, npc: npc.Id);
                    }
                    break;
                case IncursionCauseKind.Being when !open && cause.UsePerYear > 0:
                    foreach (var carrier in world.ExtraordinaryCarriers.ToArray())
                        if ((cause.PowerId is null || carrier.PowerIds.Contains(cause.PowerId)) && world.FindNpc(carrier.CarrierId) is { IsAlive: true, ControllerId: null } being
                            && IncursionActs.CanTear(world, being) && Uses(ctx, cause, year, Drive(being), $"being-{being.Id.Value}")) IncursionActs.Tear(world, ctx, being);
                    break;
            }
        }
    }

    /// <summary>A vontade de usar: 1 numa pessoa comum, até 2 na ambiciosa e impulsiva.</summary>
    private static double Drive(Npc npc) => (npc.Personality.Ambition + npc.Personality.Impulsivity) / 100.0;

    private static bool Uses(TickContext ctx, IncursionCause cause, double daysPerYear, double drive, string who) => cause is { UsePerYear: > 0, Force: > 0 }
        && ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"multiverse-tear-{who}-{ctx.CurrentTick}")).NextDouble() < cause.UsePerYear * drive / daysPerYear;

    private static int StageNow(WorldState world, WorldIncursion incursion) =>
        IncursionTimes.StageAt(incursion.Stages, world.CurrentDate.TotalMilliseconds - incursion.StartMs, world.Calendar.HoursPerDay * (long)WorldMillis.PerHour);

    private static bool Turned(WorldState world, WorldIncursion incursion) => incursion.Told <= StageNow(world, incursion);

    /// <summary>Conta ao povo as etapas que viraram e ainda não foram contadas.</summary>
    private static WorldIncursion Tell(WorldState world, TickContext ctx, IncursionRules rules, WorldIncursion incursion)
    {
        if (!Turned(world, incursion)) return incursion;
        while (Turned(world, incursion))
        {
            long evt = Announce(world, ctx, rules, incursion, incursion.Stages[incursion.Told]);
            incursion = incursion with { Told = incursion.Told + 1, EventId = evt };
        }
        world.TouchMultiverse().Reflect(incursion);
        return incursion;
    }

    private static void Live(WorldState world, TickContext ctx, IncursionRules rules, WorldIncursion incursion)
    {
        long dayMs = world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;
        int stage = StageNow(world, incursion);
        incursion = Tell(world, ctx, rules, incursion);
        if (incursion is { CauseHere: true, CauseGone: false } && !IncursionActs.CauseStands(world, rules, incursion))
        {
            incursion = incursion with { CauseGone = true };
            IncursionActs.Record(world, IncursionDeedKind.CauseGone, 0, incursion.CauseId, incursion.Id, incursion.CauseNpc);
        }
        world.TouchMultiverse().Reflect(incursion);
        Menders(world, ctx, rules);
        // passado o prazo, a colisão só espera o outro universo viver o que deve: o céu e o raio ficam, e nada mais cai nem leva ninguém
        if (ctx.CurrentMs - incursion.StartMs < IncursionTimes.LengthMs(incursion.Stages, dayMs) && incursion.Stages[stage] is { Radius: > 0 } contact) Contact(world, ctx, rules, incursion, contact);
    }

    /// <summary>A etapa vira: todos veem o céu e a terra mudarem, sentem conforme os nervos, lembram, e a história registra com uma testemunha (é ela
    /// quem conta: o relato sai dela).</summary>
    private static long Announce(WorldState world, TickContext ctx, IncursionRules rules, WorldIncursion incursion, IncursionStage stage)
    {
        var witness = Witness(world, incursion);
        long evt = ctx.LogEvent(WorldEventKind.IncursionStage, string.Create(CultureInfo.InvariantCulture,
            $"{witness?.Id.Value.ToString(CultureInfo.InvariantCulture) ?? "x"}|{incursion.Id}|{stage.Id}|{incursion.CauseId}|{incursion.OtherName}"), SystemName);
        string told = stage.Radius > 0 ? $"A terra de outro mundo apareceu dentro da nossa: {stage.Name.ToLowerInvariant()}." : $"Outro mundo apareceu no céu: {stage.Name.ToLowerInvariant()}.";
        Mark(world, ctx, rules.Seen, stage.Dread, told, (int)Math.Round(40 + 50 * stage.Dread), incursion);
        return evt;
    }

    /// <summary>Todos sentem e lembram; quem está acordado reconsidera o que fazia.</summary>
    internal static void Mark(WorldState world, TickContext ctx, LifeEventImpact impact, double scale, string told, int importance, WorldIncursion incursion, LifeEventKind kind = LifeEventKind.RiftSeen)
    {
        long grown = (long)NoticesFromYears * world.Calendar.HoursPerYear;
        foreach (var npc in world.AliveNpcIndex.Alive.ToList())
        {
            if (ctx.CurrentTick - npc.BirthDate.TotalHours < grown) continue;
            PsycheMechanic.Experience(world, npc, kind, 0, ctx.CurrentTick, scale * Nerves(npc), impact);
            world.AddNpcMemory(npc.Id, MemoryCategory.Episodic, told, importance, ctx.CurrentTick, [], incursion.Spot, LlmRules.Default.CanonicalMemoryImportanceThreshold);
            if (npc is { ControllerId: null, CurrentAction: not Domain.Behavior.ActionType.Sleep }) NpcWakeScheduler.ScheduleWake(world, ctx, npc.Id.Value, ctx.CurrentTick + 1);
        }
    }

    private static double Nerves(Npc npc) => 0.5 + (100 - npc.Personality.EmotionalStability) / 200.0;

    /// <summary>O adulto mais perto de onde os mundos se tocam (empate pelo id).</summary>
    internal static Npc? Witness(WorldState world, WorldIncursion incursion)
    {
        Npc? best = null;
        long bestDistance = long.MaxValue;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Child) continue;
            long dx = npc.CurrentLocation.X - incursion.Spot.X, dy = npc.CurrentLocation.Y - incursion.Spot.Y, distance = dx * dx + dy * dy;
            if (distance > bestDistance || (distance == bestDistance && npc.Id.Value > best!.Id.Value)) continue;
            (best, bestDistance) = (npc, distance);
        }
        return best;
    }

    /// <summary>Quem tem com que fechar a fenda pode fazê-lo por conta própria.</summary>
    private static void Menders(WorldState world, TickContext ctx, IncursionRules rules)
    {
        if (rules.Relief.MendPerDay <= 0 || (rules.Relief.Remedies.Count == 0 && world.ExtraordinaryCarriers.Count == 0)) return;
        foreach (var npc in world.AliveNpcIndex.Alive.ToList())
        {
            if (npc.ControllerId is not null || !IncursionActs.CanMend(world, rules, npc)) continue;
            double chance = rules.Relief.MendPerDay * npc.Personality.Altruism / 100.0;
            if (ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"multiverse-mend-{npc.Id.Value}-{ctx.CurrentTick}")).NextDouble() < chance) IncursionActs.Mend(world, ctx, npc);
        }
    }

    /// <summary>Onde os dois mundos se tocam: o chão treme e queima, o curioso aprende, alguém acorda do outro lado.</summary>
    private static void Contact(WorldState world, TickContext ctx, IncursionRules rules, WorldIncursion incursion, IncursionStage stage)
    {
        if (stage.Fall > 0 || stage.Burn > 0)
            SkyDamage.Ruin(world, ctx, string.Create(CultureInfo.InvariantCulture, $"multiverse-{incursion.Id}-{ctx.CurrentTick}"), incursion.EventId ?? 0,
                cell => incursion.Covers(cell, stage.Radius) ? (stage.Fall, stage.Burn) : (0, 0), npc => Buried(world, ctx, rules, incursion, npc), SystemName, fireCause: "incursao");

        var here = world.AliveNpcIndex.Alive.Where(n => incursion.Covers(n.CurrentLocation, stage.Radius)).ToList();
        foreach (var npc in here)
            if (ctx.CurrentTick - npc.BirthDate.TotalHours >= (long)NoticesFromYears * world.Calendar.HoursPerYear)
                PsycheMechanic.Experience(world, npc, LifeEventKind.RiftSeen, 0, ctx.CurrentTick, stage.Dread * Nerves(npc) / 2, rules.Seen);
        var drift = ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"multiverse-drift-{incursion.Id}-{ctx.CurrentTick}"));
        if (drift.NextDouble() < stage.CrossPerDay && here.Where(n => n.IsAlive && Drifts(world, n)).ToList() is { Count: > 0 } near)
            world.TouchMultiverse().Request(new CrossingRequest(near[(int)(drift.NextDouble() * near.Count)].Id, ctx.CurrentMs, incursion.Id, RiftTo: incursion.OtherSeed));
    }

    /// <summary>Quem foi olhar aprende sobre a fenda, e isso a enfraquece; um por dia guarda o que viu.</summary>
    private static void Onlookers(WorldState world, TickContext ctx)
    {
        if (IncursionActs.RulesOf(world) is not { } rules || IncursionActs.Ongoing(world) is not { } incursion) return;
        long dayMs = world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;
        int radius = incursion.RadiusAt(ctx.CurrentMs, dayMs);
        if (radius <= 0) return;
        var lookers = world.AliveNpcIndex.Alive.Where(n => IncursionReaction.Looks(world, rules, incursion, n, radius, ctx.CurrentTick)).ToList();
        if (lookers.Count == 0) return;
        world.AddNpcMemory(lookers[0].Id, MemoryCategory.Episodic, $"Fui ver de perto onde o outro mundo encosta no nosso ({incursion.CauseName}).", 60, ctx.CurrentTick, [], lookers[0].CurrentLocation,
            LlmRules.Default.CanonicalMemoryImportanceThreshold);
        if (rules.Relief.StudyPerPersonDay > 0) IncursionActs.Record(world, IncursionDeedKind.Study, lookers.Count * rules.Relief.StudyPerPersonDay, incursion: incursion.Id);
    }

    /// <summary>Está de pé e é dono do próprio passo: nem preso, cativo ou contido, nem caído, desmaiado ou de cama, nem nos braços de alguém, nem com alguém nos seus. A fenda só leva quem
    /// entra nela andando: senão tiraria o preso da cela, e a corte o daria por fugido.</summary>
    public static bool Walks(WorldState world, Npc npc) =>
        npc.IsAlive && !Seizure.Holds(world, npc) && !Impacts.Down(world, npc) && !Fainting.Down(npc) && !SickBehavior.IsBedridden(world, npc.Id)
        && !Landings.Holds(world, npc) && Landings.CarriedBy(world, npc) is null;

    /// <summary>A fenda leva quem anda sozinho; não o corpo de um jogador (ele escolhe) nem o único adulto de uma casa com criança.</summary>
    internal static bool Drifts(WorldState world, Npc npc)
    {
        if (!Walks(world, npc)) return false;
        if (npc.ControllerId is not null || npc.PlayerCharacterOf is not null || npc.Arms is not null || npc.AgeYears(world.CurrentDate) < WandersFromYears) return false; // #201: nem quem tem uma criança nos braços
        return !world.Multiverse!.Requests.Any(r => r.Npc == npc.Id) && !AloneWithChild(world, npc);
    }

    /// <summary>É o único adulto de uma casa com criança: ir embora a deixaria sozinha. Quem está preso ou em cativeiro não está lá para ficar com ela.</summary>
    internal static bool AloneWithChild(WorldState world, Npc npc)
    {
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } home) return false;
        bool child = false, otherAdult = false;
        foreach (var member in home.Members)
        {
            if (member == npc.Id || world.FindNpc(member) is not { IsAlive: true } other) continue;
            if (world.LifeStageRules.LifeStageOf(other.AgeYears(world.CurrentDate)) == LifeStage.Child) child = true; else otherAdult |= !world.IsTakenAway(member);
        }
        return child && !otherAdult;
    }

    private static void Buried(WorldState world, TickContext ctx, IncursionRules rules, WorldIncursion incursion, Npc npc)
    {
        if (!npc.IsAlive) return;
        if (ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"multiverse-buried-{npc.Id.Value}-{ctx.CurrentTick}")).NextDouble() < rules.Harm.DeathShare)
        {
            NpcDeath.Apply(world, ctx, npc, WorldEventKind.Death, "incursao");
            return;
        }
        npc.SetHealth(Math.Max(1, npc.Health - rules.Harm.Injury));
        PsycheMechanic.Experience(world, npc, LifeEventKind.RiftStruck, 0, ctx.CurrentTick, 1, rules.Struck);
        world.AddNpcMemory(npc.Id, MemoryCategory.Episodic, "A casa caiu com a gente dentro quando o outro mundo encostou.", 90, ctx.CurrentTick, [], incursion.Spot, LlmRules.Default.CanonicalMemoryImportanceThreshold);
    }

    /// <summary>A cicatriz: quem passa por ela ainda se assusta, até ela sumir.</summary>
    private static void Scar(WorldState world, TickContext ctx, IncursionRules rules, WorldIncursion incursion)
    {
        if (incursion.ScarUntilMs is not { } until) return;
        if (until <= ctx.CurrentMs)
        {
            world.TouchMultiverse().Reflect(incursion with { ScarUntilMs = null });
            return;
        }
        int radius = incursion.Stages[^1].Radius / 2;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (incursion.Covers(npc.CurrentLocation, radius)) PsycheMechanic.Experience(world, npc, LifeEventKind.RiftSeen, 0, ctx.CurrentTick, 0.15 * Nerves(npc), rules.Seen);
    }

    /// <summary>O fim, visto daqui: o hospedeiro decidiu, o povo sente. Alívio quando se afastam; luto quando acaba.</summary>
    internal static void Finish(WorldState world, TickContext ctx, IncursionRules rules, WorldIncursion incursion, IncursionOutcomeRule outcome)
    {
        long now = world.CurrentDate.TotalMilliseconds, dayMs = world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;
        bool scar = outcome.Kind == IncursionOutcomeKind.Scarred && rules.ScarDays > 0;
        incursion = incursion with { Outcome = outcome.Kind, EndMs = now, ScarUntilMs = scar ? now + rules.ScarDays * dayMs : null };
        world.TouchMultiverse().Reflect(incursion);
        ctx.LogEvent(WorldEventKind.IncursionEnded, string.Create(CultureInfo.InvariantCulture,
            $"{Witness(world, incursion)?.Id.Value.ToString(CultureInfo.InvariantCulture) ?? "x"}|{incursion.Id}|{outcome.Kind}|{outcome.Id}"), SystemName);
        var (impact, told) = outcome.Kind switch
        {
            IncursionOutcomeKind.Averted => (new LifeEventImpact(40, Joy: 0.5), "O outro mundo foi embora do nosso céu."),
            IncursionOutcomeKind.Scarred => (new LifeEventImpact(50, Joy: 0.3, Fear: 0.2), "Os mundos se soltaram, mas ficou uma cicatriz na terra."),
            _ => (rules.Struck, "Dois mundos viraram um só, e um deles acabou."),
        };
        Mark(world, ctx, impact, 1, told, 85, incursion, outcome.Kind is IncursionOutcomeKind.Averted or IncursionOutcomeKind.Scarred ? LifeEventKind.RiftSeen : LifeEventKind.RiftStruck);
    }
}
