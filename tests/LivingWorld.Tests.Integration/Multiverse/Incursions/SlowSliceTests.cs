using System.Diagnostics;
using LivingWorld.Api.Multiverse;

namespace LivingWorld.Tests.Integration.Multiverse.Incursions;

/// <summary>A fatia corre com prioridade baixa: ao lado de outros testes ela fica sem processador, e as guardas de tempo destes testes contariam a bateria.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public class SlowSliceCollection
{
    public const string Name = "Slow slice";
}

/// <summary>#691: a fatia da reta final numa máquina em que ela não cabe no dia.</summary>
[Collection(SlowSliceCollection.Name)]
public class SlowSliceTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const long DayMs = MultiverseHost.DayMs;

    /// <summary>A fatia para no meio de uma hora e não anda mais: as voltas do laço e as respostas acabam do mesmo jeito, até a última hora do dia. Nenhuma espera por ela, e não há relógio na conta
    /// (os 30 segundos só impedem que uma espera dure para sempre).</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_loop_and_the_answers_never_wait_for_the_slice()
    {
        using var host = new MultiverseHost(rules: IncursionHostTests.With(IncursionHostTests.Short with { Debt = new() { LeadDays = 2 } }), population: 16);
        host.Live(3);
        var line = host.Service.Jump(DayMs, enter: false, null, "admin").Value!.Universe!.Id;
        host.Live(5);
        var id = host.Service.StartIncursion(new StartIncursionRequest(line)).Value!.Id;
        using var stuck = new ManualResetEventSlim();
        using var free = new ManualResetEventSlim();
        bool asked = false;
        host.Service.HourAside = () =>
        {
            if (!Volatile.Read(ref asked)) return; // o começo pedido na virada já chamou uma fatia, e pedir o fim espera que ela acabe
            stuck.Set();
            free.Wait();
        };
        try
        {
            Assert.True(host.Service.EndIncursion(id, "cicatriz").Ok);
            Volatile.Write(ref asked, true);
            int turns = 0, answers = 0;
            await Task.Run(() =>
            {
                while (!free.IsSet && (!stuck.IsSet || host.World.CurrentDate.TotalHours % MultiverseHost.Day != MultiverseHost.Day - 1)) // até a última hora, a única que espera
                {
                    Turn();
                    host.Service.Incursions();
                    Thread.Sleep(1);
                }
                for (; turns < 50; turns++)
                {
                    Assert.False(Turn(), "a última hora passou à frente da fatia");
                    Assert.NotEmpty(host.Service.Incursions());
                    answers++;
                }
            }).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal((50, 50), (turns, answers));
        }
        finally
        {
            Volatile.Write(ref asked, false);
            free.Set();
        }

        bool Turn() // uma volta do laço: verdadeiro se o mundo andou
        {
            lock (host.Library.Gate)
            {
                host.Library.FinishDailySave();
                if (host.Library.Waits!()) return false;
                host.LoopTick();
                if (host.World.CurrentDate.TotalHours % MultiverseHost.Day == 0) host.Library.SaveDaily(host.World);
                return true;
            }
        }
    }

    /// <summary>Uma máquina lenta: a fatia não cabe no dia. A espera vem em pedaços, hora a hora, e não inteira na última. O tempo é o do teste: só anda quando a fatia vive uma hora, e a conta é a mesma
    /// em qualquer máquina (os 60 segundos só impedem que uma espera dure para sempre).</summary>
    [Theory]
    [InlineData(45, 250)] // uns três segundos ao lado de um dia que correria em um: repartida, nenhuma parada passa do limite do jogo
    [InlineData(90, int.MaxValue)] // nem repartido cabe: a última hora espera, e a colisão acaba na mesma
    [Trait("Speed", "Slow")]
    public void A_slice_slower_than_the_day_is_waited_in_pieces(int hourAsideMs, int longestMs)
    {
        using var host = new MultiverseHost(rules: IncursionHostTests.With(IncursionHostTests.Short with { Debt = new() { LeadDays = 2 } }), population: 16);
        host.Live(3);
        var line = host.Service.Jump(DayMs, enter: false, null, "admin").Value!.Universe!.Id;
        host.Live(5);
        var id = host.Service.StartIncursion(new StartIncursionRequest(line)).Value!.Id;
        var time = new SliceTime();
        host.Service.Time = time;
        using var lived = new SemaphoreSlim(0);
        using var go = new SemaphoreSlim(0);
        bool asked = false, over = false;
        host.Service.HourAside = () => // a fatia vive uma hora e para, até o laço precisar da seguinte
        {
            if (!Volatile.Read(ref asked) || Volatile.Read(ref over)) return;
            time.Pass(hourAsideMs);
            lived.Release();
            go.Wait();
        };
        double still = 0;
        var pieces = new HashSet<long>(); // as horas do mundo que esperaram por ela
        try
        {
            Assert.True(host.Service.EndIncursion(id, "cicatriz").Ok);
            Volatile.Write(ref asked, true);
            long moved = time.GetTimestamp(), until = Stopwatch.GetTimestamp() + 60 * Stopwatch.Frequency;
            for (int hour = 0; hour < 5 * MultiverseHost.Day;) // o laço: cada volta pega o portão, e larga
            {
                Assert.True(Stopwatch.GetTimestamp() < until, "o laço ficou preso");
                bool waits;
                lock (host.Library.Gate)
                {
                    host.Library.FinishDailySave();
                    if (!(waits = host.Library.Waits!()))
                    {
                        host.LoopTick();
                        if (host.World.CurrentDate.TotalHours % MultiverseHost.Day == 0) host.Library.SaveDaily(host.World);
                    }
                }
                if (waits)
                {
                    if (lived.Wait(1))
                    {
                        pieces.Add(host.World.CurrentDate.TotalHours);
                        go.Release();
                    }
                    continue;
                }
                still = Math.Max(still, time.GetElapsedTime(moved).TotalMilliseconds);
                moved = time.GetTimestamp();
                hour++;
            }
        }
        finally
        {
            Volatile.Write(ref over, true);
            go.Release();
        }
        output.WriteLine($"maior parada do relógio {still:F0} ms, {pieces.Count} horas esperaram a sua parte");
        Assert.NotNull(Assert.Single(host.Service.Incursions()).EndedMs);
        Assert.True(pieces.Count >= MultiverseHost.Day / 2, $"{pieces.Count}");
        Assert.True(still <= longestMs, $"{still:F0} ms parado");
    }

    /// <summary>O tempo do teste, em milissegundos.</summary>
    private sealed class SliceTime : TimeProvider
    {
        private long _ms = 1;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Interlocked.Read(ref _ms);
        public void Pass(int ms) => Interlocked.Add(ref _ms, ms);
    }
}
