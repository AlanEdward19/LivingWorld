using System.Globalization;
using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Api.Visual.Events;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.History;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Players;

/// <summary>#1465: a lista de acontecimentos de quem conduz um corpo: só o que o personagem guarda na cabeça (<c>Psyche.Heard</c>, #144), na versão
/// dele, que pode ter chegado trocada. Nunca o registro do mundo: o que ele não viu nem ouviu não está aqui, e o que ele não sabe do que ouviu a
/// frase não diz. Só lê.</summary>
public static class PlayerNews
{
    public static IReadOnlyList<NotableVisualEvent> Of(WorldState world, Npc npc, PresentationNames names)
    {
        var news = new List<NotableVisualEvent>();
        foreach (var heard in npc.Psyche?.Heard ?? [])
            if (world.FindFact(new FactId(heard.Fact)) is { } fact && Told(world, npc, names, heard, fact) is { } line) news.Add(line);
        return [.. news.OrderBy(n => n.Tick).ThenBy(n => n.EventId)];
    }

    private static NotableVisualEvent? Told(WorldState world, Npc npc, PresentationNames names, in HeardFact heard, Fact fact)
    {
        var evt = new WorldEvent(fact.Tick, fact.Kind, fact.Payload);
        var kind = EventSentences.Default.Kinds[fact.Kind];
        long who = heard.Who, whom = heard.Whom, self = npc.Id.Value;
        if (Visual.Scope.ScopeVeil.Hushes(world, npc, fact.Kind, heard.Hops)) return null; // #1371: assunto do povo escondido, para quem é de fora
        if (DidIt(fact, self) || KilledThem(world, fact, self)) return null; // o que ele mesmo faz não é notícia
        var truth = EventInvolvementReader.Read(world, evt);
        if (truth.RecordOnly) return null; // o que a lista não conta a ninguém com detalhe, o personagem não recebe

        bool lived = heard.Hops == 0 && fact.Participants.Contains(npc.Id);
        var fields = fact.Payload.Split('|');
        // em que campos estão as pessoas do relato: as mesmas que o motor pôs no fato, na mesma ordem
        int first = FieldOf(fact, fields, 0), second = FieldOf(fact, fields, 1);
        if (heard.What == WorldEventKind.RunnerSeen && heard.Hops == 0 && !lived) (first, second) = (0, -1); // viu com os próprios olhos: o nome é o que ele reconheceu
        var voice = new EventVoice(
            i => i == first ? Named(i, who) : i == second ? Named(i, whom) : lived && i < fields.Length && long.TryParse(fields[i], out long id) ? Known(id) : null,
            i => lived && i < fields.Length ? fields[i] : null,
            other => other.Id == self ? (other.Name, true)
                : other.Npc is { } person ? PossessorLore.Acquainted(world, npc, person) ? (PossessorLore.NameFor(world, npc, person), true) : (EventTeller.Describe(other, fact.Tick, names), false)
                : (EventTeller.Describe(other, fact.Tick, names), false),
            KnowsPlace: heard.Hops == 0 || heard.Place is not null, First: Known(who), Then: fact);
        if (kind.Young is { } young && young.Sentence.Many != kind.Main.Many && EventTeller.Shields(world, evt, kind, voice)) return null;
        var told = EventTeller.Tell(world, evt, truth, names, voice, WeightFor(world, npc, heard));
        return new NotableVisualEvent(heard.When, fact.Kind, LivingEventPresentationCatalog.Describe(evt), heard.Place)
        {
            EventId = heard.Fact,
            Told = told with { Source = SourceOf(world, npc, heard, lived, names) },
        };

        // o boato que trocou a criança por gente feita: ele sabe que nasceu alguém, não quem
        long? Named(int field, long id) => fact.Kind == WorldEventKind.Birth && field == 0 && id >= 0
            && EventTeller.Find(world, id) is { } born && EventTeller.AgeAt(born, fact.Tick) > 0 ? null : Known(id);
    }

    /// <summary>Foi ele que fez, pela verdade do fato: o boato que culpa outro não lhe conta nada, e o que o culpa sem razão é notícia.</summary>
    private static bool DidIt(Fact fact, long self)
    {
        var kind = EventSentences.Default.Kinds[fact.Kind];
        if (kind.Deed.Count == 0) return false;
        var fields = fact.Payload.Split('|');
        return kind.Deed.Any(i => i < fields.Length && long.TryParse(fields[i], out long id) && id == self)
            && (kind.DeedWhen.Count == 0 || kind.DeedWhen.Any(w => w.Split('=') is [var i, var value] && int.Parse(i, CultureInfo.InvariantCulture) is var at && at < fields.Length && fields[at] == value));
    }

    /// <summary>A morte por agressão só guarda quem morreu; quem matou está no golpe da mesma hora, ou no caso que a justiça abriu.</summary>
    private static bool KilledThem(WorldState world, Fact fact, long self)
    {
        if (fact.Kind != WorldEventKind.Homicide || fact.Participants is not [var dead, ..]) return false;
        if (world.Crime?.Cases.Exists(c => c.Offender == self && c.Victim == dead.Value && c.Kind == CrimeKind.Homicide) == true) return true;
        for (int i = world.Facts.Count - 1; i >= 0 && world.Facts[i].Tick >= fact.Tick; i--)
            if (world.Facts[i] is { Kind: WorldEventKind.Assault or WorldEventKind.CombatResolved or WorldEventKind.BodyThrown } blow && blow.Tick == fact.Tick
                && blow.Payload.Split('|').ElementAtOrDefault(blow.Kind == WorldEventKind.BodyThrown ? 0 : 1) == dead.Value.ToString(CultureInfo.InvariantCulture)
                && DidIt(blow, self)) return true;
        return false;
    }

    private static long? Known(long id) => id >= 0 ? id : null;

    private static int FieldOf(Fact fact, string[] fields, int participant)
    {
        if (participant >= fact.Participants.Count || EventPeople.FieldsOf(fact.Kind) is not { } people) return -1;
        string id = fact.Participants[participant].Value.ToString(CultureInfo.InvariantCulture);
        foreach (int i in people)
            if (i < fields.Length && fields[i].Split(',').Contains(id)) return i;
        return -1;
    }

    private static int WeightFor(WorldState world, Npc npc, in HeardFact heard)
    {
        var near = EventSentences.Default.Nearness;
        int closest = 0;
        foreach (long id in new[] { heard.Who, heard.Whom })
        {
            if (id < 0) continue;
            closest = Math.Max(closest, id == npc.Id.Value ? near.Self
                : world.FindNpc(new NpcId(id)) is not { } other ? 0
                : IsFamily(npc, other) ? near.Family : PossessorLore.Acquainted(world, npc, other) ? near.Known : 0);
        }

        return Math.Clamp(heard.Magnitude + closest, 0, 100);
    }

    private static bool IsFamily(Npc npc, Npc other) =>
        (npc.Household is { } home && other.Household == home) || npc.Spouse == other.Id || npc.MotherId == other.Id || npc.FatherId == other.Id
        || other.MotherId == npc.Id || other.FatherId == npc.Id;

    private static string SourceOf(WorldState world, Npc npc, in HeardFact heard, bool lived, PresentationNames names)
    {
        if (lived) return "Aconteceu com você";
        if (heard.Hops == 0) return "Você viu";
        if (heard.From < 0 || world.FindNpc(new NpcId(heard.From)) is not { } teller) return "Contaram para você";
        string name = PossessorLore.Acquainted(world, npc, teller) ? PossessorLore.NameFor(world, npc, teller)
            : EventTeller.Describe(EventTeller.Find(world, teller.Id.Value)!, heard.Tick, names);
        return $"{char.ToUpperInvariant(name[0])}{name[1..]} contou para você";
    }
}
