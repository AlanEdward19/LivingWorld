using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#412: no mundo de passo de uma hora cada cuidado de minutos da rotina de antes de deitar (vaso, banho, pijama, ceia) ocupava uma hora inteira; a rotina levava 4 a 5 h e o Seu Joaquim ficava 20 h acordado.
/// Com <c>NeedCritical.bedtime.chain</c> o cuidado seguinte começa quando o anterior acabou, dentro da mesma hora.</summary>
public class BedtimeChain412Tests
{
    /// <summary>O controle: o mesmo dado sem <c>bedtime.chain</c> (um cuidado por hora, o mundo de antes da #412).</summary>
    internal static void NoChain(JsonObject root)
    {
        var critical = (root["NeedCritical"] ?? JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["NeedCritical"])!.DeepClone().AsObject();
        Assert.True(critical["bedtime"]!.AsObject().Remove("chain"));
        critical["interrupt"]!.AsObject().Remove("midHour"); // #1150: a ida ao vaso no meio da hora também é de depois
        root["NeedCritical"] = critical;
    }

    private sealed record Week(int Adults, int SleepHours, int LongestAwake, int JoaquimAwake, int LongestWait, int CareUses, int BladderZeroHours);

    /// <summary>Seis dias de hora em hora dos adultos da vizinhança (o mundo de <see cref="HungryEmptyPantry404Tests"/>): horas dormidas, a maior vigília (de todos e do Seu Joaquim), a maior espera entre querer a cama e
    /// deitar, os banhos e idas ao vaso, e as horas com a bexiga a zero.</summary>
    private static Week Measure(ulong seed, Action<JsonObject>? edit)
    {
        var root = SandboxFixtures.WithoutTradesman(SandboxFixtures.Parse());
        root["Seed"] = seed;
        edit?.Invoke(root);
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        var adults = world.Npcs.Where(n => n.AgeYears(world.CurrentDate) >= 18).ToList();
        int slept = 0, longest = 0, joaquim = 0, wait = 0, zero = 0, cares = 0;
        var awake = adults.ToDictionary(n => n.Id, _ => 0);
        var waiting = adults.ToDictionary(n => n.Id, _ => 0);
        var last = new Dictionary<(NpcId, string), double>();
        for (int h = 0; h < 24 * 6; h++)
        {
            clock.Tick(world);
            long ms = world.CurrentDate.TotalMilliseconds;
            foreach (var n in adults)
            {
                foreach (var need in new[] { "bladder", "hygiene" }) // o cuidado que correu dentro da hora aparece no nível que sobe
                {
                    double v = HomeLife.Value(world, n, need, ms) ?? 100;
                    if (last.TryGetValue((n.Id, need), out double was) && v > was + 15) cares++;
                    last[(n.Id, need)] = v;
                    if (need == "bladder" && v <= 0.5) zero++;
                }

                if (n.CurrentAction == ActionType.Sleep) { slept++; awake[n.Id] = waiting[n.Id] = 0; continue; }
                longest = Math.Max(longest, ++awake[n.Id]);
                if (n.Name == "Seu Joaquim") joaquim = Math.Max(joaquim, awake[n.Id]);
                waiting[n.Id] = Rhythm.WantsBed(world, n, ms) ? waiting[n.Id] + 1 : 0;
                wait = Math.Max(wait, waiting[n.Id]);
            }
        }

        return new Week(adults.Count, slept, longest, joaquim, wait, cares, zero);
    }

    /// <summary>O aceite: com <c>bedtime.chain</c> a maior vigília do Seu Joaquim cai (20 h → 16 a 18 h) e a casa dorme mais, sem deixar de se cuidar. Controle: sem o campo no dado, a semana de antes, com 19 a 23 h.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void By_the_hour_the_bedtime_routine_fits_in_the_hour_and_nobody_is_kept_up_all_night_by_it()
    {
        ulong[] seeds = [263, 264, 265, 11];
        var now = new Week[seeds.Length];
        var before = new Week[seeds.Length];
        Parallel.For(0, seeds.Length * 2, i => { if (i % 2 == 0) now[i / 2] = Measure(seeds[i / 2], null); else before[i / 2] = Measure(seeds[i / 2], NoChain); });
        string table = $"com chain {string.Join(" / ", now.AsEnumerable())}; sem {string.Join(" / ", before.AsEnumerable())}";
        Assert.True(before[0].JoaquimAwake >= 20 && before.All(w => w.JoaquimAwake >= 19), table); // o achado
        Assert.True(now.All(w => w.JoaquimAwake <= 18), table);
        Assert.True(now.Zip(before).All(p => p.First.SleepHours >= p.Second.SleepHours * 1.08), table);
        Assert.True(now.Sum(w => w.LongestAwake) < before.Sum(w => w.LongestAwake), table);
        Assert.True(now.Sum(w => w.CareUses) >= before.Sum(w => w.CareUses) * 0.9 && now.Sum(w => w.BladderZeroHours) <= before.Sum(w => w.BladderZeroHours), table); // dormir mais não é pular o vaso e o banho
    }

    /// <summary>No passo fino a rotina já anda em minutos: com e sem o campo, a mesma noite.</summary>
    [Fact]
    public void In_fine_time_the_field_changes_nothing()
    {
        string Hash(Action<JsonObject>? edit)
        {
            var run = Playtest13Tests.Couple(body: false, 20, 263, edit);
            Playtest13Tests.Live(run, 1);
            return HomeLife.Value(run.World, run.Marina, "sleep", run.World.CurrentDate.TotalMilliseconds) + "|" + string.Join(",", run.World.Npcs.Select(n => $"{n.CurrentAction}:{n.ActionStartedAtMs}:{n.StepReadyAtMs}:{n.BodyTask?.Use}"));
        }

        Assert.Equal(Hash(NoChain), Hash(null));
    }

    /// <summary>O cuidado emendado começa no passado, dentro da hora: ninguém pode ter ocupado a mesma peça nem o mesmo cômodo num uso privado (o banho e o vaso trancam a porta) ao mesmo tempo que outra pessoa. Sem o começo ajustado (<c>HourUses</c>), 4 choques: dois banhos juntos na semente 11. #922: vale também para quem começa na mesma hora cheia (<c>Doors.TurnMs</c>).</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Two_people_never_share_the_locked_bathroom_nor_a_piece_inside_the_hour()
    {
        ulong[] seeds = [263, 264, 265, 11, 2]; // #922: a 11 (hora 118) e a 2 (hora 181) têm os choques que o corpo na entrada da casa escondia
        var clashes = new System.Collections.Concurrent.ConcurrentBag<string>();
        int pairs = 0;
        Parallel.ForEach(seeds, seed =>
        {
            var root = SandboxFixtures.Parse();
            root["Seed"] = seed;
            var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
            for (int h = 0; h < 24 * 8; h++)
            {
                clock.Tick(world);
                long now = world.CurrentDate.TotalMilliseconds;
                var uses = world.HourUses.EndedAt(now).Concat(world.Npcs.Where(n => n.IsAlive && n.BodyTask is { Action: ObjectUsage.Action, Doing: true, Use: not null })
                    .Select(n => (n.BodyTask!.Building, n.BodyTask.Piece, Use: n.BodyTask.Use!, Who: n.Id.Value, StartMs: n.BodyTask.StartedAtMs, EndMs: n.BodyTask.UntilMs))).ToList();
                for (int i = 0; i < uses.Count; i++)
                    for (int j = i + 1; j < uses.Count; j++)
                    {
                        var (a, b) = (uses[i], uses[j]); // #922: todos os pares, também os que começam na hora cheia
                        if (a.Who == b.Who || a.Building != b.Building || ObjectUsage.Resolve(world, a.Building, a.Piece, a.Use).Value is not { } ta || ObjectUsage.Resolve(world, b.Building, b.Piece, b.Use).Value is not { } tb
                            || !(a.Piece == b.Piece && ta.Use.Occupies && tb.Use.Occupies) && !Doors.PrivateTogether(world, ta, tb)) continue;
                        Interlocked.Increment(ref pairs);
                        if (a.StartMs < b.EndMs && b.StartMs < a.EndMs) clashes.Add($"{seed} h{h}: {a.Who} {a.Use} {(a.StartMs - now) / 60000}..{(a.EndMs - now) / 60000}, {b.Who} {b.Use} {(b.StartMs - now) / 60000}..{(b.EndMs - now) / 60000} min");
                    }
            }
        });
        Assert.True(clashes.IsEmpty, $"{clashes.Count} de {pairs}: {string.Join("; ", clashes.Take(6))}");
        Assert.True(pairs >= 10, $"só {pairs} pares no mesmo banheiro na mesma hora: a medida não vê o caso");
    }

    /// <summary>O mundo gravado antes da #412 (sem o campo no JSON) reabre com o mesmo hash canônico de antes: falso fica fora do JSON. O mundo novo também reabre no próprio hash.</summary>
    [Fact]
    public void A_world_saved_before_the_field_reopens_to_the_same_canonical_hash()
    {
        var (world, _) = ScenarioLoaderV2.LoadWorld(SandboxFixtures.Parse().ToJsonString()).Value;
        var root = SandboxFixtures.Parse();
        NoChain(root);
        var (before, _) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        string saved = WorldSnapshot.Serialize(world);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(saved)));

        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash( // o formato binário dos saves
            LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(world, out _))));

        var old = JsonNode.Parse(saved)!;
        Assert.Equal(2, Strip(old)); // o mundo de hoje grava o campo uma vez, e o da #1150 também
        Assert.Equal(WorldSnapshot.CanonicalHash(before), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(old.ToJsonString())));
        Assert.NotEqual(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(before));
    }

    private static int Strip(JsonNode? node) => node switch
    {
        JsonObject o => (o["Bedtime"] is JsonObject bed && bed.Remove("Chain") ? 1 : 0) + (o["Interrupt"] is JsonObject cut && cut.Remove("MidHour") ? 1 : 0) + o.ToList().Sum(p => Strip(p.Value)),
        JsonArray a => a.Sum(Strip),
        _ => 0,
    };

    [Fact]
    public void The_loader_refuses_a_chain_that_is_not_a_boolean()
    {
        var root = SandboxFixtures.Parse();
        NoChain(root);
        root["NeedCritical"]!["bedtime"]!["chain"] = "sim";
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains("bedtime.chain", loaded.Error);
    }
}
