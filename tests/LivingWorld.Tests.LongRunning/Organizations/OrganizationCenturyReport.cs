using LivingWorld.Domain.History;
using LivingWorld.Domain.Organizations;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.LongRunning.Organizations;

/// <summary>#785: a vila padrão por um século, sem guilda e com a guilda completa (socorro, aval e ensino). Medida sem asserção, que só roda
/// pedida e grava uma linha por mundo e década em <c>LW_GUILD_CENTURY</c>: <c>LW_GUILD_CENTURY=/tmp/guilda.csv bash scripts/test.sh
/// --project longrunning --filter "FullyQualifiedName~OrganizationCenturyReport"</c>. <c>LW_GUILD_SEEDS</c> e <c>LW_GUILD_YEARS</c> encurtam.</summary>
public class OrganizationCenturyReport
{
    private sealed class Sink : IWorldEventSink
    {
        public int Founded, Dissolved, Leaders;
        public void Record(WorldEvent e)
        {
            if (e.Kind == WorldEventKind.OrganizationFounded) Founded++;
            else if (e.Kind == WorldEventKind.OrganizationDissolved) Dissolved++;
            else if (e.Kind == WorldEventKind.OrganizationLeaderChanged) Leaders++;
        }
    }

    private static int Number(string name, int otherwise) => int.TryParse(Environment.GetEnvironmentVariable(name), out int n) ? n : otherwise;

    /// <summary>Quem conta: todo adulto de 18 a 50 anos dos ofícios que formam guilda, membro ou não, vivo na hora da amostra (a cada dez dias,
    /// quatro horas do dia).</summary>
    private static void Live(ulong seed, string arm, OrganizationRules? rules, int years, Action<string> write)
    {
        var (world, _) = ScenarioRunner.Create(seed, organizationRules: rules);
        var sink = new Sink();
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), 1000, sink);
        var skills = ScenarioRunner.DefaultSkillsRules.SkillByProfession;
        long perDay = world.Calendar.HoursPerDay, daysPerYear = world.Calendar.HoursPerYear / perDay;
        long people = 0, hungry = 0, jobless = 0, member = 0;
        for (long day = 1; day <= years * daysPerYear; day++)
        {
            if (day % 10 != 0) clock.Run(world, perDay);
            else
            {
                var starving = new HashSet<long>();
                List<Domain.Population.Npc> adults = [];
                for (int part = 0; part < 4; part++)
                {
                    clock.Run(world, perDay / 4);
                    adults = [.. world.AliveNpcIndex.Alive.Where(n => skills.ContainsKey(n.Profession.Id) && n.AgeYears(world.CurrentDate) is >= 18 and <= 50)];
                    foreach (var npc in adults)
                        if (100 - npc.HungerAt(world.CurrentDate.TotalHours) > NeedDistressTally.Critical) starving.Add(npc.Id.Value);
                }
                people += adults.Count;
                hungry += starving.Count;
                jobless += adults.Count(n => n.Employer is null);
                member += adults.Count(n => world.Organizations?.Of(n.Id.Value).Count > 0);
            }
            if (day % (10 * daysPerYear) != 0) continue;
            var trade = world.AliveNpcIndex.Alive.Where(n => skills.ContainsKey(n.Profession.Id) && n.AgeYears(world.CurrentDate) is >= 18 and <= 50).ToList();
            double of = Math.Max(1, people), perYear = daysPerYear / of;
            write(FormattableString.Invariant($"{seed},{arm},{day / daysPerYear},{world.AliveNpcIndex.Alive.Count},{trade.Count},{sink.Founded - sink.Dissolved},{sink.Founded},{sink.Leaders},{hungry * perYear:F4},{jobless * perYear:F4},{member / of:F4},{trade.Select(n => (double)n.Wallet.Amount).DefaultIfEmpty(0).Average():F1},{trade.Select(n => (double)n.Skills.Get(skills[n.Profession.Id])).DefaultIfEmpty(0).Average():F2}"));
            people = hungry = jobless = member = 0;
        }
    }

    [Trait("Category", "Report")]
    [Fact]
    public void A_century_with_and_without_the_guild()
    {
        if (Environment.GetEnvironmentVariable("LW_GUILD_CENTURY") is not { Length: > 0 } path) return;
        var full = new OrganizationRules { Types = [.. MedievalOrganizations.Types.Select(t => t with { Guarantee = new OrganizationGuarantee(), Teaching = 0.5 })] };
        int years = Number("LW_GUILD_YEARS", 100);
        var gate = new object();
        void Write(string line) { lock (gate) File.AppendAllText(path, line + "\n"); }
        Write("semente,braco,ano,vivos,adultos_oficio,guildas,fundadas,sucessoes,fome_dias_ano,sem_emprego_dias_ano,membros,bolsa,pericia");
        ParallelSeeds.Map(1, (ulong)Number("LW_GUILD_SEEDS", 20), seed =>
        {
            Live(seed, "sem", null, years, Write);
            Live(seed, "com", full, years, Write);
            return 0;
        });
    }
}
