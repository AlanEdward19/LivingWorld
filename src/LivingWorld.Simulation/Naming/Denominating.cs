using LivingWorld.Domain.Naming;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Naming;

/// <summary>#61: a denominação (uma cultura deu nome a uma coisa) e o que ela muda. O texto nunca passa por aqui.</summary>
public static class Denominating
{
    public static string OfDesign(WorldState world, int designId) =>
        FormattableString.Invariant($"design:{world.Invention?.RootOf(designId) ?? designId}");

    public static string OfTechnology(string category, string key) => $"technology:{category}:{key}";

    public static string OfLineage(int lineage) => FormattableString.Invariant($"lineage:{lineage}");

    /// <summary>Registra que <paramref name="culture"/> deu nome a <paramref name="entity"/>; nulo se já tinha dado.</summary>
    internal static Denomination? Give(WorldState world, TickContext ctx, string entity, int culture, long? by)
    {
        if (world.Denominations?.Find(entity, culture) is not null) return null;
        var names = world.DenominationsToWrite();
        var rng = ctx.OneShot($"denomination-{culture}-{entity}");
        int token;
        do token = (int)(rng.NextDouble() * int.MaxValue); while (names.HasToken(token));
        var given = new Denomination(entity, culture, token, ctx.CurrentTick, by);
        names.Add(given);
        return given;
    }

    /// <summary>Quanto da fidelidade fica (‰) quando <paramref name="teacher"/> ensina o design a <paramref name="learner"/>: tudo se o povo de
    /// quem aprende o chama pelo mesmo nome ou se ele já sabe uma variação; menos com outro nome; menos ainda sem palavra nenhuma.</summary>
    internal static int UnderstoodPm(WorldState world, Npc teacher, Npc learner, int designId)
    {
        if (world.EmergentNameRules is not { } rules) return 1000;
        string entity = OfDesign(world, designId);
        foreach (var known in world.Invention!.KnownBy(learner.Id.Value))
            if (OfDesign(world, known.DesignId) == entity) return 1000;
        if (world.Denominations?.Find(entity, learner.Culture.Id) is not { } word) return 1000 - rules.NoWordLossPm;
        return world.Denominations.Find(entity, teacher.Culture.Id) is { } said && said.Token == word.Token ? 1000 : 1000 - rules.OtherWordLossPm;
    }
}
