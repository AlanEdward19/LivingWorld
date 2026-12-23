using System.Reflection;
using System.Runtime.CompilerServices;

namespace LivingWorld.Tests.Shared.Performance;

/// <summary>#854: quantos bytes um conjunto de objetos ocupa, somando tudo o que eles alcançam, cada objeto uma vez. O tamanho de cada tipo é
/// o que o próprio .NET aloca por uma instância vazia dele. Não depende do coletor nem de outro teste ao lado.</summary>
public sealed class RetainedSize
{
    private readonly HashSet<object> _seen = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Type, long> _instance = [];
    private readonly Dictionary<Type, (long Header, long Item)> _arrays = [];
    private readonly Dictionary<Type, FieldInfo[]> _references = [];

    public static long Of(IEnumerable<object> roots)
    {
        var size = new RetainedSize();
        long total = 0;
        var pending = new Stack<object>(roots);
        while (pending.TryPop(out var value))
        {
            if (value is Type or Delegate or MemberInfo || !size._seen.Add(value)) continue; // do programa, não de quem guarda
            total += size.BytesOf(value);
            size.Visit(value, pending);
        }
        return total;
    }

    private long BytesOf(object value)
    {
        if (value is string text) return 22 + 2L * text.Length;
        if (value is Array array)
        {
            var element = array.GetType().GetElementType()!;
            // o tamanho por item e o cabeçalho saem de dois vetores do mesmo tipo; 8 em 8 bytes, como o .NET arredonda
            if (!_arrays.TryGetValue(element, out var shape))
            {
                long none = Allocated(() => Array.CreateInstance(element, 0)), many = Allocated(() => Array.CreateInstance(element, 800));
                _arrays[element] = shape = (none, (many - none) / 800);
            }
            return shape.Header + (shape.Item * array.Length + 7) / 8 * 8;
        }
        var type = value.GetType();
        return _instance.TryGetValue(type, out long known) ? known : _instance[type] = Allocated(() => RuntimeHelpers.GetUninitializedObject(type));
    }

    /// <summary>A segunda vez é a que vale: a primeira também aloca o que o .NET guarda sobre o tipo.</summary>
    private static long Allocated(Func<object> create)
    {
        GC.KeepAlive(create());
        long before = GC.GetAllocatedBytesForCurrentThread();
        var made = create();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        GC.KeepAlive(made);
        return bytes;
    }

    private void Visit(object value, Stack<object> pending)
    {
        if (value is string) return;
        if (value is Array array)
        {
            var element = array.GetType().GetElementType()!;
            if (!HoldsReferences(element)) return;
            foreach (object? item in array)
                if (item is null) continue;
                else if (element.IsValueType) Visit(item, pending); // a caixa é desta leitura; o que ela aponta, não
                else pending.Push(item);
            return;
        }
        foreach (var field in ReferencesOf(value.GetType()))
            if (field.GetValue(value) is not { } inner) continue;
            else if (field.FieldType.IsValueType) Visit(inner, pending);
            else pending.Push(inner);
    }

    private bool HoldsReferences(Type type) => !type.IsValueType || ReferencesOf(type).Length > 0;

    private FieldInfo[] ReferencesOf(Type type)
    {
        if (_references.TryGetValue(type, out var known)) return known;
        var fields = new List<FieldInfo>();
        for (var at = type; at is not null && !at.IsPrimitive; at = at.BaseType)
            fields.AddRange(at.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(f => !f.FieldType.IsPrimitive && !f.FieldType.IsEnum && !f.FieldType.IsPointer && HoldsReferences(f.FieldType)));
        return _references[type] = [.. fields];
    }
}
