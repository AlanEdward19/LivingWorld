namespace LivingWorld.Tests.Shared;

/// <summary>Corrida compartilhada em etapas (ADR-0044, #330): um mundo privado que avança, sob trava, só até a etapa mais longa
/// que algum leitor já pediu. Cada etapa continua o mesmo mundo da anterior, na mesma sequência de avanços que a corrida de
/// horizonte cheio faria, então o que se observa em cada etapa é idêntico ao da corrida inteira; o leitor que só precisa do
/// ano 2 não paga os anos 3–30 (o gate de rotina roda sem os cenários que pedem os horizontes longos). Quem lê recebe só os
/// valores observados, nunca o mundo. A falha de uma etapa fica guardada e é relançada a todo leitor seguinte.</summary>
public sealed class StagedRun<TWorld, TObservation>
{
    private readonly object gate = new();
    private readonly Func<TWorld> create;
    private readonly IReadOnlyList<Func<TWorld, TObservation?, TObservation>> stages;
    private readonly List<TObservation> observed = [];
    private TWorld? world;
    private Exception? failure;

    /// <param name="create">Cria o mundo (só na primeira leitura).</param>
    /// <param name="stages">Cada etapa avança o mundo e devolve a observação; recebe a observação da etapa anterior (default na primeira).</param>
    public StagedRun(Func<TWorld> create, IReadOnlyList<Func<TWorld, TObservation?, TObservation>> stages)
    {
        ArgumentNullException.ThrowIfNull(create);
        ArgumentNullException.ThrowIfNull(stages);
        if (stages.Count == 0) throw new ArgumentException("a corrida precisa de ao menos uma etapa", nameof(stages));
        this.create = create;
        this.stages = stages;
    }

    public int StageCount => stages.Count;

    /// <summary>A observação da etapa <paramref name="stage"/> (0 = a primeira), avançando o mundo até ela se ninguém pediu antes.</summary>
    public TObservation At(int stage)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(stage);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(stage, stages.Count);
        lock (gate)
        {
            if (failure is not null) throw new InvalidOperationException("a corrida compartilhada falhou numa etapa anterior", failure);
            try
            {
                if (observed.Count <= stage && observed.Count == 0) world = create();
                while (observed.Count <= stage)
                    observed.Add(stages[observed.Count](world!, observed.Count == 0 ? default : observed[^1]));
            }
            catch (Exception ex)
            {
                failure = ex;
                world = default;
                throw;
            }

            if (observed.Count == stages.Count) world = default; // a última etapa já foi: solta o mundo
            return observed[stage];
        }
    }
}
