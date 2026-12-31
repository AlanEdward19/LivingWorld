using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;

namespace LivingWorld.Simulation.Llm;

/// <summary>#144: em palavras, o que o NPC viu ou ouviu contar, para a fala. Só apresentação: usa a versão <b>dele</b> (que pode ter vindo
/// errada), nunca o fato. Tipo sem frase pronta fica de fora.</summary>
internal static class HeardFactText
{
    public static IReadOnlyList<string> Of(WorldState world, Npc npc)
    {
        if (npc.Psyche?.Heard is not { Count: > 0 } heard) return [];
        var lines = new List<string>(heard.Count);
        foreach (var fact in heard)
        {
            if ((fact.About is { } about ? AboutOf(fact.What, about) : WhatOf(fact.What)) is not { } what) continue;
            long days = Math.Max(0, world.CurrentDate.TotalHours - fact.When) / world.Calendar.HoursPerDay;
            string source = fact.Hops == 0 ? "viu" : world.FindNpc(new NpcId(fact.From)) is { } teller ? $"ouviu de {teller.Name}" : "ouviu dizer";
            string when = days == 0 ? "hoje" : days == 1 ? "há um dia" : $"há uns {days} dias";
            lines.Add($"{source}: {what} ({PeopleOf(world, fact)}, {when})");
        }
        return lines;
    }

    private static string AboutOf(WorldEventKind kind, string about) => kind == WorldEventKind.PowerWeakened ? $"o que enfraquece alguém, {about}"
        : about == PowerToll.UseCause ? "uma morte por usar o próprio poder" : "uma morte pelo desgaste do próprio poder";

    private static string PeopleOf(WorldState world, in HeardFact fact)
    {
        string who = NameOf(world, fact.Who);
        return fact.Whom >= 0 ? $"{who} e {NameOf(world, fact.Whom)}" : who;
    }

    private static string NameOf(WorldState world, long id) => id >= 0 && world.FindNpc(new NpcId(id)) is { } npc ? npc.Name : "alguém";

    private static string? WhatOf(WorldEventKind kind) => kind switch
    {
        WorldEventKind.Birth => "um nascimento",
        WorldEventKind.Marriage => "um casamento",
        WorldEventKind.StillBirth => "um bebê que não vingou",
        WorldEventKind.Starvation => "uma morte de fome",
        WorldEventKind.Dehydration => "uma morte de sede",
        WorldEventKind.Disease => "uma morte por doença",
        WorldEventKind.Homicide => "uma morte violenta",
        WorldEventKind.Executed => "um enforcamento",
        WorldEventKind.SexualAssault => "uma violência contra alguém",
        WorldEventKind.Kidnapped => "um sequestro",
        WorldEventKind.Banished => "um banimento",
        WorldEventKind.Evicted => "uma família despejada",
        WorldEventKind.Death or WorldEventKind.Accident or WorldEventKind.OldAge or WorldEventKind.Exhaustion or WorldEventKind.MaternalDeath
            or WorldEventKind.PresumedDead => "uma morte",
        WorldEventKind.SonicBoom => "um estrondo que fez tremer as janelas",
        WorldEventKind.SnareSet => "alguém que armou o chão para derrubar outra pessoa",
        WorldEventKind.SelfSeen => "a mesma pessoa vista em dois lugares ao mesmo tempo",
        WorldEventKind.RunnerSeen => "alguém que corre como ninguém corre",
        _ => null,
    };
}
