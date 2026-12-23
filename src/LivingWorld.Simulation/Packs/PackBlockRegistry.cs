using System.Reflection;

namespace LivingWorld.Simulation.Packs;

/// <summary>Os blocos que um pacote pode mexer: os do cenário (<see cref="ScenarioPackBlocks"/>) mais toda classe <see cref="IPackBlock"/> do assembly
/// com construtor sem parâmetros. Em ordem de id: a mesma lista em qualquer máquina.</summary>
public sealed class PackBlockRegistry
{
    private readonly SortedDictionary<string, IPackBlock> _blocks = new(StringComparer.Ordinal);

    public PackBlockRegistry(IEnumerable<IPackBlock> blocks)
    {
        foreach (var block in blocks)
            if (!_blocks.TryAdd(block.Id, block)) throw new InvalidOperationException($"bloco de pacote '{block.Id}' registrado duas vezes");
    }

    public static PackBlockRegistry Default { get; } = new(ScenarioPackBlocks.All.Concat(Discover(typeof(IPackBlock).Assembly)));

    public IReadOnlyCollection<IPackBlock> Blocks => _blocks.Values;

    public IPackBlock? Find(string id) => _blocks.GetValueOrDefault(id);

    public PackBlockRegistry With(IPackBlock block) => new(_blocks.Values.Append(block));

    public static IEnumerable<IPackBlock> Discover(Assembly assembly) =>
        assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false } && typeof(IPackBlock).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
            .Select(t => (IPackBlock)Activator.CreateInstance(t)!);
}
