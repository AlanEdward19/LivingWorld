namespace LivingWorld.Api.World;

/// <summary>#351: o trabalho de parada do host da API (salvar o mundo aberto e fechar todo banco que o host abriu) roda uma vez,
/// depois que todo serviço parou (relógio, servidor), e quem pede a parada espera ele terminar.
/// <para>Era um callback de <c>ApplicationStopped</c>, que não dá essa espera: o <c>WebApplicationFactory</c> dos testes chama
/// <c>StopAsync</c> e o <c>app.Run()</c> do <c>Program</c> também, em outra thread; o primeiro a disparar o aviso roda os callbacks
/// e o segundo volta na hora. O teste seguia (e apagava a pasta) com o mundo ainda salvando e o banco aberto, preso no Windows.
/// Como <see cref="IHostedLifecycleService.StoppedAsync"/>, todo <c>StopAsync</c> devolve a mesma tarefa e a espera.</para></summary>
public sealed class WorldShutdown(Action work, ILogger<WorldShutdown> logger) : IHostedLifecycleService
{
    private readonly Lazy<Task> _done = new(() => Task.Run(() =>
    {
        try
        {
            work();
        }
        catch (Exception error)
        {
            logger.LogError(error, "Falha ao salvar o mundo ou fechar os bancos na parada do host");
        }
    }), LazyThreadSafetyMode.ExecutionAndPublication);

    public Task StoppedAsync(CancellationToken cancellationToken) => _done.Value;

    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
