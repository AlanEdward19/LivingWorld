using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Api.Players;

/// <summary>#235: metas e diário do corpo controlado. Só lê, sob a trava do mundo, e só sob pedido (nunca por tick). As metas nascem do
/// estado do motor (<see cref="PlayerGoals"/>); o diário reaproveita a biografia (<see cref="PlayerDiary"/>); o texto é do catálogo de
/// apresentação, nunca da LLM.</summary>
public sealed partial class PlayerCommandGateway
{
    private PlayerReply NoBody(string playerId) =>
        new(StatusCodes.Status404NotFound, null, $"{PlayerCommands.NotFound} jogador não controla nenhum NPC");

    /// <summary>As metas do corpo, da mais urgente para a menos, cada uma com o próximo passo, e o progresso das habilidades.</summary>
    public PlayerReply Goals(string playerId, bool start = false)
    {
        lock (library.Gate)
        {
            var world = host.Current;
            if (PlayerCommands.ControlledBy(world, playerId) is not { } npc) return NoBody(playerId);
            var names = Names?.For(world);
            var rules = world.SkillsFor(ScenarioRunner.DefaultSkillsRules);
            var main = new
            {
                playerId,
                npcId = npc.Id.Value,
                urgencyLine = world.NeedsRules.UrgencyThreshold,
                goals = PlayerGoals.Of(world, npc).Select(g => new
                {
                    kind = g.Kind,
                    reason = g.Reason,
                    urgency = g.Urgency,
                    step = g.Step is { } s
                        ? new
                        {
                            command = s.Command,
                            kind = s.Kind,
                            targetId = s.TargetId,
                            verb = s.Verb,
                            label = s.Label,
                            x = s.X,
                            y = s.Y,
                            distance = s.Distance,
                            here = s.Here,
                            resourceId = s.ResourceId ?? -1
                        }
                        : new { command = "none", kind = "", targetId = 0L, verb = "", label = "", x = 0, y = 0, distance = 0, here = false, resourceId = -1 },
                }).ToList(),
                skills = PlayerSkills.Of(world, npc, rules).Select(k => new
                {
                    skillId = k.SkillId,
                    name = world.ObjectCatalog?.Careers?.SkillNameOf(k.SkillId) ?? world.ObjectCatalog?.Needs?.DayPlan?.Pastimes?.SkillNames?.GetValueOrDefault(k.SkillId) ?? names?.Skill(k.SkillId) ?? names?.Profession(rules.SkillByProfession.Where(kv => kv.Value.Id == k.SkillId).Select(kv => kv.Key).DefaultIfEmpty(-1).Min()) ?? "",
                    points = k.Points,
                    cap = k.Cap,
                    level = k.Level,
                    maxLevel = k.MaxLevel,
                    toNext = k.ToNext,
                    fraction = k.Fraction,
                    practicing = k.Practicing,
                    gainPerPractice = k.GainPerPractice,
                }).ToList(),
            };
            // #238: o ponto de partida só sob pedido (?start=true): a busca da mata custa, e a linha de metas é lida a cada poucos segundos
            var fields = System.Text.Json.JsonSerializer.SerializeToElement(main);
            var result = new Dictionary<string, object?>();
            foreach (var property in fields.EnumerateObject()) result[property.Name] = property.Value;
            if (PossessorLore.ViewOf(world, npc) is { } access) result["mindAccess"] = access; // #1462: até onde quem possui alcança a mente da pessoa
            if (PossessionManner.ViewOf(world, npc) is { } suspicion) result["suspicion"] = suspicion; // #1462: quem estranhou, por quê e o que vem depois
            if (PossessorLore.StrangersAround(world, npc) is { Count: > 0 } strangers) result["strangers"] = strangers.Select(p => new { id = p.Id, label = p.Label }).ToList(); // #1462: quem o corpo vê e de quem não tem o nome
            if (PossessorLore.Borrowed(world, npc) is { } borrowed) result["borrowed"] = new { homeUnknown = borrowed.HomeUnknown, craftUnknown = borrowed.CraftUnknown }; // #1447: o mapa só mostra o que quem possui já sabe
            if (start) result["start"] = PlayerStartQuery.Of(world, npc);
            if (LivingWorld.Simulation.Objects.MoodMechanic.ViewOf(world, npc, world.CurrentDate.TotalMilliseconds) is { } mood) result["mood"] = mood; // #262: aspiração, pontos, desejos e o que acabou de cumprir
            if (LivingWorld.Simulation.Objects.FaithMechanic.ViewOf(world, npc, world.CurrentDate.TotalMilliseconds) is { } faith) result["faith"] = faith; // #305: a fé do corpo e o dom que ele tem
            if (LivingWorld.Simulation.Extraordinary.Realtime.PowerMasteryView.For(world, npc) is { } power) result["power"] = power; // #1444: o nível no poder, o que falta e como treinar
            result["favors"] = LivingWorld.Simulation.Favors.FavorsView.For(world, npc); // #1444: o que lhe pediram, o que ele pediu e o que falta
            return new PlayerReply(StatusCodes.Status200OK, result, null);
        }
    }

    /// <summary>#455: as falas que o corpo pode dizer a <paramref name="npcId"/> agora, do motor (<see cref="DialogueOffers"/>): só lê, sob a trava, só sob pedido. 404 sem corpo ou sem a pessoa.</summary>
    public PlayerReply Dialogue(string playerId, long npcId)
    {
        lock (library.Gate)
        {
            var world = host.Current;
            if (PlayerCommands.ControlledBy(world, playerId) is not { } npc) return NoBody(playerId);
            if (world.FindNpc(new NpcId(npcId)) is not { } other) return new(StatusCodes.Status404NotFound, null, $"{PlayerCommands.NotFound} pessoa desconhecida");
            var reply = new Dictionary<string, object?>
            {
                ["playerId"] = playerId,
                ["npcId"] = npcId,
                ["name"] = PossessorLore.LabelFor(world, npc, other), // #1462: o nome aparece quando os dois se conhecem; até lá, como se vê a pessoa
                ["choices"] = DialogueOffers.For(world, npc, other),
            };
            if (PossessorLore.UnreachedText(world, npc, other) is { } missing) reply["unreached"] = missing;
            return new PlayerReply(StatusCodes.Status200OK, reply, null);
        }
    }

    /// <summary>#1465: o diário com as notícias do personagem (<c>?news=true</c>): o mesmo de sempre mais <c>news</c>, o que ele viu ou lhe contaram, na versão dele.</summary>
    public PlayerReply DiaryWithNews(string playerId)
    {
        lock (library.Gate)
        {
            var reply = Diary(playerId);
            if (!reply.Ok) return reply;
            var world = host.Current;
            var fields = System.Text.Json.JsonSerializer.SerializeToElement(reply.Body).EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value);
            fields["news"] = PlayerNews.Of(world, PlayerCommands.ControlledBy(world, playerId)!, Names?.For(world) ?? Visual.Observable.PresentationNames.None);
            return reply with { Body = fields };
        }
    }

    /// <summary>O diário: o que o mundo registrou sobre a pessoa e o que o jogador fez com o corpo, do mais novo para o mais velho.</summary>
    public PlayerReply Diary(string playerId)
    {
        lock (library.Gate)
        {
            var world = host.Current;
            if (PlayerCommands.ControlledBy(world, playerId) is not { } npc) return NoBody(playerId);
            long? since = PlayerDiary.ControlledSince(players.Log, playerId, npc.Id.Value);
            var calendar = world.Calendar;
            return new PlayerReply(StatusCodes.Status200OK, new
            {
                playerId,
                npcId = npc.Id.Value,
                name = npc.Name,
                controlledSinceMs = since ?? 0L,
                story = LivingWorld.Simulation.Favors.LifeStory.Of(world, npc), // #1444: os capítulos que o passado dele já tem
                entries = PlayerDiary.Of(world, npc, playerId, players.Log, since).Select(e =>
                {
                    long hours = e.AtMs / WorldMillis.PerHour;
                    var otherNpc = e.TargetId is { } id && e.Interaction is null or "person" or DialogueOffers.Kind ? world.FindNpc(new NpcId(id)) : null; // #272: o alvo de um móvel ou de uma vaga não é uma pessoa
                    var other = otherNpc is null ? "" : PossessorLore.NameFor(world, npc, otherNpc);
                    var line = new Dictionary<string, object?>
                    {
                        ["atMs"] = e.AtMs,
                        ["year"] = Visual.Observable.CalendarText.ShownYear(hours / calendar.HoursPerYear), // #557: a mesma regra do relógio
                        ["month"] = hours % calendar.HoursPerYear / calendar.HoursPerMonth + 1,
                        ["day"] = hours % calendar.HoursPerMonth / calendar.HoursPerDay + 1,
                        ["hour"] = (int)(hours % calendar.HoursPerDay),
                        ["source"] = e.Source,
                        ["kind"] = e.Kind,
                        ["text"] = DiaryText(e, other, UseName(world, e.Verb), otherNpc?.Sex, npc.Sex),
                        ["significance"] = e.Significance,
                        ["milestone"] = e.Milestone,
                        ["whileControlled"] = e.WhileControlled,
                        ["otherId"] = other.Length > 0 ? e.TargetId ?? -1L : -1L,
                        ["otherName"] = other,
                    };
                    if (e.Count > 1) line["count"] = e.Count; // #271: só quando juntou fatos iguais do dia (o contrato de sempre não muda)
                    return line;
                }).ToList(),
            }, null);
        }
    }

    private static readonly IReadOnlyDictionary<string, string> Deeds = new Dictionary<string, string>
    {
        ["Eat"] = "Comeu",
        ["Sleep"] = "Dormiu",
        ["Work"] = "Trabalhou",
        ["Socialize"] = "Foi ao convívio",
        ["Idle"] = "Ficou à toa",
        ["Buy"] = "Foi às compras",
        ["Steal"] = "Furtou",
        ["Cry"] = "Chorou",
        ["UsePower"] = "Usou um poder",
        ["Travel"] = "Pôs-se a caminho",
        ["take"] = "Pegou algo na despensa",
        ["deposit"] = "Guardou o que levava",
        ["buy"] = "Comprou na banca",
        ["sell"] = "Vendeu",
        ["talk"] = "Conversou",
        ["strike"] = "Golpeou",
        ["drink"] = "Bebeu",
        ["fill"] = "Encheu o cântaro",
        ["enter"] = "Entrou num prédio",
        ["exit"] = "Saiu de um prédio",
        ["work"] = "Foi trabalhar",
        ["steal"] = "Furtou",
        ["collect"] = "Recolheu um achado",
        ["up"] = "Subiu",
        ["down"] = "Desceu",
        ["return"] = "Devolveu o que levava",
        ["home"] = "Tentou entrar em casa",
        ["make"] = "Escolheu o serviço no trabalho",
        ["carry"] = "Levou alguém nos braços",
        ["handover"] = "Entregou a criança em casa",
    };

    /// <summary>#272: o nome do uso do catálogo ("Navegar na internet") quando o verbo é <c>use:id</c> (ou na fila); nulo senão.</summary>
    private static string? UseName(LivingWorld.Simulation.Core.WorldState world, string? verb)
    {
        string? v = verb is not null && verb.StartsWith("queue:", StringComparison.Ordinal) ? verb[6..] : verb;
        if (v is null || !v.StartsWith("use:", StringComparison.Ordinal)) return null;
        string id = v[4..];
        return world.ObjectCatalog?.Objects.SelectMany(o => o.Uses ?? []).FirstOrDefault(u => u.Id == id)?.Name;
    }

    /// <summary>#272: o que o corpo fez pelos verbos com argumento da roda ("use:study", "apply:escritorio@7", "buy:computer"): antes caíam em "Agiu". O uso do móvel diz o nome do uso no catálogo.</summary>
    private static string? DeedByPrefix(string verb)
    {
        string v = verb.StartsWith("queue:", StringComparison.Ordinal) ? verb[6..] : verb;
        return v.Split(':')[0] switch
        {
            "use" => "Usou algo da casa",
            "apply" => "Candidatou-se a uma vaga",
            "pay" => "Pagou uma conta",
            "buy" => "Comprou um móvel",
            "deliver" => "Pediu a entrega",
            "place" or "autoplace" => "Pôs um móvel na casa",
            "fetch" or "fetchhelp" or "load" or "loadhelp" => "Foi buscar um móvel",
            "social" => "Conversou com alguém",
            _ => null,
        };
    }

    /// <summary>Texto de uma linha do diário, em português: o catálogo seguro do log para o que o mundo registrou (nada de payload
    /// técnico), a tabela de verbos para o que o jogador fez; "com X" quando há outra pessoa. #593: o que cita alguém concorda com o sexo dele ou
    /// dela (<paramref name="otherSex"/>; <paramref name="selfSex"/> é o do corpo do diário).</summary>
    private static string DiaryText(DiaryEntry e, string other, string? useName = null, LivingWorld.Domain.Population.Sex? otherSex = null, LivingWorld.Domain.Population.Sex selfSex = LivingWorld.Domain.Population.Sex.Male)
    {
        string text = e.Source is "career" or "fact" && e.Text is { Length: > 0 } said ? said // #272: o livro de emprego (e o fato que tem um motivo, #691) diz com as palavras do motor
            : e.Source == "fact" && Enum.TryParse<WorldEventKind>(e.Kind, out var kind)
            ? LivingEventPresentationCatalog.Describe(kind)
            : e.Interaction == DialogueOffers.Kind ? "Conversou" // #455: a fala escolhida na conversa (o verbo é o id da fala)
            : e.Verb == "abandon" ? otherSex is { } child ? LivingWorld.Domain.Objects.Gendered.Pick("Abandonou o filho", "Abandonou a filha", child) : "Abandonou o filho ou a filha"
            : e.Verb is { } verb && Deeds.TryGetValue(verb, out var did) ? did
            : useName is not null ? $"Usou: {useName}"
            : e.Verb is { } prefixed && DeedByPrefix(prefixed) is { } byPrefix ? byPrefix
            : e.Kind switch { "Persuade" => LivingWorld.Domain.Objects.Gendered.Pick("Tentou convencer quem o possui", "Tentou convencer quem a possui", selfSex), "Strike" => "Golpeou", "UsePower" => "Usou um poder", "Form" => "Mudou de forma", "Sleep" => "Dormiu", _ => "Agiu" };
        if (e.Count > 1) text += $" (×{e.Count})"; // #271: fatos iguais do mesmo dia numa linha só
        return other.Length > 0 ? $"{text} (com {other})" : text;
    }
}
