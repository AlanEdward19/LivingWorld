using System.Diagnostics;
using LivingWorld.Api.Periods;
using LivingWorld.Simulation.Scenarios;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>AD-179: custo dos mundos do menu, µs por NPC-tick do relógio (sem sonda), um mundo por vez. Rode com
/// <c>LW_MENU_COST_OUT=arquivo bash scripts/test.sh --project integration --filter MenuWorldsCostReport</c>; <c>LW_MENU_COST_MONTHS</c>
/// (padrão 3) e seeds 1, 2, 7; <c>LW_MENU_COST_WORLDS</c> troca a lista de mundos (id do período ou caminho de um JSON) e
/// <c>LW_MENU_COST_HOURS</c>, a duração em horas (o bairro anda no passo fino). Só lê o payload pelo seeder (o mesmo do jogo).</summary>
[Trait("Category", "Report")]
public class MenuWorldsCostReport
{
    [Fact]
    public void MenuWorldsCostReport_writes_micros_per_npc_tick()
    {
        var path = Environment.GetEnvironmentVariable("LW_MENU_COST_OUT");
        if (string.IsNullOrEmpty(path)) return;
        int months = int.TryParse(Environment.GetEnvironmentVariable("LW_MENU_COST_MONTHS"), out int m) ? m : 3;
        var worlds = Environment.GetEnvironmentVariable("LW_MENU_COST_WORLDS") is { Length: > 0 } asked ? asked.Split(',') : ["vila-pequena", "cidade-media", "grande-metropole"];
        using var output = new StreamWriter(path);
        foreach (var period in worlds)
            foreach (ulong seed in new ulong[] { 1, 2, 7 })
            {
                using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
                connection.Open();
                var options = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<LivingWorld.Infrastructure.EfCore.WorldDbContext>()
                    .UseSqlite(connection).Options;
                using var context = new LivingWorld.Infrastructure.EfCore.WorldDbContext(options);
                Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.Migrate(context.Database);
                var repository = new LivingWorld.Infrastructure.Repositories.SqlitePeriodTemplateRepository(context);
                DefaultPeriodSeeder.SeedIfEmpty(repository);
                var root = System.Text.Json.Nodes.JsonNode.Parse(File.Exists(period) ? File.ReadAllText(period) : repository.FindLatestVersion(period)!.PayloadJson)!;
                root["Seed"] = seed;
                var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
                long hours = long.TryParse(Environment.GetEnvironmentVariable("LW_MENU_COST_HOURS"), out long h0) ? h0 : months * world.Calendar.HoursPerMonth;
                long npcTicks = 0, walking = 0;
                var watch = new Stopwatch();
                long alloc0 = GC.GetAllocatedBytesForCurrentThread();
                for (long h = 0; h < hours; h++)
                {
                    npcTicks += world.AliveNpcIndex.Alive.Count;
                    watch.Start();
                    clock.Run(world, 1);
                    watch.Stop();
                    foreach (var npc in world.AliveNpcIndex.Alive) if (npc.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Travel) walking++;
                }
                long alloc = GC.GetAllocatedBytesForCurrentThread() - alloc0;
                output.WriteLine(System.FormattableString.Invariant(
                    $"custo {Path.GetFileNameWithoutExtension(period)} seed={seed} horas={hours} andando={100.0 * walking / Math.Max(1, npcTicks):F2}% pop={world.AliveNpcIndex.Alive.Count} usPorNpcTick={watch.Elapsed.TotalMilliseconds * 1000 / Math.Max(1, npcTicks):F3} bytesPorNpcTick={alloc / (double)Math.Max(1, npcTicks):F0}"));
                output.Flush();
            }
    }
}
