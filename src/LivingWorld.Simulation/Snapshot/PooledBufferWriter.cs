using System.Buffers;

namespace LivingWorld.Simulation.Snapshot;

/// <summary><see cref="IBufferWriter{T}"/> sobre o <see cref="ArrayPool{T}"/>: crescer aluga o dobro e devolve o antigo, e
/// <see cref="Dispose"/> devolve o último. Uma gravação de snapshot reaproveita os mesmos megabytes da anterior em vez de
/// alocá-los de novo (#156).</summary>
/// <param name="pool">De onde sai a memória; nulo = o pool do processo, que a guarda por muito tempo.</param>
internal sealed class PooledBufferWriter(int initialCapacity = 1 << 16, ArrayPool<byte>? pool = null) : IBufferWriter<byte>, IDisposable
{
    private readonly ArrayPool<byte> _pool = pool ?? ArrayPool<byte>.Shared;
    private byte[] _buffer = (pool ?? ArrayPool<byte>.Shared).Rent(initialCapacity);
    private int _written;

    public int WrittenCount => _written;
    public ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(0, _written);
    public ReadOnlyMemory<byte> WrittenMemory => _buffer.AsMemory(0, _written);

    public void Advance(int count) => _written += count;

    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        Ensure(sizeHint);
        return _buffer.AsMemory(_written);
    }

    public Span<byte> GetSpan(int sizeHint = 0)
    {
        Ensure(sizeHint);
        return _buffer.AsSpan(_written);
    }

    public void Write(ReadOnlySpan<byte> bytes)
    {
        Ensure(bytes.Length);
        bytes.CopyTo(_buffer.AsSpan(_written));
        _written += bytes.Length;
    }

    public void WriteByte(byte b)
    {
        Ensure(1);
        _buffer[_written++] = b;
    }

    public void Clear() => _written = 0;

    private void Ensure(int sizeHint)
    {
        if (sizeHint < 1) sizeHint = 1;
        if (_buffer.Length - _written >= sizeHint) return;

        int wanted = Math.Max(_buffer.Length * 2, _written + sizeHint);
        var next = _pool.Rent(wanted);
        _buffer.AsSpan(0, _written).CopyTo(next);
        _pool.Return(_buffer);
        _buffer = next;
    }

    public void Dispose()
    {
        if (_buffer.Length == 0) return;
        _pool.Return(_buffer);
        _buffer = [];
        _written = 0;
    }
}
