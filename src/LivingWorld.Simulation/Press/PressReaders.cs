using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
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
    internal const long LaterMs = 3 * WorldMillis.PerHour;

    internal static void Spread(WorldState world, TickContext ctx, PressRules rules, PressOutlet outlet, PressDesk desk, PressEdition edition)
    {
        var cover = edition.Articles[0];
        bool memorable = cover.Score >= rules.Memorable;
        if (memorable)
        {
            ctx.LogEvent(WorldEventKind.NewsPublished, PressEditor.Payload(desk, cover), PressSystem.SystemName);
            if (world.Facts is [.., { Kind: WorldEventKind.NewsPublished } fact]) cover.Fact = fact.Id.Value;
        }
        var identity = edition.Articles.Find(a => a.Topic == "identity" && a.Who is not null);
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

    /// <summary>Quem leu, em ordem de id: acordado, solto e com o que ler. O papel se paga, um por casa, e quem mora ali o lê; a televisão e a tela têm de haver em casa, o telefone no bolso; o arauto e
    /// o mural são de graça.</summary>
    private static List<Npc> Read(WorldState world, TickContext ctx, PressOutlet outlet, PressDesk desk, PressEdition edition)
    {
        var readers = new List<Npc>();
        var homes = new HashSet<long>();
        var screens = new Dictionary<long, bool>();
        var rng = ctx.OneShot($"press-read-{outlet.Id}-{edition.No}");
        bool paper = outlet.Channels.Contains(PressOutlet.Paper), street = outlet.Channels.Any(c => c is PressOutlet.CrierChannel or PressOutlet.Board), phone = outlet.Channels.Contains(PressOutlet.Phone);
        bool screen = outlet.Channels.Any(c => c is PressOutlet.Tv or PressOutlet.Computer), far = outlet.AwayReaders > 0 && (screen || phone);
        var till = paper ? PressSystem.Till(world, outlet, world.FindNpc(new NpcId(edition.Articles[0].Reporter))) : null;
        var town = world.FindCity(new CityId(desk.City));
        foreach (var city in world.ActiveCities())
        {
            bool here = city.Id.Value == desk.City;
            if (!here && !far) continue;
            foreach (var npc in world.AliveNpcIndex.LivingIn(city.Id))
            {
                double u = rng.NextDouble();
                if (u >= (here ? outlet.Readers : outlet.AwayReaders) || npc.ControllerId is not null || npc.AgeYears(world.CurrentDate) < 12 || npc.CurrentAction == ActionType.Sleep || world.IsHeld(npc.Id)
                    || outlet.Folk && !PressSystem.Folk(world, npc)) continue;
                if (here && street || phone && PressViews.Phone(world, npc) || screen && Screen(npc) || here && paper && Bought(npc)) readers.Add(npc);
            }
        }
        return readers;

        bool Screen(Npc npc)
        {
            if (npc.Household is not { } home) return false;
            if (!screens.TryGetValue(home.Value, out bool has)) screens[home.Value] = has = world.FindHousehold(home)?.Dwelling is { } dwelling && outlet.Channels.Any(c => c is PressOutlet.Tv or PressOutlet.Computer && PressViews.Owns(world, dwelling, c));
            return has;
        }

        bool Bought(Npc npc)
        {
            if (outlet.Price == 0 || npc.Household is { } had && homes.Contains(had.Value)) return true;
            if (!Pay(npc, till, outlet.Price, town)) return false;
            if (npc.Household is { } home) homes.Add(home.Value);
            return true;
        }
    }

    /// <summary>Paga o jornal: ao caixa da redação, ou à prefeitura quando um morador o faz.</summary>
    internal static bool Pay(Npc npc, LivingWorld.Domain.Economy.Workplace? till, int price, LivingWorld.Domain.Cities.City? town = null)
    {
        if (till is null && town is null || npc.Wallet.Amount < price * 10L || !npc.TryDebitWallet(new Money(price)).IsSuccess) return false;
        if (till is not null) till.CreditTreasury(new Money(price));
        else town!.CreditTreasury(new Money(price));
        return true;
    }

    /// <summary>Passa a saber do que a capa conta, na versão do jornal: sem nome, se o jornal não o disse. O lugar do crime vira perigo.</summary>
    internal static void Know(WorldState world, Npc npc, PressArticle a, long tick)
    {
        if (a.Fact < 0 || !Gossip.On(world, out var rules)) return;
        bool danger = a.Topic is "holdup" or "robbery" or "murder" or "kidnap";
        Gossip.Learn(world, npc, new HeardFact(a.Fact, WorldEventKind.NewsPublished, danger ? KnowledgeKind.Danger : KnowledgeKind.None, a.Who is null ? Knowledge.Nobody : a.Actor,
            a.Whom is null ? Knowledge.Nobody : a.Victim, WorldMillis.ToHourFloor(a.Ms), Math.Clamp(a.Score, 0, 100), Hops: 1, From: Knowledge.Nobody, tick, danger ? new CellCoord(a.X, a.Y) : null), rules);
    }

    /// <summary>Uma notícia do jornal do povo escondido não se conta a quem é de fora.</summary>
    internal static bool Hushed(WorldState world, long fact, Npc hearer)
    {
        if (world.Press is not { } press || world.PressRules is not { } rules) return false;
        foreach (var outlet in rules.Outlets)
            if (outlet.Folk && press.DeskOf(outlet.Id) is { } desk && desk.Editions.Exists(e => e.Articles.Exists(a => a.Fact == fact))) return !PressSystem.Folk(world, hearer);
        return false;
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
