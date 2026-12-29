using System.Text.Json.Nodes;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>Um mundo salvo antes de um campo existir tem de abrir com o hash com que foi gravado.</summary>
internal static class SavedWorld
{
    /// <summary>A vila padrão com alguém que já viveu algo, e o que <paramref name="change"/> fizer nela.</summary>
    private static WorldState Village(Action<WorldState, Npc>? change)
    {
        var (world, _) = ScenarioRunner.Create(7);
        var npc = world.Npcs[0];
        npc.SetPsyche(PsycheState.Empty with { Memories = [new(LifeEventKind.Married, 2, 1, 60, 1)] });
        change?.Invoke(world, npc);
        return world;
    }

    /// <summary>Grava a vila com os campos novos em uso (<paramref name="use"/>), tira-os do JSON (<paramref name="fields"/>: caminhos separados
    /// por ponto, que têm de existir), reabre e exige o hash da vila que nunca os teve, no JSON e no posicional.</summary>
    /// <param name="before">A mente daquele tempo, sem a regra: o mundo novo nasce com ela, e o arquivo que não a tem não a ganha ao abrir.</param>
    public static void OpensWithout(Action<WorldState, Npc> use, Func<PsycheRules, PsycheRules> before, params string[] fields)
    {
        string hash = WorldSnapshot.CanonicalHash(Village((world, _) => world.NeedsRules = world.NeedsRules with { Psyche = before(world.NeedsRules.Psyche) }));
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(Village(use)))!;
        Assert.NotEqual(hash, WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(saved.ToJsonString())));

        foreach (string field in fields)
        {
            JsonNode at = saved;
            string[] path = field.Split('.');
            foreach (string step in path[..^1]) at = int.TryParse(step, out int i) ? at[i]! : at[step]!;
            Assert.True(at.AsObject().Remove(path[^1]), field);
        }

        var opened = WorldSnapshot.Deserialize(saved.ToJsonString());
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(opened));
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(opened, out _))));
    }
}
