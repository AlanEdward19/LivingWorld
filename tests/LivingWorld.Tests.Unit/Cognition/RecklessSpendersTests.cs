using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Economy.Credit;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>#150: quem não segura o dinheiro quebra de verdade e segue pelos caminhos que o mundo já tem: fiado de parente ou conhecido, dívida, calote. São poucos: a vila
/// não quebra com eles.</summary>
public class RecklessSpendersTests(ITestOutputHelper output)
{
    private const int Years = 15;
    private const int Broke = 0, Tab = 1, Default = 2;

    private sealed record Life(ulong Seed, long Id, bool Reckless, int[] Since, int BrokeMonths);

    /// <summary>Os adultos do começo por quinze anos: em que mês cada um, com emprego, ficou sem dinheiro, comprou comida fiada e deu calote (−1: nunca).</summary>
    private static List<Life> Follow(ulong seed)
    {
        var (world, clock) = ScenarioRunner.Create(seed);
        var traits = PersonalityRules.Default;
        var people = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 18 and < 55).OrderBy(n => n.Id.Value)
            .Select(n => (Npc: n, Life: new Life(seed, n.Id.Value, traits.RecklessnessOf(n.Personality) >= 1, [-1, -1, -1], 0))).ToArray();
        for (int month = 0; month < Years * world.Calendar.MonthsPerYear; month++)
        {
            clock.Run(world, world.Calendar.HoursPerMonth);
            var tabs = world.Credit?.Loans.Where(l => l.Purpose == LoanPurpose.Food).Select(l => l.Borrower).ToHashSet() ?? [];
            var defaults = world.Credit?.Defaults.Select(d => d.Npc).ToHashSet() ?? [];
            for (int i = 0; i < people.Length; i++)
            {
                var (npc, life) = people[i];
                if (!npc.IsAlive) continue;
                bool broke = npc.Employer is not null && npc.Wallet.Amount < 10;
                if (broke) people[i].Life = life with { BrokeMonths = life.BrokeMonths + 1 };
                bool[] now = [broke, tabs.Contains(npc.Id.Value), defaults.Contains(npc.Id.Value)];
                for (int k = 0; k < now.Length; k++) if (now[k] && life.Since[k] < 0) life.Since[k] = month;
            }
        }

        return [.. people.Select(p => p.Life)];
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void Who_cannot_hold_money_goes_broke_and_into_debt_and_they_are_few()
    {
        var lives = ParallelSeeds.Map(301, 20, Follow).SelectMany(x => x).ToList();
        var reckless = lives.Where(l => l.Reckless).ToList();
        var others = lives.Where(l => !l.Reckless).ToList();
        string Count(List<Life> of) => $"{of.Count} pessoas, {of.Count(l => l.Since[Broke] >= 0)} quebraram, {of.Count(l => l.Since[Tab] >= 0)} no fiado, {of.Count(l => l.Since[Default] >= 0)} calotes";
        var whole = reckless.Where(l => l.Since[Tab] >= 0 && l.Since[Default] > l.Since[Tab] && l.BrokeMonths >= 12).ToList(); // o caso do começo ao fim
        string line = $"não seguram: {Count(reckless)}; os outros: {Count(others)}; do fiado ao calote: "
            + string.Join(", ", whole.Select(l => $"semente {l.Seed} pessoa {l.Id} (quebrou no mês {l.Since[Broke]}, fiado {l.Since[Tab]}, calote {l.Since[Default]}, {l.BrokeMonths} meses sem nada)"));
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("LW_PAIRS_OUT") is { Length: > 0 } file) File.AppendAllText(file, line + "\n");
        Assert.True(2 * reckless.Count(l => l.Since[Broke] >= 0) > reckless.Count, line);
        Assert.True(20 * lives.Count(l => l.Since[Broke] >= 0) < lives.Count, line); // menos de um em vinte
        Assert.NotEmpty(whole);
    }
}
