using LivingWorld.Api.Periods;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Shared.Cities;

/// <summary>AD-179: monta o mundo que o jogador cria pelo menu (o payload do período, com a seed trocada) ou a vila de código
/// (<c>padrao</c>), pelo mesmo caminho do jogo (<see cref="ScenarioLoaderV2"/>).</summary>
public static class MenuWorlds
{
    public static (WorldState World, WorldClock Clock) Load(string period, ulong seed, Action<System.Text.Json.Nodes.JsonObject>? edit = null)
    {
        // AD-184: LW_AD184=off mede a obra como na AD-179 (antes × depois pareado)
        var off = Environment.GetEnvironmentVariable("LW_AD184") == "off"
            ? LivingWorld.Domain.Cities.CityLayoutRules.Default with { Streets = LivingWorld.Domain.Cities.StreetRules.Default.WithoutAd184() }
            : Environment.GetEnvironmentVariable("LW_AD194") == "off" // AD-194: material em horas, sem eventos de dia perdido
                ? LivingWorld.Domain.Cities.CityLayoutRules.Default with { Streets = LivingWorld.Domain.Cities.StreetRules.Default.WithoutAd194() }
                : null;
        // AD-192: LW_AD192=off|nohygiene|noregard|noleft mede a fatia desligada (pareado no mesmo binário)
        if (Environment.GetEnvironmentVariable("LW_AD192") is { } ad192)
        {
            var baseRules = off ?? LivingWorld.Domain.Cities.CityLayoutRules.Default;
            off = baseRules with { Streets = baseRules.Streets.WithAd192Mode(ad192) };
        }
        if (Environment.GetEnvironmentVariable("LW_AD195") is { } ad195) // AD-195: off|nowalk|nohome
        {
            var baseRules = off ?? LivingWorld.Domain.Cities.CityLayoutRules.Default;
            off = baseRules with { Streets = baseRules.Streets.WithAd195Mode(ad195) };
        }
        // #68/#202: LW_PRESENCE=on liga todas as mecânicas que já têm encontro e off desliga (pareado no mesmo binário); vazio = o cenário
        var presence = Environment.GetEnvironmentVariable("LW_PRESENCE") switch
        {
            "on" => LivingWorld.Domain.Population.Presence.PresenceRules.Default,
            "off" => new LivingWorld.Domain.Population.Presence.PresenceRules(),
            _ => null,
        };
        // #191: LW_DEARTH=off desliga o socorro da carestia (pareado no mesmo binário); vazio = o cenário
        var dearth = Environment.GetEnvironmentVariable("LW_DEARTH") == "off" ? new LivingWorld.Domain.Economy.DearthRules() : null;
        if (period == "padrao") return ScenarioRunner.Create(seed, cityLayout: off, presenceRules: presence, dearthRules: dearth);
        var root = System.Text.Json.Nodes.JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(period))!;
        root["Seed"] = seed;
        edit?.Invoke(root.AsObject());
        if (presence is not null) root["Presence"] = System.Text.Json.JsonSerializer.SerializeToNode(presence);
        if (dearth is not null) root.AsObject().Remove("Dearth");
        if (off is not null) root["CityLayout"] = System.Text.Json.JsonSerializer.SerializeToNode(off);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        if (!loaded.IsSuccess) throw new InvalidOperationException($"{period}: {loaded.Error}");
        return loaded.Value;
    }

    /// <summary>O nascer do sol do primeiro dia pela conta dos livros (declinação de Cooper 1969, cos H = −tg φ · tg δ), fora do motor, na
    /// latitude em que a semente pôs a vila (#311): a hora esperada da abertura muda com o lugar.</summary>
    public static double TextbookSunrise(WorldState world)
    {
        double latitude = world.ClimateRules.Weather!.LatitudeDeg * Math.PI / 180, day = world.CurrentDate.Month * 30 + world.CurrentDate.Day + 1;
        double declination = 23.45 * Math.PI / 180 * Math.Sin(2 * Math.PI * (284 + day) / 365);
        return 12 - Math.Acos(-Math.Tan(latitude) * Math.Tan(declination)) * 12 / Math.PI;
    }
}
