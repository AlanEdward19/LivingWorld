using System.IO.Compression;
using System.Text.Json.Nodes;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Shared.Snapshot;

/// <summary>Mundos gravados de verdade pela <c>main</c> de 2026-12-23 (c7d202f), em <c>tests/fixtures/saves</c>, com o hash que ela gravou. Um
/// campo novo no estado que mude este hash impede o jogo salvo de abrir. Não regravar: o valor está em serem velhos.</summary>
public static class OldSaves
{
    /// <summary>A vila de código com 24 pessoas no mapa de região, dia 60, com um protótipo correndo pelo prazo.</summary>
    public const string Village = "prototype-by-deadline", VillageHash = "588061b882a8da35a201083cc3c8f861c40eaa095ed56dd49bd1cd9ecbf8688e";

    /// <summary>O sandbox do casal, semente 11, dia 20.</summary>
    public const string Sandbox = "sandbox-day-20", SandboxHash = "5ab69c5c79f3bca33e10f07300bf7cd3d4e488c5f2a83899fd130a45c959fddb";

    /// <summary>A vila com placas e cosmos cuja longitude pedida é mar, dia 30, gravada pela <c>main</c> de antes do #751 (1e2e7b4), nos dois formatos.
    /// O <c>.txt</c> traz o hash, o lugar, o céu de 400 dias e a queda da pedra do dia 45, como aquele código os dava.</summary>
    public const string SkyOverTheSea = "sky-over-the-sea";

    public static WorldState Open(string name) => WorldSnapshot.Deserialize(Text(name));

    /// <summary>O arquivo como foi gravado.</summary>
    public static string Text(string name)
    {
        using var gz = new GZipStream(File.OpenRead(PathOf(name + ".json.gz")), CompressionMode.Decompress);
        return new StreamReader(gz).ReadToEnd();
    }

    /// <summary>#175: o hash que um mundo gravado antes de a tecnologia por cidade sair tem de dar depois de aberto: o do mundo aberto com as regras
    /// antigas (<paramref name="saved"/>, o que foi gravado) no lugar das de calçar. Só a conversão é desfeita: um campo novo que aparecesse ao
    /// abrir muda o hash e é visto.</summary>
    public static string HashBeforeConversion(WorldState opened, string saved) =>
        HashWithOldTechnology(opened, SnapshotStringInterning.Resolve(JsonNode.Parse(saved)!.AsObject())["EmergenceRules"]!);

    /// <summary>O mesmo para um mundo de hoje, dadas as regras antigas que ele teria (<paramref name="emergence"/>).</summary>
    public static string HashWithOldTechnology(WorldState world, JsonNode emergence)
    {
        var tree = SnapshotStringInterning.Resolve(JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject());
        tree.Remove("PavingRules");
        tree["EmergenceRules"] = emergence.DeepClone();
        return LegacyTechnology.SavedHashOf(tree)!;
    }

    public static string PathOf(string file)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)?.FullName;
        return Path.Combine(dir!, "tests", "fixtures", "saves", file);
    }
}
