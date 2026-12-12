using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#369: o carinho na cama. Quem vai deitar em casa propõe deitar junto a quem dorme com ele (<c>Social.interactions[cuddle].initiative.bedtime</c>), uma vez por noite, e espera o
/// outro sair do banho ou trocar de roupa; o outro aceita pelo consentimento do dado. Cada teste tem o controle: o dado sem o bloco <c>bedtime</c> (o comportamento de antes).</summary>
public class BedCuddle369Tests
{
    private static string Catalog(string name) => File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", $"{name}.json"));

    /// <summary>O catálogo social sem a proposta na hora de deitar (o controle daqui e a medida dos testes que olham outra coisa e a agenda da noite mudaria por sorteio): edita o
    /// <c>Social</c> que o teste já pôs, ou o do catálogo.</summary>
    internal static JsonObject WithoutBedtime(JsonObject root)
    {
        bool own = root["Social"] is null;
        var social = root["Social"] ?? JsonNode.Parse(Catalog("social"))!["Social"]!.DeepClone();
        foreach (var i in social["interactions"]!.AsArray().Where(i => i!["id"]!.ToString() == "cuddle")) i!["initiative"]!.AsObject().Remove("bedtime");
        if (own) root["Social"] = social;
        return root;
    }

    private static long Night(long ms) => (ms - 12 * 3_600_000L) / 86_400_000L;

    /// <summary>As noites em que um dos dois deitou com o outro acordado em casa e, delas, as que tiveram o carinho na cama.</summary>
    private static (int Nights, int Cuddled) Nights(ulong seed, int days, Action<JsonObject>? edit = null, int startHour = 7, Action<Run>? setup = null)
    {
        var run = Couple(body: false, startHour, seed, edit);
        setup?.Invoke(run);
        var together = new HashSet<long>();
        var cuddled = new HashSet<long>();
        var awake = new Dictionary<long, bool>();
        Live(run, days, w =>
        {
            long t = w.CurrentDate.TotalMilliseconds;
            foreach (var (a, b) in new[] { (run.Marina, run.Rafael), (run.Rafael, run.Marina) })
            {
                if (a.BodyTask is { Use: "cuddle-left" or "cuddle-right" }) cuddled.Add(Night(t));
                bool asleep = a.CurrentAction == ActionType.Sleep;
                if (asleep && awake.GetValueOrDefault(a.Id.Value) && b.CurrentAction != ActionType.Sleep && CriticalNeeds.AtHomeNow(w, a) && CriticalNeeds.AtHomeNow(w, b)) together.Add(Night(t));
                awake[a.Id.Value] = !asleep;
            }
        });
        return (together.Count, cuddled.Intersect(together).Count());
    }

    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(123UL)]
    public void A_couple_cuddles_in_bed_on_most_nights_they_go_to_bed_with_the_other_awake(ulong seed)
    {
        var (nights, cuddled) = Nights(seed, 14);
        var (controlNights, controlCuddled) = Nights(seed, 14, r => WithoutBedtime(r));

        Assert.True(nights >= 10, $"o casal deita com o outro acordado em casa quase toda noite ({nights})");
        Assert.True(cuddled * 2 > nights, $"o carinho na maioria dessas noites: {cuddled} de {nights}"); // #393: menos que antes nas noites sem folga até o turno (8 a 11 de 12 a 14)
        Assert.True(controlCuddled * 2 < controlNights, $"o controle (sem a proposta na hora de deitar): {controlCuddled} de {controlNights}");
    }

    [Fact]
    public void A_recent_quarrel_takes_the_bedtime_cuddle_away()
    {
        int calm = 0, quarrel = 0;
        for (ulong seed = 1; seed <= 12; seed++)
        {
            calm += Nights(seed, 1, startHour: 20).Cuddled;
            quarrel += Nights(seed, 1, startHour: 20, setup: run =>
            {
                long now = run.World.CurrentDate.TotalMilliseconds;
                foreach (var (a, b) in new[] { (run.Marina, run.Rafael), (run.Rafael, run.Marina) })
                    if (run.World.Relationships.TryGetValue(new RelationshipKey(a.Id, b.Id), out var rel)) rel.NoteSocial("argue", now, accepted: true, actor: a == run.Marina);
            }).Cuddled;
        }

        Assert.True(calm >= 8, $"a noite calma tem o carinho na maioria das sementes ({calm} de 12)");
        Assert.True(quarrel * 3 <= calm, $"a briga da noite tira o carinho: {quarrel} contra {calm}");
    }

    [Theory]
    [InlineData("{\"base\": 80, \"waitMin\": 300}", "waitMin")]
    [InlineData("{\"base\": 80, \"terms\": [{\"of\": \"actor.nothing\", \"weight\": 1}]}", "terms")]
    public void A_malformed_bedtime_block_is_refused_by_the_loader(string bedtime, string expected)
    {
        var root = SandboxFixtures.Parse();
        var social = JsonNode.Parse(Catalog("social"))!["Social"]!.DeepClone();
        foreach (var i in social["interactions"]!.AsArray().Where(i => i!["id"]!.ToString() == "cuddle")) i!["initiative"]!["bedtime"] = JsonNode.Parse(bedtime);
        root["Social"] = social;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains(expected, loaded.Error);
    }
}
