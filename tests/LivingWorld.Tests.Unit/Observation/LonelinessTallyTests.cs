using LivingWorld.Domain.Cities;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Observation;

/// <summary>#489 (AD-358): a medida de solidão por pessoa não depende de poucas pessoas, separa quem mora só de quem mora acompanhado e conta
/// pessoa-dias pelo pior momento do dia.</summary>
public class LonelinessTallyTests
{
    private static void Days(LonelinessTally t, long id, bool alone, int days, double loneliness, long fromDay = 0)
    {
        for (long h = fromDay * 24; h < (fromDay + days) * 24; h++) t.Add(id, alone, h, loneliness, 10);
    }

    [Fact]
    public void One_very_lonely_person_moves_the_head_count_by_one_not_the_whole_measure()
    {
        var t = new LonelinessTally();
        for (int i = 0; i < 10; i++) Days(t, i, alone: true, 40, 0.1);
        Days(t, 99, alone: true, 40, 0.9);

        var g = t.Stats(alone: true);
        Assert.Equal(11, g.People);
        Assert.Equal(0.1, g.MeanMedian, 9); // a mediana segue a gente comum
        Assert.Equal(1 / 11.0, g.People02, 9);
        Assert.Equal(1 / 11.0, g.PeopleDay05, 9);
        Assert.Equal(40 / 440.0, g.Days02, 9);
        Assert.Equal(40 / 440.0, g.Days05, 9);

        // a soma de horas de 0,5+ (AD-186) é toda dessa uma pessoa; a mediana e a contagem de pessoas não mudam se ela piorar
        var worse = new LonelinessTally();
        for (int i = 0; i < 10; i++) Days(worse, i, alone: true, 40, 0.1);
        Days(worse, 99, alone: true, 40, 1.0);
        Assert.Equal(g.MeanMedian, worse.Stats(alone: true).MeanMedian, 9);
        Assert.Equal(g.People02, worse.Stats(alone: true).People02, 9);
    }

    [Fact]
    public void Alone_and_accompanied_are_separate_and_a_short_stay_counts_only_in_person_days()
    {
        var t = new LonelinessTally();
        Days(t, 1, alone: false, 60, 0.0);
        Days(t, 1, alone: true, 10, 0.6, fromDay: 60); // mudou para casa só por 10 dias: passagem, não modo de viver
        Days(t, 2, alone: true, 31, 0.3);

        var alone = t.Stats(alone: true);
        Assert.Equal(1, alone.People);
        Assert.Equal(0.3, alone.MeanMedian, 9);
        Assert.Equal(41, alone.PersonDays);
        Assert.Equal(1.0, alone.Days02, 9); // os 41 dias com 0,2+
        Assert.Equal(10 / 41.0, alone.Days05, 9);

        var company = t.Stats(alone: false);
        Assert.Equal(1, company.People);
        Assert.Equal(0, company.Days02);
    }

    [Fact]
    public void A_day_is_lonely_by_its_worst_hour_and_the_share_counts_hours()
    {
        var t = new LonelinessTally();
        for (long h = 0; h < 30 * 24; h++) t.Add(7, true, h, h % 24 == 20 ? 0.25 : 0.0, 0); // uma hora por dia sentindo-se só
        var g = t.Stats(alone: true);
        Assert.Equal(1.0, g.Days02, 9);
        Assert.Equal(1 / 24.0, g.Share02Median, 9);
        Assert.Equal(0, g.People02); // menos de 5% das horas
    }

    [Fact]
    public void Quantile_interpolates_between_neighbours()
    {
        Assert.Equal(2.5, LonelinessTally.Quantile([1, 2, 3, 4], 0.5), 9);
        Assert.Equal(3.7, LonelinessTally.Quantile([1, 2, 3, 4], 0.9), 9);
        Assert.Equal(0, LonelinessTally.Quantile([], 0.5));
    }

    [Fact]
    public void The_village_hour_splits_adults_by_who_lives_with_them()
    {
        var (world, clock) = ScenarioRunner.Create(3, initialPopulation: 40);
        clock.Run(world, 24);
        var t = new LonelinessTally(world) { HoursPerDay = world.Calendar.HoursPerDay };
        t.SampleHour();

        var adults = world.AliveNpcIndex.Alive.Where(n => n.AgeYears(world.CurrentDate) >= 16).ToList();
        int aloneExpected = adults.Count(n => n.Household is not { } h || world.FindHousehold(h) is not { IsHomeless: false } home
            || home.Members.Count(m => world.FindNpc(m) is { IsAlive: true }) <= 1);
        Assert.Equal(aloneExpected, t.Stats(alone: true).PersonDays);
        Assert.Equal(adults.Count - aloneExpected, t.Stats(alone: false).PersonDays);
    }

    [Fact]
    public void Ad192_modes_combine_with_a_plus()
    {
        var both = StreetRules.Default.WithAd192Mode("nowentout+noleftalone");
        Assert.False(both.SightAtOutingDestination);
        Assert.False(both.CompanyLeavingWakes);
        Assert.True(StreetRules.Default.WithAd192Mode("nowentout").CompanyLeavingWakes);
    }
}
