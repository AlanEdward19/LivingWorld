using System.Text.Json.Serialization;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Economy.Tenure;

/// <summary>De quem é uma casa (#171). <see cref="Owner"/> −1 = da comuna (a cidade).</summary>
public sealed class HomeTitle
{
    public const long Commune = -1;

    public long Building { get; init; }
    public Guid City { get; set; }
    public long Owner { get; set; } = Commune;
    /// <summary>A família que mora nela (a mais antiga), −1 = vazia, −2 = a rever (a posse mudou).</summary>
    public long Occupant { get; set; } = -2;
    /// <summary>Aluguel do mês; 0 = mora de graça (dono, parente do dono, abrigo da comuna).</summary>
    public long Rent { get; set; }
    /// <summary>Tick em que quem mora tem de sair; 0 = sem ordem de saída.</summary>
    public long LeaveBy { get; set; }
}

/// <summary>Uma parcela da terra arável (#171): de que fazenda, de quem é, quantos hectares e que células ocupa (y × largura + x).</summary>
public sealed class Parcel
{
    public long Id { get; init; }
    public Guid City { get; set; }
    public long Farm { get; init; }
    public long Owner { get; set; } = HomeTitle.Commune;
    public double Hectares { get; set; }
    public List<int> Cells { get; set; } = [];
}

/// <summary>O livro das posses (#171), em ordem de id. Vazio = fora do snapshot e do hash.</summary>
public sealed class TitleLedger
{
    public List<HomeTitle> Homes { get; init; } = [];
    public List<Parcel> Parcels { get; init; } = [];
    public long NextParcelId { get; set; } = 1;

    [JsonIgnore] public bool IsEmpty => Homes.Count == 0 && Parcels.Count == 0;

    /// <summary>Volátil: o que o registro já viu (prédios e chão); recomeça ao carregar.</summary>
    [JsonIgnore] internal (long Buildings, long Works, long Layout) Seen { get; set; } = (-1, -1, -1);

    /// <summary>Volátil: rascunho da passada diária (não aloca um dicionário por dia).</summary>
    [JsonIgnore] internal Dictionary<BuildingId, Household> Scratch { get; } = [];

    [JsonIgnore] internal Dictionary<BuildingId, int> TenantCount { get; } = [];

    public HomeTitle? HomeOf(long building)
    {
        int lo = 0, hi = Homes.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            long id = Homes[mid].Building;
            if (id == building) return Homes[mid];
            if (id < building) lo = mid + 1; else hi = mid - 1;
        }
        return null;
    }

    internal HomeTitle Add(HomeTitle title)
    {
        int i = Homes.Count;
        while (i > 0 && Homes[i - 1].Building > title.Building) i--;
        Homes.Insert(i, title);
        return title;
    }

    public Parcel? ParcelOf(long id)
    {
        foreach (var p in Parcels) if (p.Id == id) return p;
        return null;
    }
}
