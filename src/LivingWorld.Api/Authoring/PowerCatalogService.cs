using System.Text.Json.Nodes;
using LivingWorld.Api.Admin;
using LivingWorld.Api.Creator;
using LivingWorld.Api.Packs;
using LivingWorld.Api.Players;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Catalog;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Authoring;

/// <summary>#1368: o catálogo de poderes do servidor (os do mundo aberto, os dos pacotes e os modelos que o jogador guardou) e quem pode dá-los: quem conduz o
/// mundo. Só na própria máquina, qualquer um; num servidor que outra alcança, só com o token de admin.
/// #1435: com vários jogadores, <c>PLAYER_POWERS_MAX=&lt;nível&gt;</c> é o administrador a dizer que quem visita pode criar um personagem com poderes, e até que domínio;
/// sem isso, não pode.</summary>
public sealed class PowerCatalogService(PackLibrary packs, CreatorTemplateLibrary templates, PlayerAuthPolicy policy, string? arrivalMax = null)
{
    public IReadOnlyList<PowerCatalogEntry> List(WorldState world, ICollection<string>? skipped = null) => PowerCatalog.Build(
        world, packs.All().Where(p => p.Pack is not null).Select(p => new PowerSource(p.Id, p.Pack!.Name, p.Pack.Blocks)),
        templates.List("power").Where(t => t.Error is null).Select(t => JsonNode.Parse(t.Block)).OfType<JsonObject>(), skipped);

    /// <summary>#1440: o criador de poderes com o que os pacotes do servidor somam a ele. O pacote com defeito, ou que repete um id, fica de fora e diz por quê.
    /// É lido ao abrir a tela; a conta de cada mexida usa <see cref="KnownMaker"/>.</summary>
    public PowerMaker Maker(ICollection<string>? skipped = null)
    {
        var maker = PowerMaker.Embedded;
        foreach (var entry in packs.All())
        {
            if (entry.Pack is not { } pack || pack.Blocks[PowerMakerPack.Key] is not { } block) continue;
            var more = PowerMakerPack.Add(maker, block);
            if (more.IsSuccess) maker = more.Value.Maker;
            else skipped?.Add($"{pack.Name}: {more.Error}");
        }
        return _maker = maker;
    }

    private volatile PowerMaker? _maker;

    /// <summary>O criador como foi lido da última vez, sem reler os pacotes: é o mesmo que a tela mostra.</summary>
    public PowerMaker KnownMaker() => _maker ?? Maker();

    /// <summary>O recorte que leva o poder a este mundo; nulo se ele já o tem ou se ninguém o conhece (o motor diz qual dos dois).</summary>
    public JsonObject? ParcelOf(WorldState world, string powerId) => List(world).FirstOrDefault(e => e.Id == powerId)?.Parcel;

    /// <summary>A escolha do criador com o recorte de cada poder. O recorte que veio no pedido não conta: só vale o do catálogo.</summary>
    public CharacterSpec Fill(WorldState world, CharacterSpec spec)
    {
        if (spec.Powers is not { Count: > 0 } chosen) return spec with { Powers = null };
        var known = List(world);
        return spec with { Powers = [.. chosen.Select(p => p with { Parcel = known.FirstOrDefault(e => e.Id == p.Id)?.Parcel })] };
    }

    /// <summary>Ninguém de outra máquina alcança este servidor: quem joga é quem conduz o mundo.</summary>
    public bool Local => !policy.Exposed;

    public bool MayGive(HttpContext? http, IConfiguration? config) => Local || http is not null && config is not null && AdminEndpoints.Authorize(http, config) is not null;

    /// <summary>Quem pede pode criar um personagem que já chega com poderes.</summary>
    public bool MayArrive(HttpContext http, IConfiguration config, WorldState world) => MayGive(http, config) || Ceiling(world) >= 0;

    /// <summary>O maior nível de domínio que quem pede pode escolher; vazio num mundo sem níveis ou para quem não pode chegar com poder.</summary>
    public string MasteryMax(HttpContext http, IConfiguration config, WorldState world)
    {
        if (world.Extraordinary is { Enabled: true, Mastery: null }) return "";
        var levels = PowerMastery.Shown(world).Levels;
        return MayGive(http, config) ? levels[^1].Id : Ceiling(world) is >= 0 and var at ? levels[at].Id : "";
    }

    /// <summary>Por que <c>PLAYER_POWERS_MAX</c> não serve neste mundo, ou nulo. Com um valor desses ninguém de fora chega com poder: quem administra precisa saber.</summary>
    public string? ArrivalProblem(WorldState world) => string.IsNullOrWhiteSpace(arrivalMax) || Ceiling(world) >= 0 ? null
        : $"PLAYER_POWERS_MAX={arrivalMax.Trim()} não é um nível de domínio deste mundo (use {string.Join(", ", PowerMastery.Shown(world).Levels.Select(l => l.Id))}); nenhum visitante chega com poder";

    private int Ceiling(WorldState world) => string.IsNullOrWhiteSpace(arrivalMax) ? -1 : LevelAt(world, arrivalMax.Trim());

    private static int LevelAt(WorldState world, string? id) => PowerMastery.Shown(world).Levels.ToList().FindIndex(l => l.Id == id);

    /// <summary>A escolha de quem cria um personagem, conferida com o que o administrador deixa: a recusa, ou a escolha com o domínio dito em cada poder.
    /// Vale igual pela rota e pelo canal do jogador.</summary>
    public (CharacterSpec Spec, PlayerReply? Refused) Arrive(HttpContext? http, IConfiguration? config, WorldState world, CharacterSpec spec)
    {
        if (spec.Powers is not { Count: > 0 } chosen || MayGive(http, config)) return (spec, null);
        int top = Ceiling(world);
        if (top < 0) return (spec, Denied(http, config));
        var levels = PowerMastery.Shown(world).Levels;
        if (chosen.Any(p => p?.Mastery is { } wanted && LevelAt(world, wanted) > top))
            return (spec, new(StatusCodes.Status403Forbidden, null, $"Neste servidor, um personagem novo chega no máximo em “{levels[top].Name}”."));
        return world.Extraordinary is { Enabled: true, Mastery: null } ? (spec, null)
            : (spec with { Powers = [.. chosen.Select(p => p is null || p.Mastery is not null ? p! : p with { Mastery = levels[0].Id })] }, null);
    }

    /// <summary>Nulo se quem pede conduz o mundo; senão 401 sem token e 403 com o errado.</summary>
    public IResult? Refusal(HttpContext http, IConfiguration config) =>
        Denied(http, config) is { } no ? Results.Json(new { error = no.Error }, statusCode: no.Status) : null;

    private PlayerReply? Denied(HttpContext? http, IConfiguration? config)
    {
        if (MayGive(http, config)) return null;
        bool sent = !string.IsNullOrEmpty(http?.Request.Headers[AdminEndpoints.TokenHeader].FirstOrDefault());
        return new(sent ? StatusCodes.Status403Forbidden : StatusCodes.Status401Unauthorized, null, "Neste servidor, só quem administra dá ou tira poderes.");
    }
}
