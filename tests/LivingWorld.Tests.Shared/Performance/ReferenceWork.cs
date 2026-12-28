using System.Diagnostics;

namespace LivingWorld.Tests.Shared.Performance;

/// <summary>A régua da máquina (#158): um trabalho fixo, sem código do motor e sem alocar, com a mistura do tick (dicionário, objeto espalhado na
/// memória, conta em double, fila de prioridade). O tempo de um sistema dividido pelo dela é o custo dele em qualquer máquina, também numa ocupada:
/// as duas medidas andam juntas. <b>Mudar este arquivo muda a unidade</b> de <c>tests/baselines/system-costs.json</c>: regrave tudo.</summary>
public sealed class ReferenceWork
{
    private sealed class Cell
    {
        public double Need;
        public long Key;
        public Cell? Next;
        public readonly Dictionary<int, double> Ties = [];
    }

    private const int Cells = 4096;
    private readonly Cell[] _cells = new Cell[Cells];
    private readonly Dictionary<long, Cell> _byKey = new(Cells);
    private readonly PriorityQueue<int, (long, int)> _queue = new(512);
    private uint _state = 2463534242;

    /// <summary>Soma do que foi feito: usada para o compilador não descartar o trabalho.</summary>
    public double Sink { get; private set; }

    public long ElapsedTicks { get; private set; }
    public double Milliseconds => ElapsedTicks * 1000.0 / Stopwatch.Frequency;

    public ReferenceWork()
    {
        for (int i = 0; i < Cells; i++) _cells[i] = new Cell { Need = i % 100, Key = i * 7919L };
        for (int i = 0; i < Cells; i++)
        {
            _cells[i].Next = _cells[(int)(Next() % Cells)];
            _byKey[_cells[i].Key] = _cells[i];
            for (int k = 0; k < 8; k++) _cells[i].Ties[(int)(Next() % Cells)] = k;
        }
    }

    public void Reset() => ElapsedTicks = 0;

    /// <summary>Uma fatia do trabalho (perto de 2 ms); sempre a mesma conta.</summary>
    public void Slice()
    {
        long started = Stopwatch.GetTimestamp();
        double sum = 0;
        for (int i = 0; i < 6000; i++)
        {
            var cell = _byKey[Next() % Cells * 7919L];
            for (int hop = 0; hop < 4; hop++)
            {
                cell.Need = Math.Clamp(cell.Need * 0.98 + Math.Exp(-cell.Need * 0.05), 0, 100);
                cell = cell.Next!;
            }

            foreach (var (id, weight) in cell.Ties) sum += _cells[id].Need * weight;
            _queue.Enqueue(i, (Next() % 720, i));
            if (_queue.Count > 256) sum += _queue.Dequeue();
        }

        _queue.Clear();
        Sink += sum;
        ElapsedTicks += Stopwatch.GetTimestamp() - started;
    }

    private uint Next()
    {
        _state ^= _state << 13;
        _state ^= _state >> 17;
        _state ^= _state << 5;
        return _state;
    }
}
