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
    private const int MostCharges = 3;

    internal const string Pay = "pay", Refuse = "refuse", Report = "report", Confront = "confront", Confess = "confess";

    private static long DayMs(WorldState world) => (long)world.Calendar.HoursPerDay * WorldMillis.PerHour;

    // ---------------- descobrir ----------------

    private const int MaxProbes = 60, MaxAsked = 60, SlipDays = 10;

    /// <summary>Quanto a apuração rende menos logo depois de um nome ter saído.</summary>
    private const double Wary = 0.75;

    /// <summary>De 1 a 0 em cerca de um ano: o susto que um nome publicado deixou nesta cidade. Quem guarda o segredo de alguém viu o que acontece, e se cala mais.</summary>
    internal static double Scandal(WorldState world, CityId city) =>
        world.Press?.Scandals is { } all && all.TryGetValue(city.Value.ToString(), out long ms)
            ? Math.Clamp(1 - (world.CurrentDate.TotalMilliseconds - ms) / ((double)world.Calendar.HoursPerYear * WorldMillis.PerHour), 0, 1) : 0;

    private static PressProbe Probe(WorldState world, string outlet, long actor)
    {
        var press = world.Press!;
        if (press.ProbeOf(outlet, actor) is { } had) return had;
        var probe = new PressProbe { Outlet = outlet, Actor = actor };
        press.Probes.Add(probe);
        if (press.Probes.Count > MaxProbes) press.Probes.RemoveAt(0);
        return probe;
    }

    /// <summary>Mais uma pista. O nome só se prova com duas fontes independentes que viram e sabem quem é, de casas diferentes; quem ouviu dizer, ou deixou escapar, só encurta a apuração.</summary>
    /// <param name="names">Disse o nome, e não deixou escapar um detalhe.</param>
    internal static void Clue(WorldState world, TickContext ctx, PressRules rules, PressOutlet outlet, Npc reporter, Npc hero, bool names, long from)
    {
        if (reporter.Id == hero.Id || DoubleLife.NameOf(world, hero) is null || PressIntake.Child(world, hero)) return;
        var probe = Probe(world, outlet.Id, hero.Id.Value);
        if (!names || !DoubleLife.SawIt(world, hero, from)) probe.Days += Math.Max(1, (int)Math.Round(SlipDays * (1 - Wary * Scandal(world, hero.City))));
        else if (!probe.Sources.Contains(from) && !probe.Sources.Exists(s => Together(world, s, from))) probe.Sources.Add(from);
        Prove(world, ctx, rules, outlet, probe, reporter, hero, from);
    }

    /// <summary>O próprio herói diz quem é: sai na próxima edição.</summary>
    internal static void Own(WorldState world, TickContext ctx, PressRules rules, PressOutlet outlet, Npc reporter, Npc hero)
    {
        DoubleLife.Clue(world, ctx, hero, reporter, 100, hero.Id.Value);
        Print(world, ctx, rules, new PressDeal { Outlet = outlet.Id, Reporter = reporter.Id.Value, Actor = hero.Id.Value }, reporter, hero);
    }

    private static bool Together(WorldState world, long a, long b) =>
        world.FindNpc(new NpcId(a))?.Household is { } home && world.FindNpc(new NpcId(b))?.Household == home;

    private static void Prove(WorldState world, TickContext ctx, PressRules rules, PressOutlet outlet, PressProbe probe, Npc reporter, Npc hero, long from)
    {
        if (probe.Sources.Count < 2 && probe.Days < rules.ProbeDays) return;
        DoubleLife.Clue(world, ctx, hero, reporter, 100, from == reporter.Id.Value ? null : from);
        Found(world, ctx, outlet.Id, reporter, hero);
    }

    /// <summary>A quem já se perguntou não se pergunta, não se paga e não se conta de novo.</summary>
    internal static bool Asks(WorldState world, string outlet, Npc hero, Npc who)
    {
        var probe = Probe(world, outlet, hero.Id.Value);
        if (probe.Asked.Contains(who.Id.Value)) return false;
        probe.Asked.Add(who.Id.Value);
        if (probe.Asked.Count > MaxAsked) probe.Asked.RemoveAt(0);
        return true;
    }

    private static void Found(WorldState world, TickContext ctx, string outlet, Npc reporter, Npc hero)
    {
        var press = world.Press!;
        if (press.Deals.Exists(d => d.Reporter == reporter.Id.Value && d.Actor == hero.Id.Value) || press.Exposed(hero.Id.Value) || PressIntake.Child(world, hero)) return; // já decidiu, ou já não é segredo
        press.Deals.Add(new PressDeal { Id = press.NextId++, Outlet = outlet, Reporter = reporter.Id.Value, Actor = hero.Id.Value, DueMs = ctx.CurrentMs + (reporter.ControllerId is null ? 1 : 3) * DayMs(world) });
        if (press.Deals.Count > PressLedger.MaxDeals && press.Deals.FindIndex(d => d.DueMs == 0) is >= 0 and var done) press.Deals.RemoveAt(done); // uma decisão pendente não se apaga
        PressSystem.Tell(world, ctx, reporter, $"Você descobriu quem é {DoubleLife.NameOf(world, hero)}: {hero.Name}. Publicar, guardar, cobrar ou vender? Decida em 3 dias.");
    }

    /// <summary>Quem acompanha um mascarado continua apurando: de vez em quando bate a uma porta, e cada dia de trabalho com um fio na mão soma. Quem da redação sabe por si é uma fonte, não duas.</summary>
    internal static void Follow(WorldState world, TickContext ctx, PressRules rules, PressOutlet outlet, PressDesk desk, List<Npc> staff, long day)
    {
        if (world.DoubleLives is null || outlet.Folk) return;
        long now = ctx.CurrentMs, old = now - 15 * DayMs(world);
        foreach (var story in desk.Stories)
        {
            if (story.LastLevel is not (PressLevel.Suit or PressLevel.Face) || story.Ms < old || world.FindNpc(new NpcId(story.Actor)) is not { IsAlive: true } hero || PressIntake.Child(world, hero) || DoubleLife.NameOf(world, hero) is null) continue;
            if (staff.Find(n => n.Id.Value == story.Reporter) is not { } reporter || reporter.Id == hero.Id || world.Press!.Deals.Exists(d => d.Reporter == reporter.Id.Value && d.Actor == hero.Id.Value)) continue;
            if (!(reporter.Household is { } own && own == hero.Household) && DoubleLife.Knows(world, hero, reporter) && Asks(world, outlet.Id, hero, reporter)) Clue(world, ctx, rules, outlet, reporter, hero, names: true, reporter.Id.Value); // sabe por si: uma fonte
            foreach (var mate in staff) // o colega que sabe só conta se quiser, como qualquer um
                if (mate.Id != hero.Id && mate.Id != reporter.Id && mate.ControllerId is null && DoubleLife.Knows(world, hero, mate) && world.Press!.ProbeOf(outlet.Id, story.Actor)?.Asked.Contains(mate.Id.Value) != true)
                    PressTalk.Ask(world, ctx, rules, outlet, null, reporter, mate, hero);
            var draw = ctx.OneShot($"press-follow-{outlet.Id}-{story.Actor}-{day}");
            double luck = draw.NextDouble();
            var probe = world.Press!.ProbeOf(outlet.Id, story.Actor);
            if (probe is not null && (probe.Sources.Count > 0 || probe.Days > 0) && draw.NextDouble() < (0.2 + 0.4 * reporter.Personality.Conscientiousness / 100) * (1 - Wary * Scandal(world, hero.City)))
            {
                probe.Days++;
                Prove(world, ctx, rules, outlet, probe, reporter, hero, probe.Sources is [var first, ..] ? first : reporter.Id.Value);
            }
            if (luck >= 0.1) continue;
            // não sabe a quem perguntar: bate à porta de quem estava lá e dos seus próprios conhecidos (os da pessoa, só se já tem um rosto), e a maioria não tem nada a dizer
            var seen = new HashSet<long>(world.Press!.Leads.Where(l => l.Actor == story.Actor).SelectMany(l => l.Seers).Select(s => s.Npc));
            var doors = new List<Npc>();
            foreach (var npc in world.AliveNpcIndex.LivingIn(new CityId(desk.City)))
                if (npc.Id != hero.Id && npc.Id != reporter.Id && npc.ControllerId is null && !PressIntake.Child(world, npc) && probe?.Asked.Contains(npc.Id.Value) != true && (seen.Contains(npc.Id.Value) || DoubleLife.Acquainted(world, story.LastLevel == PressLevel.Face ? hero : npc, story.LastLevel == PressLevel.Face ? npc : reporter))) doors.Add(npc);
            if (doors.Count == 0) continue;
            var who = doors[(int)(draw.NextDouble() * doors.Count)];
            if (DoubleLife.Knows(world, hero, who)) PressTalk.Ask(world, ctx, rules, outlet, null, reporter, who, hero);
            else Asks(world, outlet.Id, hero, who);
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
            if (reporter.ControllerId is not null && !(deal.Kind == PressDeal.Blackmail && deal.Amount > 0)) Wait(world, ctx, deal); // quem joga decide quando quiser
            else if (deal.Kind == PressDeal.Decide) Choose(world, ctx, rules, deal, reporter, hero, Of(world, rules.Voices, reporter, hero, Buyer(world, deal, reporter, hero) is not null).Pick(rng.NextDouble()));
            else if (deal.Kind == PressDeal.Blackmail && deal.Amount > 0) Answer(world, ctx, rules, deal, reporter, hero, hero.ControllerId is null ? Reply(world, reporter, hero, deal, rng) : Refuse, rng);
            else if (deal.Kind == PressDeal.Blackmail) Demand(world, ctx, rules, deal, reporter, hero); // quem pagou pode ser cobrado de novo
            else deal.DueMs = 0;
        }
    }

    /// <summary>A decisão volta para a mão de quem joga.</summary>
    private static void Wait(WorldState world, TickContext ctx, PressDeal deal)
    {
        (deal.Kind, deal.Amount, deal.DueMs) = (PressDeal.Decide, 0, ctx.CurrentMs + 3 * DayMs(world));
        world.PressChanged();
    }

    /// <summary>Por que este caminho não dá agora; nulo = dá.</summary>
    internal static string? Blocked(WorldState world, PressRules rules, PressDeal deal, Npc reporter, Npc hero, string path) =>
        PressIntake.Child(world, hero) && path != PressDeal.Guard ? "é menor de idade: isso não se publica, não se cobra e não se vende"
        : world.Press!.Exposed(hero.Id.Value) ? "já saiu em outro jornal"
        : path == PressDeal.Publish && rules.Outlets.FirstOrDefault(o => o.Id == deal.Outlet) is null ? "você não tem onde publicar"
        : path == PressDeal.Blackmail && hero.Wallet.Amount / 4 < 10 ? $"{hero.Name} não tem dinheiro para pagar"
        : path == PressDeal.Blackmail && deal.Paid >= MostCharges ? $"{hero.Name} já pagou o que dava"
        : path == PressDeal.Sale && Buyer(world, deal, reporter, hero) is null && RivalOf(world, rules, deal, hero) is null ? "você não conhece ninguém que pague por isso"
        : null;

    /// <summary>O caminho escolhido, por quem o motor conduz ou pelo jogador.</summary>
    internal static void Choose(WorldState world, TickContext ctx, PressRules rules, PressDeal deal, Npc reporter, Npc hero, string path)
    {
        if (PressIntake.Child(world, hero)) path = PressDeal.Guard; // o segredo de um menor não se publica, não se cobra e não se vende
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
        if (rules.Outlets.FirstOrDefault(o => o.Id == deal.Outlet) is null || world.Press!.Exposed(hero.Id.Value) || PressIntake.Child(world, hero)) return;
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

    /// <summary>Há a quem denunciar.</summary>
    internal static bool Courts(WorldState world) => world.CrimeOn && world.CrimeRules!.Justice is { Enabled: true, Authority: not LivingWorld.Domain.Crime.JusticeAuthority.None };

    /// <summary>O que a vítima faz, pelo que é.</summary>
    internal static string Reply(WorldState world, Npc reporter, Npc hero, PressDeal deal, WorldRng rng)
    {
        var p = hero.Personality;
        double pay = 0.4 + p.RiskAversion / 100.0 + PsycheMechanic.AffectOf(world, hero, world.CurrentDate.TotalHours).Fear - 0.3 * deal.Paid, refuse = 0.3 + p.EmotionalStability / 100.0 + 0.3 * deal.Paid,
            report = Courts(world) ? 0.2 + 0.8 * p.Conscientiousness / 100 : 0,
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
                deal.Sum += amount;
                if (reporter.ControllerId is not null) Wait(world, ctx, deal);
                else if (deal.Paid < MostCharges && rng.NextDouble() < 0.6) deal.DueMs = ctx.CurrentMs + (long)(rules.BlackmailAgainDays * (0.7 + 0.6 * rng.NextDouble())) * DayMs(world);
                break;
            case Report:
                Justice.Denounce(world, ctx, CrimeKind.Extortion, reporter, hero, deal.Sum, rng); // vale o que já se pagou
                if (reporter.ControllerId is not null) Wait(world, ctx, deal);
                else if (!world.IsHeld(reporter.Id) && reporter.IsAlive && rng.NextDouble() < 0.5) Print(world, ctx, rules, deal, reporter, hero); // não tem mais nada a perder
                break;
            case Confront when rng.NextDouble() < Math.Min(0.9, Helpers.Nerve(world, hero, reporter) + 0.25 * reporter.Personality.RiskAversion / 100):
                if (reporter.ControllerId is null) deal.Kind = PressDeal.Guard; // teve medo
                else Wait(world, ctx, deal);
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
        if (reporter.ControllerId is not null) { Wait(world, ctx, deal); return; }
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

    private static long Offered(LivingWorld.Domain.Economy.Workplace till) => Math.Min(till.Treasury.Amount / 50, 500);

    /// <summary>Outro jornal com gente e dinheiro para pagar pela história.</summary>
    private static (PressOutlet Outlet, Npc Editor, LivingWorld.Domain.Economy.Workplace Till)? RivalOf(WorldState world, PressRules rules, PressDeal deal, Npc hero)
    {
        foreach (var outlet in rules.Outlets)
            if (outlet.Id != deal.Outlet && !outlet.Folk && outlet.Career is not null && PressSystem.Staff(world, outlet).Find(n => n.Id != hero.Id && n.ControllerId is null) is { } editor && PressSystem.Till(world, outlet, editor) is { } till && Offered(till) >= 20)
                return (outlet, editor, till);
        return null;
    }

    private static bool Rival(WorldState world, TickContext ctx, PressRules rules, PressDeal deal, Npc reporter, Npc hero)
    {
        if (RivalOf(world, rules, deal, hero) is not var (outlet, editor, till)) return false;
        long price = Offered(till);
        if (!till.TryDebitTreasury(new Money(price)).IsSuccess) return false;
        reporter.CreditWallet(new Money(price));
        deal.Buyer = editor.Id.Value;
        DoubleLife.Learn(world, ctx, hero, editor, $"comprou de {reporter.Name} o segredo", keep: true, from: reporter.Id.Value);
        ctx.LogEvent(WorldEventKind.SecretSold, string.Create(CultureInfo.InvariantCulture, $"{reporter.Id.Value}|{editor.Id.Value}|{hero.Id.Value}|{price}"), PressSystem.SystemName);
        Print(world, ctx, rules, new PressDeal { Outlet = outlet.Id, Reporter = editor.Id.Value, Actor = hero.Id.Value }, editor, hero);
        return true;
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
        if (article.Who is null || world.FindNpc(new NpcId(article.Actor)) is not { } hero) return;
        long tick = ctx.CurrentTick;
        var chain = Chain(DoubleLife.Knowers(world, hero), article.Reporter);
        DoubleLife.Publish(world, hero, desk.City);
        var scandals = world.Press!.Scandals ??= new(StringComparer.Ordinal);
        foreach (var city in readers.Select(r => r.City.Value).Append(desk.City).Distinct()) scandals[city.ToString()] = ctx.CurrentMs; // até onde a notícia chegou
        foreach (var other in world.Press.Desks) if (other.StoryOf(hero.Id.Value) is { } story) story.Level = story.LastLevel = PressLevel.Name;
        world.Press.Deals.RemoveAll(d => d.Actor == hero.Id.Value && d.DueMs != 0); // não há mais o que calar
        // só reage quem leu, ou ouviu de quem leu: alguém da casa, ou um conhecido
        if (!readers.Exists(r => r.Household is { } at && at == hero.Household || DoubleLife.Acquainted(world, hero, r))) return;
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
