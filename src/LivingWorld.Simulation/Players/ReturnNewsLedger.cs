namespace LivingWorld.Simulation.Players;

/// <summary>#63 (AD-366): quem ainda não sabe que <see cref="Npc"/> voltou. A volta é crença, não verdade: sabe quem o vê ou ouve de
/// quem sabe (<see cref="ReturnNews"/>). <see cref="Unaware"/> são os vínculos (força &gt; 0, reagem ao saber) e os conhecidos dele
/// (força 0, só passam a saber e contam adiante); <see cref="Knowers"/> são os que já sabem e podem contar. Canônico.</summary>
public sealed class ReturnNewsEntry
{
    public long Npc { get; set; }

    /// <summary>A hora da volta (a notícia corre por <see cref="LivingWorld.Domain.Population.PlayerRules.NewsDays"/> a partir dela).</summary>
    public long BackTick { get; set; }

    /// <summary>Dias que ficou sumido (o peso do reencontro cresce com eles).</summary>
    public int Days { get; set; }

    /// <summary>#217: voltou da morte, não de um sumiço: quem o ama o recebe, quem não o ama o teme.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Dead { get; set; }

    public List<NewsWaiter> Unaware { get; set; } = [];
    public List<long> Knowers { get; set; } = [];
}

/// <summary>Alguém que ainda o crê sumido (ou morto) e a força do vínculo dele (0 = conhecido).</summary>
public sealed class NewsWaiter
{
    public long Id { get; set; }
    public double Strength { get; set; }
}

/// <summary>Livro das voltas cuja notícia ainda corre, ordenado pelo id de quem voltou. Nulo no mundo enquanto ninguém voltou: o
/// mundo sem jogador fica com o hash de antes.</summary>
public sealed class ReturnNewsLedger
{
    public List<ReturnNewsEntry> Entries { get; set; } = [];

    internal ReturnNewsEntry? Of(long npc) => Entries.Find(e => e.Npc == npc);

    internal void Put(ReturnNewsEntry entry)
    {
        Entries.RemoveAll(e => e.Npc == entry.Npc);
        int i = Entries.FindIndex(e => e.Npc > entry.Npc);
        Entries.Insert(i < 0 ? Entries.Count : i, entry);
    }
}
