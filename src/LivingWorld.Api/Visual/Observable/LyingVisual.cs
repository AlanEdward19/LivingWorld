using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Visual.Observable;

/// <summary>#1188: o corpo de quem morreu, no chão onde o motor o tem (células, com a fração), com a aparência que tinha. <c>WayX/WayY</c> = o rumo da
/// queda (0,0 = caiu no lugar); <c>BuildingId</c> = morreu dentro (o interior dele o mostra). #1461: <c>Stage</c> ausente = caído; <c>carried</c> (nos braços de
/// <c>Bearer</c>), <c>wake</c>, <c>grave</c> (com <c>Marker</c>) ou <c>remains</c>.</summary>
public sealed record LyingVisual(long Id, double X, double Y, double WayX, double WayY, long DiedAtMs, long UntilAtMs,
    Appearance? Appearance, NpcObservable Observable,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? BuildingId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Stage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Bearer = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Marker = null)
{
    /// <summary>O registro de quem já não se mexe é sempre o mesmo objeto: o túmulo não se projeta de novo a cada passo do mundo.</summary>
    private static readonly ConditionalWeakTable<Burial, LyingVisual> Settled = new();

    public static IReadOnlyList<LyingVisual> In(ObservableContext ctx, Func<CellCoord, bool> inScope)
    {
        if (ctx.World.LyingDead is null && ctx.World.Burials is null) return [];
        var list = new List<LyingVisual>();
        foreach (var body in ctx.World.LyingDead ?? [])
            if (inScope(LyingBodies.CellOf(body)) && ctx.World.FindNpc(new NpcId(body.NpcId)) is { } npc)
                list.Add(new LyingVisual(body.NpcId, body.X / 1000.0, body.Y / 1000.0, body.WayX / 1000.0, body.WayY / 1000.0, body.DiedMs, body.UntilMs,
                    npc.Appearance, ObservableProjector.Npc(ctx, npc), LyingBodies.InsideOf(ctx.World, body)?.Building.Value));
        foreach (var burial in ctx.World.Burials ?? [])
        {
            var cell = new CellCoord((int)Math.Floor(burial.X / 1000.0), (int)Math.Floor(burial.Y / 1000.0));
            if (!inScope(cell) || burial.Stage == BurialStage.Grave && PlayerGround.BuildingIdAt(ctx.World, cell) is not null) continue; // ergueram uma casa por cima
            if (Settled.TryGetValue(burial, out var same)) list.Add(same);
            else if (ctx.World.FindNpc(new NpcId(burial.NpcId)) is { } npc)
            {
                var visual = new LyingVisual(burial.NpcId, burial.X / 1000.0, burial.Y / 1000.0, 0, 0, burial.DiedMs, 0, npc.Appearance, ObservableProjector.Npc(ctx, npc),
                    burial.Inside?.Building.Value, burial.Stage.ToString().ToLowerInvariant(), burial.Bearer, burial.Stage == BurialStage.Grave ? burial.Marker : null);
                Settled.AddOrUpdate(burial, visual);
                list.Add(visual);
            }
        }
        list.Sort((a, b) => a.Id.CompareTo(b.Id));
        return list;
    }
}
