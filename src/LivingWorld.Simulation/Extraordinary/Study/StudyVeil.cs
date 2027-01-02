using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: o que da cidade não se mostra a cada um. Só leitura: a mesma regra que barra o passo (<see cref="StudySecrets.Hidden"/>).</summary>
public static class StudyVeil
{
    /// <summary>Ninguém o vê agora: está sob o manto ou o feitiço que esconde.</summary>
    public static bool Covers(WorldState world, Npc npc) => SpellDark.Veiled(world, npc);

    /// <summary>Há neste mundo lugar que nem todos acham.</summary>
    public static bool Any(WorldState world) => StudyPeople.Rules(world) is { Hidden.Count: > 0 };

    /// <summary>Os lugares que esta pessoa não acha agora, nem vê.</summary>
    public static IReadOnlyList<StudyHidden> HiddenFrom(WorldState world, Npc npc) =>
        !Any(world) ? [] : [.. StudyPeople.Rules(world)!.Hidden.Where(place => StudySecrets.Hidden(world, npc, new CellCoord(place.X, place.Y)))];
}
