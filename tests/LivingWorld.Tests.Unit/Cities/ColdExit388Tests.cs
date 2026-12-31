using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#388 (AD-312): a previsão de frio vale em toda saída de prédio. Na porta de casa, o frio do destino (a porta do vizinho, o posto, a loja) conta junto com o da soleira, porque o tempo muda de uma célula
/// para outra do bairro; o passo à toa que cruza a porta para a rua e a ida à rua falar com alguém também são saídas. Fora de casa o agasalho que a pessoa trouxe fica no corpo. Mesma regra para NPC e o corpo
/// do jogador livre. Controle: dia ameno, ninguém leva agasalho.</summary>
public class ColdExit388Tests
{
    private static JsonObject Clothes() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "clothes.json")))!["Clothes"]!.DeepClone().AsObject();

    private static Action<JsonObject> ColdBelow(double c) => root =>
    {
        var clothes = Clothes();
        clothes["moments"]!["coldBelowC"] = c;
        root["Clothes"] = clothes;
    };

    /// <summary>#341: o bairro com o tempo de antes, mudando a cada 5 células: só nele a soleira do vizinho é mais fria que a de casa.</summary>
    private static Action<JsonObject> Regional(Action<JsonObject>? edit = null) => root =>
    {
        SandboxFixtures.RegionalWeather(root);
        edit?.Invoke(root);
    };

    private static long Now(Run run) => run.World.CurrentDate.TotalMilliseconds;

    /// <summary>A soleira de casa da pessoa e, das soleiras das outras casas, a de sensação mais baixa agora.</summary>
    private static (CellCoord Door, CellCoord Dest, double DoorFeel, double DestFeel) Doors(Run run, Npc who)
    {
        var home = HomeLife.HomeOf(run.World, who)!;
        var door = PlayerGround.DoorOf(home)!.Value.Doorstep;
        var dest = run.World.Buildings.Where(b => b.Id != home.Id && PlayerGround.DoorOf(b) is not null).Select(b => PlayerGround.DoorOf(b)!.Value.Doorstep)
            .OrderBy(c => Wardrobe.ApparentAt(run.World, c)).ThenBy(c => c.Y).ThenBy(c => c.X).First();
        return (door, dest, Wardrobe.ApparentAt(run.World, door)!.Value, Wardrobe.ApparentAt(run.World, dest)!.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // o corpo do jogador (Marina) no livre-arbítrio: a mesma regra
    public void Leaving_for_a_colder_doorstep_takes_the_coat_even_when_the_own_doorstep_is_mild(bool body)
    {
        var probe = Couple(body, 7, 275, Regional());
        var (_, _, doorFeel, destFeel) = Doors(probe, body ? probe.Marina : probe.Rafael);
        Assert.True(destFeel < doorFeel - 0.5, $"o teste precisa de uma soleira de vizinho mais fria ({destFeel:0.0} contra {doorFeel:0.0})");
        foreach (var withDest in new[] { true, false })
        {
            var run = Couple(body, 7, 275, Regional(ColdBelow((doorFeel + destFeel) / 2))); // a linha do frio entre as duas soleiras
            var who = body ? run.Marina : run.Rafael;
            if (body) CriticalNeeds.SetFreeWill(run.World, who, true);
            var (_, dest, _, _) = Doors(run, who);
            Wardrobe.Dress(run.World, who, Wardrobe.Rules(run.World)!, Now(run), "out");
            Wardrobe.Door(run.World, who, Now(run), Now(run) + 1, to: withDest ? dest : null); // a volta logo: só o frio de agora conta
            Assert.Equal(withDest ? "cold" : null, who.Wardrobe!.OverGarment?.Kind); // controle: sem o destino, a soleira amena deixa o agasalho pendurado
        }
    }

    [Fact]
    public void On_a_mild_day_the_door_to_a_neighbor_leaves_the_coat_hanging()
    {
        var run = Couple(body: false, 7, 275, ColdBelow(-30));
        var (_, dest, _, _) = Doors(run, run.Rafael);
        Wardrobe.Dress(run.World, run.Rafael, Wardrobe.Rules(run.World)!, Now(run), "out");
        Wardrobe.Door(run.World, run.Rafael, Now(run), to: dest);
        Assert.Null(run.Rafael.Wardrobe!.Over);
    }

    [Fact]
    public void Out_in_the_street_without_the_coat_as_it_gets_cold_heads_home_and_with_it_on_or_on_a_mild_day_does_not()
    {
        bool CallsHome(double coldBelowC, bool coatOn)
        {
            var run = Couple(body: false, 7, 275, ColdBelow(coldBelowC));
            var (door, _, _, _) = Doors(run, run.Rafael);
            Assert.Null(PlayerGround.At(run.World, door)); // a soleira é rua
            Wardrobe.Dress(run.World, run.Rafael, Wardrobe.Rules(run.World)!, Now(run), "out");
            if (coatOn) Wardrobe.Door(run.World, run.Rafael, Now(run), Now(run) + 1, to: door); // na porta de casa, com o frio: veste
            run.Rafael.MoveTo(door, run.World.CurrentDate.TotalHours);
            Assert.Equal(coatOn, run.Rafael.Wardrobe!.Over is not null);
            bool calls = Wardrobe.ColdCallsHome(run.World, run.Rafael, Now(run));
            if (calls) Assert.True(LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.CareCallsHome(run.World, run.Rafael, Now(run))); // a decisão: o à toa vira a ida para casa
            return calls;
        }

        Assert.True(CallsHome(35, coatOn: false)); // o achado (#388, semente 99 depois da #394): a Marina à toa na rua da tarde até esfriar, com o agasalho secando em casa
        Assert.False(CallsHome(35, coatOn: true)); // controle: com o agasalho, fica
        Assert.False(CallsHome(-30, coatOn: false)); // controle: dia ameno, fica
    }

    /// <summary>#349: quem dirige ou vai no carro da casa (a busca do móvel, #422) está na cabine, um abrigo como o do prédio, não na rua: na semente 5 a Marina voltava da loja ao volante a 15 °C, com o
    /// agasalho secando.</summary>
    private static bool InCar(Npc n) => n.BodyTask is { Action: HomeFreight.DriveAction or HomeHaulTrip.RideAction };

    internal sealed record Away(int Cold, int ColdBare, int NoCoat, int CoatOutside);

    /// <summary>21 dias, a cada 10 min: acordados, fora do turno fora do mapa e fora do prédio de casa, no frio (a sensação + o abrigo do prédio): quantas amostras, quantas sem o agasalho entre quem tem um,
    /// quantas de quem não tem nenhum (gasto, o novo a caminho); e, em qualquer tempo, quantas com o agasalho por cima fora de casa.</summary>
    internal static Away Measure(ulong seed, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var rules = Wardrobe.Rules(run.World)!;
        int cold = 0, bare = 0, none = 0, outside = 0;
        long last = -1;
        Live(run, 21, w => // #404: 21 dias (eram 14): quem dorme a noite e come a tempo passa menos horas à toa na rua, e as oito sementes somavam 999 amostras de frio; os mesmos limites
        {
            long now = w.CurrentDate.TotalMilliseconds;
            if (now / 600_000 == last) return;
            last = now / 600_000;
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.Wardrobe is not { } wr || n.CurrentAction == ActionType.Sleep || CareerWork.IsAway(w, n)) continue;
                var job = w.Careers?.JobOf(n.Id.Value);
                if (job is { ArriveMs: > 0, ReturnMs: 0 } && job.WorkEndMs > now) continue; // no posto: a medida do posto é a do Layers361
                var inside = PlayerGround.InsideBuilding(w, n);
                if (HomeLife.HomeOf(w, n) is { } home && inside == home.Id.Value) continue;
                if (wr.Over is not null) outside++;
                if (Wardrobe.ApparentAt(w, n.CurrentLocation) is not { } feel || feel + (inside is null && !InCar(n) ? 0 : rules.Moments.IndoorC) >= rules.Moments.ColdBelowC) continue;
                cold++;
                if (!wr.Items.Any(g => g.Kind == rules.Moments.Cold)) none++;
                else if (wr.Over is null) bare++;
            }
        });
        return new Away(cold, bare, none, outside);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void In_fourteen_days_nobody_with_a_coat_is_out_in_the_cold_without_it_on_the_eight_seeds_of_ad310()
    {
        var runs = new[] { 275UL, 11UL, 280UL, 277UL, 279UL, 5UL, 99UL, 123UL }.Select(seed => (Seed: seed, Now: Measure(seed))).ToList();
        string table = string.Join("; ", runs.Select(r => $"semente {r.Seed}: {r.Now}"));
        Assert.True(runs.Sum(r => r.Now.Cold) > 1000, table);
        Assert.Equal(0, runs.Sum(r => r.Now.ColdBare)); // na main: 13 amostras (a porta do vizinho mais fria que a de casa, o passo à toa pela porta)

        foreach (var seed in new[] { 275UL, 5UL }) // controle: dia ameno, ninguém põe o agasalho para sair
            Assert.Equal(0, Measure(seed, ColdBelow(-30)).CoatOutside);
    }
}
