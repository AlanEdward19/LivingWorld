using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Shared;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#319: no sandbox a refeição vem do catálogo da casa (o prato, o lanche, a pausa do turno) e nunca concluía o plano de comer do motor: a intenção <c>Eat</c> ficava <c>Active</c> por dias
/// (Helena e Rafael, 289–301 h seguidas na semente 275). O plano aberto barrava o destino do passeio (<c>PinCompanyTarget</c>) e seguia decidindo atenção e despertar. Agora a necessidade servida
/// (<c>HomePlan.NoteServed</c>, fome) cumpre o plano de comer: quem jantou não segue "querendo comer".</summary>
public class StaleEatIntent319Tests
{
    /// <summary>Anda <paramref name="days"/> dias do casal sem ninguém conduzindo e mede, entre quem come pelo catálogo da casa: a maior sequência com o plano de comer aberto (horas) e as horas por pessoa
    /// e dia em viagem sem perna (o passeio sem destino guardado, parado no lugar).</summary>
    private static (double LongestEatH, string Who, double StillH) Measure(ulong seed, int days)
    {
        var run = Couple(body: false, 7, seed);
        var people = run.World.Npcs.Where(n => n.ExtraNeeds is not null).ToList();
        var since = new Dictionary<long, long>();
        long longest = 0, still = 0;
        string who = "";
        long prev = run.World.CurrentDate.TotalMilliseconds;
        Live(run, days, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds, dt = now - prev;
            prev = now;
            foreach (var n in people)
            {
                if (n.IntentStatus == IntentStatus.Active && n.CurrentIntent == ActionType.Eat)
                {
                    long from = since.TryGetValue(n.Id.Value, out var s) ? s : since[n.Id.Value] = now;
                    if (now - from > longest) (longest, who) = (now - from, n.Name);
                }
                else since.Remove(n.Id.Value);
                if (n.CurrentAction == ActionType.Travel && n.TravelLegTo is null) still += dt;
            }
        });
        return (longest / (double)WorldMillis.PerHour, who, still / (double)WorldMillis.PerHour / days / people.Count);
    }

    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void Someone_who_ate_at_home_does_not_keep_wanting_to_eat_for_days(ulong seed)
    {
        var (longest, who, still) = Measure(seed, 14);

        Assert.True(longest < 3, $"{who}: o plano de comer ficou aberto {longest:F1} h seguidas"); // antes, na semente 275: Helena 301 h, Rafael 289 h
        Assert.True(still < 0.05, $"{still:F2} h por pessoa e dia em viagem sem destino"); // o passeio guarda o destino (o desvio da #302 saiu)
    }
}
