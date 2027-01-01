using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs.Presentation;

namespace LivingWorld.Api.Visual.Scope;

/// <summary>#1371: a aparência do mundo como cada um pode recebê-la. A linha do trem e o feitio dos prédios escondidos dizem onde eles ficam: só vão a quem os acha.</summary>
public static class PresentationVeil
{
    public static WorldPresentation For(WorldState world, long? viewer)
    {
        var all = world.Presentation ?? WorldPresentation.Empty;
        if (all is { Places: null, Rails: null }) return all;
        IReadOnlyList<StudyHidden> hidden = viewer is null ? world.Extraordinary.Study?.Hidden ?? [] : ScopeVeil.PlacesFor(world, viewer);
        if (hidden.Count == 0) return all;
        return all with { Places = Some(all.Places?.Where(p => Shown(p.Type))), Rails = Some(all.Rails?.Where(r => !At(r.From) && !At(r.To))) };

        bool At(IReadOnlyList<int> cell) => ScopeVeil.Covers(hidden, new CellCoord(cell[0], cell[1]));
        bool Shown(int type) => world.Workplaces.Any(w => w.LocationType.Id == type && !ScopeVeil.Covers(hidden, w.Location));
    }

    private static IReadOnlyList<T>? Some<T>(IEnumerable<T>? items) => items?.ToList() is { Count: > 0 } kept ? kept : null;
}
