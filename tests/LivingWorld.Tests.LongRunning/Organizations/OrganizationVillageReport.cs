using LivingWorld.Domain.History;
using LivingWorld.Domain.Organizations;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using Xunit.Abstractions;

namespace LivingWorld.Tests.LongRunning.Organizations;

/// <summary>#786: o que a guilda muda na vida de quem é do ofício dela, na vila padrão inteira, sem nada montado. Medida sem asserção, de
/// 7 a 17 minutos, que só roda pedida: <c>LW_GUILD_REPORT=1 bash scripts/test.sh --project longrunning --filter "FullyQualifiedName~OrganizationVillageReport"</c>.</summary>
public class OrganizationVillageReport(ITestOutputHelper output)
{
    private const int Seeds = 20, Years = 10;

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Loans { get; } = [];
        public void Record(WorldEvent e) { if (e.Kind == WorldEventKind.LoanGranted) Loans.Add(e); }
    }

    private static OrganizationRules Rules(Func<OrganizationType, OrganizationType> change) =>
        new() { Types = [.. MedievalOrganizations.Types.Select(change)] };

    /// <summary>Por pessoa-ano vivida: dias com fome crítica, dias sem emprego e empréstimos para comer; no fim, vivos, bolsa e perícia.
    /// <c>YoungSkill</c>: a perícia de quem tinha de 4 a 15 anos no primeiro dia, no ofício que acabou tendo.</summary>
    private sealed record Life(double Hungry, double Jobless, double Loans, double Alive, double Wallet, double Skill, double YoungSkill, double Member, int People);

    /// <summary>A mesma gente nos três braços: os adultos de até 50 anos, dos ofícios que formam guilda, que a vila já tem no primeiro dia
    /// (entrem na guilda ou não, para a escolha de entrar não pesar na conta).</summary>
    private static Life Live(ulong seed, OrganizationRules? rules)
    {
        var (world, _) = ScenarioRunner.Create(seed, organizationRules: rules);
        var sink = new Sink();
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), 1000, sink);
        var skills = ScenarioRunner.DefaultSkillsRules.SkillByProfession;
        var people = world.AliveNpcIndex.Alive.Where(n => n.AgeYears(world.CurrentDate) is >= 18 and <= 50 && skills.ContainsKey(n.Profession.Id)).ToList();
        var young = world.AliveNpcIndex.Alive.Where(n => n.AgeYears(world.CurrentDate) is >= 4 and < 16).ToList();
        var trade = people.ToDictionary(n => n.Id, n => skills[n.Profession.Id]);
        long hungry = 0, jobless = 0, member = 0, days = 0;
        for (long day = 0; day < Years * world.Calendar.HoursPerYear / world.Calendar.HoursPerDay; day++)
        {
            var today = new HashSet<long>();
            for (int part = 0; part < 4; part++)
            {
                clock.Run(world, world.Calendar.HoursPerDay / 4);
                foreach (var npc in people)
                    if (npc.IsAlive && 100 - npc.HungerAt(world.CurrentDate.TotalHours) > NeedDistressTally.Critical) today.Add(npc.Id.Value);
            }
            hungry += today.Count;
            foreach (var npc in people)
            {
                if (!npc.IsAlive) continue;
                days++;
                if (npc.Employer is null) jobless++;
                if (world.Organizations?.Of(npc.Id.Value).Count > 0) member++;
            }
        }
        double years = days * (double)world.Calendar.HoursPerDay / world.Calendar.HoursPerYear;
        var ids = people.Select(n => n.Id.Value.ToString()).ToHashSet();
        int loans = sink.Loans.Count(e => e.Payload!.Split('|') is var p && ids.Contains(p[3]) && p[4] == "comida");
        var alive = people.Where(n => n.IsAlive).ToList();
        return new Life(hungry / years, jobless / years, loans / years, alive.Count / (double)people.Count,
            alive.Select(n => (double)n.Wallet.Amount).DefaultIfEmpty(0).Average(), alive.Select(n => n.Skills.Get(trade[n.Id])).DefaultIfEmpty(0).Average(),
            young.Where(n => n.IsAlive && skills.ContainsKey(n.Profession.Id)).Select(n => n.Skills.Get(skills[n.Profession.Id])).DefaultIfEmpty(0).Average(),
            member / (double)days, people.Count);
    }

    [Trait("Category", "Report")]
    [Fact]
    public void What_the_guild_changes_in_the_ordinary_village()
    {
        if (Environment.GetEnvironmentVariable("LW_GUILD_REPORT") != "1") return;
        var benefits = Rules(t => t with { Guarantee = new OrganizationGuarantee(), Teaching = 0.5 });
        var runs = ParallelSeeds.Map(1, Seeds, seed => (None: Live(seed, null), Today: Live(seed, Rules(t => t)), Full: Live(seed, benefits)));
        void Row(string name, Func<Life, double> of, bool lessIsBetter)
        {
            string Against(Func<(Life None, Life Today, Life Full), Life> arm)
            {
                var gaps = runs.Select(r => of(arm(r)) - of(r.None)).ToList();
                double mean = gaps.Average(), error = Math.Sqrt(gaps.Sum(g => (g - mean) * (g - mean)) / (gaps.Count - 1) / gaps.Count);
                return $"{runs.Average(r => of(arm(r))):F2} (dif {mean:+0.00;-0.00;0.00} ± {error:F2}; melhor em {gaps.Count(g => lessIsBetter ? g < 0 : g > 0)}/{gaps.Count})";
            }
            output.WriteLine($"{name}: sem {runs.Average(r => of(r.None)):F2} | socorro {Against(r => r.Today)} | socorro+aval+ensino {Against(r => r.Full)}");
        }
        output.WriteLine($"{runs.Average(r => r.None.People):F0} pessoas por vila, {Years} anos, {Seeds} sementes; tempo como membro: "
            + $"{runs.Average(r => r.Today.Member):P0} e {runs.Average(r => r.Full.Member):P0}");
        Row("dias de fome crítica por pessoa-ano", l => l.Hungry, true);
        Row("dias sem emprego por pessoa-ano", l => l.Jobless, true);
        Row("empréstimos para comer por pessoa-ano", l => l.Loans, false);
        Row("vivos no fim (fração)", l => l.Alive, false);
        Row("bolsa média no fim", l => l.Wallet, false);
        Row("perícia no ofício no fim", l => l.Skill, false);
        Row("perícia no ofício de quem era criança", l => l.YoungSkill, false);
    }
}
