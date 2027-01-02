using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Emergencies;

/// <summary>#1369: uma cena em que alguém precisa de ajuda. <see cref="Kind"/>: <c>holdup</c> (assalto na rua), <c>robbery</c> (roubo a caixa), <c>ledge</c> (alguém no alto de um prédio),
/// <c>fall</c> (alguém caindo), <c>plane</c> (avião em pane) e <c>flight</c> (o avião que só passa). <see cref="Stage"/>: <c>coming</c> (a caminho) ou <c>on</c>.</summary>
public sealed record EmergencyScene(long Id, string Kind, long Who, int X, int Y, long StartMs, long EndMs, string Cause)
{
    public const string Holdup = "holdup", Robbery = "robbery", Ledge = "ledge", Fall = "fall", Plane = "plane", Flight = "flight", Coming = "coming", On = "on";

    public string Stage { get; init; } = Coming;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<long>? Held { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Building { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double HeightM { get; init; }

    /// <summary>Do avião: de onde a cena começa (<c>X</c>, <c>Y</c> é onde ela acaba) e a linha.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int FromX { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int FromY { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Line { get; init; }

    /// <summary>Quanto a pessoa no alto já se acalmou (0–100), quem falou com ela por último e quando.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Calm { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long TalkedMs { get; init; }

    /// <summary>Quem veio ajudar (o vizinho a caminho, o herói que segura o avião); 0 e menos = ninguém (guardado como id + 1).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long HelperPlus { get; init; }
    [JsonIgnore] public long Helper => HelperPlus - 1;

    /// <summary>#1566: as moedas que o assalto levou; só vale para quem conta o fim da cena.</summary>
    [JsonIgnore] public long Taken { get; init; }

    [JsonIgnore] public bool Aircraft => Kind is Plane or Flight;

    /// <summary>Onde (células) e a que altura (m) a cena está agora.</summary>
    public (double X, double Y, double H) At(long now)
    {
        if (!Aircraft) return (X + 0.5, Y + 0.5, HeightM);
        double k = EndMs <= StartMs ? 1 : Math.Clamp((now - StartMs) / (double)(EndMs - StartMs), 0, 1);
        return (FromX + 0.5 + (X - FromX) * k, FromY + 0.5 + (Y - FromY) * k, Kind == Flight ? HeightM : HeightM * (1 - k * k));
    }
}

/// <summary>#1369: um avião da linha: o desgaste (milésimos) e o dia da última revisão.</summary>
public sealed record PlaneWear(string Line, int WearPm, long ServicedDay);

/// <summary>#1369: como uma emergência acabou, na frase que o povo conta. <see cref="Good"/>: ninguém se perdeu.</summary>
public sealed record EmergencyEnd(long Id, string Kind, long AtMs, int X, int Y, string Text, bool Good);

/// <summary>#1426: o último assalto a este lugar: dali a uns meses ele fica alerta, e a gaveta levada enche de novo aos poucos. <see cref="TakenMs"/>: se o último foi impedido, quando a levaram antes
/// (-1: nunca).</summary>
public sealed record RobbedTill(long Shop, long AtMs)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? TakenMs { get; init; }
}

/// <summary>#1426: quem pediu ajuda aos seus, e em que dia.</summary>
public sealed record AskedOwn(long Npc, long Day);

public sealed record EmergencyLedger
{
    private const int Told = 12;

    public long NextId { get; init; } = 1;
    public IReadOnlyList<EmergencyScene> Scenes { get; init; } = [];
    public IReadOnlyList<PlaneWear> Planes { get; init; } = [];
    public IReadOnlyList<EmergencyEnd> Ends { get; init; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<RobbedTill>? Robbed { get; init; }

    /// <summary>#1426: os pedidos de ajuda que ainda contam; nulo = nenhum.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<AskedOwn>? Asked { get; init; }

    public EmergencyScene? Find(long id)
    {
        foreach (var scene in Scenes) if (scene.Id == id) return scene;
        return null;
    }

    internal EmergencyLedger Put(EmergencyScene scene) => this with { NextId = Math.Max(NextId, scene.Id + 1), Scenes = [.. Scenes.Where(s => s.Id != scene.Id).Append(scene).OrderBy(s => s.Id)] };
    internal EmergencyLedger Close(EmergencyScene scene, EmergencyEnd? end) => this with { Scenes = [.. Scenes.Where(s => s.Id != scene.Id)], Ends = end is null ? Ends : [.. Ends.Append(end).TakeLast(Told)] };
    internal EmergencyLedger Put(RobbedTill hit) => this with { Robbed = [.. (Robbed ?? []).Where(r => r.Shop != hit.Shop).Append(hit).OrderBy(r => r.Shop)] };
    /// <summary>Guarda o pedido e esquece os de <paramref name="days"/> dias ou mais.</summary>
    internal EmergencyLedger Put(AskedOwn ask, int days) => this with { Asked = [.. (Asked ?? []).Where(a => a.Npc != ask.Npc && ask.Day - a.Day < days).Append(ask).OrderBy(a => a.Npc)] };
    internal EmergencyLedger Put(PlaneWear plane) => this with { Planes = [.. Planes.Where(p => p.Line != plane.Line).Append(plane).OrderBy(p => p.Line, StringComparer.Ordinal)] };
}
