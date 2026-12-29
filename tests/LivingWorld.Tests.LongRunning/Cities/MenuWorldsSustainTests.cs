using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.LongRunning.Cities;

/// <summary>AD-190, regra do dono ("tem que funcionar no jogo"): os três mundos do menu se sustentam pelas próprias regras. Cada
/// mundo roda 10 anos numa seed (vila pequena 7, que colapsava: 40 → 14 em 20 anos em 57b59394; cidade média 2; metrópole 7, que
/// ia a 98 em 20 anos na AD-180) e precisa terminar com ao menos <see cref="PopulationFloor"/> da população inicial, mortes de fome
/// até <see cref="StarvationCeilingPerThousand"/> por mil pessoas-ano e nenhuma morte de sede. A junção que quebrou foi a AD-180 (o
/// ano de safra do menu com a faixa uniforme 500–1500). Medido com a AD-190: 38/40, 190/150, 471/400, 0 de fome e de sede. A cidade
/// média seed 1 e a metrópole seed 2 ainda passam fome em 20 anos (bloco de issue no decisions-log); o relatório de 20 anos × 3
/// seeds é <c>MenuWorldsYearsReport</c>. AD-191: de volta às seeds que colapsavam (cidade média seed 1, metrópole seed 2): a lavoura
/// que vale o grão, a ida de água que não volta vazia, a bolsa da casa a quem compra, o preço que olha o celeiro e a reserva de
/// fundação. E a cidade média atravessa uma quebra de safra de 1 em 50 anos sem perder mais de 10%.</summary>
[Trait("Category", "Scenario")]
public class MenuWorldsSustainTests
{
    public const double PopulationFloor = 0.9;
    public const double VillageFloor = 0.7;
    public const double StarvationCeilingPerThousand = 1.0;
    public const int Years = 10;

    /// <summary>#1339: a vila de quarenta pessoas tem uns oito nascimentos na década; sozinha, uma em cada catorze fica abaixo do piso por sorte (7 de 100
    /// sementes). O piso é o mesmo, na soma de 24 vilas, e nenhuma delas perde mais de três em cada dez (<see cref="VillageFloor"/>; a pior de 200 vilas perdeu um quarto). De sede não morre ninguém; de fome, no máximo uma pessoa nas 24 juntas: uma só já é
    /// 2,5 por mil na vila dela (medido: 1 em 100 vilas aqui, 0 em 100 na main de antes; #1358).</summary>
    [Fact]
    public void The_small_villages_of_the_menu_feed_themselves_for_a_decade()
    {
        var villages = new Decade[24];
        Parallel.For(0, villages.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) },
            i => villages[i] = Live("vila-pequena", (ulong)(i + 1), MenuWorlds.Load("vila-pequena", (ulong)(i + 1))));
        Assert.All(villages, v => Assert.True(v.Dehydrated == 0, v.Told));
        Assert.True(villages.Sum(v => v.Starved) <= 1, string.Join("; ", villages.Where(v => v.Starved > 0).Select(v => v.Told)));
        Assert.All(villages, v => Assert.True(v.After >= v.Before * VillageFloor, v.Told));
        int before = villages.Sum(v => v.Before), after = villages.Sum(v => v.After);
        Assert.True(after >= before * PopulationFloor, $"{before} → {after}: {string.Join("; ", villages.Select(v => v.Told))}");
    }

    [Theory]
    [InlineData("cidade-media", 1UL)]
    [InlineData("grande-metropole", 2UL)]
    public void Menu_world_feeds_itself_for_a_decade(string period, ulong seed) => Sustains(period, seed, MenuWorlds.Load(period, seed));

    /// <summary>A semente do menu em que a terra temperada mais próxima fica no sul (43° S): semeia em abril e colhe em janeiro. Com os
    /// meses do norte a cidade morria inteira (150 → 0, 96 de fome).</summary>
    [Theory]
    [InlineData("cidade-media", 612UL)]
    [InlineData("vila-pequena", 194UL)]
    public void Southern_menu_world_feeds_itself_for_a_decade(string period, ulong seed)
    {
        var loaded = MenuWorlds.Load(period, seed);
        Assert.True(loaded.World.ClimateRules.Weather!.LatitudeDeg < -30);
        Sustains(period, seed, loaded);
    }

    private sealed record Decade(int Before, int After, double Starvation, int Starved, int Dehydrated, string Told);

    private static void Sustains(string period, ulong seed, (WorldState World, WorldClock Clock) loaded)
    {
        var lived = Live(period, seed, loaded);
        Assert.True(lived.After >= lived.Before * PopulationFloor, lived.Told);
        FedAndWatered(lived);
    }

    private static void FedAndWatered(Decade lived)
    {
        Assert.True(lived.Starvation <= StarvationCeilingPerThousand, $"{lived.Told}: {lived.Starvation:F2} mortes de fome por mil pessoas-ano");
        Assert.True(lived.Dehydrated == 0, lived.Told);
    }

    private static Decade Live(string period, ulong seed, (WorldState World, WorldClock Clock) loaded)
    {
        var (world, baseClock) = loaded;
        var deaths = new Deaths();
        var clock = new WorldClock(baseClock.Systems, baseClock.MaxIterationsPerTick, deaths);
        int pop0 = world.AliveNpcIndex.Alive.Count;
        double personYears = 0;
        for (int y = 0; y < Years; y++)
        {
            int before = world.AliveNpcIndex.Alive.Count;
            clock.Run(world, world.Calendar.HoursPerYear);
            personYears += (before + world.AliveNpcIndex.Alive.Count) / 2.0;
        }
        int pop = world.AliveNpcIndex.Alive.Count;
        double starvation = deaths.Starved * 1000.0 / Math.Max(1, personYears);
        return new Decade(pop0, pop, starvation, deaths.Starved, deaths.Dehydrated, $"{period} seed {seed}: {pop0} → {pop} em {Years} anos ({deaths.Starved} de fome, {deaths.Dehydrated} de sede)");
    }

    /// <summary>AD-191: fator de safra de 1 em 50 anos (2% dos anos do menu ficam abaixo de 600).</summary>
    public const int OneInFiftyHarvest = 590;

    [Fact]
    public void The_middle_city_crosses_a_one_in_fifty_crop_failure_losing_at_most_a_tenth()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 2UL);
        const long failYear = 4; // o quinto ano
        clock.Run(world, failYear * world.Calendar.HoursPerYear - 1);
        foreach (var region in world.Map.Regions) world.SetClimateYear(region.Id, failYear, OneInFiftyHarvest);
        int before = world.AliveNpcIndex.Alive.Count;
        clock.Run(world, 2 * world.Calendar.HoursPerYear + 1); // a colheita quebrada e o ano até a seguinte
        int after = world.AliveNpcIndex.Alive.Count;
        Assert.True(after >= before * 0.9, $"quebra de safra: {before} → {after}");
    }

    private sealed class Deaths : IWorldEventSink
    {
        public int Starved, Dehydrated;

        public void Record(WorldEvent evt)
        {
            if (evt.SourceSystem != YearEventTally.DeathSource) return;
            if (evt.Kind == WorldEventKind.Starvation) Starved++;
            else if (evt.Kind == WorldEventKind.Dehydration) Dehydrated++;
        }
    }
}
