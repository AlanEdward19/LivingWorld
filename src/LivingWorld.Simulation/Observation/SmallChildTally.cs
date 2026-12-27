using System.Globalization;
using System.Text;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Observation;

/// <summary>Horas de fome e de sede crítica (déficit acima de 80) das crianças abaixo de 5 anos e das de 5 a 14, por hora vivida (#201), e quem
/// estava com a pequena nessas horas: crescido da casa ali acordado, crescido dormindo, ninguém crescido. Só lê o mundo.</summary>
public sealed class SmallChildTally(WorldState world)
{
    public const int SmallUntil = 5;
    public long MeasureFromTick { get; init; }

    /// <summary>[0] abaixo de 5 anos, [1] de 5 a 14: horas vividas, com sede crítica, com fome crítica.</summary>
    public long[] Hours { get; } = new long[2];
    public long[] Thirst { get; } = new long[2];
    public long[] Hunger { get; } = new long[2];

    /// <summary>Das horas da pequena: com crescido da casa ali acordado, só dormindo, nenhum; fora de casa; e a mesma divisão nas de sede crítica.</summary>
    public long Awake, Asleep, Alone, Away, ThirstAwake, ThirstAsleep, ThirstAlone, ThirstAway, ThirstDry, ThirstChildAsleep, HungerDry, HungerAlone;

    public void SampleHour()
    {
        long now = world.CurrentDate.TotalHours;
        if (now < MeasureFromTick) return;
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            int age = npc.AgeYears(world.CurrentDate);
            if (age > 14) continue;
            int band = age < SmallUntil ? 0 : 1;
            bool thirsty = 100 - npc.ThirstAt(now) > NeedDistressTally.Critical, hungry = 100 - npc.HungerAt(now) > NeedDistressTally.Critical;
            Hours[band]++;
            if (thirsty) Thirst[band]++;
            if (hungry) Hunger[band]++;
            if (band != 0) continue;
            var home = npc.Household is { } h ? world.FindHousehold(h) : null;
            bool awake = false, asleep = false;
            if (home is not null)
                foreach (var id in home.Members)
                    if (id != npc.Id && world.FindNpc(id) is { IsAlive: true } m && m.CurrentLocation == npc.CurrentLocation && m.AgeYears(world.CurrentDate) >= 12)
                    {
                        if (m.CurrentAction == ActionType.Sleep) asleep = true;
                        else awake = true;
                    }
            bool away = home is not null && !home.IsHomeless && npc.CurrentLocation != home.Location;
            if (awake) Awake++; else if (asleep) Asleep++; else Alone++;
            if (away) Away++;
            if (hungry && (home?.Stock.GetValueOrDefault(food) ?? 0) == 0) HungerDry++;
            if (hungry && !awake && !asleep) HungerAlone++;
            if (!thirsty) continue;
            if (awake) ThirstAwake++; else if (asleep) ThirstAsleep++; else ThirstAlone++;
            if (away) ThirstAway++;
            if (npc.CurrentAction == ActionType.Sleep) ThirstChildAsleep++;
            if (home is null || LivingWorld.Simulation.Economy.Supply.WaterFetch.PotWater(world, home) <= 0) ThirstDry++;
        }
    }

    /// <summary>Uma linha por seed; as chaves `mc_*` são horas (o pareado divide pelas horas vividas).</summary>
    public string Measure()
    {
        var sb = new StringBuilder();
        void P(string k, long v) => sb.Append(CultureInfo.InvariantCulture, $" mc_{k}={v}");
        P("h5", Hours[0]); P("sede5", Thirst[0]); P("fome5", Hunger[0]); P("h14", Hours[1]); P("sede14", Thirst[1]); P("fome14", Hunger[1]);
        P("acordado", Awake); P("dormindo", Asleep); P("so", Alone); P("fora", Away);
        P("sede5_acordado", ThirstAwake); P("sede5_dormindo", ThirstAsleep); P("sede5_so", ThirstAlone); P("sede5_fora", ThirstAway);
        P("sede5_seca", ThirstDry); P("sede5_criancadorme", ThirstChildAsleep); P("fome5_sem", HungerDry); P("fome5_so", HungerAlone);
        P("levadas", world.InventionTally.ChildrenTaken); P("deixadas", world.InventionTally.ChildrenLeftAlone);
        P("na_rua", world.InventionTally.ChildrenStranded); P("achadas", world.InventionTally.ChildrenFound);
        return sb.ToString();
    }
}
