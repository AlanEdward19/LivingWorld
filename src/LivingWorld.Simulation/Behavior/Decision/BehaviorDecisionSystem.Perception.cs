using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;

namespace LivingWorld.Simulation.Behavior.Decision;

// Parte de BehaviorDecisionSystem — percepção do entorno que muda o candidato.
public sealed partial class BehaviorDecisionSystem
{
    /// <summary>Considera NPCs/perigo no raio Chebyshev do portador (1 = adjacência
    /// sem poder). Perigo observável = saúde ≤ 1; percepção &gt; 1 aproxima socialmente.</summary>
    private static ActionType ApplyPerception(WorldState world, Npc npc, ActionType candidate) =>
        ApplyPerceptionWithin(world, npc, candidate, AttributeMechanic.PerceptionRadius(world, npc));

    internal static ActionType ApplyPerceptionWithin(WorldState world, Npc npc, ActionType candidate, int radius)
    {
        if (radius < 0) return candidate;
        if (npc.ControllerId is not null) return candidate; // #1504: quem conduz decide. Com os sentidos aguçados há sempre alguém ao alcance: a ordem de dormir virava conversa e o corpo saía da cama
        if (AggressorInSight(world, npc, radius)) return ActionType.Travel; // #164: quem joga foge se quiser

        var index = world.AliveNpcIndex;
        // Sem ninguém em perigo no mundo não há ameaça a achar; com raio ≤ 1 a mera presença de outros
        // também não muda nada (só raio > 1 aproxima socialmente): o resultado é o candidato.
        bool anyEndangered = index.EndangeredCount > 0;
        if (!anyEndangered && radius <= 1) return candidate;
        bool stays = anyEndangered && StaysNearTheDying(world, npc, candidate);
        if (stays && radius <= 1) return candidate; // nem procura: vendo ou não, a escolha é a mesma

        bool threat = false;
        bool otherNpc = false;
        long? within = null; // o prédio onde o observador está (lido só se houver alguém em perigo ao alcance)
        bool withinRead = false, aid = false;
        var origin = npc.CurrentLocation;
        long window = (2L * radius + 1) * (2L * radius + 1);
        if (window >= index.Alive.Count)
        {
            // Raio grande: varrer os vivos custa menos que visitar a janela inteira de células.
            foreach (var other in index.Alive)
                if (Observe(other)) break;
        }
        else
        {
            for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                    foreach (var other in index.At(new CellCoord(origin.X + dx, origin.Y + dy)))
                        if (Observe(other)) goto scanned;
        }
    scanned:

        // Devolve true quando o resultado já está decidido e o restante da varredura não pode mudá-lo:
        // ameaça → Travel; sem ninguém em perigo, um vizinho basta para Socializar (raio > 1).
        bool Observe(Npc other)
        {
            if (other.Id == npc.Id) return false;
            if (Chebyshev(origin, other.CurrentLocation) > radius) return false;
            otherNpc = true;
            if (other.Health <= AliveNpcIndex.EndangeredHealth && !OutOfSight(other))
                threat = true;
            return threat || (!anyEndangered && radius > 1);
        }

        // #487 (AD-353): com o socorro no dado (Symptoms.help, #320), quem está em perigo no mesmo prédio (o colega caído no posto, o doente da casa) é alguém a acudir, não uma ameaça
        // de que fugir: quem está no prédio vem ver e liga para o posto de saúde (CallingHelp). A fuga sem destino nem fim levava o colega para casa, a rotina o devolvia ao posto e lá
        // ele fugia de novo, a cada despertar, até ser demitido pelo desempenho. #1147: nem do que a parede esconde: o doente na casa ao lado (ou no andar de cima da própria casa) tirava a
        // vizinhança da cama hora após hora, para o largo e de volta, até o sono, a saúde e a fome dela irem a zero também. O perigo na rua, à vista de quem está na rua, ou sem o socorro no
        // dado, segue sendo de onde se afasta quem não tem o que fazer ali (#1214).
        bool OutOfSight(Npc other)
        {
            if (!withinRead)
            {
                aid = LivingWorld.Simulation.Objects.BodySymptoms.RulesOf(world) is { Help: not null };
                within = aid ? LivingWorld.Simulation.Players.PlayerGround.InsideBuilding(world, npc) : null;
                withinRead = true;
            }

            return aid && (within is not null || LivingWorld.Simulation.Players.PlayerGround.InsideBuilding(world, other) is not null);
        }

        if (threat) return stays ? candidate : ActionType.Travel;
        // #1147: ver ou ouvir longe aproxima quem está à toa, não quem vai dormir, comer ou trabalhar. O herói de sentidos aguçados sempre tem alguém ao alcance: toda decisão dele virava conversa, e ele passava semanas
        // sem dormir, perdia as refeições e o emprego.
        if (otherNpc && radius > 1 && (npc.ExtraNeeds is null || candidate is ActionType.Idle or ActionType.Socialize or ActionType.Travel)) return ActionType.Socialize;
        return candidate;
    }

    /// <summary>#164: quem acabou de agredir, ao alcance e à vista (no mesmo prédio, ou os dois na rua: #1147), é perigo de que foge até quem come ou dorme;
    /// quem mora com ele, não. Parte da lista de agressores, quase sempre nula e sempre curta, e não dos vizinhos: a varredura de vizinhos custava a toda decisão.</summary>
    private static bool AggressorInSight(WorldState world, Npc npc, int radius)
    {
        if (!world.CrimeOn || world.Crime!.Aggressors is not { } aggressors || world.CrimeRules!.Danger is not { Enabled: true }) return false;
        long tick = world.CurrentDate.TotalHours;
        for (int i = 0; i < aggressors.Count; i++)
        {
            var mark = aggressors[i];
            if (mark.UntilTick <= tick || mark.Npc == npc.Id.Value || world.FindNpc(new NpcId(mark.Npc)) is not { IsAlive: true } other) continue;
            if (Chebyshev(npc.CurrentLocation, other.CurrentLocation) <= radius && !LivingWorld.Simulation.Crime.Violence.Domestic(npc, other)
                && LivingWorld.Simulation.Players.PlayerGround.InsideBuilding(world, npc) == LivingWorld.Simulation.Players.PlayerGround.InsideBuilding(world, other)) return true;
        }
        return false;
    }

    /// <summary>#1214: a escolha não muda por causa de alguém à beira da morte por perto (<see cref="DyingInSightRules"/>): o que o corpo e a casa pedem
    /// segue, e ninguém foge da própria casa. Quem está fora à toa, conversando ou ainda longe da cama se afasta.</summary>
    private static bool StaysNearTheDying(WorldState world, Npc npc, ActionType candidate)
    {
        var rules = world.NeedsRules.DyingInSightOrDefault;
        if (rules.NecessitiesGoOn && (candidate is ActionType.Eat or ActionType.Buy or ActionType.Work or ActionType.Cry
            || candidate == ActionType.Sleep && (SleepDestinationOf(world, npc) is not { } bed || bed == npc.CurrentLocation))) return true;
        return rules.NobodyFleesHome && npc.Household is { } h && world.FindHousehold(h) is { IsHomeless: false } home && home.Location == npc.CurrentLocation;
    }

    private static int Chebyshev(CellCoord a, CellCoord b) =>
        Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
}
