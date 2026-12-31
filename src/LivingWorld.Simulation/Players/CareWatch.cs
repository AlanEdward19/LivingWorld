using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Players;

/// <summary>#1187: até onde um perigo do corpo já foi: <c>Early</c> (dá tempo de sobra), <c>Danger</c> (a linha que já acorda quem dorme) e
/// <c>Last</c> (quase no fim).</summary>
public enum CareLevel { None, Early, Danger, Last }

/// <summary>#1187: o personagem próprio que espera a ordem (<see cref="BodyCare.Waits"/>) não se cuida sozinho; em troca o motor avisa cedo e, para
/// quem joga sozinho, segura o tempo: o primeiro aviso o traz a 1×, o perigo o para até o jogador agir. Só lê o mundo; quem lembra o que já avisou é
/// o hospedeiro, fora do mundo salvo.</summary>
public static class CareWatch
{
    /// <summary>O déficit (0–100) de quem está quase no fim: o tempo para de novo, se o jogador o soltou depois do primeiro perigo.</summary>
    private const int LastDeficit = 95;

    /// <summary>Os perigos do corpo que espera a ordem, por necessidade. Vazio para quem se cuida, para o possuído e sem jogador.</summary>
    public static IReadOnlyList<(string Id, CareLevel Level)> Of(WorldState world, Npc npc) => BodyCare.Waits(world, npc) ? Dangers(world, npc) : [];

    /// <summary>#1466: os mesmos perigos em qualquer pessoa, também na que se cuida sozinha.</summary>
    public static IReadOnlyList<(string Id, CareLevel Level)> Dangers(WorldState world, Npc npc)
    {
        var time = world.Players.Time;
        long hours = world.CurrentDate.TotalHours, ms = world.CurrentDate.TotalMilliseconds;
        List<(string, CareLevel)>? list = null;
        Add("thirst", ByDeficit(100 - npc.ThirstAt(hours), time));
        Add("hunger", ByDeficit(100 - npc.HungerAt(hours), time));
        if (npc.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Sleep) Add("sleep", ByDeficit(100 - npc.SleepAt(hours), time));
        if (WeatherSystem.RoughNightC(world, npc) is { } night && night < time.EarlyColdC) Add("cold", night < 0 ? CareLevel.Danger : CareLevel.Early);
        if (npc.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Sleep && LivingWorld.Simulation.Fire.Fires.Burning(world)) // #1338
            Add("fire", LivingWorld.Simulation.Fire.Fires.Threatens(world, npc) ? CareLevel.Danger : LivingWorld.Simulation.Fire.Fires.IsNear(world, npc) ? CareLevel.Early : CareLevel.None);
        Add("radiation", OfSun(world, ms)); // #739: para o tempo uma vez, quando a radiação chega
        if (npc.ExtraNeeds is not null)
            foreach (var (id, value, _) in CriticalNeeds.Now(world, npc, ms)) // o catálogo: abaixo da linha avisa; na que tira saúde, é perigo
                if (id is not ("thirst" or "hunger" or "sleep")) Add(id, value < HomeLife.HealthLine(world, id) ? CareLevel.Danger : CareLevel.Early);
        return list ?? (IReadOnlyList<(string, CareLevel)>)[];

        void Add(string id, CareLevel level) { if (level != CareLevel.None) (list ??= []).Add((id, level)); }
    }

    /// <summary>#739: o risco do sol sem ozônio, por ano: a partir de 1 em 100, perigo; a partir de 1 em 1000, aviso.</summary>
    internal static CareLevel OfSun(WorldState world, long ms) => Cosmos.SkyDamage.SunRisk(world, ms) switch { >= 0.01 => CareLevel.Danger, >= 0.001 => CareLevel.Early, _ => CareLevel.None };

    private static CareLevel ByDeficit(int deficit, TimeRules time) =>
        deficit >= LastDeficit ? CareLevel.Last : deficit >= time.CriticalNeedDeficit ? CareLevel.Danger : deficit >= time.EarlyDeficit ? CareLevel.Early : CareLevel.None;
}
