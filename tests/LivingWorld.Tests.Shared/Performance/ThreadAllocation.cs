namespace LivingWorld.Tests.Shared.Performance;

/// <summary>Bytes que a thread do teste aloca num trecho: a menor de cinco medidas. O que o trecho aloca a cada vez está em todas; uma sobra que entra
/// uma vez só, não (#1329: 7.368 bytes numa única corrida da CI, em 20 mil leituras que não alocam; causa não reproduzida, nem forçando coletas nem sem
/// otimização do JIT). O que só a primeira volta aloca não aparece aqui: quem precisa disso dá um mundo novo a cada medida.</summary>
public static class ThreadAllocation
{
    public const int Rounds = 5;

    public static long Least(Action stretch)
    {
        long least = long.MaxValue;
        for (int round = 0; round < Rounds; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            stretch();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        return least;
    }
}
