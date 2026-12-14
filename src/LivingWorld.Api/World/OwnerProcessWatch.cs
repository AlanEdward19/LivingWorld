using System.Diagnostics;

namespace LivingWorld.Api.World;

/// <summary>#432 (ADR-0066): o jogo exportado liga a API como processo filho e passa o próprio PID em <c>LW_OWNER_PID</c>. Se o
/// jogo some sem desligá-la (travou, foi encerrado pelo Gerenciador de Tarefas), a API para pelo caminho normal
/// (<see cref="WorldShutdown"/> salva o mundo) em vez de ficar órfã segurando a porta e o banco até o próximo "Continuar".</summary>
public sealed class OwnerProcessWatch(int ownerPid, Func<int, bool> isAlive, IHostApplicationLifetime lifetime, TimeSpan interval)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                if (isAlive(ownerPid)) continue;
                lifetime.StopApplication();
                return;
            }
        }
        catch (OperationCanceledException)
        {
            // o host já está parando por outro motivo
        }
    }

    /// <summary>O processo dono ainda roda.</summary>
    public static bool IsAlive(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false; // nenhum processo com esse PID
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
