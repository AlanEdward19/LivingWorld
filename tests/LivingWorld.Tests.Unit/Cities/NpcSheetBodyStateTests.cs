using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Queries;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#320/#321/#316 no cliente: a ficha da pessoa (<see cref="NpcInspectionDto"/>) traz o corpo como o motor o tem — os sintomas sentidos, a doença em curso (só depois do
/// sintoma: na incubação ninguém sabe) e a roupa vestida. Antes a ficha não mostrava nada disso e o cliente só lia os sintomas de quem estava na casa em foco.</summary>
public class NpcSheetBodyStateTests
{
    private const long HourMs = WorldMillis.PerHour;

    /// <summary>O bloco <c>Illness</c> do catálogo sem o ambiente: só a doença que o teste introduz.</summary>
    private static void NoAmbient(JsonObject root)
    {
        var block = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Illness"]!.DeepClone().AsObject();
        foreach (var p in block["profiles"]!.AsArray()) p!["ambient"] = new JsonArray(new JsonArray(0, 0));
        root["Illness"] = block;
    }

    [Fact]
    public void The_sheet_shows_the_illness_and_symptoms_once_they_are_felt_and_the_clothes_being_worn()
    {
        var run = Couple(body: false, 7, 275, NoAmbient);
        var world = run.World;
        long now = world.CurrentDate.TotalMilliseconds;

        var healthy = NpcInspectionQuery.Inspect(world, run.Rafael.Id).Value!;
        Assert.Null(healthy.Illness);
        Assert.NotNull(healthy.Outfit); // o sandbox liga o catálogo de roupa: alguém sempre está vestido
        Assert.Equal(LivingWorld.Simulation.Objects.Wardrobe.View(world, run.Rafael, now)!.Kind, healthy.Outfit!.Kind);

        Assert.True(LivingWorld.Simulation.Objects.Illness.Introduce(world, run.Marina, "flu", now + 6 * HourMs)); // pegou, mas o sintoma só começa daqui a 6 h
        Assert.Null(NpcInspectionQuery.Inspect(world, run.Marina.Id).Value!.Illness);

        Assert.True(LivingWorld.Simulation.Objects.Illness.Introduce(world, run.Rafael, "flu", now - 5 * HourMs));
        var sick = NpcInspectionQuery.Inspect(world, run.Rafael.Id).Value!;
        var profile = LivingWorld.Simulation.Objects.Illness.RulesOf(world)!.Find("flu")!;
        Assert.Equal(("flu", profile.Name, now - 5 * HourMs), (sick.Illness!.Profile, sick.Illness.Name, sick.Illness.OnsetMs));
        Assert.False(sick.Illness.SawDoctor);
        Assert.Null(sick.Illness.SickNoteUntilMs);
        Assert.NotNull(sick.Symptoms);
        Assert.Contains(sick.Symptoms!, s => s.Id == "fever" && s.Intensity > 0);
    }

    /// <summary>#316: o varal da casa na ficha de qualquer morador — as peças de todos que ainda secam, com a hora de secar (a lavagem na chuva já a pôs mais longe).
    /// A peça seca sai do varal (conta como guardada); sem nada secando o campo some.</summary>
    [Fact]
    public void The_sheet_shows_the_house_clothesline_with_the_pieces_still_drying_and_when_each_dries()
    {
        var run = Couple(body: false, 7, 275);
        var world = run.World;
        long now = world.CurrentDate.TotalMilliseconds;
        Assert.Null(NpcInspectionQuery.Inspect(world, run.Marina.Id).Value!.Clothesline);

        var wardrobe = run.Rafael.Wardrobe!;
        var items = wardrobe.Items.ToList();
        int wet = items.FindIndex(g => g.Place == LivingWorld.Domain.Objects.GarmentPlace.Closet);
        int dry = items.FindIndex(wet + 1, g => g.Place == LivingWorld.Domain.Objects.GarmentPlace.Closet);
        Assert.True(wet >= 0 && dry > wet, "Rafael tem peças guardadas");
        items[wet] = items[wet] with { Place = LivingWorld.Domain.Objects.GarmentPlace.Drying, ReadyMs = now + 3 * HourMs };
        items[dry] = items[dry] with { Place = LivingWorld.Domain.Objects.GarmentPlace.Drying, ReadyMs = now - HourMs }; // já secou: guardada
        run.Rafael.SetWardrobe(wardrobe with { Items = items });

        var line = NpcInspectionQuery.Inspect(world, run.Marina.Id).Value!.Clothesline; // a ficha de quem mora junto mostra o varal da casa
        var piece = Assert.Single(line!);
        var kind = LivingWorld.Simulation.Objects.Wardrobe.Rules(world)!.Find(items[wet].Kind)!;
        Assert.Equal((run.Rafael.Id.Value, items[wet].Kind, kind.Name, kind.Color, now + 3 * HourMs), (piece.Owner, piece.Kind, piece.Name, piece.Color, piece.ReadyMs));
    }
}
