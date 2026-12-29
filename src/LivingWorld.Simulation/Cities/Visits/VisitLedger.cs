namespace LivingWorld.Simulation.Cities.Visits;

/// <summary>Em que ponto a visita está: indo, lá, voltando.</summary>
public enum VisitPhase : byte { Going, There, Returning }

/// <summary>#204: uma visita em curso. <see cref="X"/>, <see cref="Y"/>: a célula para onde a pessoa anda agora. <see cref="BedUntil"/>: até quando a cama paga vale; <see cref="ArrivedEvent"/>: o evento da chegada, causa do da partida. Moedas em inteiros.</summary>
public sealed record CityVisit(long Npc, Guid From, Guid To, VisitPhase Phase, int X, int Y, long StartTick, long ArrivedTick, long LeaveTick,
    long Purse, long Lodging = 0, long Market = 0, int Nights = 0, long BedUntil = -1, long ArrivedEvent = -1, int BedX = 0, int BedY = 0)
{
    /// <summary>Está na célula da cama que pagou.</summary>
    internal bool InBed(LivingWorld.Domain.Geography.CellCoord at) => BedUntil >= 0 && at.X == BedX && at.Y == BedY;
}

/// <summary>#204: a última visita de alguém a uma cidade: quando acabou e se foi boa (é o que ela conta a quem conhece).</summary>
public sealed record PastVisit(long Npc, Guid City, long EndTick, bool Good);

/// <summary>#204: o que os visitantes deixaram numa cidade num ano: gente que chegou, noites pagas, moeda da cama e do mercado.</summary>
public sealed record VisitIncome(Guid City, int Year, int Visitors, int Nights, long Lodging, long Market);

/// <summary>#204: as visitas de lazer do mundo (nulo enquanto ninguém viajou). Listas em ordem de pessoa, cidade e ano.</summary>
public sealed class VisitLedger
{
    public List<CityVisit> Now { get; set; } = [];
    public List<PastVisit> Past { get; set; } = [];
    public List<VisitIncome> Income { get; set; } = [];

    internal int IndexOf(long npc)
    {
        for (int i = 0; i < Now.Count; i++)
            if (Now[i].Npc == npc) return i;
        return -1;
    }

    internal void Put(CityVisit visit)
    {
        int i = IndexOf(visit.Npc);
        if (i >= 0) { Now[i] = visit; return; }
        i = 0;
        while (i < Now.Count && Now[i].Npc < visit.Npc) i++;
        Now.Insert(i, visit);
    }

    internal void Remember(PastVisit past)
    {
        Past.RemoveAll(p => p.Npc == past.Npc && p.City == past.City);
        Past.Add(past);
    }

    internal void Earn(Guid city, int year, int visitors = 0, int nights = 0, long lodging = 0, long market = 0)
    {
        int i = Income.FindIndex(r => r.City == city && r.Year == year);
        var row = i >= 0 ? Income[i] : new VisitIncome(city, year, 0, 0, 0, 0);
        row = row with { Visitors = row.Visitors + visitors, Nights = row.Nights + nights, Lodging = row.Lodging + lodging, Market = row.Market + market };
        if (i >= 0) Income[i] = row; else Income.Add(row);
    }
}
