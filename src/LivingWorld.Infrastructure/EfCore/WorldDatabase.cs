using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Infrastructure.EfCore;

/// <summary>#326 (ADR-0061): o banco do host da API. Cada <see cref="WorldDbContext"/> abre a <b>própria</b> conexão a
/// partir de <see cref="ConnectionString"/> — nunca uma <see cref="SqliteConnection"/> única dividida entre requisições,
/// que não é thread-safe e fazia as primeiras requisições paralelas falharem com "database is locked". É o mesmo molde
/// de uma conexão por contexto do Postgres (ADR-0002); só o texto da conexão é do SQLite.
/// <list type="bullet">
/// <item>Arquivo: <c>journal_mode=WAL</c> (gravado no arquivo, vale para toda conexão) — leitores não bloqueiam o
/// escritor e vice-versa; o escritor é único pelo próprio SQLite (<c>BEGIN IMMEDIATE</c>) e quem espera repete até o
/// <c>Default Timeout</c> da conexão, o <c>busy_timeout</c> do Microsoft.Data.Sqlite.</item>
/// <item><c>:memory:</c> (testes): vira um banco em memória com nome próprio e cache compartilhado, mantido vivo por uma
/// conexão-âncora até <see cref="Dispose"/>; sem isso cada conexão nova veria um banco vazio.</item>
/// </list></summary>
public sealed class WorldDatabase : IDisposable
{
    /// <summary>Segundos que um comando espera o banco ocupado antes de falhar (o padrão do provedor, explícito).</summary>
    public const int BusyTimeoutSeconds = 30;
    private static int _memoryDatabases;
    private readonly SqliteConnection? _anchor;

    /// <summary>Texto da conexão que todo contexto do host usa.</summary>
    public string ConnectionString { get; }

    /// <summary>Opções de um contexto avulso (migração, repositório de longa vida): cada contexto abre a sua conexão.</summary>
    public DbContextOptions<WorldDbContext> Options { get; }

    private WorldDatabase(string connectionString, SqliteConnection? anchor)
    {
        ConnectionString = connectionString;
        _anchor = anchor;
        Options = new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connectionString).Options;
    }

    /// <summary>Prepara o banco descrito por <paramref name="configured"/> (o <c>ConnectionStrings:World</c>).</summary>
    public static WorldDatabase Open(string configured)
    {
        var builder = new SqliteConnectionStringBuilder(configured);
        if (!builder.ContainsKey("Default Timeout")) builder.DefaultTimeout = BusyTimeoutSeconds;
        if (builder.DataSource is ":memory:" or "")
        {
            // Nome único no processo: várias WebApplicationFactory rodam em paralelo e cada uma tem o seu banco.
            builder.DataSource = $"livingworld-{Interlocked.Increment(ref _memoryDatabases)}";
            builder.Mode = SqliteOpenMode.Memory;
            builder.Cache = SqliteCacheMode.Shared;
            var anchor = new SqliteConnection(builder.ToString());
            anchor.Open();
            return new WorldDatabase(builder.ToString(), anchor);
        }

        using (var connection = new SqliteConnection(builder.ToString()))
        {
            connection.Open();
            using var wal = connection.CreateCommand();
            wal.CommandText = "PRAGMA journal_mode=WAL;";
            wal.ExecuteNonQuery();
        }
        return new WorldDatabase(builder.ToString(), anchor: null);
    }

    /// <summary>Liga um contexto ao banco (usado pelo <c>AddDbContext</c> do host): conexão própria por contexto.</summary>
    public void Configure(DbContextOptionsBuilder options) => options.UseSqlite(ConnectionString);

    /// <summary>#351: fecha a âncora (<c>:memory:</c>) e as conexões que o pool guarda ociosas para este banco: com o host parado,
    /// nenhuma conexão dele segura o arquivo (no Windows, um arquivo aberto não pode ser apagado nem movido).</summary>
    public void Dispose()
    {
        _anchor?.Dispose();
        using var key = new SqliteConnection(ConnectionString);
        SqliteConnection.ClearPool(key);
    }
}
