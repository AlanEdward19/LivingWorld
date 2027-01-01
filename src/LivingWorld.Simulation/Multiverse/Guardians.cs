using System.Globalization;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>O guardião deste jogo, já sorteado: o mesmo em todos os universos dele.</summary>
public sealed record Guardian(
    string Model, GuardianForm Form, string Name, GuardianGoal Goal, double Strictness, double Sense, int Agents, bool ReadsSignature,
    IReadOnlyList<GuardianStep> Never, GuardianWeakness Weakness, IReadOnlyList<GuardianAnswer> Deals, string Says)
{
    /// <summary>O último degrau que o objetivo dele pede.</summary>
    [JsonIgnore]
    public GuardianStep Last => Goal switch { GuardianGoal.Persuade => GuardianStep.Charge, GuardianGoal.Order => GuardianStep.Capture, GuardianGoal.Mend => GuardianStep.Undo, _ => GuardianStep.Erase };

    /// <summary>O degrau depois de <paramref name="step"/>, pulando o que ele não faz; nulo = não há.</summary>
    public GuardianStep? After(GuardianStep step)
    {
        for (var next = step + 1; next <= Last; next++)
            if (!Never.Contains(next)) return next;
        return null;
    }
}

/// <summary>Um caso aberto. <paramref name="Step"/>: o último degrau dado, em <paramref name="StepMs"/>; <paramref name="DueMs"/>: a próxima conferência; <paramref name="Place"/>: onde se procura; <paramref name="Suspect"/>:
/// quem se procura, se já se sabe, visto por um agente em <paramref name="SeenMs"/>; <paramref name="LastTrace"/>: o último rastro que já contou; <paramref name="Sent"/>: quantos agentes já vieram;
/// <paramref name="WaitMs"/>: antes disso não se tenta de novo; <paramref name="Deal"/>: o acordo em curso, desde <paramref name="DealMs"/>;
/// <paramref name="Met"/>: um agente já falou com ele neste caso; <paramref name="Asks"/>: e espera resposta; <paramref name="Defied"/>: recusou, ou quebrou o acordo, e isso ainda não contou.</summary>
public sealed record GuardianCase(
    long Id, long SinceMs, GuardianStep Step, long StepMs, long DueMs, long LastTrace, IReadOnlyList<NpcId> Agents,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CellCoord? Place = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CityId? City = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NpcId? Suspect = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long SeenMs = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Sent = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long WaitMs = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GuardianAnswer? Deal = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long DealMs = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Taken = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Met = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Asks = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Defied = false);

/// <summary>Quantas vezes ele já teve de ir até <paramref name="Npc"/>.</summary>
public sealed record GuardianFile(NpcId Npc, int Times);

/// <summary>O que este universo sabe do guardião: quem é, o caso aberto e quem já deu trabalho.</summary>
public sealed record GuardianLedger(
    Guardian Who, long LastCase = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GuardianCase? Open = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<GuardianFile>? Files = null);

/// <summary>#1174: quem zela pela história. Um por jogo, sorteado da semente dele. Só sabe o que o rastro (#1173) mostra e o que os agentes veem; os agentes são pessoas que chegam por uma travessia,
/// andam, erram e morrem. Sem rastro que ele note, nada roda.</summary>
public static partial class Guardians
{
    internal const string ReviewEvent = "guardian";

    /// <summary>De onde vêm os agentes: nenhum universo do registro.</summary>
    internal const ulong HomeSeed = ulong.MaxValue - 1174;
    private const int FilesKept = 64, TakenDays = 2;

    // --- quem é ---

    /// <summary>O guardião deste jogo; nulo = ninguém zela por ele.</summary>
    public static Guardian? Of(WorldState world) => world.Multiverse is not { Rules: { Guardian: { } rules, Alteration: not null } } state ? null : state.Guardian?.Who ?? Draw(rules, world.OriginSeed());

    /// <summary>O sorteio, só da semente do jogo.</summary>
    public static Guardian Draw(GuardianRules rules, ulong gameSeed)
    {
        var rng = new WorldRngRegistry(gameSeed).OneShot("guardian");
        double total = 0;
        foreach (var one in rules.Models) total += one.Weight;
        double at = rng.NextDouble() * total;
        var model = rules.Models[^1];
        foreach (var one in rules.Models)
            if ((at -= one.Weight) < 0)
            {
                model = one;
                break;
            }
        T Pick<T>(IReadOnlyList<T> from) => from[(int)(rng.NextDouble() * from.Count)];
        double In(GuardianSpan span) => Math.Round(span.Min + rng.NextDouble() * (span.Max - span.Min), 3);
        return new Guardian(model.Id, model.Form, Pick(model.Names), Pick(model.Goals), In(model.Strictness), In(model.Sense), (int)Math.Round(In(model.Agents), MidpointRounding.AwayFromZero),
            model.ReadsSignature, model.Never, Pick(model.Weaknesses), model.Deals, model.Says);
    }

    /// <summary>O hospedeiro diz quem é o guardião do jogo: um universo criado à parte tem outra semente, e o guardião é o mesmo.</summary>
    public static void Adopt(WorldState world, Guardian guardian)
    {
        if (Of(world) is not { } mine || Same(mine, guardian)) return;
        world.TouchMultiverse().Guarded((world.Multiverse!.Guardian ?? new GuardianLedger(guardian)) with { Who = guardian });
    }

    private static bool Same(Guardian a, Guardian b) =>
        a.Never.SequenceEqual(b.Never) && a.Deals.SequenceEqual(b.Deals) && a with { Never = b.Never, Deals = b.Deals } == b;

    // --- o caso ---

    private static long DayMs(WorldState world) => world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;

    /// <summary>Um prazo dele: o rigor o encurta, a demora o dobra.</summary>
    private static long Span(WorldState world, Guardian who, int days) => (long)(days * DayMs(world) * (1.5 - who.Strictness) * (who.Weakness == GuardianWeakness.Slow ? 2 : 1));

    private static GuardianCase Put(WorldState world, GuardianCase open)
    {
        world.TouchMultiverse().Guarded((world.Multiverse!.Guardian ?? new GuardianLedger(Of(world)!)) with { Open = open, LastCase = open.Id });
        return open;
    }

    /// <summary>O rastro acaba de dar na vista (#1173): se ele nota, abre um caso.</summary>
    internal static void Noticed(WorldState world, TickContext ctx)
    {
        if (Of(world) is not { } who || world.Multiverse!.Guardian?.Open is not null || Alterations.ReadingOf(world, who.Sense) is null) return;
        long now = world.CurrentDate.TotalMilliseconds;
        Wait(world, ctx, new GuardianCase((world.Multiverse.Guardian?.LastCase ?? 0) + 1, now, GuardianStep.Observe, now, 0, LastTraceOf(world, null), []));
    }

    /// <summary>Com alguém no lugar, olha de hora em hora; senão, uma vez por dia.</summary>
    private static void Wait(WorldState world, TickContext ctx, GuardianCase open)
    {
        long due = world.CurrentDate.TotalMilliseconds + (open.Agents.Count > 0 ? WorldMillis.PerHour : DayMs(world));
        Put(world, open with { DueMs = due });
        ctx.ScheduleEventAtMs(due, PassageSystem.SystemName, string.Create(CultureInfo.InvariantCulture, $"{ReviewEvent}|{due}"));
    }

    private static long LastTraceOf(WorldState world, NpcId? of)
    {
        long last = 0;
        foreach (var trace in world.Multiverse!.Alteration?.Traces ?? [])
            if (of is null || trace.Who == of) last = Math.Max(last, trace.Id);
        return last;
    }

    internal static void Review(WorldState world, TickContext ctx, long due)
    {
        if (Of(world) is not { } who || world.Multiverse!.Guardian?.Open is not { } open || open.DueMs != due) return;
        long now = world.CurrentDate.TotalMilliseconds;
        open = open with { Agents = [.. open.Agents.Where(a => world.FindNpc(a) is { IsAlive: true, IsAway: false })] };
        if (open.Suspect is { } sought && world.FindNpc(sought) is not { IsAlive: true, IsAway: false })
        {
            Finish(world, ctx, who, open, open.Taken ? "taken" : open.Deal is not null ? "deal" : "gone");
            return;
        }
        var reading = Alterations.ReadingOf(world, who.Sense);
        if (open.Deal is not null)
        {
            KeepDeal(world, ctx, who, open, now);
            return;
        }
        if (reading is null) // o tempo ou a cautela apagaram o rastro
        {
            Finish(world, ctx, who, open, "calm");
            return;
        }
        if (reading.Who is { } named && open.Suspect != named && open.Step < GuardianStep.Intercept) // o rastro se definiu: antes disso um agente pode ter seguido a pessoa errada
        {
            open = open with { Suspect = named, Place = reading.Place, City = reading.City, SeenMs = now, LastTrace = LastTraceOf(world, named), Step = GuardianStep.Observe, Met = false, Asks = false, Defied = false };
            if (world.FindNpc(named) is not { IsAlive: true, IsAway: false }) // quem mexeu já não está: ninguém paga no lugar dele
            {
                Finish(world, ctx, who, open, "gone");
                return;
            }
        }
        open = open with { City = open.City ?? reading.City };
        if (open.Agents.Count == 0)
        {
            if ((open.Suspect is not null || who.ReadsSignature) && now - open.StepMs >= Span(world, who, Rules(world).ObserveDays))
            {
                if (open.Sent >= who.Agents) // não tem mais quem mandar
                {
                    Finish(world, ctx, who, open, "spent");
                    return;
                }
                open = Send(world, ctx, who, open, Math.Min(who.Agents - open.Sent, reading.Size));
            }
            Wait(world, ctx, open);
            return;
        }
        if (Patrol(world, ctx, who, open, now) is { } still) Wait(world, ctx, still);
    }

    private static GuardianRules Rules(WorldState world) => world.Multiverse!.Rules.Guardian!;

    // --- os agentes ---

    /// <summary>Cada agente olha em volta. Só age sobre quem ele vê; quem não acha ninguém procura perto do último lugar conhecido. Nulo = o caso acabou.</summary>
    private static GuardianCase? Patrol(WorldState world, TickContext ctx, Guardian who, GuardianCase open, long now)
    {
        var rules = Rules(world);
        foreach (var id in open.Agents)
        {
            var agent = world.FindNpc(id)!;
            if (open.Suspect is null && who.ReadsSignature && StrangerSeenBy(world, who, agent) is { } stranger) // o primeiro estranho que vê: pode não ser quem mexeu
                open = open with { Suspect = stranger.Id, SeenMs = now, LastTrace = LastTraceOf(world, stranger.Id) };
            if (open.Suspect is not { } sought || world.FindNpc(sought) is not { } suspect || !Recognizes(world, who, agent, suspect)) continue;
            open = open with { SeenMs = now, Place = PlayerGround.PoseOf(world, suspect), City = suspect.City };
            return now < open.WaitMs ? open : Act(world, ctx, who, open, agent, suspect, now);
        }
        if (now - Math.Max(open.SeenMs, open.StepMs) >= Span(world, who, rules.LoseDays))
        {
            Finish(world, ctx, who, open, "lost");
            return null;
        }
        if (open.Agents.Any(a => world.FindNpc(a)!.CurrentLocation == open.Place)) // já está lá e não achou: procura em volta
        {
            var rng = ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"guardian-search-{open.Id}-{now}"));
            int Off() => (int)((rng.NextDouble() * 2 - 1) * rules.SearchCells);
            open = open with { Place = ArrivalAt(world, world.FindNpc(open.Agents[0])!, new CellCoord(open.Place!.Value.X + Off(), open.Place.Value.Y + Off())) };
        }
        return open;
    }

    /// <summary>Vê a pessoa e sabe que é ela: a assinatura escondida (#1172) engana quem tem essa fraqueza.</summary>
    private static bool Recognizes(WorldState world, Guardian who, Npc agent, Npc suspect) =>
        PowerWitness.Sees(world, agent, suspect) && !(who.Weakness == GuardianWeakness.Veil && world.Multiverse!.SignatureOf(suspect.Id) is { Hidden: >= 0.5 });

    private static Npc? StrangerSeenBy(WorldState world, Guardian who, Npc agent)
    {
        foreach (var link in world.Multiverse!.Travelers)
            if (link.HomeSeed != HomeSeed && world.FindNpc(link.Body) is { IsAlive: true, IsAway: false } body && Signatures.DistanceOf(world, body.Id) > 0 && Recognizes(world, who, agent, body)) return body;
        return null;
    }

    /// <summary>Para onde vai este agente; nulo = não é um, ou já está ali.</summary>
    internal static CellCoord? Heading(WorldState world, Npc npc) => world.Multiverse?.Guardian?.Open is { Agents.Count: > 0, Place: { } place } open && open.Agents.Contains(npc.Id) ? place : null;

    internal static string? Target(WorldState world, Npc npc) => Heading(world, npc) is { } to ? string.Create(CultureInfo.InvariantCulture, $"site:{to.X},{to.Y}") : null;

    // --- os degraus ---

    private static GuardianCase? Act(WorldState world, TickContext ctx, Guardian who, GuardianCase open, Npc agent, Npc suspect, long now)
    {
        var rules = Rules(world);
        long day = DayMs(world), last = LastTraceOf(world, suspect.Id);
        bool again = last > open.LastTrace, first = open.Step == GuardianStep.Observe;
        if (!first && !again && !open.Defied) // quem para depois do aviso não é punido, por maior que tenha sido a mudança
        {
            if (now - open.StepMs < Span(world, who, rules.PatienceDays)) return open;
            Finish(world, ctx, who, open, "calm");
            return null;
        }
        var from = open.Step == GuardianStep.Warn && Times(world, suspect.Id) > 0 ? GuardianStep.Follow : open.Step; // quem já deu trabalho não é mais seguido: do aviso, o agente vai direto a ele
        if ((first ? GuardianStep.Warn : who.After(from)) is not { } step) // todo caso começa por um aviso
        {
            Finish(world, ctx, who, open, "done");
            return null;
        }
        if (step > GuardianStep.Warn && ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"guardian-talk-{open.Id}-{now}")).NextDouble() < Talk(rules, who, suspect))
        {
            Log(world, ctx, step, suspect, agent, "convinced");
            return open with { StepMs = now, LastTrace = last, WaitMs = now + day, Defied = false };
        }
        if (step is GuardianStep.Intercept or GuardianStep.Capture && !Caught(world, ctx, rules, open, agent, suspect, now))
        {
            Log(world, ctx, step, suspect, agent, "escaped");
            return open with { WaitMs = now + day };
        }
        open = open with { Step = step, StepMs = now, LastTrace = last, Defied = false, WaitMs = step == GuardianStep.Follow ? 0 : now + day };
        if (step != GuardianStep.Follow) // seguir é às escondidas: não vira notícia
        {
            bool silent = step == GuardianStep.Warn && who.Never.Contains(GuardianStep.Warn);
            open = open with { Met = true, Asks = !silent };
            Log(world, ctx, step, suspect, silent ? null : agent, silent ? "omen" : "done");
        }
        switch (step)
        {
            case GuardianStep.Warn when !open.Asks: // quem nunca fala dá um pressentimento, e não espera resposta
                Remember(world, suspect, null, string.IsNullOrWhiteSpace(who.Says) ? $"{suspect.Name} sentiu que alguém de fora vigiava o que muda aqui" : $"{suspect.Name} sentiu, sem que ninguém falasse: \"{who.Says}\"");
                break;
            case GuardianStep.Warn:
                Remember(world, suspect, agent, $"{agent.Name} avisou {suspect.Name} em nome de {who.Name}: \"{who.Says}\"");
                Remember(world, agent, suspect, $"{agent.Name} avisou {suspect.Name} para não mexer mais na história");
                break;
            case GuardianStep.Intercept:
                Remember(world, suspect, agent, $"{agent.Name} segurou {suspect.Name} em nome de {who.Name} e exigiu uma resposta");
                break;
            case GuardianStep.Charge:
                Charge(world, ctx, rules, suspect, agent);
                break;
            case GuardianStep.Capture:
                SendHome(world, suspect, now);
                return open with { Taken = true, Deal = GuardianAnswer.Leave, DealMs = now };
            case GuardianStep.Undo or GuardianStep.Erase:
                Mend(world, ctx, who, suspect.Id);
                break;
        }
        return suspect.ControllerId is null && step is GuardianStep.Warn or GuardianStep.Intercept && Chosen(world, who, open, suspect) is { } answer
            ? Accept(world, ctx, open, suspect, answer, now) : open;
    }

    /// <summary>A chance de convencer o agente a esperar: a de quem fala bem e agrada é até o dobro da de alguém comum.</summary>
    private static double Talk(GuardianRules rules, Guardian who, Npc suspect) =>
        (who.Weakness == GuardianWeakness.Talk ? rules.WeakTalkChance : rules.TalkChance) * (suspect.Personality.Extroversion + suspect.Personality.Agreeableness) / 100.0;

    private static bool Caught(WorldState world, TickContext ctx, GuardianRules rules, GuardianCase open, Npc agent, Npc suspect, long now)
    {
        if (ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"guardian-catch-{open.Id}-{now}")).NextDouble() >= rules.CatchChance) return false;
        if (!PowerCombat.IsHeld(world, suspect)) suspect.SetCombat((suspect.Combat ?? new CombatState()) with { HeldUntilMs = now + rules.HoldMinutes * 60_000L, HeldBy = agent.Id.Value });
        Passages.OnHeld(world, ctx, suspect); // quem abria uma passagem é interrompido
        return true;
    }

    /// <summary>Toma o que ele trouxe de fora e uma parte do dinheiro, que o agente leva.</summary>
    private static void Charge(WorldState world, TickContext ctx, GuardianRules rules, Npc suspect, Npc agent)
    {
        Alterations.TakeBack(world, ctx, suspect.Id, anywhere: false);
        var fine = new Money((long)(suspect.Wallet.Amount * rules.ChargeShare));
        if (fine.Amount > 0 && suspect.TryDebitWallet(fine).IsSuccess) agent.CreditWallet(fine);
        Remember(world, suspect, agent, $"{agent.Name} cobrou de {suspect.Name} o que não era deste universo");
    }

    /// <summary>O hospedeiro o leva para casa na próxima virada, como quem passou por uma passagem.</summary>
    private static void SendHome(WorldState world, Npc suspect, long now)
    {
        if (world.Multiverse!.LinkOf(suspect.Id) is { } link && world.Multiverse.Requests.All(r => r.Npc != suspect.Id))
            world.TouchMultiverse().Request(new CrossingRequest(suspect.Id, now, "guardian", Rolled: new CrossingAttempt(ResolutionResult.Success, null, 0), ToSeed: link.HomeSeed));
    }

    /// <summary>Desfaz o que dá: tira o que ele deixou e apaga o sinal; quem limpa apaga também a lembrança dele.</summary>
    private static void Mend(WorldState world, TickContext ctx, Guardian who, NpcId suspect)
    {
        if (who.Last < GuardianStep.Undo) return;
        if (!who.Never.Contains(GuardianStep.Undo))
        {
            Alterations.TakeBack(world, ctx, suspect, anywhere: true);
            Alterations.Ease(world, 0, all: true);
        }
        if (who.Last == GuardianStep.Erase && !who.Never.Contains(GuardianStep.Erase)) world.ForgetPerson(suspect);
    }

    // --- o acordo ---

    /// <summary>O que <paramref name="npc"/> pode responder agora; vazio = ninguém o alcançou.</summary>
    public static IReadOnlyList<GuardianAnswer> AnswersOf(WorldState world, Npc npc) =>
        Of(world) is { } who && world.Multiverse!.Guardian?.Open is { } open ? AnswersOf(world, who, open, npc) : [];

    private static IReadOnlyList<GuardianAnswer> AnswersOf(WorldState world, Guardian who, GuardianCase open, Npc npc) =>
        open is { Deal: null, Asks: true } && open.Suspect == npc.Id
            ? [.. who.Deals.Where(d => d != GuardianAnswer.Return || Brought(world, npc.Id)), GuardianAnswer.Refuse] : [];

    private static bool Brought(WorldState world, NpcId npc) =>
        world.Multiverse!.Alteration?.Brought?.Any(b => b.Npc == npc && world.PowerOrigins?.Artifacts.Any(a => a.ItemId == b.ItemId && a.BearerId == npc.Value) == true) == true;

    /// <summary>A resposta de quem foi alcançado. Nulo = aceita; senão, por que não vale.</summary>
    public static string? Answer(WorldState world, TickContext ctx, Npc npc, GuardianAnswer answer)
    {
        if (!AnswersOf(world, npc).Contains(answer)) return "answer: ninguém espera essa resposta agora";
        var open = Accept(world, ctx, world.Multiverse!.Guardian!.Open!, npc, answer, world.CurrentDate.TotalMilliseconds);
        if (open is not null) Put(world, open);
        return null;
    }

    /// <summary>Quem ninguém conduz responde pelo que é; nulo = não responde.</summary>
    private static GuardianAnswer? Chosen(WorldState world, Guardian who, GuardianCase open, Npc npc)
    {
        var p = npc.Personality;
        if (p.Impulsivity + p.Ambition + (100 - p.Agreeableness) > p.Conscientiousness + p.Loyalty + p.RiskAversion) return null;
        GuardianAnswer? best = null;
        int most = -1;
        foreach (var deal in AnswersOf(world, who, open, npc))
        {
            int will = deal switch { GuardianAnswer.Return => p.Agreeableness, GuardianAnswer.Mend => p.Conscientiousness, GuardianAnswer.Serve => p.Altruism, GuardianAnswer.Leave => p.RiskAversion, _ => -1 };
            if (will > most) (best, most) = (deal, will);
        }
        return best;
    }

    private static GuardianCase? Accept(WorldState world, TickContext ctx, GuardianCase open, Npc npc, GuardianAnswer answer, long now)
    {
        Log(world, ctx, open.Step, npc, null, answer.ToString().ToLowerInvariant());
        switch (answer)
        {
            case GuardianAnswer.Refuse:
                return open with { Defied = true, Step = open.Step < GuardianStep.Follow ? GuardianStep.Follow : open.Step, WaitMs = 0, Asks = false };
            case GuardianAnswer.Return:
                int given = Alterations.TakeBack(world, ctx, npc.Id, anywhere: false);
                Alterations.Ease(world, given * world.Multiverse!.Rules.Alteration!.LeftObject);
                Finish(world, ctx, Of(world)!, open, "deal");
                return null;
            case GuardianAnswer.Leave:
                SendHome(world, npc, now);
                break;
        }
        return open with { Deal = answer, DealMs = now, LastTrace = LastTraceOf(world, npc.Id), SeenMs = now };
    }

    /// <summary>O combinado vale enquanto ele não mexe mais; quem serve tem de ser visto pelos agentes. Quebrado, volta a subir.</summary>
    private static void KeepDeal(WorldState world, TickContext ctx, Guardian who, GuardianCase open, long now)
    {
        var rules = Rules(world);
        long day = DayMs(world);
        var npc = world.FindNpc(open.Suspect!.Value)!;
        if (open.Deal == GuardianAnswer.Leave)
        {
            if (now - open.DealMs < TakenDays * day) Wait(world, ctx, open);
            else Finish(world, ctx, who, open with { Taken = false }, "nowhere"); // não há mais aonde o levar
            return;
        }
        foreach (var id in open.Agents)
            if (Recognizes(world, who, world.FindNpc(id)!, npc)) open = open with { SeenMs = now, Place = PlayerGround.PoseOf(world, npc), City = npc.City };
        if (LastTraceOf(world, npc.Id) > open.LastTrace || open.Deal == GuardianAnswer.Serve && open.Agents.Count > 0 && now - open.SeenMs >= 3 * day)
        {
            Log(world, ctx, open.Step, npc, null, "broken");
            Wait(world, ctx, open with { Deal = null, DealMs = 0, WaitMs = 0, Defied = true, Step = open.Step < GuardianStep.Follow ? GuardianStep.Follow : open.Step });
            return;
        }
        long span = open.Agents.Count > 0 ? WorldMillis.PerHour : day;
        Alterations.Ease(world, rules.EasePerDay * (open.Deal == GuardianAnswer.Serve ? 2 : 1) * span / day);
        if (now - open.DealMs >= rules.DealDays * day) Finish(world, ctx, who, open, "deal");
        else Wait(world, ctx, open);
    }

    // --- o fim ---

    private static int Times(WorldState world, NpcId npc) => world.Multiverse!.Guardian?.Files?.FirstOrDefault(f => f.Npc == npc)?.Times ?? 0;

    private static void Finish(WorldState world, TickContext ctx, Guardian who, GuardianCase open, string why)
    {
        if (why == "taken") Mend(world, ctx, who, open.Suspect!.Value);
        var files = world.Multiverse!.Guardian?.Files;
        if (open.Suspect is { } npc && open.Step >= GuardianStep.Warn) files = [.. (files ?? []).Where(f => f.Npc != npc).TakeLast(FilesKept - 1), new GuardianFile(npc, Times(world, npc) + 1)];
        world.TouchMultiverse().Guarded(new GuardianLedger(who, open.Id, null, files));
        if (open.Met) Log(world, ctx, open.Step, open.Suspect is { } id ? world.FindNpc(id) : null, null, why); // quem nunca foi abordado não fica sabendo
        foreach (var agent in open.Agents)
            if (world.FindNpc(agent) is { IsAlive: true, IsAway: false, ControllerId: null } body && Crossing.Ready(world, ctx, body)) Crossing.Settle(world, Crossing.Leave(world, ctx, body, HomeSeed).CrossingId);
    }

    private static void Log(WorldState world, TickContext ctx, GuardianStep step, Npc? suspect, Npc? agent, string result) =>
        ctx.LogEvent(WorldEventKind.GuardianActed, string.Create(CultureInfo.InvariantCulture, $"{suspect?.Id.Value ?? -1}|{agent?.Id.Value ?? -1}|{step}|{result}"), sourceSystem: Crossing.SourceSystem);

    private static void Remember(WorldState world, Npc owner, Npc? other, string what) =>
        world.AddNpcMemory(owner.Id, MemoryCategory.Episodic, what, 80, world.CurrentDate.TotalHours, other is null ? [] : [other.Id], PlayerGround.PoseOf(world, owner), LlmRules.Default.CanonicalMemoryImportanceThreshold);
}
