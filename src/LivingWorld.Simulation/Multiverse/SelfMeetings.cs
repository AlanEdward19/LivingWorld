using System.Globalization;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Multiverse.Incursions;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>Até onde o encontro foi, do mais leve ao mais grave.</summary>
public enum MeetingDepth { None, Seen, Near, Spoke, Touched, Hurt }

/// <summary>#1453: o encontro de <paramref name="Body"/>, que veio de fora, com <paramref name="Self"/>, a mesma pessoa que já vivia aqui. <paramref name="Depth"/>: o mais longe a que
/// chegou; <paramref name="LookMs"/>: a próxima conferência; <paramref name="Strain"/>: o desgaste ainda por contar; <paramref name="BodyKnows"/> e <paramref name="SelfKnows"/>: quem já
/// reconheceu quem; <paramref name="Moves"/>: os passos que o daqui ainda dá, para longe (negativos) ou para perto; <paramref name="Seen"/>: quem mais viu os dois juntos.</summary>
public sealed record SelfMeeting(
    NpcId Body, NpcId Self, long LookMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] MeetingDepth Depth = MeetingDepth.None,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Strain = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool BodyKnows = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool SelfKnows = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Moves = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<NpcId>? Seen = null);

/// <summary>#1453: quem volta a um tempo em que já existia pode dar de cara consigo. Só se reconhecem se veem o rosto: a distância, a luz da parede e a idade contam. O susto fica em quem
/// não esperava, quem vê os dois juntos estranha e conta, e a história se gasta mais quanto mais perto e por mais tempo. Uma conferência por par, marcada pela distância entre os dois: sem
/// ninguém dobrado, nada roda.</summary>
internal static class SelfMeetings
{
    internal const string LookEvent = "self";
    private const long NearMs = 1000;
    private const double WatchM = 40, FastestMps = 12, NearM = 3, TouchM = 0.8;
    private const int Steps = 12, SeenKept = 64;

    private static MeetingRules? RulesOf(WorldState world) => world.Multiverse?.Rules.Meeting;

    /// <summary>Alguém chegou: se a mesma pessoa vive aqui, começa a conferência.</summary>
    internal static void Arrived(WorldState world, TickContext ctx, Npc body)
    {
        if (RulesOf(world) is null || world.Multiverse!.LinkOf(body.Id) is not { Counterpart: { } self } || world.FindNpc(self) is not { IsAlive: true }) return;
        var before = world.Multiverse.MeetingOf(body.Id);
        Next(world, ctx, before is { } met && met.Self == self ? met : new SelfMeeting(body.Id, self, 0), NearMs);
    }

    private static void Next(WorldState world, TickContext ctx, SelfMeeting meeting, long inMs)
    {
        long due = world.CurrentDate.TotalMilliseconds + inMs;
        world.TouchMultiverse().Put(meeting with { LookMs = due });
        ctx.ScheduleEventAtMs(due, PassageSystem.SystemName, string.Create(CultureInfo.InvariantCulture, $"{LookEvent}|{meeting.Body.Value}|{due}"));
    }

    internal static void Look(WorldState world, TickContext ctx, NpcId id, long due)
    {
        if (RulesOf(world) is not { } rules || world.Multiverse!.MeetingOf(id) is not { } met || met.LookMs != due) return;
        if (world.FindNpc(id) is not { IsAlive: true, IsAway: false } body || world.FindNpc(met.Self) is not { IsAlive: true } self) // um dos dois já não está: o que aconteceu fica
        {
            Spend(world, met, all: true);
            return;
        }
        if (self.IsAway || self.City != body.City || PlayerCombat.MetersBetween(world, body, self) is var meters && meters > WatchM)
        {
            double far = self.IsAway || self.City != body.City ? WorldMillis.PerHour / 1000.0 * FastestMps : PlayerCombat.MetersBetween(world, body, self) - WatchM;
            Next(world, ctx, Spend(world, met with { Moves = 0 }, all: true), Math.Clamp((long)(far / FastestMps * 1000), NearMs, WorldMillis.PerHour));
            return;
        }
        bool bodySees = Recognizes(world, rules, body, self, meters), selfSees = Recognizes(world, rules, self, body, meters);
        if (bodySees && !met.BodyKnows)
        {
            met = met with { BodyKnows = true };
            Startle(world, ctx, rules, body, self, 0.4); // ele sabia que podia acontecer
        }
        if (selfSees && !met.SelfKnows)
        {
            met = met with { SelfKnows = true, Moves = Reaction(world, ctx, self, body) };
            Startle(world, ctx, rules, self, body, 1);
        }
        if (bodySees || selfSees)
        {
            var depth = PlayerGround.SameLevel(body, self) && meters <= TouchM || LiftedPeople.Held(world, body)?.Id == self.Id || LiftedPeople.Held(world, self)?.Id == body.Id ? MeetingDepth.Touched
                : meters <= NearM ? MeetingDepth.Near : MeetingDepth.Seen;
            met = Deepen(world, ctx, rules, met, body, self, depth);
            met = met with { Strain = met.Strain + rules.Paradox * Weight(depth) * NearMs / WorldMillis.PerHour }; // e o tempo juntos também gasta
            met = Bystanders(world, ctx, met, body, self);
        }
        if (met.Moves != 0) met = Move(world, ctx, met, body, self);
        Next(world, ctx, Spend(world, met, all: false), met.Moves != 0 ? PassageWitnesses.StrideMs(world) : NearMs);
    }

    /// <summary>Vê o rosto e o reconhece: perto, à vista, sem o que o esconda, e parecidos na idade.</summary>
    private static bool Recognizes(WorldState world, MeetingRules rules, Npc one, Npc other, double meters)
    {
        double apart = Math.Abs(one.AgeYears(world.CurrentDate) - other.AgeYears(world.CurrentDate));
        return meters <= rules.FaceM * (1 - apart / rules.LikeYears) && !Veiled(world, other) && PowerWitness.InView(world, one, other) && HighSpeed.Recognizes(world, one, other);
    }

    /// <summary>Um poder mudou a forma dele: ninguém vê o rosto de sempre.</summary>
    private static bool Veiled(WorldState world, Npc npc) => world.CarrierOf(npc.Id)?.Runtime?.FormId is not null;

    /// <summary>O susto de ver o próprio rosto noutra pessoa. Assusta mais quem é nervoso; quem é aberto também se admira. Tira o sono e fica na lembrança.</summary>
    private static void Startle(WorldState world, TickContext ctx, MeetingRules rules, Npc who, Npc other, double surprise)
    {
        var p = who.Personality;
        double nerves = 1.5 - p.EmotionalStability / 100.0, weight = rules.Shock * surprise * nerves;
        if (weight <= 0) return;
        PsycheMechanic.Experience(world, who, LifeEventKind.MetSelf, other.Id.Value, ctx.CurrentTick, weight, new LifeEventImpact(80, Fear: 0.6 - 0.3 * p.Openness / 100.0, Joy: 0.2 * p.Openness / 100.0));
        long now = world.CurrentDate.TotalMilliseconds;
        who.SetBuiltinNeedAtMs("sleep", Math.Max(0, (int)Math.Round(who.SleepAt(world.CurrentDate.TotalHours) - 20 * weight)), now);
        int years = (int)Math.Round((double)(other.AgeYears(world.CurrentDate) - who.AgeYears(world.CurrentDate)));
        world.AddNpcMemory(who.Id, MemoryCategory.Episodic, $"{who.Name} deu de cara com alguém que tem o seu próprio rosto{(years > 0 ? ", mais velho" : years < 0 ? ", mais novo" : "")}",
            90, ctx.CurrentTick, [other.Id], PlayerGround.PoseOf(world, who), LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.None, other.Id);
        if (surprise >= 1) PlayerCommands.WakeNow(world, who); // decide de novo com o que acabou de ver
    }

    /// <summary>O que faz quem não esperava: foge, chega perto ou fica parado. Quem alguém conduz decide por si.</summary>
    private static int Reaction(WorldState world, TickContext ctx, Npc self, Npc body)
    {
        if (!world.FineTime || !PassageWitnesses.Free(world, self)) return 0;
        var p = self.Personality;
        double fear = world.NeedsRules.Psyche.Enabled ? PsycheMechanic.AffectOf(world, self, ctx.CurrentTick).Fear : 0;
        double courage = ((100 - p.RiskAversion) * 0.5 + p.EmotionalStability * 0.5) / 100.0 - 0.3 * fear, wonder = (p.Openness * 0.7 + p.Extroversion * 0.3) / 100.0;
        double noise = (ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"self-met-{self.Id.Value}-{body.Id.Value}")).NextDouble() - 0.5) * 0.1;
        double flee = 0.8 * (1 - courage) + noise, near = 0.5 * courage + 0.5 * wonder - noise;
        return Math.Max(flee, near) < 0.5 ? 0 : flee > near ? -Steps : Steps;
    }

    private static SelfMeeting Move(WorldState world, TickContext ctx, SelfMeeting met, Npc body, Npc self)
    {
        if (!world.FineTime || !PassageWitnesses.Free(world, self)) return met with { Moves = 0 };
        if (met.Moves < 0) PlayerCombat.StepAway(world, ctx, self, body, 1);
        else if (PlayerCombat.MetersBetween(world, body, self) <= NearM || !PassageWitnesses.StepToward(world, ctx, self, PlayerGround.PoseOf(world, body))) return met with { Moves = 0 };
        return met with { Moves = met.Moves - Math.Sign(met.Moves) };
    }

    /// <summary>Falaram-se. Vale nos dois sentidos, e só se um deles sabe com quem fala.</summary>
    internal static void Talked(WorldState world, TickContext ctx, Npc one, Npc other) => Act(world, ctx, one.Id, other.Id, MeetingDepth.Spoke);

    /// <summary>Um feriu o outro.</summary>
    internal static void OnEvent(WorldState world, TickContext ctx, WorldEventKind kind, string payload)
    {
        if (kind != WorldEventKind.Assault || world.Multiverse?.Meetings is null) return;
        string[] parts = payload.Split('|');
        if (parts.Length > 1 && long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long one) && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long other))
            Act(world, ctx, new NpcId(one), new NpcId(other), MeetingDepth.Hurt);
    }

    private static void Act(WorldState world, TickContext ctx, NpcId one, NpcId other, MeetingDepth depth)
    {
        if (RulesOf(world) is not { } rules || world.Multiverse!.Meetings is not { } all) return;
        foreach (var met in all)
        {
            if (!(met.Body == one && met.Self == other || met.Body == other && met.Self == one) || !met.BodyKnows && !met.SelfKnows) continue;
            if (world.FindNpc(met.Body) is { } body && world.FindNpc(met.Self) is { } self) world.TouchMultiverse().Put(Deepen(world, ctx, rules, met, body, self, depth));
            return;
        }
    }

    /// <summary>O encontro foi mais longe do que já tinha ido: entra na história, onde o rastro (#1173) e o guardião (#1174) o leem.</summary>
    private static SelfMeeting Deepen(WorldState world, TickContext ctx, MeetingRules rules, SelfMeeting met, Npc body, Npc self, MeetingDepth depth)
    {
        if (depth <= met.Depth) return met;
        met = met with { Depth = depth, Strain = met.Strain + rules.Paradox * (Weight(depth) - Weight(met.Depth)) };
        ctx.LogEvent(WorldEventKind.SelfMet, string.Create(CultureInfo.InvariantCulture, $"{body.Id.Value}|{self.Id.Value}|{depth}"), sourceSystem: Crossing.SourceSystem);
        return met;
    }

    private static double Weight(MeetingDepth depth) => depth switch
    {
        MeetingDepth.Seen => 1,
        MeetingDepth.Near => 2,
        MeetingDepth.Spoke => 4,
        MeetingDepth.Touched => 8,
        MeetingDepth.Hurt => 16,
        _ => 0,
    };

    /// <summary>O desgaste entra na conta da colisão entre universos (#691) aos poucos: um ato só, não um por segundo.</summary>
    private static SelfMeeting Spend(WorldState world, SelfMeeting met, bool all)
    {
        if (met.Strain < (all ? 0.001 : 1)) return met;
        foreach (var cause in IncursionActs.RulesOf(world)?.Causes ?? [])
            if (cause is { Kind: IncursionCauseKind.Wear, ParadoxPerDay: > 0 }) IncursionActs.Record(world, IncursionDeedKind.Wear, met.Strain * cause.ParadoxPerDay, cause.Id, npc: met.Body);
        met = met with { Strain = 0 };
        world.TouchMultiverse().Put(met);
        return met;
    }

    /// <summary>Quem está à vista dos dois estranha uma vez: a cultura dele diz se teme, admira ou hostiliza, e ele conta por aí.</summary>
    private static SelfMeeting Bystanders(WorldState world, TickContext ctx, SelfMeeting met, Npc body, Npc self)
    {
        List<Npc>? fresh = null;
        foreach (var other in PowerWitness.Watching(world, body))
            if (other.Id != self.Id && met.Seen?.Contains(other.Id) != true && PowerWitness.InView(world, other, self) && !Veiled(world, body) && !Veiled(world, self)) (fresh ??= []).Add(other);
        if (fresh is null || met.Seen?.Count >= SeenKept) return met;
        ctx.LogEvent(WorldEventKind.SelfSeen, string.Create(CultureInfo.InvariantCulture, $"{self.Id.Value}|{body.Id.Value}|{fresh.Count}"), sourceSystem: Crossing.SourceSystem);
        Gossip.LearnSight(world, WorldEventKind.SelfSeen, fresh.ConvertAll(n => (n, self.Id.Value)));
        foreach (var other in fresh)
        {
            PowerWitness.Uncanny(world, ctx, other, body);
            world.AddNpcMemory(other.Id, MemoryCategory.Episodic, $"{other.Name} viu {self.Name} em dois lugares ao mesmo tempo", 65, ctx.CurrentTick, [self.Id, body.Id], PlayerGround.PoseOf(world, other),
                LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.None, self.Id);
        }
        return met with { Seen = [.. met.Seen ?? [], .. fresh.Select(n => n.Id)] };
    }
}
