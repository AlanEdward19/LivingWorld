using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;

namespace LivingWorld.Simulation.Players;

/// <summary>Um fato do estado da pessoa presa, já em palavras: o assunto, a frase e o que a preenche (<c>Slot</c>: nome, prazo ou lugar), que
/// só vale nesta frase. É tudo o que a conversa da mente pode afirmar.</summary>
public sealed record MindFact(string Topic, string Text, string? Slot = null);

/// <summary>Uma ordem que o corpo acabou de cumprir, vista pela pessoa: contra os valores dela (e contra quem), o que ela precisava,
/// o que faria por si, ou nada disso.</summary>
public sealed record MindOrder(string Kind, string? Target = null);

/// <summary>A mente da pessoa num instante: cópia de leitura, montada sob a trava do mundo e usada fora dela.</summary>
public sealed record MindSnapshot(long NpcId, string Name, Sex Sex, PossessionMind Rules, IReadOnlyList<MindFact> Facts, string Emotion, MindOrder? Order = null);

/// <summary>#207: o que a pessoa possuída sabe e sente, como fatos ditos por ela. Uma regra só para quem quer que esteja no corpo dela: a posse
/// plena do jogador e a posse por poder dentro do jogo, com o possuído NPC ou personagem de jogador. Só lê o mundo.</summary>
public static class MindState
{
    public const string Against = "order.against", Relief = "order.relief", Habit = "order.habit", Other = "order.other";

    private static PossessionMind Rules(WorldState world) => world.Players.Possession.Mind ?? PossessionMind.Default;

    /// <summary><paramref name="playerId"/> está na mente de <paramref name="body"/>? É de quem possui: o jogador que a conduz por posse
    /// plena, ou o que conduz o corpo que a possui por poder. O personagem próprio não é possuído pelo dono.</summary>
    public static bool Reads(WorldState world, string playerId, Npc body)
    {
        if (!body.IsAlive) return false;
        if (body.Captive is not null && body.ControllerId == playerId) return body.PlayerCharacterOf != playerId;
        return ControlMechanic.IsPossessed(world, body) && world.CarrierOf(body.Id)?.PossessedBy is { } owner
            && world.FindNpc(owner) is { } possessor && possessor.ControllerId == playerId;
    }

    /// <summary>A pessoa cuja mente <paramref name="playerId"/> alcança sem dizer qual: a do corpo dele, senão a primeira que o corpo dele
    /// possui por poder (menor id).</summary>
    public static Npc? HeldBy(WorldState world, string playerId)
    {
        if (PlayerCommands.ControlledBy(world, playerId) is not { } own) return null;
        if (Reads(world, playerId, own)) return own;
        if (!world.Extraordinary.Enabled) return null;
        return world.ExtraordinaryCarriers.Where(c => c.PossessedBy == own.Id).OrderBy(c => c.CarrierId.Value)
            .Select(c => world.FindNpc(c.CarrierId)).OfType<Npc>().FirstOrDefault(n => Reads(world, playerId, n));
    }

    /// <summary>A mente agora; nula se ninguém possui <paramref name="npc"/>.</summary>
    public static MindSnapshot? Of(WorldState world, Npc npc, MindOrder? order = null)
    {
        if (npc.Captive is null && !ControlMechanic.IsPossessed(world, npc)) return null;
        long tick = world.CurrentDate.TotalHours;
        var rules = Rules(world);
        var affect = PsycheMechanic.AffectOf(world, npc, tick);
        var facts = new List<MindFact>();
        void Say(string topic, string key, string? name = null, string? time = null, string? place = null) =>
            facts.Add(new MindFact(topic, Fill(rules.Text(key), npc.Sex, name, time, place), name ?? time ?? place));

        int distress = npc.Captive?.Distress ?? 0;
        var hurt = npc.Captive is { LastObjectionTarget: >= 0 } mind ? world.FindNpc(new NpcId(mind.LastObjectionTarget)) : null;
        // #209: a pessoa não entrega de graça o nome que quem a possui ainda não sabe; persuadida ou vendo-o errar, ele aprende e ela passa a dizer
        if (hurt is not null)
            if (PossessorLore.NameUnknown(world, npc, hurt)) Say("objection", "objection.any");
            else Say("objection", "objection", hurt.Name);
        if (distress >= 60) Say("distress.high", "distress.high");
        else if (distress >= 20) Say("distress.some", "distress.some");

        var needs = new (string Topic, int Level)[]
        {
            ("hunger", npc.HungerAt(tick)), ("thirst", npc.ThirstAt(tick)), ("sleep", npc.SleepAt(tick)), ("social", npc.SocialAt(tick)),
        };
        foreach (var (topic, _) in needs.Where(n => n.Level < rules.NeedBelow).OrderBy(n => n.Level)) Say(topic, topic);
        var feelings = new (string Topic, double Level)[]
        {
            ("grief", affect.Grief), ("fear", affect.Fear), ("anger", affect.Anger), ("joy", affect.Joy), ("shame", affect.Shame),
        };
        var felt = feelings.Where(f => f.Level >= rules.FeelingFloor && f.Level > 0).OrderByDescending(f => f.Level).ToList();
        foreach (var (topic, _) in felt) Say(topic, topic);

        if (npc.Captive is null && PossessionContest.On(world))
        {
            bool holds = PossessionContest.Resistance(world, npc, tick) >= PossessionContest.Rules(world).RefuseFactor * PossessionContest.Control(world, npc, tick);
            Say(holds ? "resist" : "spent", holds ? "resist" : "spent");
        }
        Say("want", hurt is not null && distress > 0 ? "want.stop" : "want.body");
        if ((npc.Captive?.SinceTick ?? npc.Will?.SinceTick) is { } since) Say("since", "since", time: Span(rules, tick - since, world.Calendar.HoursPerDay));
        if (npc.Health < rules.WeakBelow) Say("weak", "weak");
        foreach (var other in Household(world, npc).Take(4))
            if (!PossessorLore.NameUnknown(world, npc, other.Who)) Say(other.Topic, other.Topic, other.Who.Name);
            else if (facts.All(f => f.Topic != other.Topic)) Say(other.Topic, other.Topic + ".any");
        if (npc.Household is { } home && world.FindHousehold(home) is { IsHomeless: false } && world.FindCity(npc.City) is { } city)
            Say("home", "home", place: city.Name);

        if (PossessorLore.LevelOf(world, npc) == MindLevel.Open && Secret(world, npc) is { } loved) Say("secret.love", "secret.love", loved.Name); // #1462: só a mente aberta

        string emotion = felt.Count == 0 ? distress >= 20 ? "concerned" : "neutral" : felt[0].Topic switch
        {
            "grief" or "shame" => "sad",
            "fear" => "afraid",
            "anger" => "angry",
            _ => "happy",
        };
        return new MindSnapshot(npc.Id.Value, npc.Name, npc.Sex, rules, facts, emotion, order);
    }

    /// <summary>Como a pessoa vê a ordem que o corpo dela acabou de cumprir. <paramref name="before"/> é a mente presa de antes do comando: se
    /// ela contou mais uma objeção, a ordem foi contra os valores dela (a regra é a da posse, não uma lista de ações).
    /// <paramref name="urgent"/> é a necessidade que mais apertava antes.</summary>
    public static MindOrder Judge(WorldState world, Npc npc, CaptiveMind before, ActionType? action, ActionType? urgent)
    {
        if (npc.Captive is { } now && now.Objections > before.Objections)
            return new MindOrder(Against, now.LastObjectionTarget >= 0 && world.FindNpc(new NpcId(now.LastObjectionTarget)) is { } hurt
                && !PossessorLore.NameUnknown(world, npc, hurt) ? hurt.Name : null);
        if (action is { } done && done == urgent) return new MindOrder(Relief);
        var stage = world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate));
        var habit = LivingWorld.Simulation.Careers.CareerRoutine.Now(world, npc, world.ActionCatalog, npc.Profession == ProfessionType.None ? null : npc.Profession, stage);
        return new MindOrder(action is { } same && same == habit ? Habit : Other);
    }

    /// <summary>O que resolveria a necessidade que mais aperta agora; nulo se nenhuma aperta.</summary>
    public static ActionType? Urgent(WorldState world, Npc npc)
    {
        long tick = world.CurrentDate.TotalHours;
        var (action, level) = new (ActionType, int)[]
        {
            (ActionType.Eat, Math.Min(npc.HungerAt(tick), npc.ThirstAt(tick))), (ActionType.Sleep, npc.SleepAt(tick)), (ActionType.Socialize, npc.SocialAt(tick)),
        }.MinBy(n => n.Item2);
        return level < Rules(world).NeedBelow ? action : null;
    }

    /// <summary>De quem ela gosta e não diz: o maior afeto por alguém de fora da família, a partir do vínculo próximo.</summary>
    private static Npc? Secret(WorldState world, Npc npc) =>
        world.RelationshipsFrom(npc.Id) is not { } ties ? null
            : world.RelationshipTargetsOf(npc.Id).Zip(ties).Where(t => t.Second.Affection >= Disappearance.CloseBond)
                .Select(t => (Who: world.FindNpc(t.First), t.Second.Affection)).Where(t => t.Who is { IsAlive: true } who && !PossessorLore.Family(npc, who))
                .OrderByDescending(t => t.Affection).ThenBy(t => t.Who!.Id.Value).Select(t => t.Who).FirstOrDefault();

    private static IEnumerable<(string Topic, Npc Who)> Household(WorldState world, Npc npc)
    {
        if (npc.Spouse is { } wed && world.FindNpc(wed) is { IsAlive: true } spouse) yield return ("spouse", spouse);
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } home) yield break;
        foreach (var other in home.Members.OrderBy(m => m.Value).Select(world.FindNpc).OfType<Npc>())
            if (other.IsAlive && other.Id != npc.Id && other.Id != npc.Spouse)
                yield return (other.Id == npc.MotherId || other.Id == npc.FatherId ? "parent" : PlayerOrders.DependentChild(world, npc, other) ? "child" : "housemate", other);
    }

    private static string Span(PossessionMind rules, long hours, int perDay)
    {
        string N(long n) => n.ToString(CultureInfo.InvariantCulture);
        return hours < 1 ? rules.Text("time.now")
            : hours == 1 ? rules.Text("time.hour")
            : hours < perDay ? rules.Text("time.hours").Replace("{time}", N(hours))
            : hours < 2 * perDay ? rules.Text("time.day")
            : rules.Text("time.days").Replace("{time}", N(hours / perDay));
    }

    /// <summary>Preenche a frase: nome, tempo e lugar do estado, e <c>{ele|ela}</c> pelo sexo de quem fala.</summary>
    internal static string Fill(string text, Sex sex, string? name = null, string? time = null, string? place = null)
    {
        text = text.Replace("{name}", name ?? "").Replace("{time}", time ?? "").Replace("{place}", place ?? "");
        for (int open = text.IndexOf('{'); open >= 0; open = text.IndexOf('{', open + 1))
        {
            int bar = text.IndexOf('|', open), close = text.IndexOf('}', open);
            if (bar < 0 || close < bar) break;
            text = text[..open] + Gendered.Pick(text[(open + 1)..bar], text[(bar + 1)..close], sex) + text[(close + 1)..];
        }
        return text;
    }
}
