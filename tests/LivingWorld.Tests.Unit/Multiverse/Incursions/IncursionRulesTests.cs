using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Multiverse.Incursions;

namespace LivingWorld.Tests.Unit.Multiverse.Incursions;

/// <summary>#691: o bloco <c>Multiverse.Incursions</c>, o desfecho por regra e o livro das incursões, sem mundo nenhum.</summary>
public class IncursionRulesTests
{
    private const long DayMs = 86_400_000, HourMs = DayMs / 24, YearMs = 360 * DayMs;

    [Fact]
    public void Multiverse_block_turns_incursions_on_and_enabled_false_turns_them_off()
    {
        Assert.NotNull(MultiverseScenarioBlock.Read("""{"Multiverse":{}}""").Value!.Incursions);
        Assert.Null(MultiverseScenarioBlock.Read("""{"Multiverse":{"Incursions":{"Enabled":false}}}""").Value!.Incursions);
        Assert.Null(new MultiverseRules().Incursions); // um save de antes da #691
        var read = MultiverseScenarioBlock.Read("""{"Multiverse":{"Incursions":{"Threshold":0.4,"Relief":{"StudyMax":0.5}}}}""").Value!.Incursions!;
        Assert.Equal((0.4, 0.5, IncursionRules.Default.Stages.Count), (read.Threshold, read.Relief.StudyMax, read.Stages.Count));
    }

    [Fact]
    public void Example_scenario_declares_every_kind_of_cause_by_data()
    {
        var read = MultiverseScenarioBlock.Read(File.ReadAllText(Path.Combine(Cities.SandboxFixtures.RepoRoot(), "scenarios", "multiverse", "incursoes.json")));
        Assert.True(read.IsSuccess, read.Error);
        var kinds = read.Value!.Incursions!.Causes.Concat(IncursionRules.Default.Causes).Select(c => c.Kind).ToHashSet();
        Assert.Equal(Enum.GetValues<IncursionCauseKind>().ToHashSet(), kinds);
    }

    [Theory]
    [InlineData("""{"Threshold":0}""", "Threshold")]
    [InlineData("""{"RecoverPerYear":-1}""", "RecoverPerYear")]
    [InlineData("""{"Causes":[]}""", "Causes")]
    [InlineData("""{"Causes":[{"Id":"a|b","Name":"x","Kind":"Wear"}]}""", "Causes[0].Id")]
    [InlineData("""{"Causes":[{"Id":"a","Name":"x","Kind":"Artifact"}]}""", "Causes[0].ResourceId")]
    [InlineData("""{"Causes":[{"Id":"a","Name":"x","Kind":"Machine"}]}""", "Causes[0].BuildingTypeId")]
    [InlineData("""{"Causes":[{"Id":"a","Name":"x","Kind":"Order"}]}""", "Causes[0].Force")]
    [InlineData("""{"Causes":[{"Id":"a","Name":"x","Kind":"Wear"},{"Id":"a","Name":"y","Kind":"Wear"}]}""", "Causes[1].Id")]
    [InlineData("""{"Stages":[{"Id":"a","Name":"x","Days":3}]}""", "Stages")]
    [InlineData("""{"Stages":[{"Id":"a","Name":"x","Days":0},{"Id":"b","Name":"y","Days":1}]}""", "Stages[0].Days")]
    [InlineData("""{"Relief":{"Remedies":[{"ResourceId":0,"Power":1}]}}""", "Relief.Remedies[0].ResourceId")]
    [InlineData("""{"Harm":{"DeathShare":2}}""", "Harm.DeathShare")]
    [InlineData("""{"Outcomes":[{"Id":"a","Name":"x","Kind":"Averted"}]}""", "Outcomes")]
    [InlineData("""{"Outcomes":[{"Id":"a","Name":"x","Kind":"Merged","Escape":0.5}]}""", "Outcomes[0].Escape")]
    [InlineData("""{"Treshold":0.5}""", "Treshold")]
    public void Bad_block_is_refused_with_the_field_name(string incursions, string field)
    {
        var read = MultiverseScenarioBlock.Read("""{"Multiverse":{"Incursions":""" + incursions + "}}");
        Assert.False(read.IsSuccess);
        Assert.Contains(field, read.Error);
    }

    [Theory]
    [InlineData(0.2, true, IncursionOutcomeKind.Scarred)]
    [InlineData(0.6, true, IncursionOutcomeKind.Merged)]
    [InlineData(0.6, false, IncursionOutcomeKind.Destroyed)]
    [InlineData(1.4, true, IncursionOutcomeKind.Annihilated)]
    [InlineData(1.4, false, IncursionOutcomeKind.Annihilated)]
    public void Deadline_outcome_comes_from_the_force_left_and_the_kinship(double grip, bool sharedOrigin, IncursionOutcomeKind expected)
    {
        Assert.Equal(expected, IncursionRules.Default.AtDeadline(grip, sharedOrigin).Kind);
        Assert.Equal(IncursionOutcomeKind.Averted, IncursionRules.Default.Released(overlapping: false).Kind);
        Assert.Equal(IncursionOutcomeKind.Scarred, IncursionRules.Default.Released(overlapping: true).Kind);
    }

    private static (MultiverseRegistry Registry, Guid A, Guid B) Two()
    {
        Guid a = Guid.Parse("00000000-0000-0000-0000-000000000001"), b = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var registry = new MultiverseRegistry(a, a);
        registry.Add(a, null, UniverseKind.Branch, "raiz", 7, 7, 0, 0);
        registry.Add(b, a, UniverseKind.Branch, "linha", 8, 7, 0, 0);
        return (registry, a, b);
    }

    [Fact]
    public void Boundary_worn_by_crossings_yields_and_names_the_cause()
    {
        var (registry, a, b) = Two();
        var rules = IncursionRules.Default;
        var book = registry.UseIncursions();
        int crossings = 0;
        while (book.Yielding(registry, a, rules, DayMs) is null)
        {
            registry.Append("crossed", [a, b], "x");
            book.Catch(registry, rules, YearMs);
            Assert.True(++crossings < 50);
        }
        Assert.Equal(10, crossings); // 10 × 0,06 nos dois
        Assert.Equal("travessias", book.Blamed(a, b));
        book.Catch(registry, rules, YearMs); // o diário nunca conta duas vezes
        Assert.Equal(0.6, registry.Find(a)!.Strain, 6);
    }

    [Fact]
    public void Time_heals_the_boundary_and_an_end_writes_both_histories()
    {
        var (registry, a, b) = Two();
        var rules = IncursionRules.Default;
        var book = registry.UseIncursions();
        book.WearOut(registry, a, "travessias", 0.5);
        registry.Sync(a, DayMs);
        book.Catch(registry, rules, YearMs);
        double before = registry.Find(a)!.Strain;
        registry.Sync(a, DayMs + YearMs);
        book.Catch(registry, rules, YearMs);
        Assert.Equal(before - rules.RecoverPerYear, registry.Find(a)!.Strain, 6);

        var started = book.Start(registry, rules, a, b, rules.CauseOf("ordem")!, registry.ElapsedMs, DayMs);
        Assert.Equal(30 * DayMs, started.DeadlineElapsedMs - started.StartElapsedMs);
        Assert.Null(book.Nearest(registry, a, IncursionRules.Default, DayMs)); // uma por universo
        Assert.Contains(UniverseAnchor.Incursion, registry.AnchorsOf(registry.Find(b)!));
        var ended = book.End(registry, rules, started, rules.Released(true), registry.ElapsedMs);
        Assert.Equal(rules.ScarWear, registry.Find(b)!.Strain, 6);
        var last = registry.Journal[^1];
        Assert.Equal(("incursion.ended", started.JournalId), (last.Kind, last.CauseId!.Value));
        Assert.Equal([a, b], last.Universes);
        Assert.True(ended.Over);
    }

    /// <summary>50 anos de dívida: uma fatia por dia, nunca maior que o teto, e no prazo sobra no máximo o que cabe na espera; com teto baixo, no prazo ainda falta.</summary>
    [Theory]
    [InlineData(18_000, 3_600, true)]
    [InlineData(18_000, 100, false)]
    [InlineData(20, 3_600, true)]
    public void Debt_is_spread_over_the_stages_and_never_passes_the_ceiling(int debt, int most, bool onTime)
    {
        var (registry, a, b) = Two();
        var rules = IncursionRules.Default;
        registry.Sync(a, debt * DayMs);
        var record = registry.UseIncursions().Start(registry, rules, a, b, rules.CauseOf("ordem")!, registry.ElapsedMs, DayMs);
        long biggest = 0;
        for (int day = 0; day < 30; day++)
        {
            long today = IncursionBook.DaysToLive(registry, record, b, rules, DayMs, most);
            biggest = Math.Max(biggest, today);
            registry.Simulated(b, registry.Find(b)!.SimulatedToMs + today * DayMs);
            registry.Sync(a, registry.ElapsedMs + DayMs);
        }
        Assert.True(biggest <= Math.Min(most, Math.Max(rules.Debt.WaitDays, debt / 30 + 1)), $"{biggest}");
        Assert.Equal(onTime, IncursionBook.DaysToLive(registry, record, b, rules, DayMs, most) == 0);
        Assert.Equal(onTime ? 0 : (registry.DebtMs(registry.Find(b)!) / DayMs - rules.Debt.WaitDays + most - 2) / (most - 1), IncursionBook.DaysLeft(registry, record, rules, DayMs, _ => most));
        if (onTime) Assert.True(registry.DebtMs(registry.Find(b)!) <= rules.Debt.WaitDays * DayMs);
    }

    /// <summary>A fatia encolhe com a gente que o mundo tem, e nunca passa do teto nem fica sem dia nenhum.</summary>
    [Theory]
    [InlineData(100, 1, 25)]
    [InlineData(1_000, 1, 5)]
    [InlineData(100, 2, 12)] // dois devendo dividem o mesmo trabalho
    [InlineData(1_000_000, 1, 2)]
    [InlineData(0, 1, 41)]
    public void Slice_shrinks_with_the_people_of_the_world_and_is_shared(int people, int sharing, int days) => Assert.Equal(days, new IncursionDebt().SliceDays(people, 3_600, sharing));

    [Fact]
    public void Who_owes_too_much_time_collides_only_without_another_pair()
    {
        var (registry, a, b) = Two();
        var rules = IncursionRules.Default with { Debt = new() { MaxDays = 100 } };
        var book = registry.UseIncursions();
        registry.Sync(a, 200 * DayMs);
        Assert.Equal(b, book.Nearest(registry, a, rules, DayMs)!.Id);
        var c = Guid.Parse("00000000-0000-0000-0000-000000000003");
        registry.Add(c, null, UniverseKind.Foreign, "longe", 9, 9, 0, registry.ElapsedMs);
        Assert.Equal(b, book.Nearest(registry, a, IncursionRules.Default, DayMs)!.Id); // o mais próximo
        Assert.Equal(c, book.Nearest(registry, a, rules, DayMs)!.Id);
        foreach (var worn in new[] { a, b, c }) registry.Strain(worn, 1);
        Assert.Equal(c, book.Yielding(registry, a, rules, DayMs)!.Id);
    }

    [Theory]
    [InlineData(0, 10, 4, "WaitDays")]
    [InlineData(10, -1, 4, "MaxDays")]
    [InlineData(10, 10, 0, "LeadDays")]
    public void Debt_out_of_range_is_refused_by_name(int wait, int max, int lead, string field) =>
        Assert.Contains($"Debt.{field}", (IncursionRules.Default with { Debt = new() { WaitDays = wait, MaxDays = max, LeadDays = lead } }).Validate(), StringComparison.Ordinal);

    /// <summary>O hospedeiro só decide na virada do dia do universo aberto: a hora da colisão é a primeira virada a partir do prazo, na data de lá.</summary>
    [Theory]
    [InlineData(24, 0, 24)] // o prazo já cai numa virada
    [InlineData(34, 0, 48)]
    [InlineData(34, 14, 34)] // 34h daqui é meia-noite num universo 14h adiantado
    [InlineData(34, -5, 53)] // e às 5h num atrasado, que vira o dia 19h depois
    public void The_collision_comes_at_the_first_day_turn_from_the_deadline(int deadlineHour, int offsetHours, int expectedHour) =>
        Assert.Equal(expectedHour * HourMs, IncursionBook.TurnFrom(deadlineHour * HourMs, offsetHours * HourMs, 24 * HourMs));

    /// <summary>Uma ordem de cada vez: o que o alívio tira nunca passa do que havia, e a causa que some leva a força dela.</summary>
    [Fact]
    public void Grip_falls_with_relief_and_with_the_cause()
    {
        var (registry, a, b) = Two();
        var record = registry.UseIncursions().Start(registry, IncursionRules.Default, a, b, IncursionRules.Default.CauseOf("rasgador")!, 0, DayMs);
        Assert.Equal(0.6, record.Grip, 6);
        Assert.Equal(0.35, (record with { Mended = 0.2, Studied = 0.05 }).Grip, 6);
        Assert.Equal(0, (record with { Mended = 9 }).Grip, 6);
        Assert.Equal(0, (record with { CauseGone = true }).Grip, 6);
    }

    /// <summary>#1166: as passagens e as colisões no mesmo bloco: cada erro diz o campo dele, e o poder de uma passagem continua conferido.</summary>
    [Theory]
    [InlineData("""[{"Id":""}]""", """{"Threshold":0}""", "Multiverse.Passages[0]")]
    [InlineData("""[{"Id":"fenda","Powers":["x"],"Prepare":{"Breaks":{"Energy":{}}},"Open":{"Breaks":{"Energy":{}}}}]""", """{"Threshold":0}""", "Multiverse.Incursions.Threshold")]
    [InlineData("""[{"Id":"fenda","Powers":["x"],"Prepare":{"Breaks":{"Energy":{}}},"Open":{"Breaks":{"Energy":{}}}}]""", """{"Threshold":0.5}""", null)]
    public void Passages_and_incursions_are_both_checked(string passages, string incursions, string? error)
    {
        var read = MultiverseScenarioBlock.Read("{\"Multiverse\":{\"Passages\":" + passages + ",\"Incursions\":" + incursions + "}}");
        if (error is not null)
        {
            Assert.StartsWith(error, read.Error);
            return;
        }
        Assert.True(read.IsSuccess, read.Error);
        Assert.Equal((1, 0.5), (read.Value!.Passages!.Count, read.Value.Incursions!.Threshold));
        Assert.Equal("Multiverse.Passages[0].Powers[0]: poder desconhecido 'x'", read.Value.UnknownPower([]));
        Assert.Null(read.Value.UnknownPower(["x"]));
    }
}
