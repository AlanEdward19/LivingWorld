namespace LivingWorld.Api.World;

/// <summary>#1466: a leitura acontece com o mundo parado (a trava do laço de tick, #921). Num ritmo longo o laço ocupa quase todo o tempo: quem percorre o
/// mundo sem a trava pega a lista mudando no meio.</summary>
public static class StillWorld
{
    /// <summary>Só para rota síncrona que devolve a resposta já montada.</summary>
    public static RouteHandlerBuilder WithStillWorld(this RouteHandlerBuilder route) => route.AddEndpointFilter((context, next) =>
    {
        lock (context.HttpContext.RequestServices.GetRequiredService<SavedWorldLibrary>().Gate)
        {
            var answer = next(context);
            return answer.IsCompleted ? answer : throw new InvalidOperationException("WithStillWorld: a rota tem de ser síncrona");
        }
    });
}
