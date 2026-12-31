namespace LivingWorld.Tests.Shared;

/// <summary>#1391: a pasta do repositório, a partir de onde os testes rodam. Procura <c>LivingWorld.sln</c>, que só existe na raiz. Quem procurava
/// <c>scenarios</c> parava, no Windows, em <c>tests/LivingWorld.Tests.Unit/Scenarios</c>: lá maiúscula e minúscula são a mesma pasta.</summary>
public static class RepoFolder
{
    private static readonly Lazy<string> Found = new(() => From(AppContext.BaseDirectory));

    public static string Root => Found.Value;

    /// <summary>Um caminho dentro do repositório: <c>RepoFolder.Of("scenarios", "default.json")</c>.</summary>
    public static string Of(params string[] parts) => Path.Combine([Root, .. parts]);

    public static string From(string start)
    {
        string? dir = start;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException($"LivingWorld.sln não encontrado acima de {start}");
    }
}
