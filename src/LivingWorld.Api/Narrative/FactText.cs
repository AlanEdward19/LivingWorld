using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Narrative;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Trajectory;

namespace LivingWorld.Api.Narrative;

/// <summary>Um fato na língua de quem joga (#125): "No dia 3 do mês 2 do ano 6: Um habitante faleceu (Ana)". O registro do motor
/// (<c>7|fome|cidade</c>) nunca sai daqui. Crime vai sem nome: quem o cometeu pode não ter sido visto por ninguém.</summary>
public static class FactText
{
    public static string Of(WorldState world, Fact fact)
    {
        var when = WorldDate.FromHours(world.Calendar, fact.Tick);
        string text = $"No dia {when.Day + 1} do mês {when.Month + 1} do ano {CalendarText.ShownYear(when.Year)}: {LivingEventPresentationCatalog.Describe(fact.Kind)}";
        if (!FactPeople.AreRight(fact, world) || CrimeEventNarrator.Describe(world, new WorldEvent(fact.Tick, fact.Kind, fact.Payload)) is not null) return text;
        var names = fact.Participants.Select(id => world.FindNpc(id)?.Name ?? world.ColdArchive.Lookup(id.Value)?.Name).OfType<string>().Distinct().ToList();
        return names.Count == 0 ? text : $"{text} ({string.Join(", ", names)})";
    }

    /// <summary>As afirmações com o texto trocado; a que não aponta fato conhecido fica como veio.</summary>
    public static IReadOnlyList<NarrativeClaimDto> Claims(WorldState world, IEnumerable<NarrativeClaim> claims) =>
        claims.Select(c => new NarrativeClaimDto(c.EventIds is [var id] && world.FindFact(new FactId(id)) is { } fact ? Of(world, fact) : c.Text, c.EventIds)).ToList();

    /// <summary>A prosa é a soma das afirmações; sem nenhuma, vale o aviso que o motor escreveu.</summary>
    public static string Prose(IReadOnlyList<NarrativeClaimDto> claims, string empty) =>
        claims.Count == 0 ? empty : string.Join(" ", claims.Select(c => c.Text + "."));
}
