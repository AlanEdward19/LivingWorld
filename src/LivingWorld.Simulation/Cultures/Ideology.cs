using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Cultures;

/// <summary>Quem segue uma ideologia, desde quando e de quem a ouviu (nulo = o fundador).</summary>
public sealed record IdeologyFollower(long Npc, long SinceTick,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? From = null);

/// <summary>Uma ideologia do mundo (#61): os eixos que ela prega (índices de <c>CultureRules.Axes</c>), o valor de cada um (unidades de
/// <c>CultureModel</c>), de onde veio e quem a segue. Não tem nome nem tipo: o nome é de cada povo (<c>ideology:{id}</c>).</summary>
public sealed class Ideology
{
    public int Id { get; set; }
    public long Founder { get; set; }
    public Guid City { get; set; }
    public long FoundedAtTick { get; set; }

    /// <summary>O evento da fundação: a causa de cada adesão.</summary>
    public long Event { get; set; }

    public int[] Axes { get; set; } = [];
    public int[] Values { get; set; } = [];

    /// <summary>Em ordem de id da pessoa.</summary>
    public List<IdeologyFollower> Followers { get; set; } = [];

    /// <summary>Quantas pessoas já a seguiram.</summary>
    public int Ever { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? EndedAtTick { get; set; }

    /// <summary>Distância (0 a 1, média nos eixos dela) entre o que ela prega e estes valores.</summary>
    internal double DistanceTo(int[] values)
    {
        long sum = 0;
        for (int i = 0; i < Axes.Length; i++) sum += Math.Abs(values[Axes[i]] - Values[i]);
        return sum / (double)Axes.Length / LivingWorld.Domain.Cultures.CultureModel.Scale;
    }

    internal void Add(IdeologyFollower follower)
    {
        int at = Followers.FindIndex(f => f.Npc > follower.Npc);
        Followers.Insert(at < 0 ? Followers.Count : at, follower);
        Ever++;
    }
}
