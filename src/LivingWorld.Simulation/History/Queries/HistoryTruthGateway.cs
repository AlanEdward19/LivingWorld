using System.Security.Cryptography;
using System.Text;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.History.Queries;

/// <summary>Esqueleto Tier A de um fato, como a consulta de verdade o expõe (sem distorção).</summary>
public sealed record TruthFactView(
    long Id, long Tick, string Kind, IReadOnlyList<long> Participants, Guid? Location, double Significance, string Payload);

/// <summary>Porta única da consulta de verdade para a borda HTTP: só responde com um
/// <see cref="EngineScope"/> válido. A API nunca referencia <see cref="HistoryTruthQuery"/> direto
/// (guarda <c>HistoryQuerySeparationGuard</c>); o jogo lê crença, só o motor/autor lê o fato.</summary>
public static class HistoryTruthGateway
{
    public const string ForbiddenError = "forbidden: consulta de verdade exige escopo de motor";

    public static Result<IReadOnlyList<TruthFactView>> Skeleton(WorldState world, EngineScope? scope, long fromTick)
    {
        if (scope is null)
            return Result<IReadOnlyList<TruthFactView>>.Fail(ForbiddenError);

        // Uma passada: buscar cada fato pelo id outra vez custava o quadrado da história, com o tick parado à espera.
        return Result<IReadOnlyList<TruthFactView>>.Ok(world.Facts
            .Where(f => f.Tick >= fromTick && world.HistoryIndex.Reads(f.Id)).OrderBy(f => f.Id.Value).Select(ViewOf).ToList());
    }

    internal static TruthFactView ViewOf(Domain.History.Fact f) => new(
        f.Id.Value, f.Tick, f.Kind.ToString(), f.Participants.Select(p => p.Value).ToList(), f.Location?.Value, f.Significance, f.Payload);
}

/// <summary>Credencial de motor: só existe se o token apresentado bate com o configurado.
/// Sem token configurado, nenhum escopo é concedido.</summary>
public sealed class EngineScope
{
    private EngineScope() { }

    /// <summary>O admin lê a verdade pela própria credencial (#62): o token de motor não abre o console, nem o de admin a rota do motor.</summary>
    internal static EngineScope For(LivingWorld.Simulation.Hosting.AdminAccess access)
    {
        ArgumentNullException.ThrowIfNull(access);
        return new EngineScope();
    }

    /// <summary>#1196: quem só assiste lê a verdade quando ninguém conduz, nem conduziu há pouco, uma pessoa deste mundo. Vale para o mundo e não para quem
    /// pede: um jogador não ganha a verdade dizendo que assiste, trocando de modo ou abrindo outra sessão.</summary>
    /// <param name="lastConductedMs">O último instante do mundo em que alguém conduziu uma pessoa; nulo = ninguém ainda.</param>
    public static EngineScope? ForSpectator(WorldState world, long? lastConductedMs, int waitDays)
    {
        if (lastConductedMs is { } last && world.CurrentDate.TotalMilliseconds - last < waitDays * (long)world.Calendar.HoursPerDay * WorldMillis.PerHour) return null;
        foreach (var npc in world.Npcs)
            if (npc.ControllerId is not null || npc.IsAway) return null; // o personagem que espera o dono também é de quem joga
        return new EngineScope();
    }

    public static EngineScope? TryGrant(string? presented, string? configured)
    {
        if (string.IsNullOrEmpty(presented) || string.IsNullOrEmpty(configured)) return null;
        bool equal = CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(presented), Encoding.UTF8.GetBytes(configured));
        return equal ? new EngineScope() : null;
    }
}
