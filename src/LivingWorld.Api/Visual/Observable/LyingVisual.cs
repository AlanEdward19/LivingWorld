using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Visual.Observable;

/// <summary>#1188: o corpo de quem morreu, no chão onde o motor o tem (células, com a fração), com a aparência que tinha. <c>WayX/WayY</c> = o rumo da
/// queda (0,0 = caiu no lugar); <c>BuildingId</c> = morreu dentro (o interior dele o mostra).</summary>
public sealed record LyingVisual(long Id, double X, double Y, double WayX, double WayY, long DiedAtMs, long UntilAtMs,
    Appearance? Appearance, NpcObservable Observable,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? BuildingId = null)
{
    public static IReadOnlyList<LyingVisual> In(ObservableContext ctx, Func<CellCoord, bool> inScope)
    {
        if (ctx.World.LyingDead is not { } bodies) return [];
        var list = new List<LyingVisual>(bodies.Count);
        foreach (var body in bodies)
            if (inScope(LyingBodies.CellOf(body)) && ctx.World.FindNpc(new NpcId(body.NpcId)) is { } npc)
                list.Add(new LyingVisual(body.NpcId, body.X / 1000.0, body.Y / 1000.0, body.WayX / 1000.0, body.WayY / 1000.0, body.DiedMs, body.UntilMs,
                    npc.Appearance, ObservableProjector.Npc(ctx, npc), LyingBodies.InsideOf(ctx.World, body)?.Building.Value));
        list.Sort((a, b) => a.Id.CompareTo(b.Id));
        return list;
    }
}
