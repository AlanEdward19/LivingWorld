using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#1361: levar uma pessoa crescida nos braços. A força diz quem ele aguenta, o peso tira velocidade e gasta mais fôlego e mais fome, e quem o leva correndo arranca e freia no que um
/// corpo sem poder suporta. Depressa demais, o vento fere quem vai de carona; numa batida ou num tombo, os dois se machucam (<see cref="Impacts"/>). Quem está desperto só vai se quiser.</summary>
public static class LiftedPeople
{
    public const string LiftVerb = "lift", PutVerb = "putdown", LetVerb = "letlift", DownVerb = "getdown";

    /// <summary>O evento que confere, a cada segundo de mundo, quem vai nos braços.</summary>
    internal const string BeatEvent = "arms", LapseEvent = "ask-over";

    /// <summary>Quanto tempo (ms) espera a resposta de quem outra pessoa joga, e em quanto não soltar quem pediu para descer vira sequestro.</summary>
    private const long AnswerMs = 30_000, ForcedMs = 10_000;

    /// <summary>Quantos quilos cada quilo de músculo ergue e leva: um adulto comum leva outro do tamanho dele.</summary>
    private const double KgPerMuscleKg = 2.6;

    /// <summary>A partir de que idade é gente crescida demais para o colo de sempre.</summary>
    private const int FromAge = 6;

    /// <summary>O quanto um corpo nos braços aguenta (em g) sem apagar, e a velocidade (m/s) a partir da qual o vento fere quem não tem o poder.</summary>
    internal const double GentleG = 4, WindMps = 120;

    /// <summary>De quem ele aceita colo: afeto e confiança (0 a 100).</summary>
    private const double Fond = 25, Trusts = 25;

    /// <summary>Quem esta pessoa leva nos braços agora, ou nulo.</summary>
    public static Npc? Held(WorldState world, Npc npc) =>
        npc.Arms is { Lifted: true } arms && world.FindNpc(new NpcId(arms.Children[0])) is { IsAlive: true } held && held.CarriedBy == npc.Id.Value && held.CurrentLocation == npc.CurrentLocation ? held : null;

    /// <summary>Quem leva esta pessoa crescida nos braços agora, ou nulo.</summary>
    public static Npc? BearerOf(WorldState world, Npc npc) => npc.CarriedBy is { } id && world.FindNpc(new NpcId(id)) is { IsAlive: true } by && Held(world, by)?.Id == npc.Id ? by : null;

    /// <summary>O peso (kg) que ele consegue levar.</summary>
    internal static double MostKg(WorldState world, Npc npc) => npc.MuscleMass * KgPerMuscleKg * AttributeMechanic.StrengthMultiplier(world, npc);

    /// <summary>Quanto da velocidade sobra com o peso (1 = tudo).</summary>
    internal static double Share(WorldState world, Npc npc) => Held(world, npc) is { } held ? 1 - 0.5 * Math.Min(1, held.Weight / Math.Max(1, MostKg(world, npc))) : CarLift.Share(world, npc);

    /// <summary>Quantas vezes mais a corrida custa com o peso.</summary>
    internal static double Toil(WorldState world, Npc npc) => Held(world, npc) is { } held ? 1 + held.Weight / Math.Max(20, npc.Weight) : 1;

    /// <summary>Não está em condição de dizer sim nem não.</summary>
    internal static bool Unconscious(WorldState world, Npc other) => Fainting.Down(other) || Impacts.Down(world, other) && other.Combat?.Thrown?.Out == true;

    /// <summary>Quer ir (ou continuar) no colo dele? Nulo = quer; senão, por que não.</summary>
    private static string? Unwilling(WorldState world, Npc npc, Npc other)
    {
        if (other.Combat is { RetaliateAtMs: > 0, RetaliateTarget: var foe } && foe == npc.Id.Value) return $"{other.Name} está lutando com você";
        if (other.Household is not null && other.Household == npc.Household) return null;
        return world.Relationships.TryGetValue(new RelationshipKey(other.Id, npc.Id), out var tie) && tie.Affection >= Fond && tie.Trust >= Trusts
            ? null : $"{other.Name} não quer ir no seu colo";
    }

    /// <summary>A fome ou a sede aperta e não há o que tomar ali: a viagem acaba.</summary>
    private static bool Needs(WorldState world, Npc held)
    {
        int urgent = 100 - world.NeedsRules.UrgencyThreshold;
        return held.HungerAt(world.CurrentDate.TotalHours) <= urgent || held.ThirstAt(world.CurrentDate.TotalHours) <= urgent;
    }

    /// <summary>Faz sentido oferecer? Quem está ao alcance da mão, crescido, com o mundo no passo fino.</summary>
    internal static bool Offered(WorldState world, Npc npc, Npc other) =>
        world.FineTime && world.Players.Fast is { RampS: > 0 } && npc.Arms is null && npc.CarriedBy is null && other is { IsAlive: true, CarriedBy: null, Arms: null }
        && other.AgeYears(world.CurrentDate) >= FromAge && MostKg(world, npc) >= other.Weight && !HighSpeed.Drives(world, npc) && !HighSpeed.Drives(world, other);

    /// <summary>Por que não dá, ou nulo.</summary>
    internal static string? Refusal(WorldState world, Npc npc, Npc other, bool asks = true)
    {
        if (!Offered(world, npc, other)) return $"não consegue levar {other.Name} agora";
        if (!HandReach.Touches(world, npc, other)) return $"não alcança {other.Name} dessa altura";
        if (Impacts.Down(world, npc) || Extraordinary.Realtime.PowerMobility.Aloft(world, npc) || Extraordinary.Realtime.PowerMobility.Aloft(world, other)) return "só com os dois no chão";
        if (world.IsHeld(other.Id)) return $"{other.Name} está sob custódia";
        if (Impacts.Moving(world, other) is not null) return $"{other.Name} ainda está caindo";
        return !asks || Unconscious(world, other) ? null : Unwilling(world, npc, other);
    }

    /// <summary>Alguém pediu para levar este corpo e espera a resposta de quem o joga?</summary>
    internal static bool Asked(WorldState world, Npc npc, Npc other) =>
        world.Lifts?.Asks.Any(a => a.By == npc.Id.Value && a.Of == other.Id.Value && a.UntilMs > world.CurrentDate.TotalMilliseconds) == true;

    /// <summary>Quer levá-la nos braços. A desacordada vai sem ser perguntada; a desperta, mesmo caída ou ferida, responde por si; o corpo que alguém joga, só com o sim dele.</summary>
    internal static Result<string?> Ask(WorldState world, TickContext ctx, Npc npc, Npc other)
    {
        if (other.ControllerId is null) return Take(world, ctx, npc, other) is { IsSuccess: false } no ? Result<string?>.Fail(no.Error!) : Result<string?>.Ok(null);
        if (!Offered(world, npc, other)) return Result<string?>.Fail($"{PlayerCommands.Conflict} interact: não consegue levar {other.Name} agora");
        long now = world.CurrentDate.TotalMilliseconds;
        world.SetLifts([.. (world.Lifts?.Asks ?? []).Where(a => a.UntilMs > now && (a.Of != other.Id.Value || a.By != npc.Id.Value)), new LiftAsk(npc.Id.Value, other.Id.Value, now + AnswerMs)]);
        ctx.ScheduleEventAtMs(now + AnswerMs, ImpactSystem.SystemName, $"{LapseEvent}|{other.Id.Value}|{now}");
        return Result<string?>.Ok($"Você perguntou. {other.Name} decide.");
    }

    /// <summary>Os pedidos que ninguém respondeu a tempo saem do estado.</summary>
    internal static void Lapse(WorldState world)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (world.Lifts?.Asks.Exists(a => a.UntilMs <= now) == true) world.SetLifts(world.Lifts.Asks.Where(a => a.UntilMs > now));
    }

    /// <summary>Quem joga este corpo deixou <paramref name="npc"/> levá-lo.</summary>
    internal static Result<Unit> Let(WorldState world, TickContext ctx, Npc npc, Npc other)
    {
        if (!Asked(world, npc, other)) return Result<Unit>.Fail($"{PlayerCommands.Conflict} interact: ninguém pediu para levar você");
        world.SetLifts(world.Lifts!.Asks.Where(a => a.Of != other.Id.Value));
        return Take(world, ctx, npc, other, agreed: true);
    }

    /// <summary>Quem vai nos braços pede para descer: quem não é jogado solta na hora em que o põe no chão; de quem é, ele desce assim que parar.</summary>
    internal static void AskDown(WorldState world, TickContext ctx, Npc npc, Npc held)
    {
        if (npc.Arms is not { Lifted: true, AskedDownMs: null } arms) return;
        npc.SetArms(arms with { AskedDownMs = world.CurrentDate.TotalMilliseconds });
        world.AddNpcMemory(held.Id, MemoryCategory.Episodic, $"{held.Name} pediu a {npc.Name} para descer do colo", 40, ctx.CurrentTick, [npc.Id], npc.CurrentLocation,
            LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.None, npc.Id);
        LetDown(world, ctx, npc);
    }

    /// <summary>Andar nos braços de alguém é pedir para descer. Verdadeiro = o corpo segue levado e não anda agora.</summary>
    internal static bool Walks(WorldState world, TickContext ctx, Npc npc, bool moves)
    {
        if (npc.CarriedBy is null || BearerOf(world, npc) is not { } bearer) return false;
        if (moves) AskDown(world, ctx, bearer, npc);
        return npc.CarriedBy is not null;
    }

    /// <summary>Por que quem vai nos braços não faz isto agora, ou nulo: fala, bate, se defende e usa poder dali; o que pede os pés no chão, só depois de descer.</summary>
    internal static string? Refusal(WorldState world, Npc npc, ActionType? needs) =>
        needs is null or ActionType.Socialize or ActionType.Idle || npc.CarriedBy is null || BearerOf(world, npc) is not { } bearer ? null
            : $"{PlayerCommands.Conflict} {npc.Name} está nos braços de {bearer.Name}: ande para pedir para descer";

    /// <summary>O poder tirou dos braços quem ia neles (voou, saltou para outro lugar).</summary>
    internal static void Escaped(WorldState world, Npc npc)
    {
        if (npc.CarriedBy is not { } id || world.FindNpc(new NpcId(id)) is not { Arms: { Lifted: true } } bearer) return;
        if (Extraordinary.Realtime.PowerMobility.AirOf(world, npc) is null && Held(world, bearer)?.Id == npc.Id) return;
        bearer.SetArms(null);
        npc.SetCarriedBy(null);
    }

    /// <summary>Parado e no chão, ele a deixa descer.</summary>
    private static bool LetDown(WorldState world, TickContext ctx, Npc npc)
    {
        if (HighSpeed.MpsOf(world, npc) > 0 || npc.Fine is { } pose && (pose.HeadingX != 0 || pose.HeadingY != 0) || Unsafe(world, npc) || Impacts.Down(world, npc)) return false;
        PutDown(world, npc, ctx);
        return true;
    }

    /// <summary>Quem o soltasse aqui o deixaria cair, ou na água.</summary>
    private static bool Unsafe(WorldState world, Npc npc) =>
        PlayerGround.InsideBuilding(world, npc) is null && (Extraordinary.Realtime.PowerMobility.HeightM(world, npc) > StepOffM || Extraordinary.Realtime.PowerMobility.Wet(world, PlayerGround.PoseOf(world, npc)));

    /// <summary>Não tem como a pôr no chão: está no meio de um salto ou de um tombo, ou num telhado de que só sairia caindo.</summary>
    private static bool Stuck(WorldState world, Npc npc) =>
        Impacts.Down(world, npc) || Extraordinary.Realtime.PowerMobility.ArcPoint(world, npc) is not null || Extraordinary.Realtime.PowerMobility.Stranded(world, npc);

    /// <summary>Um segundo depois: quem acordou decide de novo, quem tem fome ou sede quer descer, e quem pediu e não foi solto está sendo levado à força.</summary>
    internal static void Beat(WorldState world, TickContext ctx, Npc npc, long since)
    {
        if (Held(world, npc) is not { } held || npc.Arms is not { } arms || arms.SinceMs != since) return;
        long now = world.CurrentDate.TotalMilliseconds;
        ctx.ScheduleEventAtMs(now + WorldMillis.PerSecond, ImpactSystem.SystemName, $"{BeatEvent}|{npc.Id.Value}|{since}");
        if (Unconscious(world, held)) return;
        if (arms.AskedDownMs is null)
        {
            if (held.ControllerId is null && (Unwilling(world, npc, held) is not null || Needs(world, held))) AskDown(world, ctx, npc, held);
            return;
        }
        if (LetDown(world, ctx, npc) || arms.Forced) return;
        if (Stuck(world, npc)) { npc.SetArms(arms with { AskedDownMs = arms.AskedDownMs + WorldMillis.PerSecond }); return; } // só conta contra ele o tempo em que podia soltá-la
        if (now - arms.AskedDownMs < ForcedMs) return;
        npc.SetArms(arms with { Forced = true });
        if (!world.CrimeOn) return;
        string category = world.LifeStageRules.LifeStageOf(held.AgeYears(world.CurrentDate)) == LifeStage.Child ? "crianca" : "adulto";
        int adult = world.CrimeRules!.Kidnapping?.PossessionFromYears ?? LivingWorld.Domain.Crime.SexualViolenceRules.AdultYears; // #1367: levar um menor à força não é «querer a pessoa»
        string motive = Math.Min(npc.AgeYears(world.CurrentDate), held.AgeYears(world.CurrentDate)) < adult ? "a-forca" : "posse";
        var outcome = Crime.Justice.OnCrime(world, ctx, Crime.CrimeKind.Kidnapping, npc, held, held.Id.Value, npc.CurrentLocation, 0, category, motive, caught: false,
            ctx.OneShot($"arms-taken-{held.Id.Value}-{since}"), victimKnows: true);
        ctx.LogEvent(WorldEventKind.Kidnapped, $"{npc.Id.Value}|{held.Id.Value}|{motive}|{category}|0|{outcome.Seers}|{outcome.CaseId}", ImpactSystem.SystemName);
        if (world.Press is not null && outcome.Seers > 0) LivingWorld.Simulation.Press.PressIntake.Taken(world, ctx, held, motive, npc.CurrentLocation); // #1566
        Crime.Violence.AddGrudge(world, held.Id.Value, npc.Id.Value, "sequestro", world.CrimeRules.Violence.AssaultGrudge, ctx.CurrentTick);
        if (world.NeedsRules.Psyche.Enabled) PsycheMechanic.Experience(world, held, LifeEventKind.Kidnapped, npc.Id.Value, ctx.CurrentTick, place: npc.CurrentLocation);
    }

    /// <summary>Toma a pessoa nos braços.</summary>
    /// <param name="agreed">Quem joga este corpo disse que sim.</param>
    internal static Result<Unit> Take(WorldState world, TickContext ctx, Npc npc, Npc other, bool agreed = false)
    {
        if ((agreed ? Refusal(world, npc, other, asks: false) : other.ControllerId is not null ? $"{other.Name} decide por si" : Refusal(world, npc, other)) is { } no) return Result<Unit>.Fail($"{PlayerCommands.Conflict} interact: {no}");
        if (ObjectUsage.Active(other)) ObjectUsage.Stop(world, ctx, other);
        Crime.Kidnapping.Put(other, npc.CurrentLocation, ctx.CurrentTick);
        if (other.CurrentAction != ActionType.Sleep) other.SetCurrentAction(ActionType.Idle, ctx.CurrentTick);
        other.SetCarriedBy(npc.Id.Value);
        long now = world.CurrentDate.TotalMilliseconds;
        npc.SetArms(new ArmsLoad([other.Id.Value], (int)Math.Round(other.Weight * 1000)) { Lifted = true, SinceMs = now });
        ctx.ScheduleEventAtMs(now + WorldMillis.PerSecond, ImpactSystem.SystemName, $"{BeatEvent}|{npc.Id.Value}|{now}");
        return Result<Unit>.Ok(Unit.Value);
    }

    private const long StandsMs = 5000; // desceu: fica de pé ali um instante antes de seguir com o dia

    /// <summary>Até que altura (m) descer dos braços é só um passo.</summary>
    private const double StepOffM = 0.6;

    /// <summary>Solta quem leva, onde ele está: no chão, ela fica de pé; no alto ou sobre a água, cai pela regra de qualquer corpo, e quem a soltou responde pelo que lhe acontecer.</summary>
    /// <param name="ctx">Nulo só onde não há altura de que cair.</param>
    /// <param name="lost">Não a soltou: morreu, sumiu ou foi levado. Ela cai do mesmo jeito, e ninguém responde por isso.</param>
    internal static void PutDown(WorldState world, Npc npc, TickContext? ctx = null, bool lost = false)
    {
        if (npc.Arms is not { Lifted: true } arms) return;
        var held = Held(world, npc);
        double high = ctx is null || held is null ? 0 : Extraordinary.Realtime.PowerMobility.HeightM(world, npc), mps = HighSpeed.MpsOf(world, npc);
        bool drops = ctx is not null && held is not null && Unsafe(world, npc);
        var (ux, uy) = npc.Fine is { } going && (going.HeadingX != 0 || going.HeadingY != 0) ? (going.HeadingX, going.HeadingY) : (0, 0);
        var (atX, atY) = PlayerCombat.Where(world, npc);
        npc.SetArms(null);
        if (held is null)
        {
            if (world.FindNpc(new NpcId(arms.Children[0])) is { } gone && gone.CarriedBy == npc.Id.Value) gone.SetCarriedBy(null);
            return;
        }
        held.SetCarriedBy(null);
        Crime.Kidnapping.Put(held, npc.CurrentLocation, world.CurrentDate.TotalHours);
        if (!drops) SetBeside(world, held, npc);
        if (drops && world.Players.Impact is { } rules)
        {
            Impacts.Push(world, ctx!, held, ux, uy, Impacts.MassKg(world, held) * Math.Max(mps, rules.FallMps * 2), Impacts.Dropped, lost ? null : npc, defended: false, lifts: false, from: (atX, atY, high));
            return;
        }
        if (arms.Forced && !lost && ctx is not null && held.ControllerId is null && npc.IsAlive && world.Players.CombatOn && world.CrimeOn && world.FineTime && !world.IsHeld(held.Id))
            PlayerCombat.React(world, ctx, held, npc, world.CurrentDate.TotalMilliseconds);
        else if (world.FineTime && held.IsAlive) world.ReplaceNpcWakeAtMs(held.Id.Value, world.CurrentDate.TotalMilliseconds + StandsMs);
    }

    /// <summary>De pé ao lado de quem a soltou. Quem é jogado anda pela casa por célula, sem <see cref="Npc.Interior"/>; sem o dela, ela ficava "na rua" debaixo do telhado e sumia da tela.</summary>
    private static void SetBeside(WorldState world, Npc held, Npc npc)
    {
        if (npc.Interior is null && held.ControllerId is null && PlayerGround.InsideBuilding(world, npc) is { } id && world.FindBuilding(new BuildingId(id)) is { Position: { } origin })
        {
            var at = PlayerGround.PoseOf(world, npc);
            held.EnterBuilding(new BuildingId(id), new FloorLevel(0), new CellCoord(at.X - origin.X, at.Y - origin.Y));
        }

        Objects.SocialInteractions.PlaceBeside(world, held, npc);
    }

    /// <summary>Tiram-na dos braços de quem a leva: a lei a prendeu.</summary>
    internal static void Freed(WorldState world, Npc held)
    {
        if (BearerOf(world, held) is not { } bearer) return;
        bearer.SetArms(null);
        held.SetCarriedBy(null);
    }

    /// <summary>Quem o leva mudou de célula: ele vai junto.</summary>
    internal static void Moved(WorldState world, Npc npc, CellCoord from, long tick)
    {
        if (npc.Arms is { } arms && world.FindNpc(new NpcId(arms.Children[0])) is { IsAlive: true } held && held.CarriedBy == npc.Id.Value && held.CurrentLocation == from) held.MoveTo(npc.CurrentLocation, tick);
        else if (Held(world, npc) is null) PutDown(world, npc); // já não estava com ele: só desfaz o vínculo
    }

    /// <summary>Correu este trecho com alguém nos braços: o vento de quem não tem o poder para se proteger, e a primeira corrida, que ninguém esquece. Uma vez por segundo de mundo.</summary>
    internal static void Rode(WorldState world, TickContext ctx, Npc npc, double mps, long elapsedMs)
    {
        if (npc.Arms is null && Cosmos.Landings.CarriedBy(world, npc) is null) return;
        Buffeted(world, ctx, npc, mps, elapsedMs);
        if (Held(world, npc) is not { } held) return;
        long tick = ctx.CurrentTick, now = world.CurrentDate.TotalMilliseconds;
        if (world.NeedsRules.Psyche.Enabled && mps >= world.Players.Fast!.BlurMps && held.CurrentAction != ActionType.Sleep && !Unconscious(world, held)
            && held.Psyche?.Memories.Any(m => m.Kind == LifeEventKind.SawPower && m.Other == npc.Id.Value) != true)
        {
            bool afraid = held.Personality.RiskAversion > held.Personality.Openness;
            PsycheMechanic.Experience(world, held, LifeEventKind.SawPower, npc.Id.Value, tick, 0.9, afraid ? new LifeEventImpact(60, Fear: 0.6) : new LifeEventImpact(60, Fear: 0.1, Joy: 0.5));
            world.AddNpcMemory(held.Id, MemoryCategory.Episodic, $"{npc.Name} levou {held.Name} nos braços, mais depressa do que qualquer coisa", 70, tick, [npc.Id], npc.CurrentLocation,
                LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.None, npc.Id);
        }
    }

    /// <summary>O quanto o corpo de quem vai de carona aguenta, contra o de um adulto: a criança, menos.</summary>
    private static double Tolerance(WorldState world, Npc rider) => rider.AgeYears(world.CurrentDate) switch { < 3 => 0.4, < 12 => 0.7, _ => 1 };

    /// <summary>Quanto (em g) quem ele leva nos braços aguenta de arrancada e de freada; nulo = não leva ninguém. Criança de colo conta como qualquer corpo.</summary>
    internal static double? GentleOf(WorldState world, Npc npc) => Least(world, npc) is { } least ? GentleG * least : null;

    /// <summary>A velocidade (m/s) a partir da qual o vento fere alguém que ele leva; nulo = não leva ninguém, ou quem leva resiste.</summary>
    internal static double? WindOf(WorldState world, Npc npc) => Least(world, npc) is { } least ? WindMps * least : null;

    private static double? Least(WorldState world, Npc npc)
    {
        if (world.Players.Fast is not { RampS: > 0 } || npc.Arms is null && Cosmos.Landings.CarriedBy(world, npc) is null) return null;
        double? least = null;
        foreach (var rider in Impacts.BorneBy(world, npc)) if (least is null || Tolerance(world, rider) < least) least = Tolerance(world, rider);
        return least;
    }

    /// <summary>O vento da corrida em cada um que ele leva, uma vez por segundo de mundo: quem resiste a pancada resiste a ele.</summary>
    internal static void Buffeted(WorldState world, TickContext ctx, Npc npc, double mps, long elapsedMs)
    {
        long now = world.CurrentDate.TotalMilliseconds, seconds = now / WorldMillis.PerSecond - (now - elapsedMs) / WorldMillis.PerSecond;
        if (seconds <= 0 || WindOf(world, npc) is not { } from || mps <= from) return;
        foreach (var rider in Impacts.BorneBy(world, npc))
        {
            double over = mps / (WindMps * Tolerance(world, rider)), passes = Extraordinary.Realtime.PowerCombat.Passes(world, rider, Extraordinary.Mechanics.ResistMechanic.Impact);
            if (over > 1 && passes > 0) Impacts.WindBurn(world, ctx, rider, npc, (int)Math.Ceiling(6 * (over * over - 1) * passes * seconds));
        }
    }
}
