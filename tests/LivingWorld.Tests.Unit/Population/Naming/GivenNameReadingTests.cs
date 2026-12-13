using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Population.Naming;

namespace LivingWorld.Tests.Unit.Population.Naming;

/// <summary>#225: o criador avisa (sem bloquear) quando o nome próprio soa do outro sexo. Quem decide é a fonologia da cultura:
/// a terminação mais longa que casa, primeiro as da própria cultura, depois as de qualquer cultura do mundo.</summary>
public class GivenNameReadingTests
{
    private static CultureNaming Culture(string[] female, string[] male) =>
        new(["Bar", "Gal"], female, male, [""], Lineage.Patrilineal, false, 0.2);

    [Fact]
    public void The_culture_endings_decide_the_sex_a_name_reads_as()
    {
        var culture = Culture(["ina", "eth", "ra"], ["ek", "or", "us"]);

        var female = culture.ReadGivenName("Barina");
        var male = culture.ReadGivenName("Galor");

        Assert.Equal(new GivenNameReading(Sex.Female, "ina", true), female);
        Assert.Equal(new GivenNameReading(Sex.Male, "or", true), male);
    }

    [Fact]
    public void The_longest_ending_wins_and_the_case_does_not_matter()
    {
        var culture = Culture(["ra", "a"], ["an"]);

        Assert.Equal("ra", culture.ReadGivenName("BARRA")!.Ending);
        Assert.Equal(Sex.Male, culture.ReadGivenName("Galan")!.Sex);
    }

    [Fact]
    public void Without_a_culture_verdict_the_endings_of_the_whole_world_decide_and_say_so()
    {
        var culture = Culture(["eth"], ["ek"]);

        var ana = culture.ReadGivenName("Ana");
        var pedro = culture.ReadGivenName("Pedro");

        Assert.Equal(new GivenNameReading(Sex.Female, "a", false), ana);
        Assert.Equal(new GivenNameReading(Sex.Male, "o", false), pedro);
    }

    [Fact]
    public void A_name_no_ending_fits_reads_as_nothing_and_the_ending_alone_is_not_a_name()
    {
        var culture = Culture(["eth"], ["ek"]);

        Assert.Null(culture.ReadGivenName("Brux"));
        Assert.Null(culture.ReadGivenName("eth"));
        Assert.Null(culture.ReadGivenName(""));
    }
}
