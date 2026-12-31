using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics.X86;

namespace LivingWorld.Simulation.Core;

/// <summary>#167 (custo): pede ao processador que traga à memória rápida o que se vai ler daqui a pouco. A decisão da hora visita as pessoas em fila, e a primeira leitura de cada
/// uma esperava a memória principal. É só um aviso: não lê, não escreve e não falha (nem com o endereço já velho, se o coletor moveu o objeto), então não muda resultado
/// nenhum. Onde a instrução não existe, não faz nada. É o único trecho do motor com ponteiros.</summary>
internal static unsafe class MemoryHint
{
    private const int Line = 64;

    /// <summary>O valor inteiro em <paramref name="value"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Fetch<T>(ref T value)
    {
        if (Sse.IsSupported) Fetch((byte*)Unsafe.AsPointer(ref value), Unsafe.SizeOf<T>());
    }

    /// <summary>Os primeiros <paramref name="bytes"/> do objeto, sem lê-lo.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Fetch(object target, int bytes)
    {
        if (Sse.IsSupported) Fetch(*(byte**)Unsafe.AsPointer(ref target), bytes);
    }

    private static void Fetch(byte* at, int bytes)
    {
        for (int i = 0; i < bytes; i += Line) Sse.Prefetch0(at + i);
    }
}
