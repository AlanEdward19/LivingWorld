using System.IO.Compression;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Shared.Snapshot;

/// <summary>Mundos gravados de verdade pela <c>main</c> de 2026-12-23 (c7d202f), em <c>tests/fixtures/saves</c>, com o hash que ela gravou. Um
/// campo novo no estado que mude este hash impede o jogo salvo de abrir. Não regravar: o valor está em serem velhos.</summary>
public static class OldSaves
{
    /// <summary>A vila de código com 24 pessoas no mapa de região, dia 60, com um protótipo correndo pelo prazo.</summary>
    public const string Village = "prototype-by-deadline", VillageHash = "588061b882a8da35a201083cc3c8f861c40eaa095ed56dd49bd1cd9ecbf8688e";

    /// <summary>O sandbox do casal, semente 11, dia 20.</summary>
    public const string Sandbox = "sandbox-day-20", SandboxHash = "5ab69c5c79f3bca33e10f07300bf7cd3d4e488c5f2a83899fd130a45c959fddb";

    public static WorldState Open(string name) => WorldSnapshot.Deserialize(Text(name));

    /// <summary>O arquivo como foi gravado.</summary>
    public static string Text(string name)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)?.FullName;
        using var gz = new GZipStream(File.OpenRead(Path.Combine(dir!, "tests", "fixtures", "saves", name + ".json.gz")), CompressionMode.Decompress);
        return new StreamReader(gz).ReadToEnd();
    }
}
