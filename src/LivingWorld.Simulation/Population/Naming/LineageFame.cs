using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Population.Naming;

/// <summary>O que a cidade sabe das linhagens no tick (AD-183): por cidade e nome de família, o mais honrado (vivo ou morto,
/// enquanto lembrado) e o de pior fama (vivo), os dois primeiros de cada para excluir a própria pessoa. Montado na primeira
/// leitura do tick e reaproveitado até o fim dele: o feito corre a cidade no tick seguinte. Derivado, fora do snapshot e do hash;
/// o mundo reaberto o remonta no mesmo ponto do tick. O tick é o instante em ms: no passo fino a hora tem centenas deles (#771).</summary>
internal sealed class LineageFame
{
    private readonly struct Top
    {
        public readonly double First, Second;
        public readonly long FirstNpc;

        public Top(double first, long firstNpc, double second) => (First, FirstNpc, Second) = (first, firstNpc, second);

        public Top With(double value, long npc) =>
            value > First || (value == First && npc < FirstNpc) ? new Top(value, npc, First)
            : value > Second ? new Top(First, FirstNpc, value) : this;

        public double Except(long npc) => FirstNpc == npc ? Second : First;
    }

    private long _tick, _ms;
    private readonly Dictionary<Guid, Dictionary<string, Top>> _honor = new();
    private readonly Dictionary<Guid, Dictionary<string, Top>> _infamy = new();

    public static LineageFame Of(WorldState world, long now)
    {
        long ms = world.CurrentDate.TotalMilliseconds;
        if (world.LineageFameMemo is { } memo && memo._tick == now && memo._ms == ms) return memo;
        var fame = world.LineageFameMemo ?? new LineageFame(); // o de um tick que passou é refeito no lugar, com as tabelas já crescidas
        fame._tick = now;
        fame._ms = ms;
        foreach (var byFamily in fame._honor.Values) byFamily.Clear();
        foreach (var byFamily in fame._infamy.Values) byFamily.Clear();
        if (world.Honor is { } honor)
            foreach (var record in honor.Records)
                if (record.Family.Length > 0)
                    Add(fame._honor, record.City, record.Family, Honor.Decayed(world, record, now), record.Npc);
        if (world.CrimeOn)
            foreach (var record in world.Crime!.Records)
                if (world.FindNpc(new LivingWorld.Domain.Shared.NpcId(record.Npc)) is { IsAlive: true } npc
                    && npc.Name.LastIndexOf(' ') is > 0 and var cut)
                    Add(fame._infamy, npc.City.Value, npc.Name.AsSpan(cut + 1),
                        LivingWorld.Simulation.Crime.Justice.InfamyOf(world, record.Npc, now).All, record.Npc);
        world.LineageFameMemo = fame;
        return fame;
    }

    private static void Add(Dictionary<Guid, Dictionary<string, Top>> into, Guid city, ReadOnlySpan<char> family, double value, long npc)
    {
        if (value <= 0 || family.IsEmpty) return;
        if (!into.TryGetValue(city, out var byFamily)) into[city] = byFamily = new Dictionary<string, Top>(StringComparer.Ordinal);
        var names = byFamily.GetAlternateLookup<ReadOnlySpan<char>>(); // só a família nova na tabela vira texto
        names[family] = names.TryGetValue(family, out var top) ? top.With(value, npc) : new Top(value, npc, 0);
    }

    public double BestHonorExcept(Npc npc) => Lookup(_honor, npc);

    public double WorstInfamyExcept(Npc npc) => Lookup(_infamy, npc);

    private static double Lookup(Dictionary<Guid, Dictionary<string, Top>> from, Npc npc)
    {
        if (from.Count == 0 || !from.TryGetValue(npc.City.Value, out var byFamily)) return 0;
        int cut = npc.Name.LastIndexOf(' ');
        if (cut <= 0) return 0;
        var lookup = byFamily.GetAlternateLookup<ReadOnlySpan<char>>();
        return lookup.TryGetValue(npc.Name.AsSpan(cut + 1), out var top) ? top.Except(npc.Id.Value) : 0;
    }
}
