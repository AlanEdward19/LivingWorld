using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#961: quem está em casa não sai para uma visita ao largo que a casa cortaria em minutos: a pergunta da #508 (<see cref="SocialOuting.CalledBackSoon"/>) também olha o turno que começa no meio da saída,
/// os hábitos de quem ainda está na cama, a hora de dormir e o frio que a porta não vê.</summary>
public class EmptySquare961Tests
{
    private const long Minute = 60_000L;

    /// <summary>As 12 sementes da issue, 56 dias: antes 7 voltas para casa em menos de 15 min depois de chegar ao largo (3 na semente 3), hoje uma, na 10. As idas seguem: 1306 antes, 1261 hoje.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Over_twelve_seeds_nobody_goes_to_the_square_to_come_straight_back()
    {
        ulong[] seeds = [99, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];
        var rows = seeds.AsParallel().AsOrdered().Select(seed => (Seed: seed, Got: Square(seed))).ToList();
        string table = string.Join("; ", rows.Select(r => $"{r.Seed}: {r.Got.Back} de {r.Got.Trips}"));
        Assert.True(rows.Sum(r => r.Got.Back) <= 4 && rows.All(r => r.Got.Back <= 1), $"voltas em menos de 15 min: {table}");
        Assert.True(rows.Sum(r => r.Got.Trips) >= 1100, $"a regra não pode prender as pessoas em casa: {table}");
    }

    /// <summary>Cada motivo novo, no estado em que a regra de antes deixava sair: em casa, com nada urgente no fim da saída.</summary>
    [Fact]
    public void At_home_the_shift_the_bed_the_habits_and_the_cold_within_the_outing_keep_who_would_be_called_back()
    {
        int shift = 0, bed = 0, habit = 0, cold = 0, free = 0;
        foreach (ulong seed in new[] { 3UL, 6UL, 9UL })
        {
            var run = Couple(body: false, 7, seed, r => SandboxFixtures.WithoutFoodKinds505(r));
            long worth = SocialOuting.RulesOf(run.World)!.WorthMin * Minute;
            Assert.True(worth > 0);
            Live(run, 12, world =>
            {
                long now = world.CurrentDate.TotalMilliseconds, end = now + worth;
                foreach (var npc in world.Npcs)
                {
                    if (!npc.IsAlive || npc.ExtraNeeds is null || npc.Household is not { } h || npc.CurrentLocation != world.FindHousehold(h)!.Location) continue;
                    if (HomeLife.UrgentHomeServes(world, npc, end) || HomePlan.CallsHome(world, npc, end)) continue; // a regra da #508 já segurava
                    bool byShift = HomePlan.NextCommitment(world, npc, now) is { } next && next.Leave > now && next.Leave <= end && HomePlan.CallsHome(world, npc, next.Leave - 1);
                    bool byBed = Rhythm.WantsBed(world, npc, end);
                    bool byHabit = npc.CurrentAction == ActionType.Sleep && HomePlan.CallsHome(world, npc, end, awake: true);
                    bool byCold = npc.Wardrobe is not null && Wardrobe.ColdCallsBack(world, npc, now, end);
                    if (byShift) shift++;
                    if (byBed) bed++;
                    if (byHabit) habit++;
                    if (byCold) cold++;
                    bool stays = SocialOuting.CalledBackSoon(world, npc, now);
                    if (byShift || byBed || byHabit || byCold) Assert.True(stays, $"{npc.Name} sairia em {world.CurrentDate}: turno {byShift}, cama {byBed}, hábito {byHabit}, frio {byCold}");
                    else if (!stays) free++;
                }
            });
        }

        Assert.True(shift > 0 && bed > 0 && habit > 0 && cold > 0, $"cada motivo aparece: turno {shift}, cama {bed}, hábito {habit}, frio {cold}");
        Assert.True(free > 1000, $"sem motivo, a pessoa pode sair: {free}");
    }

    /// <summary>#1027: a refeição aberta em que a pessoa só espera o cônjuge também segura (é em casa que se espera). Antes a Helena, esperando o Marcos para o café, ia ao largo, a fome a chamava de volta em 5 min, e em
    /// casa ela esperava de novo: três voltas em meia hora na semente 3.</summary>
    [Fact]
    public void At_home_waiting_for_the_spouse_to_eat_nobody_leaves_for_the_square()
    {
        int waiting = 0;
        foreach (ulong seed in new[] { 3UL, 6UL, 9UL })
        {
            var run = Couple(body: false, 7, seed);
            Live(run, 12, world =>
            {
                long now = world.CurrentDate.TotalMilliseconds, end = now + SocialOuting.RulesOf(world)!.WorthMin * Minute;
                foreach (var npc in world.Npcs)
                {
                    if (!npc.IsAlive || npc.CurrentAction == ActionType.Sleep || npc.Household is not { } h || npc.CurrentLocation != world.FindHousehold(h)!.Location) continue;
                    if (HomePlan.CallsHome(world, npc, end) || !HomePlan.CallsHome(world, npc, end, awake: true)) continue; // de pé, só a espera pelo cônjuge separa as duas perguntas
                    waiting++;
                    Assert.True(SocialOuting.CalledBackSoon(world, npc, now), $"{npc.Name} sairia esperando o cônjuge em {world.CurrentDate}");
                }
            });
        }

        Assert.True(waiting > 0, "ninguém esperou o cônjuge");
    }

    /// <summary>#1027: quem ainda dorme e vai se levantar para sair olha as necessidades na queda da vigília: a bexiga cai mais devagar no sono, e o Marcos saía da cama direto para o largo e voltava em 5 min para o vaso, antes do turno.</summary>
    [Fact]
    public void Who_is_still_asleep_asks_with_the_waking_decay()
    {
        var lower = new Dictionary<string, int> { ["bladder"] = 0, ["hunger"] = 0, ["thirst"] = 0 };
        Live(Couple(body: false, 7, 3), 3, world =>
        {
            long now = world.CurrentDate.TotalMilliseconds, end = now + 60 * Minute;
            foreach (var npc in world.Npcs)
            {
                if (!npc.IsAlive || npc.ExtraNeeds is null) continue;
                foreach (string need in lower.Keys.ToList())
                {
                    double same = HomeLife.Value(world, npc, need, end)!.Value, up = HomeLife.AwakeValue(world, npc, need, end)!.Value;
                    if (npc.CurrentAction != ActionType.Sleep) Assert.Equal(same, up); // de pé, é a mesma conta
                    else if (npc.SleepNeed.DecayRatePerHour < 0 && same > 0)
                    {
                        Assert.True(up <= same + 0.5, $"{npc.Name}, {need}: {up:F1} de pé, {same:F1} dormindo"); // a taxa da bexiga se refaz de hora em hora: logo ao deitar as duas ainda são iguais
                        if (up < same - 0.3) lower[need]++;
                    }
                }
            }
        });
        Assert.All(lower, l => Assert.True(l.Value > 100, $"{l.Key}: só {l.Value} leituras de quem dorme caem mais de pé"));
    }

    /// <summary>Sem <c>worthMin</c> no dado nada segura: é o mundo de antes.</summary>
    [Fact]
    public void Without_the_data_nothing_holds_anyone_at_home()
    {
        var run = Couple(body: false, 7, 3, CareBeforeLeaving508Tests.WithoutWorth);
        Live(run, 2, world => Assert.All(world.Npcs, n => Assert.False(SocialOuting.CalledBackSoon(world, n, world.CurrentDate.TotalMilliseconds))));
    }

    private static (int Back, int Trips) Square(ulong seed)
    {
        var run = Couple(body: false, 7, seed, r => SandboxFixtures.WithoutFoodKinds505(r));
        var square = run.World.Cities.First().Location; // #468: o largo de cada mapa (era a célula fixa do antigo)
        var at = new Dictionary<NpcId, CellCoord>();
        var arrived = new Dictionary<NpcId, long>();
        int back = 0, trips = 0;
        Live(run, 56, world =>
        {
            long now = world.CurrentDate.TotalMilliseconds;
            foreach (var npc in world.Npcs)
            {
                if (!npc.IsAlive) continue;
                var here = npc.CurrentLocation;
                bool known = at.TryGetValue(npc.Id, out var before);
                at[npc.Id] = here;
                if (!known || before == here || npc.Household is not { } h) continue;
                var home = world.FindHousehold(h)!.Location;
                if (here == square && before == home) { arrived[npc.Id] = now; trips++; }
                else if (before == square && arrived.Remove(npc.Id, out long since) && here == home && now - since < 15 * Minute) back++;
            }
        });
        return (back, trips);
    }
}
