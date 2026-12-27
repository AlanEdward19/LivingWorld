using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Cities;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Cities.Repair427Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#694: o que deixava casas com a despensa cheia e gente com fome, ou com o chuveiro quebrado para sempre, nos mundos pequenos que andam de hora em hora.</summary>
public class SmallHouse694Tests
{
    /// <summary>A família cujo lote só aceita a casa menor (4 × 4) nasce com fogão, mesa e cadeira: a casa térrea encolhida ganha um andar.</summary>
    [Theory]
    [InlineData("altos-do-varal", 694UL)]
    [InlineData("bairro-das-horas", 694UL)]
    [InlineData("bairro-das-horas", 101UL)]
    [InlineData("campina-do-poente", 694UL)]
    [InlineData("vale-da-brasa", 694UL)]
    public void Every_family_is_born_in_a_house_with_a_stove_a_table_and_a_chair(string period, ulong seed)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "scenarios", "periods", period + ".json")))!.AsObject();
        root.Remove("Packs");
        root["Seed"] = seed;
        var world = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
        var lacking = new List<string>();
        foreach (var home in world.Households)
        {
            var house = world.FindBuilding(home.Dwelling!.Value)!;
            var pieces = HomeFurniture.Of(house, world.ObjectCatalog!);
            foreach (string id in new[] { "bed", "fridge", "stove", "table", "chair", "shower", "toilet" })
                if (!pieces.Any(p => p.Id.StartsWith(id, StringComparison.Ordinal) && p.Spot is not null)) lacking.Add($"casa {house.Id.Value} ({house.Shape}): {id}");
        }

        Assert.True(lacking.Count == 0, string.Join("; ", lacking));
    }

    /// <summary>De hora em hora a passada do conserto corre antes da volta de minutos atrás: a ida à loja da peça termina, e a peça comprada conserta o chuveiro.</summary>
    [Fact]
    public void Hour_by_hour_the_resident_comes_back_with_the_part_and_repairs()
    {
        var run = Home(fail: 0);
        Fed(run);
        run.Marina.GainSkill(new SkillType(7), 90, 100);
        var broken = Break(run.World, run.Marina, "shower");
        bool bought = false;
        for (int hour = 0; hour < 48 && HouseOf(run.World, run.Marina).Broken?.Contains(broken) == true; hour++)
        {
            run.Clock.Tick(run.World);
            bought |= broken.PartCoins > 0;
        }

        Assert.True(bought, "a peça nunca foi comprada");
        Assert.DoesNotContain(broken, HouseOf(run.World, run.Marina).Broken ?? []);
    }

    /// <summary>A mãe sem moeda e o filho de 10 anos com a herança: ela leva o dinheiro dele ao mercado. Antes a ida ficava para "outro da casa", que era a criança.</summary>
    [Fact]
    public void A_parent_without_coins_shops_with_the_childs_money()
    {
        var run = Couple(body: false, edit: root =>
        {
            var child = root["AuthoredHouseholds"]![0]!["Members"]![1]!.AsObject();
            child["AgeYears"] = 10;
            child.Remove("Spouse");
            child.Remove("ProfessionId");
            child.Remove("Skills");
            root["AuthoredHouseholds"]![0]!["Members"]![0]!.AsObject().Remove("Spouse");
            root["CareerStart"]!.AsArray().RemoveAt(0); // o emprego era do marido
        });
        var world = run.World;
        var home = world.FindHousehold(run.Marina.Household!.Value)!;
        world.Careers!.RemoveJob(run.Marina.Id.Value);
        run.Marina.TryDebitWallet(run.Marina.Wallet);
        run.Rafael.CreditWallet(new Money(5_000));
        long before = run.Rafael.Wallet.Amount;
        int dry = 0;
        Live(run, 10, w =>
        {
            w.Careers!.RemoveJob(run.Marina.Id.Value); // ninguém a emprega
            if (new[] { 1, 3, 4 }.All(r => home.Stock.GetValueOrDefault(new ResourceType(r)) == 0)) dry++;
        });
        var house = world.Food!.Of(home.Id.Value)!;
        Assert.True(house.BigRuns + house.TopUps > 0, $"ninguém foi ao mercado: {house.Deliveries} entregas, {dry} horas de despensa vazia");
        Assert.Equal(0, dry);
        Assert.InRange(run.Rafael.Wallet.Amount, before - 1_000, before - 1); // só a compra, não a herança inteira
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
