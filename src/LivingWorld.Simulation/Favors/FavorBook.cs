using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Favors;

/// <summary>#1444: os pedidos entre moradores. Quem precisa procura quem lhe é próximo, uma pessoa por dia; cada um aceita, regateia, recusa, dá uma desculpa ou promete e
/// falha pela mesma regra, e quem o jogador conduz responde por si. Outra pessoa (ou a vida) pode resolver antes. Cumprir ou não muda o laço, a fama e a vida dos dois.</summary>
internal static class FavorBook
{
    internal const string Accept = "accept", Haggle = "haggle", Refuse = "refuse", Excuse = "excuse", Quit = "quit", Claim = "claim";
    internal const string Kind = "favor", AskFor = "ask-favor";

    internal static FavorRules Rules => FavorLoader.Default;

    // ---------------- o dia ----------------

    internal static void Daily(WorldState world, TickContext ctx)
    {
        var rules = Rules;
        long now = ctx.CurrentTick;
        if (world.Favors is { Entries.Count: > 0 } old)
        {
            long quiet = (long)rules.QuietDays * world.Calendar.HoursPerDay;
            if (old.Entries.Exists(f => f.EndTick is { } end && now - end >= quiet)) world.FavorBook().Entries.RemoveAll(f => f.EndTick is { } end && now - end >= quiet);
            foreach (var favor in old.Entries.ToList()) if (favor.Open) Review(world, ctx, rules, favor);
        }
        foreach (var need in FavorNeeds.All(world, rules))
            if (need.From.ControllerId is null) Begin(world, ctx, rules, need); // quem o jogador conduz só pede se ele quiser
        if (world.Favors is null) return;
        foreach (var favor in world.Favors.Entries.ToList())
            if (favor.Open && world.FindNpc(new NpcId(favor.From)) is { ControllerId: null } from && !favor.Oaths.Exists(Waiting) && favor.Oaths.Count < rules.MaxAsked
                && Whom(world, rules, favor, from) is { } helper) Ask(world, ctx, rules, favor, from, helper);
    }

    /// <summary>Quem pediu está à espera desta resposta, desta promessa, ou acredita que já está feito.</summary>
    private static bool Waiting(FavorOath oath) => oath.State is OathState.Asked or OathState.Promised or OathState.Claimed;

    /// <summary>O pedido novo; nulo se o mesmo já está no livro (de pé ou recente).</summary>
    private static Favor? Begin(WorldState world, TickContext ctx, FavorRules rules, FavorNeed need)
    {
        if (world.Favors is { } known && known.Entries.Exists(f => f.From == need.From.Id.Value && f.Kind == need.Kind && f.Subject == need.Subject)) return null;
        var book = world.FavorBook();
        var favor = new Favor
        {
            Id = book.NextId++,
            Kind = need.Kind,
            From = need.From.Id.Value,
            Subject = need.Subject,
            Amount = need.Amount,
            AtTick = ctx.CurrentTick,
            UntilTick = ctx.CurrentTick + (long)rules.Find(need.Kind)!.Days * world.Calendar.HoursPerDay,
        };
        book.Entries.Add(favor);
        return favor;
    }

    /// <summary>A quem pedir: gente crescida ao alcance, fora da casa, a mais querida primeiro. Sem ninguém querido, o que se pede a qualquer um (<c>MinCare</c> 0: cuidado, comida,
    /// recado) vai ao vizinho mais perto, conhecido ou não. Nunca a quem é o motivo do pedido.</summary>
    private static Npc? Whom(WorldState world, FavorRules rules, Favor favor, Npc from)
    {
        double least = rules.Find(favor.Kind)!.MinCare, most = -1;
        Npc? best = null;
        foreach (var id in world.RelationshipTargetsOf(from.Id))
        {
            if (world.FindNpc(id) is not { } other || !CanAsk(world, favor, from, other)) continue;
            double care = PossessionWill.CareFor(world, from, other);
            if (care >= Math.Max(least, 1) && (care > most || care == most && other.Id.Value < best!.Id.Value)) (best, most) = (other, care);
        }
        if (best is not null || least > 0) return best;
        long nearest = long.MaxValue;
        foreach (var other in world.AliveNpcIndex.Alive)
        {
            long dx = other.CurrentLocation.X - from.CurrentLocation.X, dy = other.CurrentLocation.Y - from.CurrentLocation.Y, away = dx * dx + dy * dy;
            if (away <= nearest && (away < nearest || other.Id.Value < best!.Id.Value) && CanAsk(world, favor, from, other)) (best, nearest) = (other, away);
        }
        return best;
    }

    internal static bool CanAsk(WorldState world, Favor favor, Npc from, Npc other) =>
        other.IsAlive && !other.IsAway && other.Id != from.Id && other.City == from.City && !world.IsHeld(other.Id) && FavorNeeds.Grown(world, other)
        && (from.Household is null || other.Household != from.Household) && !(favor.Kind is FavorKinds.Fear or FavorKinds.Revenge && other.Id.Value == favor.Subject) && other.Id.Value != FavorDeeds.Partner(favor)
        && favor.Of(other.Id.Value) is null && Messages.Near(world, from.CurrentLocation, other.CurrentLocation);

    /// <summary>Pede. O morador responde na hora; quem o jogador conduz fica com o pedido em aberto.</summary>
    private static FavorOath Ask(WorldState world, TickContext ctx, FavorRules rules, Favor favor, Npc from, Npc helper)
    {
        world.FavorBook();
        var oath = new FavorOath { Npc = helper.Id.Value, AtTick = ctx.CurrentTick, Reward = Offered(world, rules, favor, from) };
        favor.Oaths.Add(oath);
        Log(ctx, WorldEventKind.FavorAsked, favor, helper.Id.Value, "");
        if (helper.ControllerId is null) Decide(world, ctx, rules, favor, oath, from, helper);
        else world.SlowRequested = true;
        return oath;
    }

    /// <summary>As moedas que quem pede pode prometer: uma parte do que tem, só no que se paga (<c>Pays</c>): visita e companhia não se compram, e quem precisa de moeda não tem o que dar.</summary>
    private static long Offered(WorldState world, FavorRules rules, Favor favor, Npc from) =>
        rules.Find(favor.Kind)!.Pays ? (long)(from.Wallet.Amount * rules.RewardShare) : 0;

    // ---------------- a resposta do morador ----------------

    private static void Decide(WorldState world, TickContext ctx, FavorRules rules, Favor favor, FavorOath oath, Npc from, Npc helper)
    {
        var rng = ctx.OneShot($"favor-{favor.Id}-{helper.Id.Value}");
        double will = Will(world, ctx, favor, oath, from, helper), roll = rng.NextDouble();
        bool able = FavorDeeds.Able(world, favor, helper);
        if (able && roll >= will && oath.Reward > 0) // pede mais antes de dizer não
        {
            Raise(world, rules, oath, from);
            will = Will(world, ctx, favor, oath, from, helper);
        }
        if (able && roll < will) Promise(world, ctx, rules, favor, oath);
        else if (able && rng.NextDouble() < rules.LieShare * (1 - helper.Personality.Conscientiousness / 100.0)) Settle(ctx, favor, oath, OathState.Excused);
        else Settle(ctx, favor, oath, OathState.Refused);
    }

    /// <summary>A vontade de ajudar (0 a 1): a de quem dá, pelo laço, pela gratidão, pela fama de quem pede e pelo que se oferece. Por vingança, só quem é dado à briga.</summary>
    private static double Will(WorldState world, TickContext ctx, Favor favor, FavorOath oath, Npc from, Npc helper)
    {
        double will = helper.Personality.Altruism / 100.0 * (0.4 + 0.6 * PossessionWill.CareFor(world, helper, from) / 100) * Fame.AidLeft(world, [from], ctx.CurrentTick)
            * (1 + world.NeedsRules.Psyche.ReciprocityGain * Cognition.PsycheMechanic.Gratitude(world, helper, [from], ctx.CurrentTick));
        if (favor.Kind == FavorKinds.Revenge) will *= Violence.Propensity(world, world.CrimeRules!.Violence, helper, ctx.CurrentTick) / 2;
        if (oath.Reward > 0) will += (1 - will) * Math.Min(0.5, oath.Reward / (2.0 * Math.Max(1, helper.Wallet.Amount)));
        return Math.Clamp(will, 0, 0.95);
    }

    /// <summary>Quem pede sobe a oferta até onde a carteira deixa. Uma vez só.</summary>
    private static bool Raise(WorldState world, FavorRules rules, FavorOath oath, Npc from)
    {
        oath.Haggled = true;
        long more = Math.Min((long)Math.Ceiling(Math.Max(1, oath.Reward) * rules.HaggleFactor), from.Wallet.Amount / 2);
        if (more <= oath.Reward) return false;
        oath.Reward = more;
        return true;
    }

    private static void Promise(WorldState world, TickContext ctx, FavorRules rules, Favor favor, FavorOath oath)
    {
        oath.ByTick = Math.Min(favor.UntilTick, ctx.CurrentTick + (long)rules.PromiseDays * world.Calendar.HoursPerDay);
        Settle(ctx, favor, oath, OathState.Promised);
    }

    private static void Settle(TickContext ctx, Favor favor, FavorOath oath, OathState state)
    {
        oath.State = state;
        Log(ctx, WorldEventKind.FavorAnswered, favor, oath.Npc, state is OathState.Excused ? nameof(OathState.Refused) : state.ToString()); // a desculpa passa por recusa: a mentira não se anuncia
    }

    // ---------------- o que foi feito e o que não foi ----------------

    private static void Review(WorldState world, TickContext ctx, FavorRules rules, Favor favor)
    {
        world.FavorBook();
        var rule = rules.Find(favor.Kind);
        var from = world.FindNpc(new NpcId(favor.From));
        if (rule is null || from is null || FavorNeeds.Amount(world, rule, from, favor.Subject) is not { } missing) { End(ctx, favor); return; }
        favor.Amount = missing;
        foreach (var oath in favor.Oaths.ToList())
        {
            if (!favor.Open) return;
            var helper = world.FindNpc(new NpcId(oath.Npc));
            if (helper is not { IsAlive: true, IsAway: false } || world.IsHeld(helper.Id)) { if (Waiting(oath)) oath.State = OathState.Freed; continue; }
            switch (oath.State)
            {
                case OathState.Asked when helper.ControllerId is null: // o jogador largou o corpo: a pessoa responde por si
                    Decide(world, ctx, rules, favor, oath, from, helper);
                    break;
                case OathState.Asked when ctx.CurrentTick - oath.AtTick >= world.Calendar.HoursPerDay * (long)rules.PromiseDays: // o silêncio vale a recusa
                    Settle(ctx, favor, oath, OathState.Refused);
                    break;
                case OathState.Promised when helper.ControllerId is null && ctx.OneShot($"favor-do-{favor.Id}-{helper.Id.Value}-{ctx.CurrentTick}").NextDouble() < 0.3 + 0.6 * helper.Personality.Conscientiousness / 100.0
                    && Fulfil(world, ctx, rules, favor, oath, from, helper) is null:
                    break;
                case OathState.Promised when ctx.CurrentTick >= oath.ByTick:
                    Betray(world, ctx, rules, favor, oath, from, helper, OathState.Broken);
                    break;
                case OathState.Claimed: // disse que fez, e a falta continua: quem pediu percebe
                    Betray(world, ctx, rules, favor, oath, from, helper, OathState.Caught);
                    break;
                case OathState.Excused when ctx.CurrentTick - oath.AtTick < 2L * world.Calendar.HoursPerDay && FavorDeeds.Able(world, favor, helper) && ctx.OneShot($"favor-seen-{favor.Id}-{helper.Id.Value}-{ctx.CurrentTick}").NextDouble() < rules.LieSeen:
                    Betray(world, ctx, rules, favor, oath, from, helper, OathState.Caught);
                    break;
            }
        }
        if (favor.Open && ctx.CurrentTick >= favor.UntilTick) End(ctx, favor);
    }

    /// <summary>Cumpre agora; devolve o que impede, ou nulo. Dar parte do que faltava também é ajuda: o pedido segue de pé pelo resto.</summary>
    internal static string? Fulfil(WorldState world, TickContext ctx, FavorRules rules, Favor favor, FavorOath oath, Npc from, Npc helper)
    {
        var rule = rules.Find(favor.Kind)!;
        if (FavorNeeds.Amount(world, rule, from, favor.Subject) is not { } missing) { End(ctx, favor); return "já não é preciso"; }
        world.FavorBook();
        if (FavorDeeds.Do(world, ctx, favor, helper, from, rule, missing) is { } no) return no;
        if (favor.Kind is FavorKinds.News or FavorKinds.Revenge) return null; // o próprio fato encerra (Told, Struck)
        if (favor.Kind == FavorKinds.Food && FavorNeeds.Amount(world, rule, from, favor.Subject) is { } left)
        {
            favor.Amount = left;
            MutualAidSystem.Thank(world, ctx, from, helper);
            if (helper.ControllerId is null) Settle(ctx, favor, oath, OathState.Kept);
            return null;
        }
        Kept(world, ctx, favor, oath, from, helper);
        return null;
    }

    private static void Kept(WorldState world, TickContext ctx, Favor favor, FavorOath oath, Npc from, Npc helper)
    {
        world.FavorBook();
        MutualAidSystem.Thank(world, ctx, from, helper);
        long reward = Math.Min(oath.Reward, from.Wallet.Amount);
        oath.Reward = reward;
        if (reward > 0 && from.TryDebitWallet(new Money(reward)).IsSuccess) helper.CreditWallet(new Money(reward));
        Settle(ctx, favor, oath, OathState.Kept);
        End(ctx, favor);
    }

    /// <summary>Prometeu e falhou, ou mentiu e apareceu: a confiança cai, fica a mágoa e a vila comenta. O que foi pago por uma mentira volta.</summary>
    private static void Betray(WorldState world, TickContext ctx, FavorRules rules, Favor favor, FavorOath oath, Npc from, Npc helper, OathState state)
    {
        var bond = world.GetOrCreateRelationship(new RelationshipKey(from.Id, helper.Id), ctx.CurrentTick);
        bond.ApplyEvent(RelationshipEventType.Betrayal, world.FamilyRules);
        bond.MarkContact(ctx.CurrentTick);
        Violence.AddGrudge(world, from.Id.Value, helper.Id.Value, "promessa", rules.BrokenGrudge, ctx.CurrentTick);
        Justice.Shame(world, helper.Id.Value, rules.BrokenInfamy, ctx.CurrentTick);
        long back = oath.State == OathState.Claimed ? Math.Min(oath.Reward, helper.Wallet.Amount) : 0;
        if (back > 0 && helper.TryDebitWallet(new Money(back)).IsSuccess) from.CreditWallet(new Money(back));
        Settle(ctx, favor, oath, state);
    }

    private static void End(TickContext ctx, Favor favor)
    {
        favor.EndTick = ctx.CurrentTick;
        foreach (var oath in favor.Oaths) if (Waiting(oath)) oath.State = OathState.Freed;
        long who = favor.Oaths.Find(o => o.State == OathState.Kept)?.Npc ?? -1;
        Log(ctx, WorldEventKind.FavorEnded, favor, who, who >= 0 ? "cumprido" : ctx.CurrentTick >= favor.UntilTick ? "prazo" : "resolvido");
    }

    /// <summary>Alguém deu a notícia que tinham pedido para dar (#144).</summary>
    internal static void Told(WorldState world, TickContext ctx, long dead, long teller) => Happened(world, ctx, FavorKinds.News, dead, teller);

    /// <summary>Alguém bateu em quem tinham pedido para bater.</summary>
    internal static void Struck(WorldState world, TickContext ctx, long aggressor, long victim) => Happened(world, ctx, FavorKinds.Revenge, victim, aggressor);

    private static void Happened(WorldState world, TickContext ctx, string kind, long subject, long doer)
    {
        if (world.Favors is not { Entries.Count: > 0 } book) return;
        for (int i = 0; i < book.Entries.Count; i++)
            if (book.Entries[i] is { Open: true } favor && favor.Kind == kind && favor.Subject == subject && favor.Of(doer) is { State: OathState.Promised or OathState.Claimed } oath
                && world.FindNpc(new NpcId(favor.From)) is { IsAlive: true } from && world.FindNpc(new NpcId(doer)) is { } helper) Kept(world, ctx, favor, oath, from, helper);
    }

    private static void Log(TickContext ctx, WorldEventKind kind, Favor favor, long helper, string how) => ctx.LogEvent(kind,
        string.Create(CultureInfo.InvariantCulture, $"{(kind == WorldEventKind.FavorAnswered ? helper : favor.From)}|{(kind == WorldEventKind.FavorAnswered ? favor.From : helper)}|{favor.Kind}|{favor.Id}{(how == "" ? "" : "|" + how)}"),
        sourceSystem: FavorSystem.SystemName);

    // ---------------- quem o jogador conduz ----------------

    /// <summary>A resposta do jogador, de onde ele estiver.</summary>
    internal static Result<string> Answer(WorldState world, TickContext ctx, Npc npc, long id, string verb)
    {
        var rules = Rules;
        if (world.Favors?.Entries.Find(f => f.Id == id) is not { Open: true } favor || favor.Of(npc.Id.Value) is not { } oath || world.FindNpc(new NpcId(favor.From)) is not { IsAlive: true } from
            || !Choices(rules, favor, oath).Contains(verb)) return Result<string>.Fail($"{PlayerCommands.Conflict} este pedido já não está de pé");
        world.FavorBook();
        string who = PossessorLore.NameFor(world, npc, from);
        switch (verb)
        {
            case Accept:
                Promise(world, ctx, rules, favor, oath);
                return Result<string>.Ok($"Você prometeu ajudar {who}.");
            case Haggle:
                return Result<string>.Ok(Raise(world, rules, oath, from) ? $"{who} agora oferece {oath.Reward} moedas." : $"{who} não tem mais o que oferecer.");
            case Refuse:
                Settle(ctx, favor, oath, OathState.Refused);
                return Result<string>.Ok("Você recusou.");
            case Excuse:
                Settle(ctx, favor, oath, OathState.Excused);
                return Result<string>.Ok($"Você disse a {who} que não pode.");
            case Quit: // avisar é melhor que sumir: não é promessa quebrada, e quem pediu procura outra pessoa
                Settle(ctx, favor, oath, OathState.Refused);
                return Result<string>.Ok($"Você avisou {who} que não vai mais fazer.");
            default:
                Settle(ctx, favor, oath, OathState.Claimed);
                long paid = Math.Min(oath.Reward, from.Wallet.Amount);
                oath.Reward = paid;
                if (paid > 0 && from.TryDebitWallet(new Money(paid)).IsSuccess) npc.CreditWallet(new Money(paid));
                return Result<string>.Ok($"{who} acreditou em você.");
        }
    }

    internal static IReadOnlyList<string> Choices(FavorRules rules, Favor favor, FavorOath oath) => !favor.Open ? [] : oath.State switch
    {
        OathState.Asked => !rules.Find(favor.Kind)!.Pays || oath.Haggled ? [Accept, Refuse, Excuse] : [Accept, Haggle, Refuse, Excuse],
        OathState.Promised => rules.Find(favor.Kind)!.CanClaim ? [Quit, Claim] : [Quit],
        _ => [],
    };

    /// <summary>O pedido que dá para cumprir com <paramref name="other"/> ao lado.</summary>
    internal static IEnumerable<(Favor Favor, FavorKindRule Rule)> Here(WorldState world, Npc npc, Npc other)
    {
        foreach (var favor in world.Favors?.Entries ?? [])
            if (favor.Open && favor.Of(npc.Id.Value) is { State: OathState.Promised } && FavorDeeds.Partner(favor) == other.Id.Value && Rules.Find(favor.Kind) is { Act: not "" } rule) yield return (favor, rule);
    }

    internal static Result<string> Act(WorldState world, TickContext ctx, Npc npc, Npc other, long id)
    {
        if (Here(world, npc, other).FirstOrDefault(h => h.Favor.Id == id).Favor is not { } favor || world.FindNpc(new NpcId(favor.From)) is not { } from)
            return Result<string>.Fail($"{PlayerCommands.Conflict} este pedido já não está de pé");
        var oath = favor.Of(npc.Id.Value)!;
        if (Fulfil(world, ctx, Rules, favor, oath, from, npc) is { } no) return Result<string>.Fail($"{PlayerCommands.Conflict} {no}");
        return Result<string>.Ok(favor.Open ? $"Você ajudou, mas ainda faltam {favor.Amount} porções." : $"Você cumpriu o que prometeu a {PossessorLore.NameFor(world, npc, from)}{(oath.Reward > 0 ? $" e recebeu {oath.Reward} moedas" : "")}.");
    }

    /// <summary>O que o jogador pode pedir a <paramref name="other"/>: só o que lhe falta de verdade, e uma vez a cada pessoa.</summary>
    internal static List<FavorNeed> CouldAsk(WorldState world, Npc npc, Npc other)
    {
        if (!FavorNeeds.Grown(world, npc) || !FavorNeeds.Grown(world, other)) return [];
        var needs = FavorNeeds.All(world, Rules, npc);
        needs.RemoveAll(n => !CanAsk(world, world.Favors?.Entries.Find(f => f.From == npc.Id.Value && f.Kind == n.Kind && f.Subject == n.Subject)
            ?? new Favor { Kind = n.Kind, From = npc.Id.Value, Subject = n.Subject, Amount = n.Amount }, npc, other));
        return needs;
    }

    internal static Result<string> PlayerAsks(WorldState world, TickContext ctx, Npc npc, Npc other, string kind)
    {
        var need = CouldAsk(world, npc, other).Find(n => n.Kind == kind);
        if (need.From is null) return Result<string>.Fail($"{PlayerCommands.Conflict} isto não cabe agora");
        var favor = world.Favors?.Entries.Find(f => f.From == npc.Id.Value && f.Kind == kind && f.Subject == need.Subject) ?? Begin(world, ctx, Rules, need)!;
        if (!favor.Open) return Result<string>.Fail($"{PlayerCommands.Conflict} você já pediu isto há pouco");
        var oath = Ask(world, ctx, Rules, favor, npc, other);
        string who = PossessorLore.NameFor(world, npc, other);
        return Result<string>.Ok(oath.State == OathState.Promised ? $"done|{who} prometeu ajudar{(oath.Reward > 0 ? $" por {oath.Reward} moedas" : "")}." : $"refused|{who} disse que não pode.");
    }
}

/// <summary>#1444: uma vez por dia, na hora do dado, os pedidos andam. Fora dela não faz nada.</summary>
[LivingCapability("FAVORS", Events = [WorldEventKind.FavorAsked, WorldEventKind.FavorAnswered, WorldEventKind.FavorEnded], Consumers = ["timeline.knowledge"])]
public sealed class FavorSystem : ISimulationSystem
{
    public const string SystemName = "favors";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Hourly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (ctx.CurrentTick % world.Calendar.HoursPerDay == FavorBook.Rules.AskHour % world.Calendar.HoursPerDay) FavorBook.Daily(world, ctx);
    }
}
