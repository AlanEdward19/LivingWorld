using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#302: os vizinhos com cargo no local (Seu Joaquim no mercado, Seu Tomás na loja de móveis) passavam 1,2 a 1,7 h por dia "andando" num mapa de 24×24 em que a ida leva um minuto.
/// Três causas: (1) a ida conta em horas inteiras, então a pessoa saía uma hora antes, chegava em minutos e a rotina da hora (ócio, sono) a mandava de volta, num vaivém casa-posto até o turno;
/// (2) a caminhada da visita andava uma célula por passo do laço (5 min no acelerado): doze células levavam uma hora; (3) o passeio sem destino guardado (um plano de comida em curso não
/// o deixa guardar) virava uma viagem parada, recomeçada a cada despertar.</summary>
public class NeighbourWalks302Tests
{
    private static readonly string[] Neighbours = ["Seu Joaquim", "Seu Tomás"];

    private sealed record Walks(double TravelH, double TripMin, double StillH, double VisitWalkH, long CommuteMs);

    /// <summary>Anda <paramref name="days"/> dias do casal sem ninguém conduzindo e mede, por vizinho e dia: horas em viagem, a duração média de uma viagem, as horas de viagem sem perna
    /// (parado, sem destino) e as horas caminhando de ou para uma visita.</summary>
    private static Dictionary<string, Walks> Measure(ulong seed, int days)
    {
        var run = Couple(body: false, 7, seed);
        var people = Neighbours.ToDictionary(n => n, n => run.World.Npcs.Single(x => x.Name == n));
        var travel = new Dictionary<string, long>();
        var still = new Dictionary<string, long>();
        var walk = new Dictionary<string, long>();
        var trips = new Dictionary<string, int>();
        var wasTravelling = new Dictionary<string, bool>();
        long prev = run.World.CurrentDate.TotalMilliseconds;
        Live(run, days, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds, dt = now - prev;
            prev = now;
            foreach (var (name, n) in people)
            {
                bool travelling = n.CurrentAction == ActionType.Travel;
                if (travelling)
                {
                    travel[name] = travel.GetValueOrDefault(name) + dt;
                    if (n.TravelLegTo is null) still[name] = still.GetValueOrDefault(name) + dt;
                    if (!wasTravelling.GetValueOrDefault(name)) trips[name] = trips.GetValueOrDefault(name) + 1;
                }
                else if (n.BodyTask?.Use is "walk" or "leave") walk[name] = walk.GetValueOrDefault(name) + dt;
                wasTravelling[name] = travelling;
            }
        });

        const double H = WorldMillis.PerHour;
        return people.ToDictionary(p => p.Key, p =>
        {
            var job = run.World.Careers!.JobOf(p.Value.Id.Value)!;
            long commute = CareerWork.CommuteMsOf(run.World, p.Value, CareerWork.CatalogOf(run.World)!.Find(job.Career)!, job.Employer);
            long t = travel.GetValueOrDefault(p.Key);
            return new Walks(t / H / days, t / 60_000.0 / Math.Max(1, trips.GetValueOrDefault(p.Key)), still.GetValueOrDefault(p.Key) / H / days, walk.GetValueOrDefault(p.Key) / H / days, commute);
        });
    }

    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    public void The_neighbours_walk_the_real_way_to_their_post_and_back_not_hours_a_day(ulong seed)
    {
        foreach (var (name, w) in Measure(seed, 14))
        {
            Assert.True(w.CommuteMs <= 5 * 60_000L, $"{name}: a ida de casa ao posto é de minutos ({w.CommuteMs / 1000} s)"); // o mapa é pequeno: a premissa da medida
            Assert.True(w.TravelH < 0.5, $"{name}: {w.TravelH:F2} h por dia em viagem"); // antes: Tomás 1,4 h; Joaquim 0,8 h na semente 11
            Assert.True(w.TripMin <= 10, $"{name}: cada viagem durou {w.TripMin:F1} min em média"); // a ida real (1 min) num passo do laço (5 min); antes: 17 min (o vaivém da hora antes do turno)
            Assert.True(w.StillH < 0.05, $"{name}: {w.StillH:F2} h por dia em viagem sem destino"); // antes: até 1,5 h num dia (o passeio parado)
            Assert.True(w.VisitWalkH < 0.25, $"{name}: {w.VisitWalkH:F2} h por dia caminhando de e para visitas"); // antes: 0,5 a 1,1 h (uma célula por passo do laço)
        }
    }
}
