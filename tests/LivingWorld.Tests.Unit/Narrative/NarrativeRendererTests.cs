using LivingWorld.Domain.Narrative;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Narrative;

namespace LivingWorld.Tests.Unit.Narrative;

/// <summary>Fase 12, T4: <see cref="NarrativeRenderer"/> (NARR-08): a prosa sai do template determinístico, só com o que está ancorado em evento.
/// #1458: nenhuma LLM a reescreve.</summary>
public class NarrativeRendererTests
{
    private static NarrativeDraft MakeDraft() => new(
        Location: new CityId(Guid.NewGuid()), PeriodStartTick: 0, PeriodEndTick: 100,
        Claims: [new NarrativeClaim("A vila sofreu uma seca de 3 anos.", [1, 2])]);

    [Fact]
    public void Render_uses_deterministic_template_from_approved_claims()
    {
        var draft = MakeDraft();

        var doc = NarrativeRenderer.Render(new NarrativeId(1), NarrativeType.Chronicle, draft);

        Assert.Equal("A vila sofreu uma seca de 3 anos.", doc.Prose);
        Assert.Single(doc.Claims);
        Assert.Equal(new long[] { 1, 2 }, doc.Claims[0].EventIds);
    }

    [Fact]
    public void Render_is_deterministic_across_calls()
    {
        var draft = MakeDraft();

        var doc1 = NarrativeRenderer.Render(new NarrativeId(1), NarrativeType.Chronicle, draft);
        var doc2 = NarrativeRenderer.Render(new NarrativeId(1), NarrativeType.Chronicle, draft);

        Assert.Equal(doc1.Prose, doc2.Prose);
    }

    [Fact]
    public void Render_drops_unanchored_claims_from_both_prose_and_document_structure()
    {
        var draft = new NarrativeDraft(new CityId(Guid.NewGuid()), 0, 100, Claims:
        [
            new NarrativeClaim("evento ancorado", [1]),
            new NarrativeClaim("nada digno de nota", []),
        ]);

        var doc = NarrativeRenderer.Render(new NarrativeId(2), NarrativeType.Chronicle, draft);

        Assert.Single(doc.Claims);
        Assert.Equal("evento ancorado", doc.Claims[0].Text);
        Assert.DoesNotContain("nada digno de nota", doc.Prose);
    }

    [Fact]
    public void Render_with_no_approved_claims_falls_back_to_a_fixed_notice_without_throwing()
    {
        var draft = new NarrativeDraft(null, 0, 100, Claims: [new NarrativeClaim("sem lastro", [])]);

        var doc = NarrativeRenderer.Render(new NarrativeId(3), NarrativeType.Chronicle, draft);

        Assert.Empty(doc.Claims);
        Assert.Equal("sem registros ancorados para este período.", doc.Prose);
    }
}
