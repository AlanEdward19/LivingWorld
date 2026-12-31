namespace LivingWorld.Simulation.Wildlife;

/// <summary>A carne de caça de uma casa (#167): um lote por dia de caça, com o quanto da validade já gastou (milésimos).</summary>
public sealed class MeatLot
{
    public long Household { get; set; }
    public long Units { get; set; }
    public int WearMilli { get; set; }
}

/// <summary>Estado da caça (#167): a carne guardada, quem passa o dia de hoje na caça e as contas do mundo (caçadas, presas, carne).</summary>
public sealed class WildLedger
{
    /// <summary>Em ordem de casa e, na casa, do lote mais velho ao mais novo.</summary>
    public List<MeatLot> Meat { get; set; } = [];

    public long OutDay { get; set; } = -1;
    public List<long> Out { get; set; } = [];

    public long Hunts { get; set; }
    public long Kills { get; set; }
    public long MeatUnits { get; set; }
    public long EatenUnits { get; set; }
    public long SpoiledUnits { get; set; }
    public long Accidents { get; set; }
    public long Poachings { get; set; }

    /// <summary>Está na caça hoje (a lista do dia é curta).</summary>
    public bool OutToday(long npc, long day) => OutDay == day && Out.Contains(npc);
}
