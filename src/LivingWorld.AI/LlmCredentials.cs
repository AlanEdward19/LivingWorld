using System.Text.Json;
using Anthropic.Credentials;

namespace LivingWorld.AI;

/// <summary>#329: de onde vem a credencial que o servidor usa para falar com o Claude.</summary>
public enum LlmCredentialKind { None, ApiKey, AuthToken, Profile, Federation }

/// <summary>#329: o que se pode dizer da credencial sem mostrá-la: o tipo, o perfil do <c>ant auth login</c> e a organização e o
/// workspace a que ele está preso. Nunca o token nem a chave. <paramref name="Stamp"/>: quando o perfil foi gravado pela última vez
/// (só a data do arquivo, nunca o conteúdo); muda depois de um novo <c>ant auth login</c>, o que tira o "expirada" do estado.</summary>
public sealed record LlmCredentialInfo(LlmCredentialKind Kind, string? Profile = null, string? OrganizationId = null, string? WorkspaceId = null,
    long? Stamp = null)
{
    public static readonly LlmCredentialInfo None = new(LlmCredentialKind.None);

    public bool Resolved => Kind != LlmCredentialKind.None;

    /// <summary>Código curto para a API e o cliente.</summary>
    public string Code => Kind switch
    {
        LlmCredentialKind.ApiKey => "key",
        LlmCredentialKind.AuthToken => "token",
        LlmCredentialKind.Profile => "profile",
        LlmCredentialKind.Federation => "federation",
        _ => "none",
    };
}

/// <summary>#329: a fonte da credencial do servidor. A de produção (<see cref="SdkCredentialSource"/>) segue a cadeia padrão do SDK
/// (chave → token → perfil OAuth → federação); os testes trocam por uma falsa, sem rede e sem ler a máquina.</summary>
public interface ILlmCredentialSource
{
    /// <summary>O que resolveria agora, sem rede e sem o segredo. Chamado de novo a cada "Verificar de novo" e enquanto não há cliente.</summary>
    LlmCredentialInfo Describe();

    /// <summary>Credencial entregue ao cliente de propósito; nulo = o SDK procura sozinho pela cadeia padrão.</summary>
    IAccessTokenProvider? TokenProvider => null;
}

/// <summary>#329: a cadeia do SDK oficial (Anthropic 13.18.0): <c>ANTHROPIC_API_KEY</c>, <c>ANTHROPIC_AUTH_TOKEN</c>, o perfil de
/// <c>ant auth login</c> (<c>%APPDATA%\Anthropic</c> no Windows, <c>~/.config/anthropic</c> fora dele) e a federação. Quem decide se o
/// perfil vale é o próprio SDK (<see cref="AnthropicCredentials.Resolve"/>); daqui só se lê o nome do perfil e a organização e o
/// workspace do arquivo de configuração (<c>configs/&lt;perfil&gt;.json</c>), nunca o de credenciais.</summary>
public sealed class SdkCredentialSource(string baseUrl, Func<string, string?>? environment = null) : ILlmCredentialSource
{
    private readonly Func<string, string?> _env = environment ?? Environment.GetEnvironmentVariable;

    public LlmCredentialInfo Describe()
    {
        if (Set("ANTHROPIC_API_KEY")) return new(LlmCredentialKind.ApiKey);
        if (Set("ANTHROPIC_AUTH_TOKEN")) return new(LlmCredentialKind.AuthToken);
        CredentialResult? found;
        try
        {
            found = AnthropicCredentials.Resolve(null, baseUrl, null);
        }
        catch (Exception)
        {
            return LlmCredentialInfo.None; // perfil nomeado que não existe, arquivo quebrado: nada resolve (a mensagem pode ter caminho)
        }

        if (found is null) return LlmCredentialInfo.None;
        (found.Credentials as IDisposable)?.Dispose(); // só a pergunta "resolve?": o cliente monta o seu
        var kind = found.Credentials is WorkloadIdentityCredentials ? LlmCredentialKind.Federation : LlmCredentialKind.Profile;
        var names = ProfileFiles.Read(ProfileFiles.ConfigDirectory(_env), _env("ANTHROPIC_PROFILE"));
        string? workspace = found.ExtraHeaders is { } headers && headers.TryGetValue("anthropic-workspace-id", out var w) ? w : names.WorkspaceId;
        return new(kind, names.Profile, names.OrganizationId ?? Blank(_env("ANTHROPIC_ORGANIZATION_ID")), workspace, names.Stamp);
    }

    private bool Set(string name) => !string.IsNullOrEmpty(_env(name));

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}

/// <summary>#329: lê o nome do perfil ativo e a organização e o workspace dele, do jeito documentado do <c>ant</c>: o perfil vem de
/// <c>ANTHROPIC_PROFILE</c>, senão do arquivo <c>active_config</c>, senão <c>default</c>; a configuração em <c>configs/&lt;perfil&gt;.json</c>
/// (chaves <c>organization_id</c> e <c>workspace_id</c>). O diretório de credenciais nunca é aberto.</summary>
public static class ProfileFiles
{
    public sealed record Names(string Profile, string? OrganizationId, string? WorkspaceId, long? Stamp = null);

    public static string ConfigDirectory(Func<string, string?> env)
    {
        if (env("ANTHROPIC_CONFIG_DIR") is { Length: > 0 } dir) return dir;
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Anthropic");
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "anthropic");
    }

    public static Names Read(string configDirectory, string? profileFromEnvironment)
    {
        string profile = profileFromEnvironment is { Length: > 0 } p ? p : ReadText(Path.Combine(configDirectory, "active_config")) ?? "default";
        if (!SafeName(profile)) return new("default", null, null);
        string credentials = Path.Combine(configDirectory, "credentials", profile + ".json"); // só a data: o conteúdo é o token
        long? stamp = File.Exists(credentials) ? File.GetLastWriteTimeUtc(credentials).Ticks : null;
        string? text = ReadText(Path.Combine(configDirectory, "configs", profile + ".json"));
        if (text is null) return new(profile, null, null, stamp);
        try
        {
            using var doc = JsonDocument.Parse(text);
            return new(profile, Field(doc.RootElement, "organization_id"), Field(doc.RootElement, "workspace_id"), stamp);
        }
        catch (JsonException)
        {
            return new(profile, null, null, stamp);
        }
    }

    private static string? Field(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    private static string? ReadText(string path)
    {
        try
        {
            return File.Exists(path) && File.ReadAllText(path).Trim() is { Length: > 0 } text ? text : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool SafeName(string name) =>
        name.Length is > 0 and <= 64 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') && !name.Contains("..", StringComparison.Ordinal);
}
