using LivingWorld.Domain.Shared;

namespace LivingWorld.Infrastructure.Repositories;

/// <summary>O que o armazenamento em ramos precisa além de gravar e ler (ADR-0009, ADR-0068): saber que instantes um ramo guarda e
/// apagar um ramo inteiro. Nenhuma tabela nova: as linhas já trazem o ramo na chave.</summary>
public interface IBranchRepository : IWorldRepository
{
    /// <summary>Os ticks gravados do ramo, em ordem crescente (sem ler os blocos).</summary>
    IReadOnlyList<long> SnapshotTicks(BranchId branch);

    /// <summary>Cada instante do ramo e a base sobre a qual ele foi gravado (nula: é completo), em ordem crescente, sem ler os blocos.</summary>
    IReadOnlyList<(long Tick, long? BaseTick)> SnapshotIndex(BranchId branch);

    void DeleteSnapshots(BranchId branch, IReadOnlyList<long> ticks);

    long? LatestTick(BranchId branch);

    /// <summary>Bytes de snapshot que o ramo ocupa (o custo próprio dele, sem o que herda).</summary>
    long SnapshotBytes(BranchId branch);

    void DeleteBranch(BranchId branch);
}
