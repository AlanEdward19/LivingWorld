using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Press;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Study;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Naming;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Press;

/// <summary>#1566: a edição chega a quem lê. Uma passada por edição: quem lê fica sabendo, sente e comenta; quem não lê não sabe, até alguém contar. A fama e a má fama andam com o que se publica.</summary>
internal static class PressReaders
{
    internal static void Spread(WorldState world, TickContext ctx, PressRules rules, PressOutlet outlet, PressDesk desk, PressEdition edition)
    {
        var cover = edition.Articles[0];
        bool memorable = cover.Score >= rules.Memorable;
        if (memorable)
        {
            ctx.LogEvent(WorldEventKind.NewsPublished, PressEditor.Payload(desk, cover), PressSystem.SystemName);
            if (world.Facts is [.., { Kind: WorldEventKind.NewsPublished } fact]) cover.Fact = fact.Id.Value;
        }
        var identity = edition.Articles.Find(a => a.Topic == "identity");
        var readers = Read(world, ctx, outlet, desk, edition);
        var tick = ctx.CurrentTick;
        var feels = memorable ? Felt(cover) : null;
        foreach (var npc in readers)
        {
            if (cover.Fact >= 0) Know(world, npc, cover, tick);
            if (feels is { } mood) PsycheMechanic.Feel(world, npc, tick, mood);
        }
        edition.Readers = readers.Count;
        if (readers.Count > 0) foreach (var article in edition.Articles) Fame(world, outlet, desk, article, article == cover && memorable, readers.Count, tick);
        if (identity is not null) PressSecrets.Exposed(world, ctx, desk, identity, readers);
        Reward(world, ctx, outlet, cover, memorable);
        if (outlet.Folk) foreach (var article in edition.Articles.Take(2)) StudySocietyLife.Tell(world, ctx, PressWriter.Of(world, outlet, article).Title.Pt);
        if (edition.No % 7 == 0) foreach (var story in desk.Stories) if (story.Ms < edition.Ms - 6 * (long)world.Calendar.HoursPerDay * WorldMillis.PerHour) story.Fame = Math.Max(0, story.Fame - 2); // o povo esquece
    }

    /// <summary>Quem leu, em ordem de id. O papel se paga, um por casa; a televisão, a tela, o telefone, o arauto e o mural são de graça.</summary>
    private static List<Npc> Read(WorldState world, TickContext ctx, PressOutlet outlet, PressDesk desk, PressEdition edition)
    {
        var readers = new List<Npc>();
        var homes = new HashSet<long>();
        var rng = ctx.OneShot($"press-read-{outlet.Id}-{edition.No}");
        bool free = outlet.Price == 0 || outlet.Channels.Any(c => c != PressOutlet.Paper), far = outlet.AwayReaders > 0 && outlet.Channels.Any(c => c is PressOutlet.Tv or PressOutlet.Computer or PressOutlet.Phone);
        bool paper = outlet.Price > 0 && outlet.Channels.Contains(PressOutlet.Paper);
        var till = paper ? PressSystem.Till(world, outlet, world.FindNpc(new NpcId(edition.Articles[0].Reporter))) : null;
        foreach (var city in world.ActiveCities())
        {
            bool here = city.Id.Value == desk.City;
            if (!here && !far) continue;
            foreach (var npc in world.AliveNpcIndex.LivingIn(city.Id))
            {
                double u = rng.NextDouble(), chance = here ? outlet.Readers : outlet.AwayReaders;
                if (u >= chance || npc.ControllerId is not null || npc.AgeYears(world.CurrentDate) < 12 || outlet.Folk && !PressSystem.Folk(world, npc)) continue;
                bool bought = here && paper && u < chance * 0.4; // o resto lê de graça, se há onde
                if (bought && !(npc.Household is { } home && !homes.Add(home.Value)) && !Pay(npc, till, outlet.Price)) bought = false;
                if (bought || free) readers.Add(npc);
            }
        }
        return readers;
    }

    internal static bool Pay(Npc npc, LivingWorld.Domain.Economy.Workplace? till, int price)
    {
        if (till is null || npc.Wallet.Amount < price * 10L || !npc.TryDebitWallet(new Money(price)).IsSuccess) return false;
        till.CreditTreasury(new Money(price));
        return true;
    }

    /// <summary>Passa a saber do que a capa conta, na versão do jornal: sem nome, se o jornal não o disse. O lugar do crime vira perigo.</summary>
    internal static void Know(WorldState world, Npc npc, PressArticle a, long tick)
    {
        if (a.Fact < 0 || !Gossip.On(world, out var rules)) return;
        bool danger = a.Topic is "holdup" or "murder" or "kidnap";
        Gossip.Learn(world, npc, new HeardFact(a.Fact, WorldEventKind.NewsPublished, danger ? KnowledgeKind.Danger : KnowledgeKind.None, a.Who is null ? Knowledge.Nobody : a.Actor,
            a.Whom is null ? Knowledge.Nobody : a.Victim, WorldMillis.ToHourFloor(a.Ms), Math.Clamp(a.Score, 0, 100), Hops: 1, From: Knowledge.Nobody, tick, danger ? new CellCoord(a.X, a.Y) : null), rules);
    }

    internal static LifeEventImpact? Felt(PressArticle a) => PressEditor.Rescue(a.Topic) || a.Topic is "kidnap-end" or "cup" or "match" ? new LifeEventImpact(20, Joy: 0.06)
        : a.Dead > 0 || PressEditor.Crime(a.Topic) || a.Topic is "asteroid" or "plane-crash" or "outbreak" ? new LifeEventImpact(20, Fear: 0.06) : null;

    private static void Fame(WorldState world, PressOutlet outlet, PressDesk desk, PressArticle a, bool cover, int readers, long tick)
    {
        if (a.Actor < 0 || world.FindNpc(new NpcId(a.Actor)) is not { } actor) return;
        double reach = Math.Min(1, 0.3 + readers / 100.0) * (cover ? 2 : 1);
        if (desk.StoryOf(a.Actor) is { } story) story.Fame = Math.Min(100, story.Fame + (int)Math.Ceiling(reach * (a.Level == PressLevel.Blur ? 2 : 5)));
        bool good = PressEditor.Rescue(a.Topic), bad = PressEditor.Crime(a.Topic);
        if (a.Level == PressLevel.Name)
        {
            if (good || a.Topic is "invention" or "office") Honor.Credit(world, a.Actor, 3 * reach, tick);
            else if (bad) Justice.Shame(world, a.Actor, (int)Math.Ceiling(3 * reach * (0.6 + outlet.Sensation)), tick);
        }
        else if (a.Level == PressLevel.Suit && cover && (good || bad)) DoubleLife.Renown(world, actor, good); // a fama é da máscara
    }

    /// <summary>A capa vale para quem a fez: o bom trabalho na ficha, um prêmio do caixa e o nome comentado.</summary>
    private static void Reward(WorldState world, TickContext ctx, PressOutlet outlet, PressArticle cover, bool memorable)
    {
        if (!memorable || world.FindNpc(new NpcId(cover.Reporter)) is not { IsAlive: true } reporter) return;
        if (world.Careers?.JobOf(reporter.Id.Value) is { } job)
        {
            job.Good++;
            world.CareersChanged();
        }
        if (cover.There && PressSystem.Till(world, outlet, reporter) is { } till && till.Treasury.Amount > 2000 && till.TryDebitTreasury(new Money(10)).IsSuccess) reporter.CreditWallet(new Money(10));
        Honor.Credit(world, reporter.Id.Value, 0.5, ctx.CurrentTick);
        PressSystem.Tell(world, ctx, reporter, $"A capa de {outlet.Name} é sua: {PressWriter.Of(world, outlet, cover).Title.Pt}");
    }
}
