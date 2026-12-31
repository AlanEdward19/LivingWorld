using System.Diagnostics;
using System.Globalization;
using System.Text;
using LivingWorld.Api.Realtime;
using LivingWorld.Api.Simulation;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Api.World;
using LivingWorld.Domain.Population;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Shared;
using LivingWorld.Tests.Shared.Cities;
using LivingWorld.Tests.Shared.Performance;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#1466: quantos anos por segundo o motor faz nos mundos do menu e para onde vai o tempo de quem pula: o motor sozinho, a projeção de cada
/// hora para quem olha o mundo e a cidade, e a gravação de cada dia em disco. Não é gate: <c>bash scripts/long-span.sh</c>.</summary>
[Collection(ScalePerformanceCollection.Name)]
[Trait("Category", "Heavy")]
[Trait("Category", "Report")]
public class LongSpanReport
{
    private sealed class Counting(IWorldEventSink inner) : IWorldEventSink
    {
        public long Count;
        public void Record(WorldEvent evt) { Count++; inner.Record(evt); }
    }

    [Fact]
    public void Report()
    {
        var periods = (Environment.GetEnvironmentVariable("LW_SPAN_WORLDS") ?? "vila-pequena,cidade-media,grande-metropole").Split(',');
        int days = Read("LW_SPAN_DAYS", 60), warm = Read("LW_SPAN_WARM", 10);
        var text = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"dias medidos={days}, aquecimento={warm}, núcleos={Environment.ProcessorCount}, JIT {SystemCostRatchet.JitMode}\n"));
        text.AppendLine("mundo | vivos | motor ms/dia | anos/s só motor | eventos/dia | projeção ms/hora | gravação ms/dia (trava / total) | anos/s como hoje, olhado");
        using var api = new LivingWorldApiFactory();
        foreach (string period in periods) text.AppendLine(Measure(api, period, days, warm));
        File.WriteAllText(Environment.GetEnvironmentVariable("LW_SPAN_OUT") ?? Path.Combine(Path.GetTempPath(), "lw-span.txt"), text.ToString());
    }

    private static string Measure(LivingWorldApiFactory api, string period, int days, int warm)
    {
        var (world, loaded) = MenuWorlds.Load(period, 7);
        world.Rename("medida");
        var sink = new BufferingWorldEventSink();
        var counting = new Counting(sink);
        var clock = new WorldClock(loaded.Systems, loaded.MaxIterationsPerTick, counting);
        string folder = Path.Combine(Path.GetTempPath(), $"lw-span-{Environment.ProcessId}-{period}");
        Directory.CreateDirectory(folder);
        try
        {
            using var library = new SavedWorldLibrary(folder, sink);
            var names = api.Services.GetRequiredService<PresentationNameResolver>();
            VisualScope[] scopes = [new(VisualScopeKind.World, ""), .. world.Cities.Take(1).Select(c => new VisualScope(VisualScopeKind.City, c.Id.Value.ToString()))];
            var last = new Dictionary<string, LivingScopeState>();
            ScopeProjectionFrame? before = null;
            int perDay = world.Calendar.HoursPerDay;
            clock.Run(world, (long)warm * perDay);
            library.Save(world);
            counting.Count = 0;
            TimeSpan engine = default, seen = default, held = default, saved = default;
            for (int day = 0; day < days; day++)
            {
                for (int hour = 0; hour < perDay; hour++)
                {
                    long at = Stopwatch.GetTimestamp();
                    clock.Tick(world);
                    engine += Stopwatch.GetElapsedTime(at);
                    at = Stopwatch.GetTimestamp();
                    long tick = world.CurrentDate.TotalHours;
                    var frame = new ScopeProjectionFrame(world, names.For(world), before);
                    foreach (var scope in scopes)
                    {
                        var state = LivingScopeProjector.Build(frame, scope, sink.EventsAt(tick));
                        ScopeDeltaBuilder.Diff(tick, last.GetValueOrDefault(scope.ScopeKey) ?? LivingScopeState.Empty, state);
                        last[scope.ScopeKey] = state;
                    }
                    before = frame;
                    seen += Stopwatch.GetElapsedTime(at);
                }
                long saving = Stopwatch.GetTimestamp();
                library.SaveDaily(world);
                held += Stopwatch.GetElapsedTime(saving);
                library.FinishDailySave(wait: true);
                saved += Stopwatch.GetElapsedTime(saving);
            }
            double perYear = world.Calendar.HoursPerYear / perDay, all = engine.TotalSeconds + seen.TotalSeconds + saved.TotalSeconds;
            return string.Create(CultureInfo.InvariantCulture,
                $"{period} | {world.AliveNpcIndex.Alive.Count} | {engine.TotalMilliseconds / days:F1} | {days / perYear / engine.TotalSeconds:F3} | {counting.Count / (double)days:F0} | {seen.TotalMilliseconds / days / perDay:F2} | {held.TotalMilliseconds / days:F1} / {saved.TotalMilliseconds / days:F1} | {days / perYear / all:F3}");
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    /// <summary>#1466: o mesmo com a API no ar e o disco de verdade: o laço no máximo do jeito de antes (um tick por ciclo, com a projeção de cada hora e a
    /// gravação de cada dia) e no «Máximo» da régua, sem ninguém e com o mundo e uma cidade abertos; ao lado, quanto espera quem pede algo que tranca o mundo.</summary>
    [Fact]
    public async Task Api_report()
    {
        var periods = (Environment.GetEnvironmentVariable("LW_SPAN_WORLDS") ?? "vila-pequena,cidade-media,grande-metropole").Split(',');
        int seconds = Read("LW_SPAN_SECONDS", 4), warm = Read("LW_SPAN_WARM", 10);
        var text = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"segundos medidos={seconds}, aquecimento={warm} dias, núcleos={Environment.ProcessorCount}\n"));
        text.AppendLine("mundo | laço | clientes | dias/s | anos/s | envios/s | gravações/s | espera de GET /npcs ms (mediana / pior)");
        foreach (string period in periods)
            foreach (bool watched in new[] { false, true })
                foreach (bool paced in new[] { false, true })
                {
                    // cada caso com a sua API e o seu disco: o mesmo mundo, da mesma semente, começa sempre do mesmo dia
                    string folder = Path.Combine(Path.GetTempPath(), $"lw-span-api-{Environment.ProcessId}");
                    Directory.CreateDirectory(folder);
                    try
                    {
                        using var api = new LivingWorldApiFactory();
                        using var onDisk = api.WithWebHostBuilder(host => host.UseSetting("ConnectionStrings:World", $"Data Source={Path.Combine(folder, "mundo.db")}"));
                        text.AppendLine(await MeasureLoop(onDisk.Services, onDisk.CreateClient(), period, warm, seconds, watched, paced));
                    }
                    finally
                    {
                        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                        Directory.Delete(folder, recursive: true);
                    }
                }
        File.WriteAllText((Environment.GetEnvironmentVariable("LW_SPAN_OUT") ?? Path.Combine(Path.GetTempPath(), "lw-span.txt")) + ".api", text.ToString());
    }

    private static async Task<string> MeasureLoop(IServiceProvider services, HttpClient client, string period, int warm, int seconds, bool watched, bool paced)
    {
        var (world, loaded) = MenuWorlds.Load(period, 7);
        world.Rename("medida");
        var clock = new WorldClock(loaded.Systems, loaded.MaxIterationsPerTick, services.GetRequiredService<BufferingWorldEventSink>());
        clock.Run(world, (long)warm * world.Calendar.HoursPerDay);
        var library = services.GetRequiredService<SavedWorldLibrary>();
        var host = services.GetRequiredService<SimulationHost>();
        var loop = services.GetRequiredService<TickLoopService>();
        lock (library.Gate)
        {
            services.GetRequiredService<WorldHost>().Replace(world, clock);
            library.Save(world);
        }
        host.ResetRhythmOverrides();
        host.SetSpeed(1e6); // o pulo sem o teto dele: o que o laço de antes dá
        host.SetObserverSpeed(paced ? LongPace.FirstRung - 4 : SimulationHost.SkipRung);
        int sent = 0, saves = 0;
        var saved = library.Saved;
        if (services.GetRequiredService<SavedWorldLibrary>().WorldsDirectory is null) throw new InvalidOperationException("a medida pede o disco, e a API abriu o banco na memória");
        library.Saved = (id, at) => { saves++; saved?.Invoke(id, at); };
        var gateway = services.GetRequiredService<RealtimeGateway>();
        VisualScope[] scopes = [new(VisualScopeKind.World, ""), .. world.Cities.Take(1).Select(c => new VisualScope(VisualScopeKind.City, c.Id.Value.ToString()))];
        var open = watched ? scopes.Select(gateway.SubscribeChannel).ToList() : [];
        var waits = new List<double>();
        host.Resume();
        long from = world.CurrentDate.TotalHours, began = Stopwatch.GetTimestamp();
        await loop.StartAsync(CancellationToken.None);
        while (Stopwatch.GetElapsedTime(began).TotalSeconds < seconds)
        {
            long asked = Stopwatch.GetTimestamp();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(seconds)); // o laço de antes pode não deixar ninguém entrar
            try { (await client.GetAsync("/npcs?take=1", limit.Token)).EnsureSuccessStatusCode(); }
            catch (OperationCanceledException) { }
            waits.Add(Stopwatch.GetElapsedTime(asked).TotalMilliseconds);
            await Task.Delay(50);
            foreach (var (reader, _) in open) while (reader.TryRead(out _)) sent++;
        }
        double real = Stopwatch.GetElapsedTime(began).TotalSeconds, days = (world.CurrentDate.TotalHours - from) / (double)world.Calendar.HoursPerDay;
        host.Pause();
        await loop.StopAsync(CancellationToken.None);
        library.Saved = saved;
        foreach (var (_, leave) in open) leave();
        waits.Sort();
        return string.Create(CultureInfo.InvariantCulture,
            $"{period} | {(paced ? "Máximo" : "antes")} | {(watched ? "mundo+cidade" : "nenhum")} | {days / real:F1} | {days * world.Calendar.HoursPerDay / world.Calendar.HoursPerYear / real:F3} | {sent / real:F0} | {saves / real:F1} | {waits[waits.Count / 2]:F0} / {waits[^1]:F0}");
    }

    private static int Read(string name, int fallback) => int.TryParse(Environment.GetEnvironmentVariable(name), out int value) && value > 0 ? value : fallback;
}
