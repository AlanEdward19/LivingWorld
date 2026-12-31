using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Inheritance;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.LongRunning.Extraordinary;

/// <summary>#697 (ADR-0076): as origens acontecem num mundo que o jogador cria pelo menu, sem pacote nem dado do teste, e cada elo fica no registro de
/// fatos. A da pedra, a do ofício e a de quem vem de fora se procuram; a frequência em 20 sementes está em <c>docs/domain/power-arrivals.md</c>.</summary>
public sealed class MenuWorldOriginsTests
{
    private static bool Fact(WorldState world, WorldEventKind kind, string part) => world.Facts.Any(f => f.Kind == kind && f.Payload.Contains(part, StringComparison.Ordinal));

    /// <summary>Quem desperta é quem morou perto da pedra o bastante e tem as duas cópias do gene, e isso muda com a casa que a acha: numa semente só, a cadeia
    /// inteira é sorte (#583). São as 48 primeiras sementes em que ela cai no primeiro ano. Medido: achada em 48, aro em 47, alguém desperta em 12 a 14.</summary>
    [Fact]
    public void A_rock_from_the_sky_changes_who_lives_near_and_becomes_an_object()
    {
        const string rock = "rocha-viva", power = "sentido-da-rocha";
        var falls = MenuSkies.FirstFalls("vila-pequena", rock, 48);
        var rows = new (bool Found, bool Made, int Woke, string? Wrong)[falls.Count];
        Parallel.For(0, falls.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            var (world, clock) = MenuWorlds.Load("vila-pequena", falls[i].Seed);
            clock.Run(world, falls[i].Tick + 95 * world.Calendar.HoursPerDay); // o aro pede 60 dias com a pedra em casa
            var exposure = world.Extraordinary.Origins!.Exposures.Single(e => e.Type == rock);
            int locus = PowerGenome.Find(world, power)!.FirstLocus;
            bool Both(long id) => world.FindNpc(new NpcId(id)) is { } npc && PowerGenome.Copies(PowerGenome.Of(world, npc), locus) == 2;
            var woke = world.Facts.Where(f => f.Kind == WorldEventKind.PowerAwakened && f.Payload.Contains($"|{power}|exposure:", StringComparison.Ordinal))
                .Select(f => long.Parse(f.Payload.Split('|')[0], System.Globalization.CultureInfo.InvariantCulture)).ToHashSet();
            var due = world.PowerOrigins!.Doses.Where(d => d.Type == rock && d.Milli >= exposure.Threshold * 1000 && Both(d.NpcId)).Select(d => d.NpcId);
            string? wrong = !Fact(world, WorldEventKind.RelicFell, $"|{rock}|") ? "a pedra sorteada não caiu"
                : woke.Any(id => !Both(id)) ? "despertou quem não tem o gene" : due.Any(id => !woke.Contains(id)) ? "não despertou quem tem o gene e a dose" : null;
            rows[i] = (Fact(world, WorldEventKind.RelicFound, $"|{rock}|"), Fact(world, WorldEventKind.RelicMade, "|aro-da-rocha|"), woke.Count,
                wrong is null ? null : $"semente {falls[i].Seed}: {wrong}");
        });

        Assert.Empty(rows.Where(r => r.Wrong is not null).Select(r => r.Wrong));
        Assert.Contains(rows, r => r.Found && r.Woke > 0 && r.Made); // a cadeia inteira num mundo só
        // folga para a sorte: com as taxas medidas, cada um destes limites falha em menos de 1 em 300
        string seen = $"achada em {rows.Count(r => r.Found)}, aro em {rows.Count(r => r.Made)}, despertar em {rows.Count(r => r.Woke > 0)} de {rows.Length} mundos";
        Assert.True(rows.Count(r => r.Found) >= 44 && rows.Count(r => r.Made) >= 44 && rows.Count(r => r.Woke > 0) >= 4, seen);
    }

    private const string Master = "mao-de-mestre";
    private const int MasterWorlds = 12;

    /// <summary>As primeiras doze sementes em que dois jovens de 10 a 20 anos levam o traço: o despertar pede uns trinta anos de lavoura.</summary>
    private static readonly Lazy<ulong[]> MasterSeeds = new(() => [.. Enumerable.Range(1, 2000).Select(s => (ulong)s).Chunk(64) // aos blocos: monta umas trezentas vilas
        .SelectMany(block => block.AsParallel().AsOrdered().WithDegreeOfParallelism(4).Where(HasTwoYoungCarriers).ToList()).Take(MasterWorlds)]);

    private static bool HasTwoYoungCarriers(ulong seed)
    {
        var born = MenuWorlds.Load("vila-pequena", seed).World;
        return born.Npcs.Count(n => n.AgeYears(born.CurrentDate) is >= 10 and <= 20 && ExtraordinaryStateSystem.PassesGenotypeGate(born, n, Master)) >= 2;
    }

    /// <summary>Em quais das doze sementes alguém desperta pelo ofício em 38 anos.</summary>
    internal static (ulong Seed, bool Awoke)[] Masters(Action<System.Text.Json.Nodes.JsonObject>? edit = null)
    {
        var rows = new (ulong, bool)[MasterWorlds];
        Parallel.For(0, MasterWorlds, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            ulong seed = MasterSeeds.Value[i];
            var (world, clock) = MenuWorlds.Load("vila-pequena", seed, edit);
            clock.Run(world, 38 * world.Calendar.HoursPerYear);
            rows[i] = (seed, Fact(world, WorldEventKind.PowerAwakened, $"|{Master}|training:"));
        });
        return rows;
    }

    /// <summary>Numa semente só, quem desperta é sorte: qualquer mudança nos acasos troca o mundo em que acontece (#1383). Medido nas mesmas doze: 7 sem a regra do corpo, 7 com ela
    /// (uma semente a menos, outra a mais) e 0 com o ofício desligado. O mínimo sai do braço sem a regra: com a taxa (7 + 1) / 14, menos de 2 em 12 é azar de 1 em 1.500, e menos
    /// de 3 já passaria de 1 em 300.</summary>
    [Fact]
    public void A_life_of_work_awakens_what_the_family_carries()
    {
        var rows = Masters();
        Assert.True(rows.Count(r => r.Awoke) >= 2, string.Join(" ", rows.Select(r => $"{r.Seed}:{(r.Awoke ? 1 : 0)}")));
    }

    [Fact]
    public void A_child_of_another_world_grows_into_what_that_world_made_of_the_body()
    {
        // a primeira semente em que ao menos dois, crianças, chegam no primeiro ano, e todos os que vêm em 14 anos fugiram do mesmo mundo, de
        // gravidade que muda o corpo (a do dado: 1,2)
        const long years = 14 * 360 * MenuSkies.Day;
        ulong seed = MenuSkies.FirstSeed("vila-pequena", "ao menos duas crianças no primeiro ano, e todos os que vêm em 14 anos do mesmo mundo, de gravidade 1,2 vez a daqui ou mais",
            sky => sky.Events.Castaways(0, 360 * MenuSkies.Day).Count >= 2 && sky.Events.Castaways(0, years) is var coming
            && coming.All(c => c.End.Id == coming[0].End.Id && c.From.GravityMs2 > 1.2 * sky.World.GravityMs2 && c.ArriveAgeYears < 10));
        var (world, clock) = MenuWorlds.Load("vila-pequena", seed);
        Assert.Equal(360 * 24, world.Calendar.HoursPerYear);
        clock.Run(world, 14 * world.Calendar.HoursPerYear);
        // um fim só no registro, e cada um a queda e o achado dele
        int came = world.Cosmos!.Events.Castaways(0, years).Count;
        var all = world.Sky!.Strangers!.Where(s => s.FoundEvent != 0).ToList();
        Assert.Equal(came, all.Count);
        Assert.Single(world.Facts, f => f.Kind == WorldEventKind.DistantWorldEnded);
        Assert.Equal(came, world.Facts.Count(f => f.Kind == WorldEventKind.StrangerFell));
        Assert.All(all, s => Assert.True(Fact(world, WorldEventKind.StrangerFound, $"{s.Npc}|")));
        var from = all[0];
        Assert.True(Fact(world, WorldEventKind.PowerAwakened, $"{from.Npc}|corpo-de-outra-gravidade|biology:"));
        Assert.Contains("corpo-de-outra-gravidade", world.CarrierOf(new NpcId(from.Npc))!.PowerIds);
    }
}
