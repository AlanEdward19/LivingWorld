using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#336: com a conversa de quem está na mesma casa, a manhã da semente 275 mudou e Rafael saiu às 07:50 para a casa de Seu Tomás; os dois tinham turno às 08:00. A visita entrou com o
/// anfitrião já na loja e Rafael "no trabalho" (fora do mapa) com o corpo na sala do vizinho. Uma pessoa realista não sai para a casa do vizinho dez minutos antes de sair para o trabalho, nem
/// é recebida por quem está de saída: a visita inteira (ida, <c>stayMin</c>, volta) cabe antes do turno dos dois, a mesma regra da ida à loja (<c>CareerWork.ShiftLeavesBefore</c>).</summary>
public class VisitBeforeShift336Tests
{
    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void Nobody_is_on_a_visit_when_their_shift_or_the_hosts_takes_them_away(ulong seed)
    {
        var run = Couple(body: false, 7, seed);
        var clashes = new List<string>();
        var visits = new HashSet<(long, long)>();
        Live(run, 14, w =>
        {
            foreach (var v in w.Careers?.Visits ?? [])
            {
                visits.Add((v.Visitor, v.StartedMs));
                if (v.Stage == "leave" || w.FindNpc(new NpcId(v.Visitor)) is not { } guest || w.FindNpc(new NpcId(v.Host)) is not { } host) continue;
                if (CareerWork.IsAway(w, guest)) clashes.Add($"{guest.Name} no turno durante a visita ({v.Stage}) às {w.CurrentDate.TotalHours % 24}h");
                if (v.Stage == "ring" && CareerWork.IsAway(w, host)) clashes.Add($"{host.Name} no turno com {guest.Name} à porta às {w.CurrentDate.TotalHours % 24}h");
            }
        });

        Assert.True(visits.Count >= 5, $"só {visits.Count} visitas em 14 dias"); // o vizinho segue visitando: a regra só tira a visita que o turno cortaria
        Assert.True(clashes.Count == 0, string.Join(" | ", clashes.Distinct())); // antes (275): "Rafael no turno durante a visita (inside) às 8h"
    }

    [Fact]
    public void A_slack_outside_zero_to_four_hours_is_refused_with_its_path()
    {
        var root = SandboxFixtures.Parse();
        var social = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "social.json")))!["Social"]!.AsObject();
        social["rules"]!["visits"]!.AsObject()["slackMin"] = 300; // o catálogo social do arquivo, posto inteiro no cenário, com a folga além de 4 h
        root["Social"] = social.DeepClone();
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains("visits.slackMin", loaded.Error);
    }
}
