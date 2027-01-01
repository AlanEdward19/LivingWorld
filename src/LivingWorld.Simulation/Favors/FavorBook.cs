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
    internal const string Kind = "favor", AskFor = "ask-favor", Paying = "pay-";

    internal static FavorRules Rules => FavorLoader.Default;

    // ---------------- o dia ----------------

    // as listas da volta do dia, reaproveitadas: a 1.000 pessoas eram mais da metade do que os pedidos alocavam
    [ThreadStatic] private static List<FavorNeed>? _needs;
    [ThreadStatic] private static HashSet<(long, string, long)>? _known;

    internal static void Daily(WorldState world, TickContext ctx)
    {
        var rules = Rules;
        long now = ctx.CurrentTick;
        if (world.Favors is { Entries.Count: > 0 } old)
        {
            long quiet = (long)rules.QuietDays * world.Calendar.HoursPerDay;
            if (old.Entries.Exists(f => f.EndTick is { } end && now - end >= quiet)) world.FavorBook().Entries.RemoveAll(f => f.EndTick is { } end && now - end >= quiet);
            for (int i = 0; i < old.Entries.Count; i++) if (old.Entries[i] is { Open: true } favor) Review(world, ctx, rules, favor);
        }
        var needs = FavorNeeds.All(world, rules, into: _needs ??= []);
        if (needs.Count > 0)
        {
            var known = _known ??= [];
            known.Clear();
            if (world.Favors is { } asked) foreach (var favor in asked.Entries) if (Rests(world, rules, favor)) known.Add((favor.From, favor.Kind, favor.Subject));
            foreach (var need in needs)
                if (need.From.ControllerId is null && known.Add((need.From.Id.Value, need.Kind, need.Subject))) Begin(world, ctx, rules, need); // quem o jogador conduz só pede se ele quiser
            needs.Clear(); // não segura as pessoas de um mundo que acabou
        }
        if (world.Favors is null) return;
        for (int i = 0; i < world.Favors.Entries.Count; i++)
            if (world.Favors.Entries[i] is { Open: true } favor && world.FindNpc(new NpcId(favor.From)) is { ControllerId: null } from && !Awaits(favor) && favor.Oaths.Count < rules.MaxAsked
                && Whom(world, rules, favor, from) is { } helper) Ask(world, ctx, rules, favor, from, helper, pays: true);
    }

    /// <summary>Quem pediu está à espera desta resposta, desta promessa, ou acredita que já está feito.</summary>
    private static bool Waiting(FavorOath oath) => oath.State is OathState.Asked or OathState.Promised or OathState.Claimed;

    private static bool Awaits(Favor favor)
    {
        foreach (var oath in favor.Oaths) if (Waiting(oath)) return true;
        return false;
    }

    /// <summary>De pé, ou acabou há pouco: por enquanto não se pede a mesma coisa outra vez.</summary>
    private static bool Rests(WorldState world, FavorRules rules, Favor favor) =>
        favor.EndTick is not { } end || world.CurrentDate.TotalHours - end < (long)rules.RetryDays * world.Calendar.HoursPerDay;

    /// <summary>O último pedido desta mesma necessidade.</summary>
    internal static Favor? Latest(WorldState world, FavorNeed need) =>
        world.Favors?.Entries.FindLast(f => f.From == need.From.Id.Value && f.Kind == need.Kind && f.Subject == need.Subject);

    internal static bool AskedLately(WorldState world, FavorNeed need) => Latest(world, need) is { } last && Rests(world, Rules, last);

    private static Favor Begin(WorldState world, TickContext ctx, FavorRules rules, FavorNeed need)
    {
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
        var (index, at) = (world.AliveNpcIndex, from.CurrentLocation);
        void Look(Npc other)
        {
            long dx = other.CurrentLocation.X - at.X, dy = other.CurrentLocation.Y - at.Y, away = dx * dx + dy * dy;
            if (away <= nearest && (away < nearest || other.Id.Value < best!.Id.Value) && CanAsk(world, favor, from, other)) (best, nearest) = (other, away);
        }
        if (Messages.ContactCells(world) is not { } reach) foreach (var other in index.Alive) Look(other);
        else // só os blocos ao alcance da voz, não a cidade toda
            for (int by = AliveNpcIndex.BlockOf(at.Y - reach); by <= AliveNpcIndex.BlockOf(at.Y + reach); by++)
                for (int bx = AliveNpcIndex.BlockOf(at.X - reach); bx <= AliveNpcIndex.BlockOf(at.X + reach); bx++)
                    foreach (var cell in index.OccupiedInBlock(bx, by)) foreach (var other in cell.Bucket) Look(other);
        return best;
    }

    internal static bool CanAsk(WorldState world, Favor favor, Npc from, Npc other) =>
        other.IsAlive && !other.IsAway && other.Id != from.Id && other.City == from.City && !world.IsHeld(other.Id) && FavorNeeds.Grown(world, other) && FavorNeeds.Fits(world, favor, other)
        && (from.Household is null || other.Household != from.Household) && !(favor.Kind is FavorKinds.Fear or FavorKinds.Revenge && other.Id.Value == favor.Subject) && other.Id.Value != FavorDeeds.Partner(favor)
        && !(favor.Kind is FavorKinds.News or FavorKinds.Loss && Unheard(world, favor.Subject, other)) // quem também espera a notícia não a recebe por um pedido
        && favor.Of(other.Id.Value) is null && Messages.Near(world, from.CurrentLocation, other.CurrentLocation);

    /// <summary>Morreu, e <paramref name="npc"/> ainda não sabe (#144).</summary>
    internal static bool Unheard(WorldState world, long dead, Npc npc) => world.DeathNews?.Of(dead)?.Waiting.Exists(w => w.Id == npc.Id.Value) == true;

    /// <summary>Pede. O morador responde na hora; quem o jogador conduz fica com o pedido em aberto.</summary>
    private static FavorOath Ask(WorldState world, TickContext ctx, FavorRules rules, Favor favor, Npc from, Npc helper, bool pays)
    {
        world.FavorBook();
        var oath = new FavorOath { Npc = helper.Id.Value, AtTick = ctx.CurrentTick, Reward = pays ? Offered(rules, favor.Kind, from) : 0 };
        favor.Oaths.Add(oath);
        Log(ctx, WorldEventKind.FavorAsked, favor, helper.Id.Value, "");
        if (helper.ControllerId is null) Decide(world, ctx, rules, favor, oath, from, helper);
        else world.SlowRequested = true;
        return oath;
    }

    /// <summary>As moedas que quem pede pode prometer: uma parte do que tem, só no que se paga (<c>Pays</c>): visita e companhia não se compram, e quem precisa de moeda não tem o que dar.</summary>
    internal static long Offered(FavorRules rules, string kind, Npc from) =>
        rules.Find(kind)!.Pays ? (long)(from.Wallet.Amount * rules.RewardShare) : 0;

    // ---------------- a resposta do morador ----------------

    private static void Decide(WorldState world, TickContext ctx, FavorRules rules, Favor favor, FavorOath oath, Npc from, Npc helper)
    {
        var rng = ctx.OneShot($"favor-{favor.Id}-{helper.Id.Value}");
        double will = Will(world, ctx, rules, favor, oath, from, helper), roll = rng.NextDouble();
        bool able = FavorDeeds.Able(world, rules, favor, helper);
        if (able && roll >= will && oath.Reward > 0 && from.ControllerId is null) // pede mais antes de dizer não; a carteira de quem o jogador conduz, só ele abre
        {
            Raise(world, rules, oath, from);
            will = Will(world, ctx, rules, favor, oath, from, helper);
        }
        if (able && roll < will) Promise(world, ctx, rules, favor, oath);
        else if (able && rng.NextDouble() < rules.LieShare * (1 - helper.Personality.Conscientiousness / 100.0)) Dodge(world, ctx, rules, favor, oath);
        else Settle(ctx, favor, oath, OathState.Refused);
    }

    /// <summary>A vontade de ajudar (0 a 1): a de quem dá, pelo laço, pela gratidão, pela fama de quem pede e pelo que se oferece. Por vingança, só quem é dado à briga.</summary>
    internal static double Will(WorldState world, TickContext ctx, FavorRules rules, Favor favor, FavorOath oath, Npc from, Npc helper)
    {
        double will = helper.Personality.Altruism / 100.0 * (rules.WillFloor + (1 - rules.WillFloor) * PossessionWill.CareFor(world, helper, from) / 100) * Fame.AidLeft(world, [from], ctx.CurrentTick)
            * (1 + world.NeedsRules.Psyche.ReciprocityGain * Cognition.PsycheMechanic.Gratitude(world, helper, [from], ctx.CurrentTick));
        // quem já ajudou e nada recebeu de volta se cansa: a lembrança de quem pede (a ajuda desta pessoa, e um pouco a de qualquer um) menos o que ela já devolveu
        will *= 1 - rules.Weary * Math.Max(0, Cognition.PsycheMechanic.Gratitude(world, from, [helper], ctx.CurrentTick) - Cognition.PsycheMechanic.Gratitude(world, helper, [from], ctx.CurrentTick));
        if (favor.Kind == FavorKinds.Revenge) will *= Violence.Propensity(world, world.CrimeRules!.Violence, helper, ctx.CurrentTick) * rules.FightShare;
        if (oath.Reward > 0) will += (1 - will) * rules.RewardPull * Math.Min(1, oath.Reward / (double)Math.Max(1, helper.Wallet.Amount));
        return Math.Clamp(will, 0, rules.WillCap);
    }

    /// <summary>Quem pede sobe a oferta até onde a carteira deixa. Uma vez só.</summary>
    private static bool Raise(WorldState world, FavorRules rules, FavorOath oath, Npc from)
    {
        oath.Haggled = true;
        long more = Math.Min((long)Math.Ceiling(Math.Max(1, oath.Reward) * rules.HaggleFactor), (long)(from.Wallet.Amount * rules.HaggleCap));
        if (more <= oath.Reward) return false;
        oath.Reward = more;
        return true;
    }

    private static void Promise(WorldState world, TickContext ctx, FavorRules rules, Favor favor, FavorOath oath)
    {
        oath.ByTick = Math.Min(favor.UntilTick, ctx.CurrentTick + (long)rules.PromiseDays * world.Calendar.HoursPerDay);
        Settle(ctx, favor, oath, OathState.Promised);
    }

    /// <summary>A desculpa falsa: por uns dias, quem pediu ainda pode descobrir que dava.</summary>
    private static void Dodge(WorldState world, TickContext ctx, FavorRules rules, Favor favor, FavorOath oath)
    {
        oath.ByTick = ctx.CurrentTick + (long)rules.ExcuseDays * world.Calendar.HoursPerDay;
        Settle(ctx, favor, oath, OathState.Excused);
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
            if (helper is not { IsAlive: true } || !FavorNeeds.Fits(world, favor, helper) || oath.State != OathState.Claimed && (helper.IsAway || world.IsHeld(helper.Id)))
            { // ir embora ou preso não esconde a mentira
                if (Waiting(oath)) oath.State = OathState.Freed;
                continue;
            }
            switch (oath.State)
            {
                case OathState.Asked when helper.ControllerId is null: // o jogador largou o corpo: a pessoa responde por si
                    Decide(world, ctx, rules, favor, oath, from, helper);
                    break;
                case OathState.Asked when ctx.CurrentTick - oath.AtTick >= world.Calendar.HoursPerDay * (long)rules.PromiseDays: // o silêncio vale a recusa
                    Settle(ctx, favor, oath, OathState.Refused);
                    break;
                case OathState.Promised when helper.ControllerId is null && ctx.OneShot($"favor-do-{favor.Id}-{helper.Id.Value}-{ctx.CurrentTick}").NextDouble() < rules.DoChance + rules.DoDuty * helper.Personality.Conscientiousness / 100.0
                    && Fulfil(world, ctx, rules, favor, oath, from, helper) is null:
                    break;
                case OathState.Promised when ctx.CurrentTick >= oath.ByTick:
                    Betray(world, ctx, rules, favor, oath, from, helper, OathState.Broken);
                    break;
                case OathState.Claimed: // disse que fez, e a falta continua: quem pediu percebe
                    Betray(world, ctx, rules, favor, oath, from, helper, OathState.Caught);
                    break;
                case OathState.Excused when ctx.CurrentTick <= oath.ByTick && FavorDeeds.Able(world, rules, favor, helper) && ctx.OneShot($"favor-seen-{favor.Id}-{helper.Id.Value}-{ctx.CurrentTick}").NextDouble() < rules.LieSeen:
                    Betray(world, ctx, rules, favor, oath, from, helper, OathState.Caught);
                    break;
            }
        }
        if (favor.Open && ctx.CurrentTick >= favor.UntilTick) End(ctx, favor);
    }

    /// <summary>Cumpre agora; devolve o que impede, ou nulo. Dar tudo o que se pode é cumprir, mesmo que não baste: o pedido segue de pé pelo resto, com outra pessoa.</summary>
    internal static string? Fulfil(WorldState world, TickContext ctx, FavorRules rules, Favor favor, FavorOath oath, Npc from, Npc helper)
    {
        var rule = rules.Find(favor.Kind)!;
        if (FavorNeeds.Amount(world, rule, from, favor.Subject) is not { } missing) { End(ctx, favor); return "já não é preciso"; }
        world.FavorBook();
        if (favor.Kind == FavorKinds.News && missing != favor.Amount)
        {
            favor.Amount = missing;
            return "essa pessoa já sabe; falta contar a outra";
        }
        if (helper.ControllerId is null && (world.FindNpc(new NpcId(FavorDeeds.Partner(favor))) is not { } partner || !Messages.Near(world, partner.CurrentLocation, helper.CurrentLocation))) return "a pessoa não está por perto";
        if (FavorDeeds.Do(world, ctx, rules, favor, helper, from, rule, missing) is { } no) return no;
        if (favor.Kind is FavorKinds.News or FavorKinds.Revenge) return null; // o próprio fato encerra (Told, Struck)
        if (favor.Kind == FavorKinds.Food && FavorNeeds.Amount(world, rule, from, favor.Subject) is { } left)
        {
            favor.Amount = left;
            MutualAidSystem.Thank(world, ctx, from, helper);
            Settle(ctx, favor, oath, OathState.Kept);
            return null;
        }
        Kept(world, ctx, favor, oath, from, helper);
        return null;
    }

    private static void Kept(WorldState world, TickContext ctx, Favor favor, FavorOath oath, Npc from, Npc helper)
    {
        world.FavorBook();
        MutualAidSystem.Thank(world, ctx, from, helper);
        long reward = oath.State == OathState.Claimed ? 0 : Math.Min(oath.Reward, from.Wallet.Amount); // quem disse que fez já recebeu
        if (oath.State != OathState.Claimed) oath.Reward = reward;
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
                && world.FindNpc(new NpcId(favor.From)) is { IsAlive: true } from && world.FindNpc(new NpcId(doer)) is { } helper && FavorNeeds.Fits(world, favor, helper)) Kept(world, ctx, favor, oath, from, helper);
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
            || !Choices(world, rules, favor, oath).Contains(verb) || verb == Claim && world.IsHeld(npc.Id)) return Result<string>.Fail($"{PlayerCommands.Conflict} este pedido já não está de pé");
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
                Dodge(world, ctx, rules, favor, oath);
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

    /// <summary>O que dá para responder. A carteira de quem outro jogador conduz só ele abre: a ela não se pede mais.</summary>
    internal static IReadOnlyList<string> Choices(WorldState world, FavorRules rules, Favor favor, FavorOath oath) =>
        !favor.Open || world.FindNpc(new NpcId(oath.Npc)) is not { } helper || !FavorNeeds.Fits(world, favor, helper) ? [] : oath.State switch
        {
            OathState.Asked => !rules.Find(favor.Kind)!.Pays || oath.Haggled || world.FindNpc(new NpcId(favor.From)) is { ControllerId: not null } ? [Accept, Refuse, Excuse] : [Accept, Haggle, Refuse, Excuse],
            OathState.Promised => rules.Find(favor.Kind)!.CanClaim ? [Quit, Claim] : [Quit],
            _ => [],
        };

    /// <summary>O pedido que dá para cumprir com <paramref name="other"/> ao lado.</summary>
    internal static IEnumerable<(Favor Favor, FavorKindRule Rule)> Here(WorldState world, Npc npc, Npc other)
    {
        foreach (var favor in world.Favors?.Entries ?? [])
            if (favor.Open && favor.Of(npc.Id.Value) is { State: OathState.Promised } && FavorDeeds.Partner(favor) == other.Id.Value && FavorNeeds.Fits(world, favor, npc) && Rules.Find(favor.Kind) is { Act: not "" } rule) yield return (favor, rule);
    }

    internal static Result<string> Act(WorldState world, TickContext ctx, Npc npc, Npc other, long id)
    {
        if (Here(world, npc, other).FirstOrDefault(h => h.Favor.Id == id).Favor is not { } favor || world.FindNpc(new NpcId(favor.From)) is not { } from)
            return Result<string>.Fail($"{PlayerCommands.Conflict} este pedido já não está de pé");
        var oath = favor.Of(npc.Id.Value)!;
        if (Fulfil(world, ctx, Rules, favor, oath, from, npc) is { } no) return Result<string>.Fail($"{PlayerCommands.Conflict} {no}");
        return Result<string>.Ok(favor.Open ? $"Você ajudou com o que tinha. Ainda faltam {favor.Amount} porções, e outra pessoa pode completar." : $"Você cumpriu o que prometeu a {PossessorLore.NameFor(world, npc, from)}{(oath.Reward > 0 ? $" e recebeu {oath.Reward} moedas" : "")}.");
    }

    /// <summary>O que o jogador pode pedir a <paramref name="other"/>: só o que lhe falta de verdade, e uma vez a cada pessoa.</summary>
    internal static List<FavorNeed> CouldAsk(WorldState world, Npc npc, Npc other)
    {
        if (!FavorNeeds.Grown(world, npc) || !FavorNeeds.Grown(world, other)) return [];
        var needs = FavorNeeds.All(world, Rules, npc);
        needs.RemoveAll(n =>
        {
            var last = Latest(world, n);
            if (last is { Open: false } && Rests(world, Rules, last)) return true;
            return !CanAsk(world, last is { Open: true } ? last : new Favor { Kind = n.Kind, From = npc.Id.Value, Subject = n.Subject, Amount = n.Amount }, npc, other);
        });
        return needs;
    }

    internal static Result<string> PlayerAsks(WorldState world, TickContext ctx, Npc npc, Npc other, string kind)
    {
        bool pays = kind.StartsWith(Paying, StringComparison.Ordinal);
        if (pays) kind = kind[Paying.Length..];
        var need = CouldAsk(world, npc, other).Find(n => n.Kind == kind);
        if (need.From is null) return Result<string>.Fail($"{PlayerCommands.Conflict} isto não cabe agora");
        var favor = Latest(world, need) is { Open: true } standing ? standing : Begin(world, ctx, Rules, need);
        var oath = Ask(world, ctx, Rules, favor, npc, other, pays);
        string who = PossessorLore.NameFor(world, npc, other);
        var (how, text) = oath.State switch
        {
            OathState.Promised => ("done", oath.Reward > 0 ? $"{who} prometeu ajudar por {oath.Reward} moedas." : $"{who} prometeu ajudar."),
            OathState.Asked => ("done", $"{who} recebeu o seu pedido e ainda vai responder."), // outro jogador conduz essa pessoa
            _ => ("refused", $"{who} disse que não pode."),
        };
        return Result<string>.Ok($"{how}|{text}");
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
