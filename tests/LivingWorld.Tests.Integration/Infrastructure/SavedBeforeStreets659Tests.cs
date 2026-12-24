using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Multiverse;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Shared.Cities;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.Infrastructure;

/// <summary>#659 (AD-421): um mundo salvo pelo código de antes (bloco e hash gravados por ele: 5 dias de vila-pequena, semente 1, e 12 casas sem
/// posição gravada, as derivadas de quando falta terra) abre pelo caminho do jogo, que recusa o mundo se o hash canônico não bater.
/// #860: o mesmo com um mundo que nem guardava a planta (modern.json em 40 × 40, sem <c>CityLayout</c>).</summary>
public class SavedBeforeStreets659Tests
{
    [Theory]
    [InlineData("vila-pequena-antes-da-ad421", true)]
    [InlineData("modern-40-antes-da-ad421", false)]
    public void A_world_saved_before_the_street_rules_opens_with_its_hash_lots_and_doors(string name, bool savedLayout)
    {
        var (runner, world, recorded, repository) = Open(name);

        Assert.Equal(savedLayout, world.CityRules.Layout is not null);
        Assert.Equal(recorded[1], SavedHash(name));
        Assert.Equal(12, world.Buildings.Count(b => b.Position is null));
        Assert.Equal(recorded[3..], StreetLayoutStats.LotLines(world));

        // salvo de novo por este código, segue com a planta com que nasceu
        world.CurrentDate = world.CurrentDate.AddHours(1);
        runner.Snapshot(world, new BufferingWorldEventSink());
        Assert.Equal(recorded[3..], StreetLayoutStats.LotLines(new PersistentWorldRunner(repository, BranchId.Root, 24).LoadLatest()!));
    }

    /// <summary>#860: entre o #681 e a #860, o mundo de cenário sem <c>CityLayout</c> nasceu com a planta nova e não a gravou. No arquivo ele é igual ao de antes do
    /// #681, então abre com a planta de antes: ruas e casas sem posição gravada podem mudar, mas ele abre e nenhum prédio com posição gravada sai do lugar.</summary>
    [Fact]
    public void A_world_born_with_the_new_streets_but_saved_without_them_opens_and_keeps_every_recorded_building()
    {
        var (_, world, recorded, _) = Open("modern-55-sem-planta-gravada");
        Assert.Null(world.CityRules.Layout);
        Assert.Equal(recorded[1], SavedHash("modern-55-sem-planta-gravada"));
        var placed = world.Buildings.Where(b => b.Position is not null).Select(b => b.Id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToHashSet();
        string[] Kept(IEnumerable<string> lines) => [.. lines.Where(l => placed.Contains(l.Split(' ')[0])).Select(l => l[..l.IndexOf(" quintal", StringComparison.Ordinal)])];
        Assert.True(placed.Count > 20, $"só {placed.Count} prédios com posição gravada");
        Assert.Equal(Kept(recorded[3..]), Kept(StreetLayoutStats.LotLines(world)));
    }

    /// <summary>#860: a filha nasce do arquivo da mãe. Se a mãe foi salva sem a planta, a filha também fica sem ela e segue com a de antes: as mesmas ruas, lotes e
    /// portas da mãe, na abertura e depois de gravada.</summary>
    [Fact]
    public void A_timeline_child_of_a_world_saved_without_a_layout_keeps_the_mothers_town()
    {
        var (_, mother, recorded, repository) = Open("modern-40-antes-da-ad421");
        mother.UseMultiverse(new MultiverseRules());
        var root = new BranchLine(repository, BranchId.Root);
        mother.CurrentDate = mother.CurrentDate.AddHours(1);
        new PersistentWorldRunner(repository, BranchId.Root, 24, line: root).Snapshot(mother, new BufferingWorldEventSink());

        var line = root.Child(new BranchId(1), mother.CurrentDate.TotalHours);
        var child = new PersistentWorldRunner(repository, line.Branch, 24, line: line).OpenFork("teste-860");
        Assert.NotEqual(mother.Seed, child.Seed);
        Assert.Null(child.CityRules.Layout);
        Assert.Equal(recorded[3..], StreetLayoutStats.LotLines(child));

        var again = new PersistentWorldRunner(repository, line.Branch, 24, line: line).LoadLatest()!;
        Assert.Equal(new BranchId(1), again.BranchId);
        Assert.Null(again.CityRules.Layout);
        Assert.Equal(recorded[3..], StreetLayoutStats.LotLines(again));
    }

    /// <summary>#1197: a vila em carestia, com a cozinha do celeiro aberta, gravada pela <c>main</c> do #909 (sem <c>TableShareOfReaping</c>), abre com o hash
    /// que ela gravou. Um campo com valor escrito ao reabrir recusava o jogo salvo.</summary>
    [Fact]
    public void A_village_saved_with_its_dearth_kitchen_open_before_the_table_share_opens_with_its_hash()
    {
        var (_, world, recorded, _) = Open("cozinha-aberta-sem-parte-da-mesa");
        Assert.Equal(recorded[1], WorldSnapshot.CanonicalHash(world));
        Assert.NotEmpty(world.Dearth!.Kitchens);
        Assert.Null(world.DearthRules!.Kitchen!.TableShareOfReaping);
        Assert.Equal(LivingWorld.Domain.Economy.DearthKitchenRules.DefaultTableShare, world.DearthRules.Kitchen.TableShare);
    }

    /// <summary>O hash do que se leu, na forma em que foi gravado: estes mundos são de antes de a tecnologia por cidade sair (#175) e, depois de abertos, já vêm convertidos.</summary>
    private static string? SavedHash(string name)
    {
        PositionalSnapshot.Decode(File.ReadAllBytes(Path.Combine(RepoRoot(), "tests", "fixtures", "saves", name + ".lwsnap")), 0, null, _ => null, out _, out string? saved);
        return saved;
    }

    /// <summary>Abre o mundo gravado em <c>tests/fixtures/saves</c> pelo caminho do jogo.</summary>
    private static (PersistentWorldRunner Runner, WorldState World, string[] Recorded, SqliteWorldRepository Repository) Open(string name)
    {
        string file = Path.Combine(RepoRoot(), "tests", "fixtures", "saves", name);
        string[] recorded = File.ReadAllLines(file + ".txt"); // tick, hash canônico, hash volátil e uma linha por prédio
        long tick = long.Parse(recorded[0], System.Globalization.CultureInfo.InvariantCulture);
        var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();
        var repository = new SqliteWorldRepository(context);
        repository.SaveSnapshotWithEvents(BranchId.Root, tick, string.Empty, recorded[1], recorded[2], [], File.ReadAllBytes(file + ".lwsnap"));

        var runner = new PersistentWorldRunner(repository, BranchId.Root, 24);
        return (runner, runner.LoadLatest()!, recorded, repository);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("LivingWorld.sln não encontrado");
    }
}
