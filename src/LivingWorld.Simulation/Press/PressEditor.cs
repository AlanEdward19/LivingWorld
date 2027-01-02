using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Press;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Naming;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Press;

/// <summary>#1566: quem fecha a edição: dá nota a cada pista, escolhe o que cabe e o que vai na capa, e liga a matéria ao que o jornal já contou da mesma pessoa.</summary>
internal static class PressEditor
{
    /// <summary>Quanto a estreia de alguém com poderes pode somar, no melhor relato e sendo a primeira da cidade.</summary>
    private const double Novelty = 46;

    private const int Least = 8;

    internal static void Close(WorldState world, TickContext ctx, PressRules rules, PressOutlet outlet, PressDesk desk, List<Npc> staff)
    {
        int people = outlet.Voice ? world.FindNpc(new NpcId(desk.Voice)) is { IsAlive: true } ? 1 : 0 : staff.Count;
        if (people == 0) return; // sem gente, sem jornal
        long now = ctx.CurrentMs;
        var rng = ctx.OneShot($"press-edition-{outlet.Id}-{desk.No}-{PressIntake.Day(world, now)}");
        var wanted = new List<(PressLead Lead, PressKnown Known, double Score)>();
        var waves = new List<(string Key, PressLead Last)>();
        foreach (var lead in world.Press!.Leads)
        {
            if (lead.Known.Find(k => k.Outlet == outlet.Id) is not { Stage: PressKnown.Sent or PressKnown.Reported } known) continue;
            if (lead.Topic == "identity" && world.FindNpc(new NpcId(lead.Actor)) is { } who && PressIntake.Unnamed(world, who) && DoubleLife.NameOf(world, who) is null) continue; // menor sem vida dupla não tem segredo de máscara
            if (lead.Topic == "identity" && desk.StoryOf(lead.Actor) is { LastLevel: PressLevel.Name }) continue; // este jornal já disse quem é
            if (lead.Actor >= 0 && known.Level == PressLevel.None && !lead.Official) continue; // ninguém quis falar
            if (PressWaves.Joins(world, desk, lead, known, now) is { } wave) // mais um igual não é notícia; muitos juntos são
            {
                waves.RemoveAll(w => w.Key == wave);
                waves.Add((wave, lead));
                continue;
            }
            double score = Score(world, rules, outlet, desk, lead, known, now) + 3 * rng.NextDouble(); // o empate é da sorte
            if (Waits(world, rules, desk, lead, known, score, now) || score < Least) continue;
            wanted.Add((lead, known, score));
        }
        foreach (var (wave, last) in waves)
            if (PressWaves.Ready(world, ctx, desk, wave, last, outlet.Voice ? desk.Voice : staff[0].Id.Value) is { } whole) wanted.Add((whole.Lead, whole.Known, Score(world, rules, outlet, desk, whole.Lead, whole.Known, now)));
        int slots = Math.Min(outlet.Slots, Math.Max(1, (int)(outlet.PerStaff * people)));
        var picked = Page(wanted, slots);
        if (picked.Count == 0) return;
        if (outlet.Voice && outlet.VoicePay > 0 && world.FindCity(new CityId(desk.City)) is { } town && town.TryDebitTreasury(new Money(outlet.VoicePay)).IsSuccess)
            world.FindNpc(new NpcId(desk.Voice))!.CreditWallet(new Money(outlet.VoicePay));

        var edition = new PressEdition { No = ++desk.No, Ms = now };
        desk.Editions.Add(edition);
        foreach (var (lead, known, score) in picked)
        {
            edition.Articles.Add(Write(world, outlet, desk, lead, known, (int)Math.Round(score), now));
            PressWaves.Told(world, desk, lead);
        }
        foreach (var a in edition.Articles) // a capa que fica na memória, e o nome de um mascarado, são fatos desde que a edição sai
            if (a == edition.Articles[0] && a.Score >= rules.Memorable || a is { Topic: "identity", Who: not null })
            {
                ctx.LogEvent(WorldEventKind.NewsPublished, Payload(desk, a), PressSystem.SystemName);
                if (world.Facts is [.., { Kind: WorldEventKind.NewsPublished } fact]) a.Fact = fact.Id.Value;
            }
        if (desk.Editions.Count > rules.Keep) desk.Editions.RemoveRange(0, desk.Editions.Count - rules.Keep);
        // quem lê o faz ao longo da manhã, já acordado
        ctx.ScheduleEventAtMs(now + PressReaders.LaterMs, PressSystem.SystemName, $"{PressSystem.Reading}|{outlet.Id}|{edition.No}");
    }

    /// <summary>As de maior nota, no máximo duas do mesmo assunto: uma página só de assaltos ninguém lê.</summary>
    private static List<(PressLead Lead, PressKnown Known, double Score)> Page(List<(PressLead Lead, PressKnown Known, double Score)> wanted, int slots)
    {
        var page = new List<(PressLead Lead, PressKnown Known, double Score)>();
        foreach (var w in wanted.OrderByDescending(w => w.Score).ThenBy(w => w.Lead.Id))
            if (page.Count < slots && page.Count(p => p.Lead.Topic == w.Lead.Topic) < 2) page.Add(w);
        return page;
    }

    /// <summary>A nota: a gravidade, os mortos, a fama, a novidade de um poder nunca visto (que depende da qualidade do relato e de quantos já estrearam ali), a distância, o gosto do jornal e o cansaço do assunto.</summary>
    internal static double Score(WorldState world, PressRules rules, PressOutlet outlet, PressDesk desk, PressLead lead, PressKnown known, long now)
    {
        var topic = PressWords.Default.Topics[lead.Topic];
        var story = StoryOf(world, desk, lead);
        int seers = Math.Max(1, lead.Seers.Count(s => s is { Npc: >= 0, Level: not PressLevel.None }) + Math.Min(20, lead.Crowd));
        double clear = known.Level switch { PressLevel.Blur => 0.5, PressLevel.Suit => 0.8, PressLevel.Face => 0.9, PressLevel.Name => 1, _ => 0.4 }, quality = clear * Math.Min(1, 0.4 + 0.12 * seers);
        double toll = Math.Min(70, 14 * lead.Dead), score = PressWords.Default.WeightOf(rules, outlet, lead.Topic) + toll;
        if (lead.Actor >= 0 && lead.Power && !topic.Folk) score *= 0.6 + 0.4 * quality;
        bool first = lead.Power && story is null && !Apart(world, desk, lead);
        if (first) score += Novelty * quality / (1 + 0.25 * desk.Debuts);
        if (story is not null)
        {
            score += 0.3 * story.Fame;
            if (known.Level > story.LastLevel && known.Level > PressLevel.Blur) score += 18; // agora se sabe mais
        }
        if (lead.Dead > 0 && Known(desk, lead.Victim) is { } mourned) score += 0.9 * mourned.Fame; // a morte de alguém famoso
        if (lead.Topic == "obituary") score += 0.9 * (Known(desk, lead.Victim)?.Fame ?? 0) + 0.4 * Math.Max(0, Honor.OwnOf(world, lead.Victim, world.CurrentDate.TotalHours)); // quem a cidade conhecia
        score *= topic.Tone switch { PressTopic.Grave => 1.25 - 0.5 * outlet.Sensation, PressTopic.Odd => 0.75 + 0.5 * outlet.Sensation, _ => 1 };
        int same = 0;
        for (int i = Math.Max(0, desk.Editions.Count - 5); i < desk.Editions.Count; i++)
            if (desk.Editions[i].Ms >= PressWaves.Since(world, now)) // o que saiu há mais de um mês já não cansa
                foreach (var old in desk.Editions[i].Articles) if (old.Topic == lead.Topic && old.Actor == lead.Actor) same += 2; else if (old.Topic == lead.Topic) same++;
        score *= 1 / (1 + 0.35 * same);
        if (lead.City != desk.City) score *= 0.45;
        return score - 7 * Math.Max(0, PressIntake.Day(world, now) - PressIntake.Day(world, lead.Ms) - 1);
    }

    /// <summary>Foi visto sem a máscara, e o jornal ainda não sabe que é a mesma pessoa do traje: as duas histórias não se misturam, senão a matéria entregava o segredo.</summary>
    private static bool Apart(WorldState world, PressDesk desk, PressLead lead) => lead is { Masked: false, Actor: >= 0 } && lead.Topic != "identity"
        && world.FindNpc(new NpcId(lead.Actor)) is { } actor && DoubleLife.NameOf(world, actor) is not null && desk.StoryOf(lead.Actor) is not { LastLevel: PressLevel.Name };

    /// <summary>A fama da máscara não é a da pessoa: quem morre só é conhecido se o jornal já disse quem era.</summary>
    private static PressStory? Known(PressDesk desk, long id) => desk.StoryOf(id) is { LastLevel: PressLevel.Name } story ? story : null;

    internal static PressStory? StoryOf(WorldState world, PressDesk desk, PressLead lead) => Apart(world, desk, lead) ? null : desk.StoryOf(lead.Actor);

    /// <summary>O que não tem pressa espera o repórter ir ao lugar.</summary>
    private static bool Waits(WorldState world, PressRules rules, PressDesk desk, PressLead lead, PressKnown known, double score, long now) =>
        !known.There && score < rules.Urgent && lead.City == desk.City && lead.Seers.Exists(s => s.Npc >= 0) && PressIntake.Day(world, now) - PressIntake.Day(world, lead.Ms) <= 1;

    private static PressArticle Write(WorldState world, PressOutlet outlet, PressDesk desk, PressLead lead, PressKnown known, int score, long now)
    {
        var press = world.Press!;
        var actor = lead.Actor >= 0 ? world.FindNpc(new NpcId(lead.Actor)) : null;
        var victim = lead.Victim >= 0 ? world.FindNpc(new NpcId(lead.Victim)) : null;
        var reporter = world.FindNpc(new NpcId(known.Reporter));
        var story = StoryOf(world, desk, lead);
        bool child = actor is not null && PressIntake.Unnamed(world, actor);
        bool reveals = lead.Topic == "identity";
        var level = lead.Masked && !reveals && known.Level > PressLevel.Suit ? PressLevel.Suit : known.Level;
        if (level == PressLevel.Name && !reveals && actor is not null && PressTalk.Hidden(world, lead, actor)) level = PressLevel.Face; // o poder de quem tem um segredo: um rosto e a descrição
        if (child && !reveals && level > PressLevel.Face) level = PressLevel.Face; // menor não tem o nome publicado, salvo o mascarado de quem se descobriu a identidade
        var (spot, of) = PressPlaces.At(world, lead);
        bool speaks = known.Spoke && lead.Topic is ("holdup" or "theft" or "rescue-holdup") && victim is not null && !PressIntake.Child(world, victim);
        var article = new PressArticle
        {
            Id = press.NextId++,
            Topic = lead.Topic,
            Ms = lead.Ms,
            City = lead.City,
            X = lead.X,
            Y = lead.Y,
            Level = level,
            Actor = lead.Actor,
            Victim = lead.Victim,
            Who = actor is not null && level == PressLevel.Name ? actor.Name : null,
            Persona = actor is not null && (reveals || level == PressLevel.Suit) ? DoubleLife.NameOf(world, actor) : null,
            Whom = victim is not null && !lead.Nameless && !PressIntake.Unnamed(world, victim) && (!lead.Child || PressIntake.Child(world, victim)) && (speaks || Named(lead.Topic) && (lead.Topic != "kidnap-end" || Told(desk, lead.Victim))) ? victim.Name : null,
            Woman = actor?.Sex == Sex.Female,
            WhomWoman = victim?.Sex == Sex.Female,
            Age = actor?.AgeYears(world.CurrentDate) ?? 0,
            Child = lead.Child,
            First = lead.Power && story is null && actor is not null && !Apart(world, desk, lead),
            Earlier = desk.Debuts,
            Dead = lead.Dead,
            Count = lead.Count,
            Thing = lead.Thing,
            Seers = lead.Seers.Count(s => s is { Npc: >= 0, Level: not PressLevel.None }) + lead.Crowd,
            Score = score,
            Reporter = reporter?.Id.Value ?? -1,
            Byline = reporter?.Name,
            There = known.There,
            Wild = known.Wild,
            Doubt = known.Doubt,
            Hushed = known.Hushed,
            Claimed = known.Claimed && !reveals,
            Spot = spot,
            SpotOf = of,
            Way = NextWay(outlet, desk, lead),
            Recent = Lately(world, desk, lead, now),
        };
        known.Stage = PressKnown.Printed;
        if (actor is null || Apart(world, desk, lead) || !(lead.Power || lead.Masked || reveals || lead.Topic.StartsWith("rescue", StringComparison.Ordinal) || story is not null)) return article;
        if (story is null)
        {
            if (lead.Power) desk.Debuts++;
            desk.Stories.Add(story = new PressStory { Actor = lead.Actor });
            if (desk.Stories.Count > PressLedger.MaxStories) desk.Stories.Remove(desk.Stories.OrderBy(s => s.Fame).ThenBy(s => s.Ms).First(s => s != story));
        }
        else if (!(child && level == PressLevel.Face && DoubleLife.NameOf(world, actor) is null)) // de um menor sem máscara não se dá nem o rastro
            (article.Before, article.BeforeMs, article.BeforeLevel, article.BeforeTopic) = (story.Article, story.Ms, story.LastLevel, story.Topic);
        (story.Article, story.Ms, story.Topic, story.Reporter) = (article.Id, now, lead.Topic, known.Reporter);
        story.LastLevel = PressTalk.Max(story.LastLevel, level);
        story.Level = story.LastLevel;
        story.Count++;
        return article;
    }

    /// <summary>Outro modelo, diferente do que este jornal usou da última vez no mesmo assunto.</summary>
    private static int NextWay(PressOutlet outlet, PressDesk desk, PressLead lead)
    {
        int ways = PressWords.Default.Ways(outlet, lead.Topic).Count;
        for (int i = desk.Editions.Count - 1; i >= 0 && ways > 1; i--)
            if (desk.Editions[i].Articles.FindLast(a => a.Topic == lead.Topic) is { } last) return (last.Way + 1 + (int)(lead.Id % (ways - 1))) % ways;
        return (int)(lead.Id % ways);
    }

    private static bool Lately(WorldState world, PressDesk desk, PressLead lead, long now)
    {
        long old = now - 21L * world.Calendar.HoursPerDay * WorldMillis.PerHour;
        for (int i = desk.Editions.Count - 1; i >= 0 && desk.Editions[i].Ms >= old; i--)
            if (desk.Editions[i].Articles.Exists(a => a.Topic == lead.Topic && a.City == lead.City)) return true;
        return false;
    }

    /// <summary>Este jornal já disse o nome de quem sofreu: a volta para casa só repete o que era público.</summary>
    private static bool Told(PressDesk desk, long victim) => desk.Editions.Exists(e => e.Articles.Exists(a => a.Victim == victim && a.Whom is not null));

    /// <summary>Só estes assuntos dizem o nome de quem sofreu; quem esteve no alto de um prédio, nunca.</summary>
    private static bool Named(string topic) => topic is "murder" or "kidnap" or "missing" or "kidnap-end" or "wedding" or "obituary";

    internal static string Payload(PressDesk desk, PressArticle a) => string.Create(CultureInfo.InvariantCulture,
        $"{a.Id}|{desk.Outlet}|{a.Topic}|{(a.Who is null ? -1 : a.Actor)}|{(a.Whom is null ? -1 : a.Victim)}|{a.X}|{a.Y}|{(int)a.Level}|{a.Reporter}|{a.City}");

    internal static bool Crime(string topic) => topic is "holdup" or "robbery" or PressWaves.Holdups or "murder" or "assault" or "theft" or "kidnap" or "verdict";

    internal static bool Rescue(string topic) => topic.StartsWith("rescue", StringComparison.Ordinal);
}
