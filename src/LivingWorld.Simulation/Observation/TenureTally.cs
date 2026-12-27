using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Credit;
using LivingWorld.Simulation.Economy.Tenure;

namespace LivingWorld.Simulation.Observation;

/// <summary>#171: o que a posse fez numa rodada: trocas de dono por motivo, empréstimos de abertura, calotes e casos de corte, gente sem teto por
/// pessoa-ano e a terra que deixou de ser comum. Só observa: nunca escreve no mundo.</summary>
public sealed class TenureTally(WorldState world) : IWorldEventSink
{
    private readonly SortedDictionary<string, int> _moves = new(StringComparer.Ordinal);
    private readonly HashSet<long> _onHouse = [], _onLand = []; // empréstimos com casa ou terra em garantia
    public int Openings { get; private set; }
    public int Defaults { get; private set; }
    public int Judged { get; private set; }
    public int LandRents { get; private set; }
    public double PersonYears { get; private set; }
    public double HomelessDays { get; private set; }
    /// <summary>Dias de criança órfã de pai e mãe (os do registro), e quantos deles sem teto ou sem casa nenhuma (#173).</summary>
    public double OrphanDays { get; private set; }
    public double OrphanStreetDays { get; private set; }

    public void Record(WorldEvent worldEvent)
    {
        string[] f;
        switch (worldEvent.Kind)
        {
            case WorldEventKind.PropertyTransferred:
                f = worldEvent.Payload.Split('|');
                _moves[$"{f[0]}-{f[4]}"] = _moves.GetValueOrDefault($"{f[0]}-{f[4]}") + 1;
                break;
            case WorldEventKind.LoanGranted:
                string purpose = worldEvent.Payload.Split('|')[4];
                if (purpose == Lending.PurposeTag(LoanPurpose.Founding) || purpose == Lending.PurposeTag(LoanPurpose.Reopening)) Openings++;
                break;
            case WorldEventKind.LoanDefaulted: Defaults++; break;
            case WorldEventKind.DebtJudged: Judged++; break;
            case WorldEventKind.LandRentPaid: LandRents++; break;
        }
    }

    /// <summary>Uma vez por mês.</summary>
    public void SampleMonth()
    {
        long people = 0, street = 0;
        foreach (var h in world.Households)
        {
            if (h.IsEmpty) continue;
            people += h.Members.Count;
            if (h.IsHomeless) street += h.Members.Count;
        }
        foreach (var child in world.AliveNpcIndex.Alive)
        {
            if (world.LifeStageRules.LifeStageOf(child.AgeYears(world.CurrentDate)) != LivingWorld.Domain.Population.Body.LifeStage.Child || child.MotherId is null || Living(child.MotherId) || Living(child.FatherId)) continue;
            OrphanDays += world.Calendar.DaysPerMonth;
            if (child.Household is not { } home || world.FindHousehold(home) is not { IsHomeless: false }) OrphanStreetDays += world.Calendar.DaysPerMonth;
        }
        foreach (var loan in world.Credit?.Loans ?? [])
        {
            if (loan.House > 0) _onHouse.Add(loan.Id);
            if (loan.Parcel > 0) _onLand.Add(loan.Id);
        }
        PersonYears += people / (double)world.Calendar.MonthsPerYear;
        HomelessDays += street * (double)world.Calendar.DaysPerMonth;
    }

    private bool Living(NpcId? parent) => parent is { } id && world.FindNpc(id) is { IsAlive: true };

    public string Line(ulong seed)
    {
        var land = world.Titles?.Parcels ?? [];
        double mine = land.Count == 0 ? 0 : land.Count(p => p.Owner != HomeTitle.Commune) / (double)land.Count;
        double most = land.Where(p => p.Owner != HomeTitle.Commune).GroupBy(p => p.Owner).Select(g => g.Sum(p => p.Hectares)).DefaultIfEmpty(0).Max(); // o maior dono
        var homes = world.Titles?.Homes ?? [];
        int common = homes.Count(t => t.Owner == HomeTitle.Commune), let = homes.Count(t => t.Rent > 0);
        return string.Create(CultureInfo.InvariantCulture,
            $"posse seed={seed} aberturas={Openings} garantia_casa={_onHouse.Count} garantia_terra={_onLand.Count} calotes={Defaults} calotes_pessoa_ano={Defaults / Math.Max(1, PersonYears):0.00000} corte={Judged} dias_sem_teto_pessoa_ano={HomelessDays / Math.Max(1, PersonYears):0.000} orfaos_dias={OrphanDays:0} orfaos_sem_teto_dias={OrphanStreetDays:0} terra_particular={mine:0.00} maior_dono_ha={most:0.0} rendas={LandRents} casas={homes.Count} casas_comuna={common} alugadas={let} {string.Join(' ', _moves.Select(m => $"{m.Key}={m.Value}"))}");
    }
}
