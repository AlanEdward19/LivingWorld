using System.Net;
using System.Text.Json.Nodes;
using LivingWorld.AI;
using LivingWorld.Api.Narrative;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using static LivingWorld.Tests.Unit.Llm.ClaudeConversationTests;

namespace LivingWorld.Tests.Unit.Llm;

/// <summary>#1458: a crônica recontada pela IA, contra uma API de mentira: desligada de fábrica, em segundo plano, uma por vez, com teto, só o que os
/// fatos dizem, e o mundo igual com ela ligada ou não.</summary>
public sealed class ChronicleRetellingTests : IDisposable
{
    private const string Engine = "No dia 3 do mês 2 do ano 1, Ana Reis e Rui Prado se casaram. No mês 5, morreu Bento Reis, de 61 anos.";
    private const string Told = "Foi no dia 3 do mês 2 do ano 1 que Ana Reis e Rui Prado se casaram. Veio o mês 5, e com ele a morte de Bento Reis, aos 61 anos.";
    private static readonly HashSet<string> Names = ["Ana", "Reis", "Rui", "Prado", "Bento", "Clara"];

    private readonly string _settings = Path.Combine(Path.GetTempPath(), "lw-cronica-" + Path.GetRandomFileName() + ".json");

    public void Dispose() => File.Delete(_settings);

    private static HttpResponseMessage Model() => new(HttpStatusCode.OK)
    {
        Content = new StringContent(new JsonObject
        {
            ["id"] = AnthropicOptions.DefaultModel,
            ["type"] = "model",
            ["display_name"] = "Haiku",
            ["created_at"] = "2026-01-01T00:00:00Z",
        }.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
    };

    private static FakeApi Api(Func<CancellationToken, Task<HttpResponseMessage>> tell) => new((request, stop) =>
        request.RequestUri!.AbsolutePath.StartsWith("/v1/models", StringComparison.Ordinal) ? Task.FromResult(Model()) : tell(stop));

    private static FakeApi Saying(string text) => Api(_ => Task.FromResult(Ok(text, 500, 90, 0)));

    private static int Asked(FakeApi api) => api.Bodies.Count(b => b.Contains("<registro>", StringComparison.Ordinal));

    private async Task<ClaudeAccount> Linked(FakeApi api, bool chronicles = true, TimeProvider? time = null)
    {
        var account = new ClaudeAccount(new MemoryKeyVault(), _settings, new AnthropicOptions { BaseUrl = "http://fake.anthropic.local", Emotions = Emotions }, api, _ => { }, time);
        Assert.Null(await account.LinkAsync(Key, accepted: true, model: null, capCents: 100));
        if (chronicles) Assert.Null(account.Configure(null, false, null, null, chronicles: true));
        return account;
    }

    private static WorldState World() => ScenarioRunner.Create(1458, initialPopulation: 4).World;

    [Fact]
    public async Task It_comes_off_needs_a_linked_account_and_forgetting_turns_it_off()
    {
        var api = Saying(Told);
        var none = new ClaudeAccount(new MemoryKeyVault(), _settings, new AnthropicOptions { Emotions = Emotions }, api, _ => { });
        Assert.Equal("off", none.Configure(null, false, null, null, chronicles: true));

        var account = await Linked(api, chronicles: false);
        Assert.False(account.View().Chronicles);
        Assert.Equal((null, false, null), new ChronicleRetelling(account).Of(World(), Engine, true, () => Names));
        Assert.Equal(0, Asked(api)); // ligar a conta, sozinho, não manda crônica nenhuma

        Assert.Null(account.Configure(null, false, null, null, chronicles: true));
        Assert.True(account.View().Chronicles);
        Assert.Null(account.Configure(false, false, null, null));
        Assert.Null(account.Chronicler); // conta desligada: nada sai
        Assert.False(account.View().Chronicles); // e a opção cai junto
        Assert.Null(account.Configure(true, false, null, null));
        Assert.Null(account.Chronicler); // religar não volta a gastar sozinho
        Assert.Null(account.Configure(null, false, null, null, chronicles: true));
        Assert.Null(await account.LinkAsync(Key, accepted: true, model: null, capCents: 100));
        Assert.False(account.View().Chronicles); // nem com uma chave nova
        Assert.Null(account.Forget());
        Assert.False(account.View().Chronicles);
    }

    [Fact]
    public async Task The_engine_text_goes_out_at_once_and_the_ai_text_takes_its_place_without_touching_the_world()
    {
        var gate = new TaskCompletionSource<HttpResponseMessage>();
        var api = Api(_ => gate.Task);
        var retelling = new ChronicleRetelling(await Linked(api));
        var world = World();
        string before = WorldSnapshot.CanonicalHash(world);

        Assert.Equal((null, false, null), retelling.Of(world, Engine, mayAsk: false, () => Names)); // quem não é o dono da conta não a gasta
        Assert.Equal((null, true, null), retelling.Of(world, Engine, true, () => Names));
        Assert.Equal((null, true, null), retelling.Of(world, Engine, true, () => Names)); // a mesma, ainda sendo escrita
        Assert.Equal((null, false, null), retelling.Of(world, Engine + " Fim.", true, () => Names)); // uma por vez
        gate.SetResult(Ok(Told, 500, 90, 0));
        await retelling.Work;

        Assert.Equal((Told, false, null), retelling.Of(world, Engine, false, () => Names));
        Assert.Equal(1, Asked(api));
        Assert.Equal(before, WorldSnapshot.CanonicalHash(world));
        Assert.Equal((null, false, null), retelling.Of(World(), Engine, false, () => Names)); // noutro mundo, nada
    }

    [Theory]
    [InlineData("No dia 3 do mês 2 do ano 1, Ana Reis e Rui Prado se casaram. Clara chorou. No mês 5, morreu Bento Reis, de 61 anos.")] // gente a mais
    [InlineData("No dia 3 do mês 2 do ano 1, Ana Reis e Rui Prado se casaram diante de 40 convidados. No mês 5, morreu Bento Reis, de 61 anos.")]
    [InlineData("No dia 3 do mês 2 do ano 1, Ana Reis e Rui Prado se casaram.")] // esqueceu um morto
    [InlineData("")]
    public async Task What_the_facts_do_not_say_is_thrown_away_and_not_paid_for_twice(string answer)
    {
        Assert.True(ChronicleRetelling.Faithful(Told, Engine, Names));
        Assert.False(ChronicleRetelling.Faithful(answer, Engine, Names));
        var api = Saying(answer);
        var retelling = new ChronicleRetelling(await Linked(api));
        var world = World();
        retelling.Of(world, Engine, true, () => Names);
        await retelling.Work;
        Assert.Equal((null, false, null), retelling.Of(world, Engine, true, () => Names));
        Assert.Equal(1, Asked(api));
    }

    [Fact]
    public async Task A_failure_keeps_the_engine_text_and_a_day_has_a_limit()
    {
        var down = Api(_ => throw new HttpRequestException("sem rede"));
        var broken = new ChronicleRetelling(await Linked(down));
        var world = World();
        broken.Of(world, Engine, true, () => Names);
        await broken.Work;
        Assert.Equal((null, false, "offline"), broken.Of(world, Engine, true, () => Names)); // a tela diz por quê
        Assert.Equal((null, false, null), broken.Of(world, Engine, false, () => Names)); // só a quem é dono da conta

        var api = Saying(Told);
        var retelling = new ChronicleRetelling(await Linked(api));
        for (int i = 0; i < ChronicleRetelling.PerDay + 5; i++)
        {
            retelling.Of(world, Engine + new string(' ', i), true, () => Names);
            await retelling.Work;
        }
        Assert.Equal(ChronicleRetelling.PerDay, Asked(api));
        Assert.Equal((null, false, ChronicleRetelling.DayLimit), retelling.Of(world, Engine + " Outra.", true, () => Names));
    }

    /// <summary>Rede, limite e crédito passam: a mesma crônica é pedida outra vez, com uma espera que cresce, e a que dá certo zera a conta.</summary>
    [Fact]
    public async Task A_passing_failure_is_tried_again_after_a_wait_that_grows()
    {
        bool up = false;
        var time = new ManualTimeProvider();
        var api = Api(_ => up ? Task.FromResult(Ok(Told, 500, 90, 0)) : throw new HttpRequestException("sem rede"));
        var retelling = new ChronicleRetelling(await Linked(api, time: time), time);
        var world = World();
        async Task<int> Try()
        {
            retelling.Of(world, Engine, true, () => Names);
            await retelling.Work;
            return Asked(api);
        }

        int first = await Try();
        Assert.Equal(first, await Try()); // na espera, ninguém bate na rede
        time.Advance(TimeSpan.FromSeconds(31));
        int second = await Try();
        Assert.True(second > first);
        time.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(second, await Try()); // a segunda espera é maior
        up = true;
        time.Advance(TimeSpan.FromSeconds(31));
        await Try();
        Assert.Equal((Told, false, null), retelling.Of(world, Engine, true, () => Names));
    }
}
