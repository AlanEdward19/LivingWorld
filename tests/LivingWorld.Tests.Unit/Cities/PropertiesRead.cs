using System.Reflection;
using System.Reflection.Emit;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#854: que propriedades de um tipo um método lê, ele e tudo o que ele chama no LivingWorld (lambdas inclusive), achadas no
/// código compilado. Sobra para mais, nunca para menos: um ramo que não corre também conta; chamada por interface não é seguida.</summary>
internal static class PropertiesRead
{
    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => o.Value);

    public static string[] Of<T>(params MethodInfo[] roots)
    {
        var getters = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(p => p.GetMethod is not null).ToDictionary(p => p.GetMethod!.MetadataToken, p => p.Name);
        var found = new SortedSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<MethodBase>(roots);
        var pending = new Queue<MethodBase>(roots);
        while (pending.TryDequeue(out var method))
            foreach (var called in CallsOf(method))
                if (called.DeclaringType == typeof(T) && getters.TryGetValue(called.MetadataToken, out string? name)) found.Add(name);
                else if (called.DeclaringType?.Assembly.GetName().Name?.StartsWith("LivingWorld.", StringComparison.Ordinal) == true && seen.Add(called)) pending.Enqueue(called);
        return [.. found];
    }

    private static IEnumerable<MethodBase> CallsOf(MethodBase method)
    {
        if (method.GetMethodBody()?.GetILAsByteArray() is not { } il) yield break;
        var typeArguments = method.DeclaringType is { IsGenericType: true } type ? type.GetGenericArguments() : null;
        var methodArguments = method is { IsGenericMethod: true } ? method.GetGenericArguments() : null;
        for (int at = 0; at < il.Length;)
        {
            short value = il[at++];
            if (value == 0xFE) value = unchecked((short)(0xFE00 | il[at++]));
            var code = OpCodesByValue[value];
            // InlineTok pode ser tipo ou campo: só interessa quando é método (ldftn e call usam InlineMethod)
            if (code.OperandType == OperandType.InlineMethod && method.Module.ResolveMethod(BitConverter.ToInt32(il, at), typeArguments, methodArguments) is { } called)
                yield return called;
            at += code.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, at),
                _ => 4,
            };
        }
    }
}
