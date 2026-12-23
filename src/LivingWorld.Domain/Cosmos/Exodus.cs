using System.Text.Json.Serialization;
using LivingWorld.Domain.Invention;

namespace LivingWorld.Domain.Cosmos;

/// <summary>#697 (ADR-0076): quem foge de um mundo condenado e vem parar neste, como dado. A causa é sempre um fim de mundo do próprio
/// cosmos (<see cref="WorldEndRules"/>), e só foge quem já viaja entre estrelas (<see cref="LifeRules.InterstellarStage"/>).</summary>
public sealed record ExodusRules
{
    internal static readonly ExodusRules Off = new() { PerEnd = 0 };

    /// <summary>Quantos, em média, cada mundo perdido manda para cá. É a raridade: 0 desliga. É escolha de ficção: ninguém mediu.</summary>
    public double PerEnd { get; init; } = 1;

    /// <summary>Idade (anos) de quem parte, e quanto o corpo envelhece por ano a bordo (1 = acordado; menos = em torpor).</summary>
    public Span AgeYears { get; init; } = new(0, 2);
    public double AgingAboard { get; init; } = 0.05;

    /// <summary>Procura sinal de gente em terra habitável e desce perto da maior povoação: o erro (km) da descida em cada eixo.</summary>
    public double AimErrorKm { get; init; } = 0.03;

    /// <summary>O casco em que vem, pelas peças de um projeto (materiais do bloco Invention). Nulo = nada fica no chão.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<DesignPart>? Capsule { get; init; }
    public long CapsuleLifeHours { get; init; } = 876_600;

    /// <summary>Afeto (0 a 100) que nasce entre quem achou e quem foi achado: pesa na escolha de quem acolhe, não a decide.</summary>
    public int RescueBond { get; init; } = 60;

    /// <summary>O corpo é feito para a gravidade de lá: músculo × (g de lá ÷ g daqui)^expoente, estatura idem (negativo: mais g, mais baixo).
    /// Só a parte herdada: a que vem do uso é a de quem cresce aqui.</summary>
    public double MuscleByGravity { get; init; } = 0.5;
    public double HeightByGravity { get; init; } = -0.1;

    /// <summary>Fração da fertilidade entre espécies diferentes. Na biologia conhecida, zero.</summary>
    public double Interfertility { get; init; }
}

/// <summary>#697: o que cai perto de gente, seja quem foge, seja uma pedra: até onde se vê e quem vai lá olhar. Ir é uma decisão de cada
/// um: a vontade (curiosidade e generosidade) menos o medo, cortada pela distância e pelo que a pessoa está fazendo.</summary>
public sealed record FallRules
{
    internal static readonly FallRules Default = new();

    /// <summary>Até onde (km) o clarão e o estrondo chegam a quem está acordado, e até onde, depois, se repara no que ficou no chão.</summary>
    public double SeenKm { get; init; } = 15;
    public double NoticeKm { get; init; } = 0.3;

    /// <summary>A chance, por hora, de quem viu ir até lá: a de quem tem vontade e medo iguais, e quanto a diferença entre os dois pesa.</summary>
    public double GoChance { get; init; } = 0.35;
    public double WillWeight { get; init; } = 0.7;

    /// <summary>Quanto sobra dessa chance em quem está ocupado (trabalhando, comendo, a caminho de outro lugar).</summary>
    public double BusyShare { get; init; } = 0.5;
}

/// <summary>#697: alguém a caminho daqui: de que fim fugiu, quem é o povo dele, de que corpo veio e a viagem.</summary>
public sealed record Castaway(string Id, CosmosEvent End, CelestialBody From, Civilization People, double Insolation, Voyage Voyage, double DepartAgeYears, double ArriveAgeYears);

/// <summary>#697: a fuga de um mundo, função pura do fim dele e da semente.</summary>
internal static class Exodus
{
    /// <summary>Quem sai de <paramref name="system"/> (de <paramref name="body"/>, ou de todo mundo habitado dele) para o planeta do mundo entre
    /// o aviso e o fim.</summary>
    public static IEnumerable<Castaway> Flee(CosmosWorld world, CosmosEvent end, PlanetarySystem system, CelestialBody? body)
    {
        var (rules, life) = (world.Rules.Events.Flight, world.Rules.Life);
        if (body is null && system.Id == world.Home.Id) yield break; // a estrela de casa morrendo leva também o destino
        foreach (var from in body is null ? system.Bodies : [body])
        {
            if (from.Id == world.WorldBodyId || from.Civilization is not { } people || people.Stage < life.InterstellarStage) continue;
            ulong rng = CosmosMath.Mix(world.Seed, 0xF1EE);
            foreach (char c in $"{end.Id}|{from.Id}") rng = CosmosMath.Mix(rng, c);
            int count = CosmosMath.Poisson(ref rng, rules.PerEnd);
            for (int i = 0; i < count; i++)
            {
                double age = CosmosMath.Range(ref rng, rules.AgeYears.Min, rules.AgeYears.Max);
                long warned = end.Data.WarningMs ?? end.StartMs, depart = warned + (long)CosmosMath.Range(ref rng, 0, end.StartMs - warned);
                string id = $"{end.Id}-{from.Id}-{i}";
                var voyage = new Voyage(id, from.Id, world.WorldBodyId, At(system, from, depart), At(world.Home, world.World, depart), depart, life.ShipAccelerationG, life.ShipMaxVelocityC);
                yield return new Castaway(id, end, from, people, system.Insolation(from), voyage, age, age + rules.AgingAboard * voyage.ShipYears);
            }
        }
    }

    /// <summary>Quanto tempo (ms), no máximo, separa um fim sorteado da chegada de quem fugiu dele.</summary>
    public static long LongestMs(CosmosWorld world)
    {
        var life = world.Rules.Life;
        // o sorteio é por setor: a estrela pode estar uma diagonal além do raio
        double farthest = world.Rules.Events.Ends.WithinLy + 2 * world.Rules.Galaxy.SectorLy;
        return new Voyage("", "", "", default, new Vec3(farthest, 0, 0), 0, life.ShipAccelerationG, life.ShipMaxVelocityC).ArriveMs;
    }

    internal static Vec3 At(PlanetarySystem system, CelestialBody? body, long ms) =>
        system.Star.PosLy + (body is null ? default : system.PositionKm(body, ms) * (1 / CosmosMath.LightYearKm));
}
