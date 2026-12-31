using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Workers;

/// <summary>Modo CLI <c>demography-report &lt;seed-inicial&gt; &lt;seeds&gt; &lt;anos&gt; &lt;aquecimento&gt;</c> (AD-130): roda o cenário
/// padrão de código (<see cref="ScenarioRunner.Create"/>) em seeds consecutivas, em paralelo, e imprime natalidade,
/// mortalidade, 1q0, e0, intervalo entre partos, razão de sexo e calendário dos nascimentos. #162: com <c>&lt;cenario.json&gt; [pacote.json...]</c>
/// no fim, a mesma medida no mundo do cenário (as regras saem dele, não dos interruptores).</summary>
public static class DemographyReportCommand
{
    public static int Run(ulong firstSeed, int seeds, int years, int warmupYears, string? scenarioJson = null)
    {
        var runs = new DemographyReport.SeedResult[seeds];
        // AD-142: LW_BRAIN=1 liga o cérebro; LW_BRAIN_BASE_FLOOR=n muda o piso do grupo base (variante do experimento)
        // AD-160: LW_BRAIN_VARIANT escolhe a variante medida (ver BrainVariant)
        // AD-160b: o cenário liga o cérebro; LW_BRAIN=0 desliga (braço de comparação), LW_BRAIN=1 + LW_BRAIN_VARIANT escolhe a variante
        string? brainEnv = Environment.GetEnvironmentVariable("LW_BRAIN");
        var brain = brainEnv == "0" ? LivingWorld.Domain.Cognition.BrainRules.Off
            : brainEnv != "1" ? null
            : BrainVariant.FromEnvironment() is { } variant ? variant
            : int.TryParse(Environment.GetEnvironmentVariable("LW_BRAIN_BASE_FLOOR"), out int floor)
                ? LivingWorld.Domain.Cognition.BrainRules.Default with { BaseMinGain = floor }
                : LivingWorld.Domain.Cognition.BrainRules.Default;
        // AD-156: LW_POWERS=1 liga os poderes do cenário de referência e imprime a herança por geração
        var powers = Environment.GetEnvironmentVariable("LW_POWERS") == "1" ? PowerGeneticsReport.ReferenceScenario : (Func<LivingWorld.Domain.Extraordinary.ExtraordinaryScenarioData>?)null;
        var powerTallies = new PowerGeneticsReport.Tally?[seeds];
        var commutes = Environment.GetEnvironmentVariable("LW_COMMUTE") == "1" ? new (double MeanMinutes, int People)[seeds] : null; // #184: casa → trabalho no fim da corrida
        Parallel.For(0, seeds, i => runs[i] = DemographyReport.Run(firstSeed + (ulong)i, years, warmupYears, brain, KinSwitch.FamilyRules(MarriageSwitch.FamilyRules(SmallChildSwitch.FamilyRules(ExperimentSwitch.FamilyRules(PressureSwitch.FamilyRules())))), needsRules: ProvisionSwitch.NeedsRules(), inventionRules: ProvisionSwitch.InventionRules(),
            swapSystem: ExperimentSwitch.SwapSystem(), ontogenyRules: ExperimentSwitch.OntogenyRules(), // AD-163
            agricultureRules: AgricultureSwitch.AgricultureRules(), economyRules: AgricultureSwitch.EconomyRules(), crimeRules: CrimeSwitch.CrimeRules(),
            extraordinary: powers?.Invoke(), cityLayout: CityLayoutSwitch.Rules(), climateRules: WeatherSwitch.ClimateRules(), // AD-173, AD-180
            naturalWaterRules: CityLayoutSwitch.NaturalWaterRules(), // AD-185
            costWeights: Environment.GetEnvironmentVariable("LW_REGION") == "1" ? ScenarioRunner.RegionalCostWeights : null, // #178: o mapa de região, onde a água custa horas
            presenceRules: PresenceSwitch.Rules(), // #68
            dearthRules: DearthSwitch.Rules(), // #191
            create: scenarioJson is null ? null : ScenarioSource.World(scenarioJson, firstSeed + (ulong)i),
            observe: powers is null ? null : world => { powerTallies[i] = new PowerGeneticsReport.Tally(world); return null; },
            afterMonth: powers is null && commutes is null ? null : (world, m) =>
            {
                powerTallies[i]?.SampleMonth(m);
                if (commutes is not null && m + 1 == years * world.Calendar.MonthsPerYear) commutes[i] = CommuteReport.Measure(world);
            }));
        Console.Write(DemographyReport.Summarize(runs, years, warmupYears, ScenarioRunner.DefaultCalendar.HoursPerYear));
        if (commutes is not null)
            for (int i = 0; i < seeds; i++)
                Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"casa_trabalho seed={firstSeed + (ulong)i} min={commutes[i].MeanMinutes:F3} pessoas={commutes[i].People}"));
        if (powers is not null)
            Console.Write(PowerGeneticsReport.Summarize(powerTallies.Select(t => t!).ToList(), powers().Descriptors.Select(d => d.Id).ToList()));
        return 0;
    }
}
