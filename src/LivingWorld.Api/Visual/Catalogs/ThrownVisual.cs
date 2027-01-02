using System.Text.Json.Serialization;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Api.Visual.Catalogs;

/// <summary>#1191: um trecho do trajeto do corpo: <c>Kind</c> é <c>air</c>, <c>slide</c> (freia até parar) ou <c>wade</c> (sai dali por si); acaba no instante
/// <c>EndMs</c> (ms de mundo), no ponto em células do mundo (com fração) e na altura <c>H</c> (m). <c>Apex</c>: o quanto o arco sobe acima da reta (m).
/// <c>Wall</c>: acaba num choque.</summary>
public sealed record ThrownLegVisual(string Kind, long EndMs, double X, double Y, double H,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Apex,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Wall);

/// <summary>#1191: o corpo que um impacto está movendo, ou que deixou no chão: como respondeu (<c>stagger</c>, <c>step</c>, <c>fall</c>, <c>throw</c>; <c>hold</c>: preso no gelo), a causa, o
/// rumo (vetor de tamanho 1) e a velocidade (m/s) do impulso, de onde saiu, os trechos do trajeto, quando para (<c>LandMs</c>) e quando se
/// levanta (<c>UpMs</c>). <c>Said</c> e <c>Color</c>: o que dizer do disparo e a cor dele, do dado. O cliente só desenha: o corpo acaba no fim do último trecho.</summary>
public sealed record ThrownVisual(string How, string Cause, long StartMs, long LandMs, long UpMs, double WayX, double WayY, double Speed,
    double X, double Y, double H, ValueList<ThrownLegVisual> Legs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? By,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Out,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Said = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Color = null)
{
    /// <summary>#1426: o que se diz e a cor de um tipo de dano neste mundo; nulo para o tipo sem dado.</summary>
    public static ElementLook? LookOf(WorldState world, string? type) => type is null ? null : world.Players.ElementsNow.Looks.GetValueOrDefault(type);

    /// <summary>Nulo para quem está de pé. Reaproveita o anterior enquanto nada muda (o delta compara por referência).</summary>
    public static ThrownVisual? Of(WorldState world, Npc npc, ThrownVisual? previous = null)
    {
        if (LivingWorld.Simulation.Extraordinary.Realtime.PowerElements.IsIced(world, npc)) // #1426: preso no gelo: não sai do lugar, e o anel conta o que falta
        {
            var ice = npc.Combat!;
            if (previous is { How: "hold" } && previous.StartMs == ice.IcedAtMs && previous.UpMs == ice.IcedUntilMs) return previous;
            return new ThrownVisual("hold", "gelo", ice.IcedAtMs, ice.IcedUntilMs, ice.IcedUntilMs, 0, 0, 0, 0, 0, 0, ValueList<ThrownLegVisual>.Of([]), null, false,
                Color: world.Players.ElementsNow.Cold.Select(type => LookOf(world, type)).FirstOrDefault(look => look is not null)?.Color);
        }
        if (LivingWorld.Simulation.Players.Impacts.ThrownOf(world, npc) is not { } t || t.UpMs <= world.CurrentDate.TotalMilliseconds) return null;
        if (previous is not null && previous.StartMs == t.StartMs && previous.UpMs == t.UpMs) return previous;
        const double cell = FinePose.PerCell;
        return new ThrownVisual(t.How.ToString().ToLowerInvariant(), t.Cause, t.StartMs, t.LandMs, t.UpMs, t.WayX / 1000.0, t.WayY / 1000.0, t.Cmps / 100.0,
            t.FromX / cell, t.FromY / cell, t.FromCm / 100.0,
            ValueList<ThrownLegVisual>.Of(t.Legs.Select(l => new ThrownLegVisual(l.Kind.ToString().ToLowerInvariant(), l.EndMs, l.X / cell, l.Y / cell, l.Cm / 100.0, l.ApexCm / 100.0, l.Wall)).ToList()),
            t.Unseen ? null : t.By, t.Out, LookOf(world, t.Element)?.Said, LookOf(world, t.Element)?.Color);
    }
}
