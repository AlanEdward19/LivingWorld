using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>Uma proposta como o cliente a lê: quem propõe está no texto; <c>Deadline</c> diz quanto falta e que sem resposta vale a recusa.</summary>
public sealed record LifeOfferView(long Id, string Kind, string Text, string Change, string Deadline, long UntilMs, bool Later);

/// <summary>#955: o que a vida propõe a quem um jogador conduz. Onde o morador decidiria (casar, mudar, emprestar, acolher), o motor pergunta: cada proposta
/// aparece uma vez, com quem propõe, o que muda e até quando; sem resposta no prazo, vale a recusa. O sim passa pela mesma regra do morador
/// (<see cref="LifeOfferActs"/>): se ela já não vale, a resposta diz por quê e nada muda. Quem ninguém conduz nunca chega aqui.</summary>
public static class LifeOffers
{
    public const string Kind = "proposal";
    public const string AcceptVerb = "accept", DeclineVerb = "decline", LaterVerb = "later";

    internal static LifeOfferRules RulesOf(WorldState world) => world.Players.Offers ?? LifeOfferRules.Default;

    private static string KeyOf(string kind, long? from, long subject) => string.Create(CultureInfo.InvariantCulture, $"{kind}|{from ?? 0}|{subject}");

    /// <summary>Faz a proposta a <paramref name="to"/>, se a mesma não está aberta nem foi recusada há pouco. Só para quem um jogador conduz.</summary>
    internal static void Propose(WorldState world, string kind, Npc to, Npc? from, string text, string change, long amount = 0, long subject = 0,
        string? place = null, int months = 0, bool urgent = false, long? untilTick = null)
    {
        if (to.ControllerId is null || !to.IsAlive) return;
        string key = KeyOf(kind, from?.Id.Value, subject);
        long now = world.CurrentDate.TotalHours;
        if (world.LifeOffers is { } known
            && (known.Open.Exists(o => o.To == to.Id.Value && KeyOf(o.Kind, o.From, o.Subject) == key)
                || known.Answers.Exists(a => a.Npc == to.Id.Value && a.Key == key && now < a.UntilTick))) return;
        var rules = RulesOf(world);
        var book = world.LifeOfferBook();
        long until = untilTick ?? now + (long)(urgent ? rules.UrgentDays : rules.AnswerDays) * world.Calendar.HoursPerDay;
        book.Open.Add(new LifeOffer(book.NextId++, kind, to.Id.Value, text, change, now, until)
        {
            From = from?.Id.Value,
            Subject = subject,
            Place = place,
            Amount = amount,
            Months = months,
        });
    }

    /// <summary>A recusa (ou o silêncio) ainda vale para (tipo, quem propôs, assunto). Vale também depois que o jogador larga o corpo: a vida não decide na semana
    /// seguinte o contrário do que ele respondeu.</summary>
    internal static bool Declined(WorldState world, Npc npc, string kind, long? from = null, long subject = 0)
    {
        if (world.LifeOffers is not { Answers.Count: > 0 } book) return false;
        string key = KeyOf(kind, from, subject);
        long now = world.CurrentDate.TotalHours;
        return book.Answers.Exists(a => !a.Yes && a.Npc == npc.Id.Value && a.Key == key && now < a.UntilTick);
    }

    /// <summary>O sim que ainda vale para (tipo, quem propôs, assunto); nulo se não há.</summary>
    internal static LifeAnswer? Agreed(WorldState world, Npc npc, string kind, long? from = null, long subject = 0)
    {
        if (world.LifeOffers is not { } book) return null;
        string key = KeyOf(kind, from, subject);
        long now = world.CurrentDate.TotalHours;
        return book.Answers.Find(a => a.Yes && a.Npc == npc.Id.Value && a.Key == key && now < a.UntilTick);
    }

    internal static void Agree(WorldState world, Npc npc, string kind, long? from, long subject, long amount, long untilTick) =>
        Remember(world, npc.Id.Value, KeyOf(kind, from, subject), yes: true, amount, untilTick);

    /// <summary>O sim foi usado: não vale outra vez.</summary>
    internal static void Spend(WorldState world, LifeAnswer answer) => world.LifeOfferBook().Answers.Remove(answer);

    private static void Remember(WorldState world, long npc, string key, bool yes, long amount, long untilTick)
    {
        var book = world.LifeOfferBook();
        book.Answers.RemoveAll(a => a.Npc == npc && a.Key == key);
        if (untilTick > world.CurrentDate.TotalHours) book.Answers.Add(new LifeAnswer(npc, key, yes, amount, untilTick));
    }

    /// <summary>O prazo de uma proposta de pé mudou: quem propôs espera mais, ou menos.</summary>
    internal static void Until(WorldState world, LifeOffer offer, long untilTick)
    {
        if (offer.UntilTick == untilTick) return;
        var book = world.LifeOfferBook();
        book.Open[book.Open.FindIndex(o => o.Id == offer.Id)] = offer with { UntilTick = untilTick };
    }

    /// <summary>Quem propôs desistiu de esperar: a proposta cai como sem resposta, e o que vinha com ela já foi resolvido por quem desistiu.</summary>
    internal static void Lapse(WorldState world, TickContext ctx, LifeOffer offer)
    {
        world.LifeOfferBook().Open.RemoveAll(o => o.Id == offer.Id);
        Log(ctx, WorldEventKind.LifeProposalAnswered, offer, "sem-resposta");
    }

    internal static LifeOffer? OpenOf(WorldState world, Npc npc, string kind, long? from = null) =>
        world.LifeOffers?.Open.Find(o => o.To == npc.Id.Value && o.Kind == kind && (from is null || o.From == from));

    /// <summary>As propostas abertas para <paramref name="npc"/>: primeiro as que ele ainda não adiou, depois a que vence antes.</summary>
    public static IReadOnlyList<LifeOfferView> For(WorldState world, Npc npc)
    {
        if (world.LifeOffers is not { Open.Count: > 0 } book) return [];
        return book.Open.Where(o => o.To == npc.Id.Value).OrderBy(o => o.Later).ThenBy(o => o.UntilTick).ThenBy(o => o.Id)
            .Select(o => new LifeOfferView(o.Id, o.Kind, Named(world, npc, o, o.Text), Named(world, npc, o, o.Change), Deadline(world, o),
                o.UntilTick * WorldMillis.PerHour, o.Later)).ToList();
    }

    private static string Named(WorldState world, Npc npc, LifeOffer offer, string text) =>
        text.Replace("{who}", offer.From is { } id && world.FindNpc(new NpcId(id)) is { } who ? PossessorLore.NameFor(world, npc, who) : "alguém", StringComparison.Ordinal);

    private static string Deadline(WorldState world, LifeOffer offer)
    {
        long hours = Math.Max(0, offer.UntilTick - world.CurrentDate.TotalHours), days = hours / world.Calendar.HoursPerDay;
        string left = days >= 1 ? (days == 1 ? "Falta 1 dia" : $"Faltam {days} dias") : hours == 1 ? "Falta 1 hora" : $"Faltam {hours} horas";
        return $"{left}. Sem resposta até lá, vale a recusa.";
    }

    /// <summary>A resposta do jogador. O erro diz por que o sim não vale agora; a proposta segue aberta.</summary>
    internal static Result<string> Answer(WorldState world, TickContext ctx, Npc npc, long id, string verb)
    {
        if (world.LifeOffers?.Open.Find(o => o.Id == id && o.To == npc.Id.Value) is not { } offer)
            return Result<string>.Fail($"{PlayerCommands.Conflict} esta proposta já não está de pé");
        switch (verb)
        {
            case LaterVerb:
                var book = world.LifeOfferBook();
                book.Open[book.Open.IndexOf(offer)] = offer with { Later = true };
                return Result<string>.Ok(Deadline(world, offer));
            case DeclineVerb:
                Refuse(world, ctx, npc, offer, "recusou");
                return Result<string>.Ok("Você recusou.");
            case AcceptVerb:
                if (LifeOfferActs.Accept(world, ctx, npc, offer) is { } no)
                    return Result<string>.Fail(no.StartsWith(PlayerCommands.Refused, StringComparison.Ordinal) ? no : $"{PlayerCommands.Conflict} {no}");
                world.LifeOfferBook().Open.RemoveAll(o => o.Id == id);
                Log(ctx, WorldEventKind.LifeProposalAnswered, offer, "aceitou");
                return Result<string>.Ok(LifeOfferActs.Accepted(world, offer));
            default:
                return Result<string>.Fail($"{PlayerCommands.Conflict} interact: {Kind} {verb} indisponível");
        }
    }

    private static void Refuse(WorldState world, TickContext ctx, Npc npc, LifeOffer offer, string how)
    {
        world.LifeOfferBook().Open.RemoveAll(o => o.Id == offer.Id);
        Remember(world, npc.Id.Value, KeyOf(offer.Kind, offer.From, offer.Subject), yes: false, 0,
            ctx.CurrentTick + (long)RulesOf(world).QuietDays * world.Calendar.HoursPerDay);
        LifeOfferActs.Declined(world, ctx, npc, offer);
        Log(ctx, WorldEventKind.LifeProposalAnswered, offer, how);
    }

    private static void Log(TickContext ctx, WorldEventKind kind, LifeOffer offer, string what) => ctx.LogEvent(kind,
        string.Create(CultureInfo.InvariantCulture, $"{offer.To}|{offer.Kind}|{offer.From ?? 0}|{what}"), sourceSystem: LifeOfferSystem.SystemName);

    /// <summary>#691: <paramref name="npc"/> deixou este universo. O que lhe propuseram, o que ele propôs e o sim que ainda valia entre os dois acabam aqui, sem resposta: ninguém
    /// casa, muda ou empresta à distância, e a dívida segue de pé. Só a gravidez que esperava o casamento tem o fim que a recusa lhe daria.</summary>
    internal static void Left(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.LifeOffers is not { } seen) return;
        long id = npc.Id.Value;
        string proposer = string.Create(CultureInfo.InvariantCulture, $"|{id}|");
        foreach (var offer in seen.Open.Where(o => o.To == id || o.From == id).ToList())
        {
            world.LifeOfferBook().Open.RemoveAll(o => o.Id == offer.Id);
            if (world.FindNpc(new NpcId(offer.To)) is { } to) LifeOfferActs.Released(world, ctx, to, offer);
            Log(ctx, WorldEventKind.LifeProposalAnswered, offer, "partiu");
        }
        if (seen.Answers.Exists(Bound)) world.LifeOfferBook().Answers.RemoveAll(Bound);

        bool Bound(LifeAnswer a) => a.Npc == id || a.Key.Contains(proposer, StringComparison.Ordinal);
    }

    /// <summary>A hora das propostas: avisa as novas (e pede o tempo a 1×), vence as que passaram do prazo e solta as de quem o jogador largou (a vida volta a decidir por ele).</summary>
    internal static void Hour(WorldState world, TickContext ctx)
    {
        if (world.LifeOffers is not { } seen) return;
        long now = ctx.CurrentTick;
        foreach (var offer in seen.Open.ToList())
        {
            var npc = world.FindNpc(new NpcId(offer.To));
            if (npc is not { IsAlive: true, ControllerId: not null })
            {
                world.LifeOfferBook().Open.RemoveAll(o => o.Id == offer.Id);
                if (npc is { IsAlive: true }) LifeOfferActs.Released(world, ctx, npc, offer);
            }
            else if (now >= offer.UntilTick) Refuse(world, ctx, npc, offer, "sem-resposta");
            else if (!offer.Told)
            {
                var book = world.LifeOfferBook();
                book.Open[book.Open.FindIndex(o => o.Id == offer.Id)] = offer with { Told = true };
                Log(ctx, WorldEventKind.LifeProposalMade, offer, offer.Amount.ToString(CultureInfo.InvariantCulture));
                world.SlowRequested = true;
            }
        }
        if (seen.Answers.Exists(a => now >= a.UntilTick)) world.LifeOfferBook().Answers.RemoveAll(a => now >= a.UntilTick);
    }
}

/// <summary>#955: o prazo e o aviso das propostas, de hora em hora. Sem jogador não há livro e nada roda.</summary>
[LivingCapability("LIFE_OFFERS", Events = [WorldEventKind.LifeProposalMade, WorldEventKind.LifeProposalAnswered], Consumers = ["timeline.knowledge"])]
public sealed class LifeOfferSystem : ISimulationSystem
{
    public const string SystemName = "life-offers";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Hourly;

    public void Tick(WorldState world, TickContext ctx) => LifeOffers.Hour(world, ctx);
}
