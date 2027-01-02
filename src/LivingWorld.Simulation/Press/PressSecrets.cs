using System.Globalization;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Press;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Emergencies;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Press;

/// <summary>#1566: o segredo de um mascarado na mão de quem o descobriu. Conforme o jeito, o aperto, o afeto e o medo, o repórter publica, guarda, cobra para calar ou vende a quem ganha com isso. Cobrar é
/// crime, e a moeda só muda de mão. Cada passagem fica gravada em quem passou a saber (<see cref="SecretKnower.From"/>): é por ela que o herói descobre de onde vazou.</summary>
internal static class PressSecrets
{
    internal const string Pay = "pay", Refuse = "refuse", Report = "report", Confront = "confront", Confess = "confess";

    private static long DayMs(WorldState world) => (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;

    // ---------------- descobrir ----------------

    /// <summary>Mais uma pista. Uma boca só não prova; duas, ou uma prova comprada, sim.</summary>
    internal static void Clue(WorldState world, TickContext ctx, PressOutlet outlet, Npc reporter, Npc hero, int more, long from)
    {
        if (reporter.Id != hero.Id && DoubleLife.NameOf(world, hero) is not null && DoubleLife.Clue(world, ctx, hero, reporter, more, from)) Found(world, ctx, outlet.Id, reporter, hero);
    }

    private static void Found(WorldState world, TickContext ctx, string outlet, Npc reporter, Npc hero)
    {
        var press = world.Press!;
        if (press.Deals.Exists(d => d.Reporter == reporter.Id.Value && d.Actor == hero.Id.Value) || press.Exposed(hero.Id.Value)) return; // já decidiu, ou já não é segredo
        press.Deals.Add(new PressDeal { Id = press.NextId++, Outlet = outlet, Reporter = reporter.Id.Value, Actor = hero.Id.Value, DueMs = ctx.CurrentMs + (reporter.ControllerId is null ? 1 : 3) * DayMs(world) });
        if (press.Deals.Count > PressLedger.MaxDeals) press.Deals.RemoveAt(Math.Max(0, press.Deals.FindIndex(d => d.DueMs == 0)));
        PressSystem.Tell(world, ctx, reporter, $"Você descobriu quem é {DoubleLife.NameOf(world, hero)}: {hero.Name}. Publicar, guardar, cobrar ou vender? Decida em 3 dias.");
    }

    /// <summary>Quem acompanha um mascarado continua perguntando: um por dia, a quem sabe e mora na cidade. E quem convive com ele pode juntar as peças sozinho.</summary>
    internal static void Follow(WorldState world, TickContext ctx, PressRules rules, PressOutlet outlet, PressDesk desk, List<Npc> staff, long day)
    {
        if (world.DoubleLives is null || outlet.Folk) return;
        long now = ctx.CurrentMs, old = now - 30 * DayMs(world);
        foreach (var story in desk.Stories)
        {
            if (story.LastLevel is not (PressLevel.Suit or PressLevel.Face) || story.Ms < old || world.FindNpc(new NpcId(story.Actor)) is not { IsAlive: true } hero || world.DoubleLifeOf(story.Actor) is not { Knowers: { } knowers }) continue;
            foreach (var npc in staff)
                if (npc.Id != hero.Id && !(npc.Household is { } home && home == hero.Household) && DoubleLife.Knows(world, hero, npc)) Found(world, ctx, outlet.Id, npc, hero);
            if (staff.Find(n => n.Id.Value == story.Reporter) is not { } reporter || reporter.Id == hero.Id || DoubleLife.Knows(world, hero, reporter)) continue;
            var draw = ctx.OneShot($"press-follow-{outlet.Id}-{story.Actor}-{day}");
            if (draw.NextDouble() >= 0.1) continue;
            var sources = knowers.Where(k => k.Percent >= 100 && k.Npc != reporter.Id.Value && world.FindNpc(new NpcId(k.Npc)) is { IsAlive: true, ControllerId: null } who && who.City.Value == desk.City).ToList();
            if (sources.Count > 0) PressTalk.Ask(world, ctx, rules, outlet, null, reporter, world.FindNpc(new NpcId(sources[(int)(draw.NextDouble() * sources.Count)].Npc))!, hero);
        }
    }

    // ---------------- decidir ----------------

    /// <summary>O peso de cada caminho para este repórter.</summary>
    internal readonly record struct Leaning(double Publish, double Guard, double Blackmail, double Sale)
    {
        internal string Pick(double u)
        {
            double at = u * (Publish + Guard + Blackmail + Sale);
            return (at -= Publish) < 0 ? PressDeal.Publish : (at -= Guard) < 0 ? PressDeal.Guard : (at - Blackmail) < 0 ? PressDeal.Blackmail : PressDeal.Sale;
        }
    }

    internal static Leaning Of(WorldState world, PressVoices w, Npc reporter, Npc hero, bool buyer)
    {
        var p = reporter.Personality;
        double affection = world.Relationships.TryGetValue(new RelationshipKey(reporter.Id, hero.Id), out var tie) ? tie.Affection / 100 : 0;
        if (reporter.Id == hero.Id || reporter.Household is { } home && home == hero.Household) return new Leaning(0, 1, 0, 0);
        double integrity = (0.6 * p.Conscientiousness + 0.4 * p.Altruism) / 100, need = PressTalk.Need(world, reporter), fear = PsycheMechanic.AffectOf(world, reporter, world.CurrentDate.TotalHours).Fear;
        if (world.DoubleLifeOf(hero.Id.Value) is { Side: HiddenLife.Outlaw }) fear = Math.Min(1, fear + 0.3);
        double greed = w.Greed * Math.Max(0, 0.75 * need + 0.35 * p.Ambition / 100 - integrity) * (1 - 0.8 * Math.Clamp(affection, 0, 1));
        double publish = Math.Max(0.05, w.Publish + p.Ambition / 100.0 + PressTalk.Hurt(world, reporter.Id.Value, hero.Id.Value, world.CurrentDate.TotalHours) - w.Bond * Math.Max(0, affection) - fear);
        double guard = Math.Max(0.05, w.Bond * Math.Max(0, affection) + 0.7 * p.Altruism / 100 + fear);
        return new Leaning(publish, guard, greed * (1 - 0.5 * p.RiskAversion / 100), buyer ? greed * 1.3 : 0);
    }

    internal static void Daily(WorldState world, TickContext ctx, PressRules rules, long day)
    {
        var press = world.Press!;
        foreach (var deal in press.Deals.ToArray())
        {
            if (deal.DueMs == 0 || deal.DueMs > ctx.CurrentMs) continue;
            if (world.FindNpc(new NpcId(deal.Reporter)) is not { IsAlive: true } reporter || world.FindNpc(new NpcId(deal.Actor)) is not { IsAlive: true } hero || world.IsHeld(reporter.Id)) { deal.DueMs = 0; continue; }
            var rng = ctx.OneShot($"press-deal-{deal.Id}-{day}");
            if (deal.Kind == PressDeal.Decide) Choose(world, ctx, rules, deal, reporter, hero, reporter.ControllerId is null ? Of(world, rules.Voices, reporter, hero, Buyer(world, deal, reporter, hero) is not null).Pick(rng.NextDouble()) : PressDeal.Guard);
            else if (deal.Kind == PressDeal.Blackmail && deal.Amount > 0) Answer(world, ctx, rules, deal, reporter, hero, hero.ControllerId is null ? Reply(world, reporter, hero, deal, rng) : Refuse, rng);
            else if (deal.Kind == PressDeal.Blackmail) Demand(world, ctx, rules, deal, reporter, hero); // quem pagou pode ser cobrado de novo
            else deal.DueMs = 0;
        }
    }

    /// <summary>O caminho escolhido, por quem o motor conduz ou pelo jogador.</summary>
    internal static void Choose(WorldState world, TickContext ctx, PressRules rules, PressDeal deal, Npc reporter, Npc hero, string path)
    {
        deal.Kind = path;
        deal.DueMs = 0;
        switch (path)
        {
            case PressDeal.Publish: Print(world, ctx, rules, deal, reporter, hero); break;
            case PressDeal.Blackmail: Demand(world, ctx, rules, deal, reporter, hero); break;
            case PressDeal.Sale: Sell(world, ctx, rules, deal, reporter, hero); break;
        }
        world.PressChanged();
    }

    private static void Print(WorldState world, TickContext ctx, PressRules rules, PressDeal deal, Npc reporter, Npc hero)
    {
        deal.Kind = PressDeal.Publish;
        deal.DueMs = 0;
        if (rules.Outlets.FirstOrDefault(o => o.Id == deal.Outlet) is null || world.Press!.Exposed(hero.Id.Value)) return;
        var lead = new PressLead { Topic = "identity", Actor = hero.Id.Value, Official = true, Power = false };
        if (PressIntake.Put(world, ctx, lead, hero.City, PlayerGround.PoseOf(world, hero), named: true) is null) return;
        lead = world.Press!.Leads.Find(l => l.Actor == hero.Id.Value && l.Topic == "identity" && l.Ms == ctx.CurrentMs) ?? lead;
        if (!lead.Known.Exists(k => k.Outlet == deal.Outlet)) lead.Known.Add(new PressKnown { Outlet = deal.Outlet, Reporter = reporter.Id.Value, Stage = PressKnown.Reported, Level = PressLevel.Name });
    }

    // ---------------- cobrar ----------------

    private static void Demand(WorldState world, TickContext ctx, PressRules rules, PressDeal deal, Npc reporter, Npc hero)
    {
        deal.Amount = Math.Clamp(hero.Wallet.Amount / 4, 0, 5000);
        if (deal.Amount < 10) { Print(world, ctx, rules, deal, reporter, hero); return; } // não há o que tirar dele
        deal.DueMs = ctx.CurrentMs + rules.AnswerDays * DayMs(world);
        PsycheMechanic.Feel(world, hero, ctx.CurrentTick, new LifeEventImpact(60, Fear: 0.3, Anger: 0.2));
        if (hero.ControllerId is not null)
            PressSystem.Tell(world, ctx, hero, string.Create(CultureInfo.InvariantCulture, $"{reporter.Name} sabe quem é {DoubleLife.NameOf(world, hero)} e quer {deal.Amount} moedas para calar. Você tem {rules.AnswerDays} dias: pagar, recusar, denunciar, confrontar ou contar à família."));
    }

    /// <summary>O que a vítima faz, pelo que é.</summary>
    internal static string Reply(WorldState world, Npc reporter, Npc hero, PressDeal deal, WorldRng rng)
    {
        var p = hero.Personality;
        double pay = 0.4 + p.RiskAversion / 100.0 + PsycheMechanic.AffectOf(world, hero, world.CurrentDate.TotalHours).Fear - 0.3 * deal.Paid, refuse = 0.3 + p.EmotionalStability / 100.0 + 0.3 * deal.Paid,
            report = world.CrimeOn && world.CrimeRules!.Justice is { Enabled: true, Authority: not LivingWorld.Domain.Crime.JusticeAuthority.None } ? 0.2 + 0.8 * p.Conscientiousness / 100 : 0,
            confront = 0.1 + 0.6 * p.Impulsivity / 100 * (1.2 - p.Agreeableness / 100.0), confess = 0.3 * p.Loyalty / 100;
        double at = rng.NextDouble() * (Math.Max(0.05, pay) + refuse + report + confront + confess);
        return (at -= Math.Max(0.05, pay)) < 0 ? Pay : (at -= refuse) < 0 ? Refuse : (at -= report) < 0 ? Report : (at - confront) < 0 ? Confront : Confess;
    }

    internal static string Answer(WorldState world, TickContext ctx, PressRules rules, PressDeal deal, Npc reporter, Npc hero, string reply, WorldRng rng)
    {
        long amount = deal.Amount, tick = ctx.CurrentTick;
        if (reply == Pay && !hero.TryDebitWallet(new Money(amount)).IsSuccess) reply = Refuse;
        ctx.LogEvent(WorldEventKind.SecretBlackmailed, string.Create(CultureInfo.InvariantCulture, $"{reporter.Id.Value}|{hero.Id.Value}|{amount}|{reply}"), PressSystem.SystemName);
        Violence.AddGrudge(world, hero.Id.Value, reporter.Id.Value, "chantagem", 60, tick);
        deal.Amount = 0;
        deal.DueMs = 0;
        switch (reply)
        {
            case Pay:
                reporter.CreditWallet(new Money(amount));
                deal.Paid++;
                if (rng.NextDouble() < 0.6) deal.DueMs = ctx.CurrentMs + (long)(rules.BlackmailAgainDays * (0.7 + 0.6 * rng.NextDouble())) * DayMs(world);
                break;
            case Report:
                Justice.Denounce(world, ctx, CrimeKind.Extortion, reporter, hero, amount, rng);
                if (!world.IsHeld(reporter.Id) && reporter.IsAlive && rng.NextDouble() < 0.5) Print(world, ctx, rules, deal, reporter, hero); // não tem mais nada a perder
                break;
            case Confront when rng.NextDouble() < Math.Min(0.9, Helpers.Nerve(world, hero, reporter) + 0.25 * reporter.Personality.RiskAversion / 100):
                deal.Kind = PressDeal.Guard; // teve medo
                PsycheMechanic.Feel(world, reporter, tick, new LifeEventImpact(50, Fear: 0.4));
                Violence.AddGrudge(world, reporter.Id.Value, hero.Id.Value, "ofensa", 30, tick);
                break;
            case Confess:
                foreach (var kin in Violence.KinOf(world, hero))
                    if (kin.IsAlive && kin.AgeYears(world.CurrentDate) >= 12 && !DoubleLife.Knows(world, hero, kin)) DoubleLife.Learn(world, ctx, hero, kin, "ouviu dele mesmo", keep: true, from: hero.Id.Value);
                PsycheMechanic.Feel(world, hero, tick, new LifeEventImpact(40, Fear: -0.2));
                Refused(world, ctx, rules, deal, reporter, hero, rng);
                break;
            default:
                Refused(world, ctx, rules, deal, reporter, hero, rng);
                break;
        }
        PressSystem.Tell(world, ctx, reporter, reply == Pay ? $"{hero.Name} pagou {amount} moedas." : $"{hero.Name} não pagou.");
        world.PressChanged();
        return reply;
    }

    private static void Refused(WorldState world, TickContext ctx, PressRules rules, PressDeal deal, Npc reporter, Npc hero, WorldRng rng)
    {
        double u = rng.NextDouble();
        if (u < 0.55) Print(world, ctx, rules, deal, reporter, hero);
        else if (u < 0.8) Sell(world, ctx, rules, deal, reporter, hero);
        else deal.Kind = PressDeal.Guard; // desistiu
    }

    // ---------------- vender ----------------

    /// <summary>A quem ele vende: alguém que conhece ou de quem ouviu falar, que tem dinheiro e ganha com isso (guarda mágoa do herói, vive fora da lei ou já foi condenado).</summary>
    internal static Npc? Buyer(WorldState world, PressDeal deal, Npc reporter, Npc hero)
    {
        Npc? best = null;
        double most = 0;
        void Weigh(long id, double gain)
        {
            if (gain <= most || id == hero.Id.Value || id == reporter.Id.Value || world.FindNpc(new NpcId(id)) is not { IsAlive: true, ControllerId: null } other || world.IsHeld(other.Id) || other.Wallet.Amount < 40 || other.AgeYears(world.CurrentDate) < 18
                || DoubleLife.Knows(world, hero, other)) return;
            if (!world.Relationships.ContainsKey(new RelationshipKey(reporter.Id, other.Id)) && reporter.Psyche?.Heard?.Any(h => h.Who == id) != true) return;
            (best, most) = (other, gain);
        }
        if (world.CrimeOn)
        {
            foreach (var grudge in world.Crime!.Grudges) if (grudge.Target == hero.Id.Value) Weigh(grudge.Holder, grudge.Intensity);
            foreach (var record in world.Crime.Records) if (record.Convictions > 0) Weigh(record.Npc, 10 + record.Convictions);
        }
        foreach (var life in world.DoubleLives ?? []) if (life.Side == HiddenLife.Outlaw) Weigh(life.Npc, 50);
        return best;
    }

    private static void Sell(WorldState world, TickContext ctx, PressRules rules, PressDeal deal, Npc reporter, Npc hero)
    {
        deal.Kind = PressDeal.Sale;
        deal.DueMs = 0;
        if (Buyer(world, deal, reporter, hero) is not { } buyer)
        {
            if (!Rival(world, ctx, rules, deal, reporter, hero)) Print(world, ctx, rules, deal, reporter, hero); // ninguém para comprar
            return;
        }
        long price = Math.Clamp(buyer.Wallet.Amount / 4, 10, 3000);
        if (!buyer.TryDebitWallet(new Money(price)).IsSuccess) return;
        reporter.CreditWallet(new Money(price));
        deal.Buyer = buyer.Id.Value;
        DoubleLife.Learn(world, ctx, hero, buyer, $"comprou de {reporter.Name} o segredo", keep: true, from: reporter.Id.Value);
        ctx.LogEvent(WorldEventKind.SecretSold, string.Create(CultureInfo.InvariantCulture, $"{reporter.Id.Value}|{buyer.Id.Value}|{hero.Id.Value}|{price}"), PressSystem.SystemName);
        Use(world, ctx, rules, deal, buyer, hero);
    }

    /// <summary>Outro jornal paga pela história, e publica.</summary>
    private static bool Rival(WorldState world, TickContext ctx, PressRules rules, PressDeal deal, Npc reporter, Npc hero)
    {
        foreach (var outlet in rules.Outlets)
        {
            if (outlet.Id == deal.Outlet || outlet.Folk || outlet.Career is null || PressSystem.Staff(world, outlet).Find(n => n.Id != hero.Id && n.ControllerId is null) is not { } editor || PressSystem.Till(world, outlet, editor) is not { } till) continue;
            long price = Math.Min(till.Treasury.Amount / 50, 500);
            if (price < 20 || !till.TryDebitTreasury(new Money(price)).IsSuccess) continue;
            reporter.CreditWallet(new Money(price));
            deal.Buyer = editor.Id.Value;
            DoubleLife.Learn(world, ctx, hero, editor, $"comprou de {reporter.Name} o segredo", keep: true, from: reporter.Id.Value);
            ctx.LogEvent(WorldEventKind.SecretSold, string.Create(CultureInfo.InvariantCulture, $"{reporter.Id.Value}|{editor.Id.Value}|{hero.Id.Value}|{price}"), PressSystem.SystemName);
            Print(world, ctx, rules, new PressDeal { Outlet = outlet.Id, Reporter = editor.Id.Value, Actor = hero.Id.Value }, editor, hero);
            return true;
        }
        return false;
    }

    /// <summary>Quem comprou age pelo que é: parte para cima dele se o encontra, cobra também, ou guarda para depois.</summary>
    private static void Use(WorldState world, TickContext ctx, PressRules rules, PressDeal deal, Npc buyer, Npc hero)
    {
        var rng = ctx.OneShot($"press-use-{deal.Id}-{buyer.Id.Value}");
        double u = rng.NextDouble(), attack = world.CrimeOn && buyer.City == hero.City ? 0.15 + 0.35 * buyer.Personality.Impulsivity / 100 * (1 - buyer.Personality.RiskAversion / 200.0) : 0;
        if (u < attack)
        {
            if (Scenes.Free(world, buyer) && hero.ControllerId is null && !world.IsHeld(hero.Id)) Violence.Fight(world, ctx, buyer, hero, "vinganca", rng);
            else Violence.AddGrudge(world, buyer.Id.Value, hero.Id.Value, "vinganca", 70, ctx.CurrentTick); // a mágoa funda já leva à briga, pelas regras dela
        }
        else if (u < attack + 0.3)
        {
            var second = new PressDeal { Id = world.Press!.NextId++, Outlet = deal.Outlet, Reporter = buyer.Id.Value, Actor = hero.Id.Value, Kind = PressDeal.Blackmail };
            world.Press.Deals.Add(second);
            Demand(world, ctx, rules, second, buyer, hero);
        }
    }

    // ---------------- saiu no jornal ----------------

    /// <summary>O nome foi publicado: quem leu sabe, a casa tem medo do que vem, e o herói procura de onde saiu.</summary>
    internal static void Exposed(WorldState world, TickContext ctx, PressDesk desk, PressArticle article, List<Npc> readers)
    {
        if (world.FindNpc(new NpcId(article.Actor)) is not { } hero) return;
        long tick = ctx.CurrentTick;
        var chain = Chain(DoubleLife.Knowers(world, hero), article.Reporter);
        DoubleLife.Publish(world, ctx, hero, readers.ConvertAll(r => r.Id.Value));
        foreach (var other in world.Press!.Desks) if (other.StoryOf(hero.Id.Value) is { } story) story.Level = story.LastLevel = PressLevel.Name;
        world.Press.Deals.RemoveAll(d => d.Actor == hero.Id.Value && d.DueMs != 0); // não há mais o que calar
        if (hero.Household is { } h && world.FindHousehold(h) is { } home)
            foreach (var id in home.Members) if (world.FindNpc(id) is { IsAlive: true } kin) PsycheMechanic.Feel(world, kin, tick, new LifeEventImpact(70, Fear: 0.35));
        PressSystem.Tell(world, ctx, hero, $"Saiu no jornal: todos sabem que {article.Persona} é você.");
        if (!hero.IsAlive) return;
        Violence.AddGrudge(world, hero.Id.Value, article.Reporter, "denuncia", 45, tick);
        foreach (long leaker in chain)
        {
            // a fonte do jornal não é pública: ele só chega a ela pelo que sabe de quem sabia
            if (ctx.OneShot($"press-trace-{article.Id}-{leaker}").NextDouble() >= 0.6 || world.FindNpc(new NpcId(leaker)) is not { IsAlive: true } who || who.Id == hero.Id) continue;
            Betrayed(world, hero, who, tick);
            PressSystem.Tell(world, ctx, hero, $"Foi {who.Name} quem contou o seu segredo.");
        }
    }

    internal static void Betrayed(WorldState world, Npc hero, Npc who, long tick)
    {
        Violence.AddGrudge(world, hero.Id.Value, who.Id.Value, "traicao", 55, tick);
        var tie = world.GetOrCreateRelationship(new RelationshipKey(hero.Id, who.Id), tick);
        tie.ApplyEvent(RelationshipEventType.Betrayal, world.FamilyRules);
        tie.MarkContact(tick);
    }

    /// <summary>De quem em quem o segredo passou até chegar a esta pessoa, da última à primeira boca.</summary>
    internal static List<long> Chain(IReadOnlyList<SecretKnower> knowers, long last)
    {
        var chain = new List<long>();
        for (long? at = last; at is { } id && chain.Count < 8;)
        {
            at = knowers.FirstOrDefault(k => k.Npc == id)?.From;
            if (at is { } from && !chain.Contains(from)) chain.Add(from); else break;
        }
        return chain;
    }
}
